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
/// shows a move until a read started after it was accepted; a failed one goes back.
/// </summary>
public sealed partial class BacklogBoard
{
    public static readonly TimeSpan ReorderPause = TimeSpan.FromSeconds(0.8);

    public const string SelectStoryReason = "Select a story to move it.";

    public const string ChildReason = "Tasks and bugs are not moved on their own: they stay under their story, by id.";

    public const string OrderNotReadReason = "The backlog has not been read on this connection yet.";

    public const string FilterReason = "A filter hides stories: clear it to change the order.";

    public const string MineReason = "Mine hides stories: choose Everyone to change the order.";

    public const string FormReason = "Finish or close the new story first.";

    public const string CutReason = "The list stopped at its cap, so not every story is known: change the order in Azure DevOps.";

    public const string NoOrderFieldReason = "The team's backlog configuration names no order field.";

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

    /// <summary>Whether a move has not yet been accepted by Azure DevOps.</summary>
    public bool HasUnsentMove => _orders.Any(o => o.SentAfter is null);

    /// <summary>What has not yet been accepted, in words: <c>the move of User Story 4165</c>.</summary>
    public string UnsentMoves
    {
        get
        {
            var names = _orders.Where(o => o.SentAfter is null).Select(o => o.Name).Distinct().ToList();
            return names.Count == 0 ? "a move" : $"the move of {string.Join(" and ", names)}";
        }
    }

    /// <summary>
    /// Why the order cannot be changed in a list as it is shown, here and in the plan, or null: stories hidden by the
    /// filter's <paramref name="text"/> or by Mine, a list that stopped at its cap, or a backlog without an order field.
    /// </summary>
    internal static string? OrderOffReason(string? text, Shared.Settings.SprintsScope scope, bool mayHaveMore, TeamBacklog? backlog) =>
        !string.IsNullOrWhiteSpace(text) ? FilterReason
        : scope == Shared.Settings.SprintsScope.Mine ? MineReason
        : mayHaveMore ? CutReason
        : backlog is not null && !LoadWorkItems.IsPlainReferenceName(backlog.OrderField) ? NoOrderFieldReason
        : null;

    /// <summary>Why the order of <paramref name="row"/> cannot be changed now, or null.</summary>
    public string? ReorderOffReason(WorkItemRowViewModel? row)
    {
        if (row is null)
        {
            return SelectStoryReason;
        }

        if (row.IsChild)
        {
            return ChildReason;
        }

        // From a list read on this connection only: a cached one's order may be days old.
        if (Lists is not { Marks.Applied: > 0, Value: { } list })
        {
            return OrderNotReadReason;
        }

        // Being read or open: the form places a new story against the order as it is.
        if (_openStory is not null || NewStoryPreparing is not null)
        {
            return FormReason;
        }

        if (OrderOffReason(Text, Scope, list.MayHaveMore, list.Backlog) is { } off)
        {
            return off;
        }

        return row.Snapshot is { } item && !list.Backlog.IsRequirement(item.Type)
            ? $"{item.Type} is not on the backlog level, so its place cannot be changed."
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
        if (BacklogOrder.GroupOf(list, Today, row!.Id) is not var (key, ids))
        {
            return OrderNotReadReason;
        }

        var index = ids.ToList().IndexOf(row.Id);
        var target = BacklogOrder.Target(index, ids.Count, step);
        if (target == index)
        {
            var group = Groups.FirstOrDefault(g => g.Key == key)?.Name ?? "its group";
            return $"{row.Name} is already {(step < 0 ? "first" : "last")} in {group}.";
        }

        var action = step switch
        {
            BacklogOrder.Top => ReorderBacklogStory.Top,
            BacklogOrder.Bottom => ReorderBacklogStory.Bottom,
            _ => null,
        };
        Move(list, key, ids, row.Id, target, action);
        return null;
    }

    /// <summary>
    /// Where story <paramref name="dragged"/> lands when let go over row <paramref name="overId"/> (its upper or lower
    /// half): between stories of its own group, never among another story's tasks and bugs. Null where it cannot go, or
    /// where it already is.
    /// </summary>
    public StoryDrop? DropAt(int dragged, int overId, bool lowerHalf)
    {
        if (Lists?.Value is not { } read || Groups.FirstOrDefault(g => g.Rows.Any(r => r.Id == dragged)) is not { } group
            || BacklogOrder.GroupOf(WithMoves(read), Today, dragged) is not var (_, ids))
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

        if (PlaceBeside(ids, dragged, story, below) == ids.ToList().IndexOf(dragged))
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

    public const string DroppedByGoneReason = "The story it was dropped by is no longer there, so nothing was moved.";

    public const string DraggedGoneReason = "The dragged story is no longer there, so nothing was moved.";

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
            return row is null ? DraggedGoneReason : reason;
        }

