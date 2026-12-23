using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// Rearranging the backlog (<see cref="ReorderBacklogStory"/>). A key moves the row at once; the request goes when the
/// presses pause for <see cref="ReorderPause"/>, so ten presses are one request (a drop goes at once). A move waiting
/// when the view is left is sent then; one that waits for another action's dialog or request is sent after it. The list
/// shows a move until a read started after it was accepted; a failed one goes back. The first place of an item that had
/// none asks at once, and goes back when that is cancelled.
/// </summary>
public sealed partial class BacklogBoard
{
    public static readonly TimeSpan ReorderPause = TimeSpan.FromSeconds(0.8);

    private readonly List<OrderChange> _orders = [];
    private BacklogList? _lastRead;
    private CancellationTokenSource? _pause;
    private Task _pausing = Task.CompletedTask;
    private Task _sending = Task.CompletedTask;
    private int _failedMoves;
    private bool _disposed;

    /// <summary>Where a dragged story would land (the line the view draws), else null.</summary>
    [ObservableProperty]
    public partial StoryDrop? Drop { get; set; }

    /// <summary>Whether a move has not yet been accepted by Azure DevOps; one whose dialog is not answered is none.</summary>
    public bool HasUnsentMove => _orders.Any(o => o is { SentAfter: null, IsUnanswered: false });

    /// <summary>What has not yet been accepted, in words: <c>the move of User Story 4165</c>.</summary>
    public string UnsentMoves
    {
        get
        {
            var names = _orders.Where(o => o is { SentAfter: null, IsUnanswered: false }).Select(o => o.Name).Distinct().ToList();
            return names.Count == 0 ? "a move" : $"the move of {string.Join(" and ", names)}";
        }
    }

    /// <summary>Why the order of <paramref name="row"/> cannot be changed now, or null.</summary>
    public string? ReorderOffReason(WorkItemRowViewModel? row)
    {
        if (row is null)
        {
            return OrderReasons.SelectStoryReason;
        }

        if (row.IsChild)
        {
            return OrderReasons.ChildReason;
        }

        // From a list read on this connection only: a cached one's order may be days old.
        if (Lists is not { Marks.Applied: > 0, Value: { } list })
        {
            return OrderReasons.OrderNotReadReason;
        }

        // Being read or open: the form places a new story against the order as it is.
        if (_openStory is not null || NewStoryPreparing is not null)
        {
            return OrderReasons.FormReason;
        }

        if (OrderReasons.OffReason(Text, Scope, list.MayHaveMore, list.Backlog) is { } off)
        {
            return off;
        }

        return row.Snapshot is not { } item ? null
            : !list.Backlog.IsRequirement(item.Type) ? $"{item.Type} is not on the backlog level, so its place cannot be changed."
            : list.Finished?.Any(f => f.Id == item.Id) == true ? $"{row.Name} is finished ({item.State}), so its place cannot be changed."
            : null;
    }

    /// <summary>
    /// Moves the selected story by <paramref name="step"/> (<see cref="BacklogOrder.Up"/>, Down, Top, Bottom) within its
    /// group; returns why not, or null when it moved.
    /// </summary>
    public string? MoveStory(int step)
    {
        var row = Detail.Selected;
        if (ReorderOffReason(row) is { } reason)
        {
            return reason;
        }

        var list = WithMoves(Lists!.Value!);
        if (BacklogOrder.GroupOf(list, Today, row!.Id) is not { } order)
        {
            return OrderReasons.OrderNotReadReason;
        }

        if (order.IsUnplaced && step == BacklogOrder.Down)
        {
            return OrderReasons.UnplacedReason;
        }

        var target = BacklogOrder.Target(order.Index, order.Ids.Count, step);
        if (target == order.Index)
        {
            var group = Groups.FirstOrDefault(g => g.Key == order.Key)?.Name ?? "its group";
            return $"{row.Name} is already {(step < 0 ? "first" : "last")} in {group}.";
        }

        var action = step switch
        {
            BacklogOrder.Top => ReorderBacklogStory.Top,
            BacklogOrder.Bottom => ReorderBacklogStory.Bottom,
            _ => null,
        };
        Move(list, order, row.Id, target, action);
        return null;
    }

    /// <summary>
    /// Where story <paramref name="dragged"/> lands when let go over row <paramref name="overId"/> (its upper or lower
    /// half): between stories of its own group, never among another story's tasks and bugs. Null where it cannot go, or
    /// where it already is.
    /// </summary>
    public StoryDrop? DropAt(int dragged, int overId, bool lowerHalf)
    {
        if (Lists?.Value is not { } read || BacklogOrder.GroupOf(WithMoves(read), Today, dragged) is not { } order
            || Groups.FirstOrDefault(g => g.Key == order.Key) is not { } group)
        {
            return null;
        }

        var rows = group.Rows.ToList();
        var at = rows.FindIndex(r => r.Id == overId);
        if (at < 0)
        {
            return null;
        }

        var below = lowerHalf || rows[at].IsChild;
        while (at > 0 && rows[at].IsChild)
        {
            at--;
        }

        var story = rows[at].Id;
        if (story == dragged)
        {
            return null;
        }

        if (PlaceBeside(order.Ids, dragged, story, below) == order.Index)
        {
            return null;
        }

        var end = at;
        while (below && end + 1 < rows.Count && rows[end + 1].IsChild)
        {
            end++;
        }

        return new StoryDrop(dragged, story, below, rows[end].Id);
    }

