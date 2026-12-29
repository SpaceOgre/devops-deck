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

    private readonly OrderQueue _orders = new();
    private BacklogList? _lastRead;
    private CancellationTokenSource? _pause;
    private Task _pausing = Task.CompletedTask;
    private Task _sending = Task.CompletedTask;
    private int _failedMoves;

    // A move was sent and refused, or not answered: what the list then is, is not known before it is read.
    private bool _readFirst;
    private bool _disposed;

    /// <summary>Where a dragged story would land (the line the view draws), else null.</summary>
    [ObservableProperty]
    public partial StoryDrop? Drop { get; set; }

    /// <summary>Whether a move has not yet been accepted by Azure DevOps; one whose dialog is not answered is none.</summary>
    public bool HasUnsentMove => _orders.Unsent is not null;

    /// <summary>What has not yet been accepted, in words: <c>the move of User Story 4165</c>.</summary>
    public string UnsentMoves => _orders.Unsent ?? "a move";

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

        if (_orders.Placement(row.Id) is { IsAsked: true })
        {
            return OrderReasons.AskedReason;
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

        var failed = SettleOther(row!.Id);
        if (BacklogOrder.GroupOf(WithMoves(Lists!.Value!), Today, row.Id) is not { } order)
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

        Move(Lists.Value!, row.Id, target, ReorderBacklogStory.EndName(step), failed);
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

        if (BacklogOrder.PlaceBeside(order.Ids, dragged, story, below) == order.Index)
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

    /// <summary>Whether <paramref name="overId"/> is listed in the group of <paramref name="dragged"/>: a row moves only there.</summary>
    public bool IsInGroupOf(int dragged, int overId) =>
        Groups.Any(g => g.Rows.Any(r => r.Id == dragged) && g.Rows.Any(r => r.Id == overId));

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

        var failed = SettleOther(drop.StoryId);
        if (BacklogOrder.GroupOf(WithMoves(Lists!.Value!), Today, drop.StoryId) is not { } order || !order.Ids.Contains(drop.TargetStoryId))
        {
            return OrderReasons.DroppedByGoneReason;
        }

        var index = BacklogOrder.PlaceBeside(order.Ids, drop.StoryId, drop.TargetStoryId, drop.Below);
        if (index != order.Index)
        {
            Detail.Selection.SelectRow(row!);
            Move(Lists.Value!, drop.StoryId, index, null, failed);
            SendWaitingMove();
        }

        return null;
    }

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

    // Another story's move is settled by a press on this one, and sent first, before this one's order is worked out: it may be
    // refused at once. Returns how many had failed until then.
    private int SettleOther(int id)
    {
        var failed = _failedMoves;
        if (_orders.Open is { } open && open.Id != id)
        {
            SendWaitingMove();
        }

        return failed;
    }

    private void Move(BacklogList list, int id, int target, string? action, int failed)
    {
        var change = _orders.Press(
            id, target, () => BacklogOrder.GroupOf(WithMoves(list), Today, id)!, (order, after) => OrderChange.Of(list, order, id, after, failed));
        StopPause();
        if (change is { WasUnplaced: false })
        {
            change.Action = action ?? (change.ToIndex < change.FromIndex ? ReorderBacklogStory.Up : ReorderBacklogStory.Down);
            _pause = new CancellationTokenSource();
            _pausing = PauseThenSendAsync(_pause);
        }

        Apply();
        if (change is null or { WasUnplaced: true })
        {
            // A first place is asked at once: no pause, as a dialog that comes late would take a later key. A move that came to
            // nothing leaves what waited before it.
            change?.Action = action ?? ReorderBacklogStory.Up;
            SendWaitingMove();
        }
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
        _orders.Seal();
        if (_sending.IsCompleted)
        {
            _sending = SendMovesAsync();
        }
    }

    private async Task SendMovesAsync()
    {
        var actions = _services.Actions;
        for (var follows = false; _orders.Next is { } change; follows = true)
        {
            // One action at a time: a move made while a dialog is open or something is sent waits for it.
            while (actions.IsBusy)
            {
                follows = true;
                await BacklogMoveSend.ChangeOfAsync(actions);
            }

            // What it waited for may have been this very change (an Undo from the toast, sent by the pipeline itself).
            if (change.SentAfter is not null || !_orders.Contains(change))
            {
                continue;
            }

            // What went wrong just before this one stays in the notice.
            var earlier = follows || _failedMoves > change.FailedBefore ? actions.LastResult : null;

            // Never asked over another view.
            var left = change.IsUnanswered && Lists is null;
            if ((left ? $"{change.Name} was not given a place: its list was left before the question."
                : NotSendable(change) is { } why ? $"The move of {change.Name} was not sent: {why}" : null) is { } said)
            {
                _ = left ? TakeBack(change) : Failed(change);
                actions.ReportFailure(said);
                actions.KeepFailure(earlier);
                continue;
            }

            change.IsAsked = true;
            var running = actions.RunAsync(RequestFor(change).On(Connection));
            actions.KeepFailure(earlier);
            var outcome = await running;
            actions.KeepFailure(earlier);
            if (outcome == ActionOutcome.Busy)
            {
                change.IsAsked = false;
                continue;
            }

            if (outcome == ActionOutcome.Cancelled)
            {
                // Not placed: the row goes back, and nothing failed.
                TakeBack(change);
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
            if (UndoWaits is { } waits)
            {
                // Made between the press on Undo and here.
                throw BacklogMoveSend.NotSent(change, waits);
            }

            _orders.AddSending(change);
            Apply();
        }

        change.IsUnanswered = false;
        try
        {
            if (Lists?.IsFresh != true || _readFirst)
            {
                await BacklogMoveSend.CheckNowAsync(Connection, _sync, _time, LevelId, change, cancellationToken);
                _readFirst = false;
            }
            else if (NotSendable(change) is { } why)
            {
                // The list was read again while the dialog was open, or since it was checked.
                throw BacklogMoveSend.NotSent(change, why);
            }

            await BacklogMoveSend.SendAsync(Connection, change, cancellationToken);
        }
        catch (Exception ex)
        {
            _readFirst |= ex is not ActionNotSentException;
            Failed(change);
            throw;
        }

        change.SentAfter = Lists?.Marks.Started ?? 0;
        Apply();
    }

    // The row goes back, and the list is read again.
    private bool Failed(OrderChange change)
    {
        var held = TakeBack(change);
        if (held)
        {
            _failedMoves++;
            ReadAgain();
        }

        return held;
    }

    private bool TakeBack(OrderChange change)
    {
        var held = _orders.TakeBack(change);
        Apply();
        return held;
    }

    // Why a move is not sent by the list as last read with our accepted moves, or null. A list that is not fresh does not
    // say: it is read before the send.
    private string? NotSendable(OrderChange change) =>
        Lists?.IsFresh != true ? null
        : _lastRead is not { } read ? BacklogMoveSend.ListChanged
        : BacklogMoveSend.WhyNot(
            read with { Stories = [.. read.Stories.Select(_moved.Apply)] }, Today, _orders.Accepted, change);

    private string? UndoBlocked(OrderChange change)
    {
        if (_disposed)
        {
            return "the connection or profile changed since.";
        }

        return UndoWaits ?? NotSendable(change.Reverse());
    }

    // An Undo goes back to an order that a waiting move was not made on, so none starts before that is done.
    private string? UndoWaits => _orders.Waiting is { } waiting ? $"{waiting} is not done yet." : null;

    private IReadOnlyList<WorkItemSnapshot> WithOrder(IReadOnlyList<WorkItemSnapshot> stories) => BacklogMoveSend.WithOrder(stories, _orders.All);

    // A read started after a move was accepted shows it: the list's own order takes over.
    private void DropShownMoves(ReadMarks marks)
    {
        if (_orders.TakeShown(marks.Applied).FirstOrDefault(o => o.WasUnplaced && Lists!.Value!.Stories.Any(s => s.Id == o.Id && s.Order is null)) is { } unplaced)
        {
            _services.Actions.ReportFailure(ReorderBacklogStory.StillUnplaced(unplaced.Name));
        }
    }
}