        var list = WithMoves(Lists!.Value!);
        if (BacklogOrder.GroupOf(list, Today, drop.StoryId) is not var (key, ids) || !ids.Contains(drop.TargetStoryId))
        {
            return DroppedByGoneReason;
        }

        var index = PlaceBeside(ids, drop.StoryId, drop.TargetStoryId, drop.Below);
        if (index != ids.ToList().IndexOf(drop.StoryId))
        {
            Detail.Selection.SelectRow(row!);
            Move(list, key, ids, drop.StoryId, index, null);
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

    private void Move(BacklogList list, string key, IReadOnlyList<int> ids, int id, int target, string? action)
    {
        var waiting = _orders.FirstOrDefault(o => !o.IsSealed);
        if (waiting is not null && waiting.Id != id)
        {
            // Another story: the first one's place is settled now, and it is sent first.
            SendWaitingMove();
            waiting = null;
        }

        var index = ids.ToList().IndexOf(id);
        var to = BacklogOrder.NeighboursOf(BacklogOrder.Moved(ids, id, target), id);
        if (waiting is null)
        {
            var story = list.Stories.First(s => s.Id == id);
            var sprint = list.Sprints.FirstOrDefault(s => BacklogRules.KeyOf(s) == key);
            waiting = new OrderChange
            {
                Id = id,
                Name = $"{story.Type} {id.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                GroupKey = key,
                IterationId = sprint?.Id,
                IterationPath = sprint?.Path,
                ParentId = story.ParentId ?? 0,
                FromIndex = index,
                From = BacklogOrder.NeighboursOf(ids, id),
                To = to,
                Count = ids.Count,
            };
            _orders.Add(waiting);
        }

        waiting.To = to;
        waiting.ToIndex = target;
        waiting.Action = action is not null ? action : target < waiting.FromIndex ? ReorderBacklogStory.Up : ReorderBacklogStory.Down;
        StopPause();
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
                await ChangeOfAsync(actions);
            }

            // What it waited for may have been this very change (an Undo from the toast, sent by the pipeline itself).
            if (change.SentAfter is not null || !_orders.Contains(change))
            {
                continue;
            }

            if (NotSendable(change) is { } why)
            {
                Failed(change);
                actions.ReportFailure($"The move of {change.Name} was not sent: {why}");
                continue;
            }

            if (await actions.RunAsync(RequestFor(change)) == ActionOutcome.Busy)
            {
                continue;
            }

            if (change.SentAfter is null && _orders.Contains(change))
            {
                Failed(change);
            }
        }
    }

    private static Task ChangeOfAsync(ActionPipeline actions)
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            actions.PropertyChanged -= OnChanged;
            changed.TrySetResult();
        }

        actions.PropertyChanged += OnChanged;
        return changed.Task;
    }

    private ActionRequest RequestFor(OrderChange change) =>
        ReorderBacklogStory.Create(Connection, change, ct => SendAsync(change, ct), () => RequestFor(change.Reverse())) with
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

        try
        {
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

    // Why a move that waited no longer fits the list, or null.
    private string? NotSendable(OrderChange change) =>
        _lastRead is { } read && BacklogMoveSend.StillFits(read, Today, _orders.TakeWhile(o => !ReferenceEquals(o, change)).Append(change), change)
            ? null
            : "the list has changed since.";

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

        return StoriesOf(change) is { } ids && BacklogOrder.CanGoBetween(ids, change.Id, change.From)
            ? null
            : "the stories it was between are gone or have moved.";
    }

    // The stories of the change's group as last read, with the moves since; null when it is no longer in that group.
    private IReadOnlyList<int>? StoriesOf(OrderChange change) =>
        _lastRead is { } read && BacklogOrder.GroupOf(WithMoves(read), Today, change.Id) is var (key, ids) && key == change.GroupKey
            ? ids
            : null;

    private IReadOnlyList<WorkItemSnapshot> WithOrder(IReadOnlyList<WorkItemSnapshot> stories) => BacklogMoveSend.WithOrder(stories, _orders);

    // A read started after a move was accepted shows it: the list's own order takes over.
    private void DropShownMoves(ReadMarks marks) => _orders.RemoveAll(o => o.SentAfter is { } after && marks.Applied > after);

    // The lists were leased anew, so their reads are numbered from the start again.
    private void RestartShownMoves()
    {
        foreach (var change in _orders.Where(o => o.SentAfter is not null))
        {
            change.SentAfter = 0;
        }
    }
}