    /// <summary>
    /// Puts the story where <see cref="Drop"/> shows, by the list as it is now (a refresh may have changed it since the
    /// line was drawn), and sends it at once; returns why not, or null.
    /// </summary>
    public string? DropStory(StoryDrop drop)
    {
        ArgumentNullException.ThrowIfNull(drop);
        Drop = null;
        var row = VisibleRows().FirstOrDefault(r => r.Id == drop.StoryId);
        if (ReorderOffReason(row) is { } reason)
        {
            return row is null ? OrderReasons.DraggedGoneReason : reason;
        }

        var list = WithMoves(Lists!.Value!);
        if (BacklogOrder.GroupOf(list, Today, drop.StoryId) is not { } order || !order.Ids.Contains(drop.TargetStoryId))
        {
            return OrderReasons.DroppedByGoneReason;
        }

        var index = PlaceBeside(order.Ids, drop.StoryId, drop.TargetStoryId, drop.Below);
        if (index != order.Index)
        {
            Detail.Selection.SelectRow(row!);
            Move(list, order, drop.StoryId, index, null);
            SendWaitingMove();
        }

        return null;
    }

    // The place of the dragged story when put above or below another of its group.
    private static int PlaceBeside(IReadOnlyList<int> ids, int dragged, int target, bool below) =>
        ids.Where(i => i != dragged).ToList().IndexOf(target) + (below ? 1 : 0);

    /// <summary>Sends a waiting move now; false when one of those it sent or waited for failed.</summary>
    public async Task<bool> FlushMovesAsync()
    {
        var failed = _failedMoves;
        SendWaitingMove();
        await _sending;
        return failed == _failedMoves;
    }

    /// <summary>Completes once no pause runs and nothing is being sent (screenshots, tests).</summary>
    public async Task WhenMovesSettledAsync()
    {
        await _pausing;
        await _sending;
    }

    private DateOnly Today => SprintPhaseRules.Today(_time);

    private void Move(BacklogList list, StoryOrder order, int id, int target, string? action)
    {
        var waiting = _orders.FirstOrDefault(o => !o.IsSealed);
        if (waiting is not null && waiting.Id != id)
        {
            // Another story: the first one's place is settled now, and it is sent first.
            SendWaitingMove();
            waiting = null;
        }

        var to = BacklogOrder.NeighboursOf(BacklogOrder.Moved(order.Ids, id, target), id);
        if (waiting is null)
        {
            waiting = OrderChange.Of(list, order, id, to);
            _orders.Add(waiting);
        }

        waiting.To = to;
        waiting.ToIndex = target;
        waiting.Action = action is not null ? action : waiting.WasUnplaced || target < waiting.FromIndex ? ReorderBacklogStory.Up : ReorderBacklogStory.Down;
        StopPause();
        if (waiting.WasUnplaced)
        {
            // Shown where it would go, then asked at once: no pause, as a dialog that comes late would take a later key.
            Apply();
            SendWaitingMove();
            return;
        }

        if (waiting.To == waiting.From)
        {
            // Back where it started: nothing to send.
            _orders.Remove(waiting);
        }
        else
        {
            _pause = new CancellationTokenSource();
            _pausing = PauseThenSendAsync(_pause);
        }

        Apply();
    }

    // Each pause is its own source: one that ran out but whose continuation is still queued when a later press starts
    // another does nothing (it must not seal the newer move).
    private async Task PauseThenSendAsync(CancellationTokenSource pause)
    {
        try
        {
            await Task.Delay(ReorderPause, _time, pause.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (ReferenceEquals(pause, _pause))
        {
            SendWaitingMove();
        }
    }

    private void StopPause()
    {
        _pause?.Cancel();
        _pause?.Dispose();
        _pause = null;
    }

    // Seals the waiting move and sends the sealed ones, one after the other.
    private void SendWaitingMove()
    {
        StopPause();
        foreach (var change in _orders)
        {
            change.IsSealed = true;
        }

        if (_sending.IsCompleted)
        {
            _sending = SendMovesAsync();
        }
    }

    private async Task SendMovesAsync()
    {
        var actions = _services.Actions;
        while (_orders.FirstOrDefault(o => o.IsSealed && o.SentAfter is null) is { } change)
        {
            // One action at a time: a move made while a dialog is open or something is sent waits for it.
            while (actions.IsBusy)
            {
                await BacklogMoveSend.ChangeOfAsync(actions);
            }

            // What it waited for may have been this very change (an Undo from the toast, sent by the pipeline itself).
            if (change.SentAfter is not null || !_orders.Contains(change))
            {
                continue;
            }

            // Never asked over another view.
            if (change.IsUnanswered && Lists is null)
            {
                _orders.Remove(change);
                actions.ReportFailure($"{change.Name} was not given a place: its list was left before the question.");
                continue;
            }

            if (NotSendable(change) is { } why)
            {
                Failed(change);
                actions.ReportFailure($"The move of {change.Name} was not sent: {why}");
                continue;
            }

            var outcome = await actions.RunAsync(RequestFor(change));
            if (outcome == ActionOutcome.Busy)
            {
                continue;
            }

            if (outcome == ActionOutcome.Cancelled)
            {
                // Not placed: the row goes back, and nothing failed.
                _orders.Remove(change);
                Apply();
                continue;
            }

            if (change.SentAfter is null && _orders.Contains(change))
            {
                Failed(change);
            }
        }
    }

    private ActionRequest RequestFor(OrderChange change) => change.WasUnplaced
        ? ReorderBacklogStory.Placement(Connection, change, _lastRead?.Stories ?? [], ct => SendAsync(change, ct)) with { Refresh = ReadAgain }
        : ReorderBacklogStory.Create(Connection, change, ct => SendAsync(change, ct), () => RequestFor(change.Reverse())) with
        {
            UndoBlocked = () => UndoBlocked(change),
            Refresh = ReadAgain,
        };

    private async Task SendAsync(OrderChange change, CancellationToken cancellationToken)
    {
        // An Undo's move shows as its request starts, as a move by key showed at the press.
        if (!_orders.Contains(change))
        {
            _orders.Add(change);
            Apply();
        }

        change.IsUnanswered = false;
        try
        {
            if (Lists?.IsFresh != true)
            {
                await BacklogMoveSend.CheckNowAsync(Connection, _sync, _time, LevelId, change, cancellationToken);
            }
            else if (change.WasUnplaced && NotSendable(change) is { } why)
            {
                // The list was read again while the dialog was open.
                throw BacklogMoveSend.NotSent(change, why);
            }

            await BacklogMoveSend.SendAsync(Connection, change, cancellationToken);
        }
        catch
        {
            Failed(change);
            throw;
        }

        change.SentAfter = Lists?.Marks.Started ?? 0;
    }

    // The row goes back, and the list is read again.
    private void Failed(OrderChange change)
    {
        if (_orders.Remove(change))
        {
            _failedMoves++;
            Apply();
            ReadAgain();
        }
    }

    // Why a move that waited no longer fits the list, or null. A list that is not fresh does not say: it is read before the send.
    private string? NotSendable(OrderChange change) =>
        Lists?.IsFresh != true || _lastRead is { } read && BacklogMoveSend.StillFits(read, Today, _orders.TakeWhile(o => !ReferenceEquals(o, change)).Append(change), change)
            ? null
            : BacklogMoveSend.ListChanged;

    private string? UndoBlocked(OrderChange change)
    {
        if (_disposed)
        {
            return "the connection or profile changed since.";
        }

        if (_orders.Any(o => o.Id == change.Id && o.SentAfter is null))
        {
            return $"{change.Name} has been moved again since.";
        }

        // Not shown, or read too long ago: the list is read before it is sent, and says then.
        return Lists?.IsFresh != true || StoriesOf(change) is { } ids && BacklogOrder.CanGoBetween(ids, change.Id, change.From)
            ? null
            : BacklogMoveSend.NeighboursGone;
    }

    // The stories of the change's group as last read, with the moves since; null when it is no longer in that group.
    private IReadOnlyList<int>? StoriesOf(OrderChange change) =>
        _lastRead is { } read && BacklogOrder.GroupOf(WithMoves(read), Today, change.Id) is { } order && order.Key == change.GroupKey
            ? order.Ids
            : null;

    private IReadOnlyList<WorkItemSnapshot> WithOrder(IReadOnlyList<WorkItemSnapshot> stories) => BacklogMoveSend.WithOrder(stories, _orders);

    // A read started after a move was accepted shows it: the list's own order takes over.
    private void DropShownMoves(ReadMarks marks)
    {
        var shown = _orders.Where(o => o.SentAfter is { } after && marks.Applied > after).ToList();
        _orders.RemoveAll(shown.Contains);
        if (shown.Find(o => o.WasUnplaced && Lists!.Value!.Stories.Any(s => s.Id == o.Id && s.Order is null)) is { } unplaced)
        {
            _services.Actions.ReportFailure(ReorderBacklogStory.StillUnplaced(unplaced.Name));
        }
    }

    // The lists were leased anew, so their reads are numbered from the start again.
    private void RestartShownMoves() => _orders.ForEach(o => o.SentAfter = o.SentAfter is null ? null : 0);
}
