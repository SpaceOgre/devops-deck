using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>Where dragged stories would land: before or after a row of a side.</summary>
public sealed record PlanDrop(PlanSide Side, int RowId, bool Below);

/// <summary>
/// The Sprints page's Plan view: two sides, each a place (the backlog, a current or coming sprint, or the latest finished
/// one as a source), between which stories are moved into a draft (<see cref="PlanDraft"/>), sent after one review
/// (<see cref="PlanSend"/>). It lists what the Backlog view reads, and the finished sprint only when that is chosen.
/// Nothing is sent while planning. No Avalonia types.
/// </summary>
public sealed partial class PlanBoard : ObservableObject, IDisposable
{
    private readonly AppServices _services;
    private readonly ActiveConnection _connection;
    private readonly IItemOpener? _opener;
    private readonly PlanStore _store;
    private readonly MovedOverlay _moved = new();
    private readonly Dictionary<string, (IReadOnlyList<int> Ids, long After)> _sentOrders = new(StringComparer.Ordinal);
    private ConnectionShared<BacklogLists>.Lease? _lease;
    private BacklogList? _finished;
    private string? _finishedPath;
    private Task _readingFinished = Task.CompletedTask;
    private bool _disposed;
    private Task<BacklogList>? _readingReview;
    private readonly PlanReviewSend _reviewSend;

    public PlanBoard(ActiveConnection connection, AppServices services, IItemOpener? opener = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _services = services;
        _opener = opener;
        _store = PlanStore.For(services);
        _store.Use(connection);
        _reviewSend = new PlanReviewSend(services, connection, _store.Draft, ReadFreshAsync, SendAsync);
        Report = _store.Report;
        Left = new PlanSide(isLeft: true) { IsActive = true };
        Right = new PlanSide(isLeft: false);
        Left.Selection.SelectionChanged += OnSelectionChanged;
        Right.Selection.SelectionChanged += OnSelectionChanged;
        Left.Selection.RowPicked += (_, _) => Activate(Left);
        Right.Selection.RowPicked += (_, _) => Activate(Right);
        Draft.Changed += OnDraftChanged;
    }

    /// <summary>Raised when the selected row (or the side it is in) changed.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Raised with the items a send moved, for the other views to show them at once.</summary>
    public event EventHandler<IReadOnlyList<MovedItem>>? Moved;

    public PlanDraft Draft => _store.Draft;

    public PlanSide Left { get; }

    public PlanSide Right { get; }

    public PlanSide ActiveSide => Left.IsActive ? Left : Right;

    public PlanRow? Selected => ActiveSide.Selection.Selected;

    public BacklogLists? Lists => _lease?.Value;

    /// <summary>The lists shown: what was read, with the finished sprint when it is needed and what was just sent.</summary>
    public BacklogList? Data { get; private set; }

    public IReadOnlyList<PlanPlace> Places { get; private set; } = [];

    [ObservableProperty]
    public partial SprintsScope Scope { get; set; }

    [ObservableProperty]
    public partial string? Text { get; set; }

    [ObservableProperty]
    public partial string BarText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasDraft { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    public partial bool IsReading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    public partial bool IsSending { get; private set; }

    public bool CanReview => HasDraft && !IsReading && !IsSending;

    /// <summary>What the last send said, on the bar until it is dismissed; null when there is none.</summary>
    [ObservableProperty]
    public partial string? Report { get; private set; }

    /// <summary>What the lists here may be missing, or null.</summary>
    [ObservableProperty]
    public partial string? Warning { get; private set; }

    /// <summary>How far the send under way has come, in words; null when none is.</summary>
    [ObservableProperty]
    public partial string? SendProgress { get; private set; }

    /// <summary>What the request under way changes (<c>Task 4161</c>), else <c>your plan</c>; null when no send is.</summary>
    public string? SendingItem { get; private set; }

    /// <summary>Takes the last send's report off the bar.</summary>
    [RelayCommand]
    public void DismissReport() => Report = _store.Report = null;

    /// <summary>Why the last key or drag did nothing, for the footer.</summary>
    public event EventHandler<string>? Notice;

    public string? Error => Lists?.Error ?? _finishedError;

    private string? _finishedError;

    public string Status => Lists?.Status ?? string.Empty;

    /// <summary>The send under way (the window waits for it before it closes), or done.</summary>
    public Task Sending { get; private set; } = Task.CompletedTask;

    public bool IsPageVisible
    {
        get => _lease is not null;
        set
        {
            if (value && _lease is null && !_disposed)
            {
                _lease = BacklogLists.Acquire(_connection, _services.Sync);
                _lease.IsPageVisible = true;
                _lease.Value.Changed += OnListsChanged;
                _lease.Value.PropertyChanged += OnListsPropertyChanged;
                _moved.Restart(_lease.Value.Marks);
                foreach (var (key, sent) in _sentOrders.ToList())
                {
                    _sentOrders[key] = (sent.Ids, 0);
                }

                Apply();
            }
            else if (!value && _lease is { } lease)
            {
                lease.Value.Changed -= OnListsChanged;
                lease.Value.PropertyChanged -= OnListsPropertyChanged;
                _lease = null;
                lease.Dispose();
                Left.IsChooserOpen = Right.IsChooserOpen = false;
            }

            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(Error));
        }
    }

    [RelayCommand]
    public void Refresh()
    {
        _finished = null;
        _finishedPath = null;
        Lists?.RefreshAll();
    }

    public async Task WhenLoadedAsync()
    {
        await (Lists?.WhenLoadedAsync() ?? Task.CompletedTask);
        await _readingFinished;

        // The dialog follows the read; its answer is not waited for.
        await ((Task?)_readingReview ?? Task.CompletedTask).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Shows <paramref name="name"/> (a sprint's name, or <c>backlog</c>) on a side; false when it is not offered there.</summary>
    public bool Show(PlanSide side, string name)
    {
        ArgumentNullException.ThrowIfNull(side);
        var place = Places.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        return place is not null && Choose(side, place);
    }

    /// <summary>Opens Plan with a sprint on the right (the Backlog view's Plan button); before the lists are read, too.</summary>
    public void ShowOnRight(string placeKey)
    {
        if (_store.LeftKey == placeKey)
        {
            _store.LeftKey = _store.RightKey;
        }

        _store.RightKey = placeKey;
        Apply();
    }

    public void Activate(PlanSide side)
    {
        ArgumentNullException.ThrowIfNull(side);
        if (side.IsActive)
        {
            return;
        }

        Left.IsActive = ReferenceEquals(side, Left);
        Right.IsActive = !Left.IsActive;
        OnSelectionChanged(this, EventArgs.Empty);
    }

    /// <summary>H or L: the keys go to the left or right side; false when they are there already.</summary>
    public bool SwitchSide(bool right)
    {
        var side = right ? Right : Left;
        if (side.IsActive)
        {
            return false;
        }

        Activate(side);
        return true;
    }

    public PlanRow? MoveSelection(int delta) => ActiveSide.Selection.Move(delta);

    public void Tick(PlanRow? row)
    {
        if (row is null || row.IsChild)
        {
            return;
        }

        var side = SideOf(row);
        if (side is null)
        {
            return;
        }

        if (!side.Ticked.Remove(row.Id))
        {
            side.Ticked.Add(row.Id);
        }

        row.IsTicked = side.Ticked.Contains(row.Id);
        Activate(side);
        UpdateFooters();
    }

    public void ClearTicks(PlanSide side)
    {
        ArgumentNullException.ThrowIfNull(side);
        side.Ticked.Clear();
        foreach (var row in side.Rows)
        {
            row.IsTicked = false;
        }

        UpdateFooters();
    }

    /// <summary>Right (+1) opens the selected story, Left (-1) closes it (or goes to the story of a task or bug).</summary>
    public bool Fold(int direction)
    {
        if (Selected is not { } row)
        {
            return false;
        }

        if (row.IsChild)
        {
            if (direction > 0 || row.Item.Snapshot?.ParentId is not { } parent
                || ActiveSide.Rows.FirstOrDefault(r => r.Id == parent) is not { } story)
            {
                return false;
            }

            ActiveSide.Selection.SelectRow(story);
            return true;
        }

        if (!row.CanFold || row.IsOpen == direction > 0)
        {
            return false;
        }

        ToggleFold(row);
        return true;
    }

    public void ToggleFold(PlanRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!_store.OpenStories.Remove(row.Id))
        {
            _store.OpenStories.Add(row.Id);
        }
        else if (Selected is { IsChild: true, Item.Snapshot.ParentId: { } parent } && parent == row.Id)
        {
            ActiveSide.Selection.SelectRow(row);
        }

        Apply();
    }

    /// <summary>S: the ticked stories of the side the keys are on, else the selected one, to the other side.</summary>
    public void MoveAcross()
    {
        var from = ActiveSide;
        var to = from.IsLeft ? Right : Left;
        var ids = Picked(from);
        if (ids.Count == 0)
        {
            Say(from.Ticked.Count > 0 ? "The ticked stories are hidden by the filter, so nothing was moved." : "Nothing is selected to move.");
            return;
        }

        var stories = from.Rows.Where(r => !r.IsChild).Select(r => r.Id).ToList();
        var selected = from.Selection.Selected is { } row ? (row.IsChild ? row.Item.Snapshot?.ParentId : row.Id) : null;
        var at = selected is { } held ? stories.IndexOf(held) : -1;
        MoveTo(ids, from, to.Place);

        // The keys stay where the hand is: the next story that stayed, else the one before.
        if (at >= 0 && ids.Contains(stories[at]) && from.Rows.All(r => r.Id != stories[at]))
        {
            var neighbour = stories.Skip(at + 1).Concat(stories.Take(at).Reverse()).FirstOrDefault(id => from.Rows.Any(r => r.Id == id));
            if (from.Rows.FirstOrDefault(r => r.Id == neighbour) is { } next)
            {
                from.Selection.SelectRow(next);
            }
        }
    }

    /// <summary>Moves stories listed on <paramref name="from"/> to <paramref name="target"/>.</summary>
    public void MoveTo(IReadOnlyList<int> ids, PlanSide from, PlanPlace? target)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(from);
        if (target is null || Data is null || IsSending)
        {
            return;
        }

        if (target.IsFinished)
        {
            Say($"{target.Name} is over: nothing can be moved into it.");
            return;
        }

        var stories = ids.Select(id => StoryOf(id, from)).OfType<PlanStory>().ToList();
        using (Draft.Batch())
        {
            foreach (var story in stories)
            {
                from.Ticked.Remove(story.Id);
                Draft.Move(story, target);
            }
        }

        UpdateFooters();
    }

    /// <summary>Alt+Up, Down, Home, End: the selected story's place among the stories of its side.</summary>
    public void Reorder(int step)
    {
        var side = ActiveSide;
        if (Selected is not { IsChild: false } row || side.Place is not { } place || Data is not { } data)
        {
            return;
        }

        if (OrderOffReason(place) is { } why)
        {
            Say(why);
            return;
        }

        var (ids, _) = PlanRules.Ids(data, Places, Draft, place);
        var index = ids.ToList().IndexOf(row.Id);
        var target = BacklogOrder.Target(index, ids.Count, step);
        if (index < 0 || target == index)
        {
            Say($"{row.Item.Name} is already {(step < 0 ? "first" : "last")} in {place.Words}.");
            return;
        }

        if (StoryOf(row.Id, side) is { } story)
        {
            Draft.Place(story, place, target, ids, PlanRules.Baseline(data, Places, Draft, place, story.Id));
        }
    }

    /// <summary>Delete: drops the selected story's change from the plan.</summary>
    public bool RemoveSelected()
    {
        if (Selected is not { } row || Draft.Find(row.Id) is null || IsSending)
        {
            return false;
        }

        Draft.Remove(row.Id);
        return true;
    }

    /// <summary>What a drag of <paramref name="row"/> takes: the ticked stories when it is one of them, else it alone.</summary>
    public IReadOnlyList<int> Dragged(PlanRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return SideOf(row) is { } side && side.Ticked.Contains(row.Id) ? Picked(side) : [row.Id];
    }

    public PlanSide? SideOf(PlanRow row) => Left.Rows.Contains(row) ? Left : Right.Rows.Contains(row) ? Right : null;

    /// <summary>Where a drag over a row would land, or null where it cannot go.</summary>
    public PlanDrop? DropAt(IReadOnlyList<int> dragged, PlanSide from, PlanRow over, bool lowerHalf)
    {
        ArgumentNullException.ThrowIfNull(dragged);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(over);
        if (SideOf(over) is not { Place: { IsFinished: false } place } side || Data is null
            || (ReferenceEquals(side, from) && OrderOffReason(place) is not null))
        {
            return null;
        }

        // Never among another story's tasks and bugs.
        var rows = side.Rows.ToList();
        var at = rows.IndexOf(over);
        var below = lowerHalf || over.IsChild;
        while (at > 0 && rows[at].IsChild)
        {
            at--;
        }

        return dragged.Contains(rows[at].Id) ? null : new PlanDrop(side, rows[at].Id, below);
    }

    /// <summary>Puts the dragged stories where the drop shows, by the lists as they are now.</summary>
    public void Drop(IReadOnlyList<int> dragged, PlanSide from, PlanDrop drop)
    {
        ArgumentNullException.ThrowIfNull(dragged);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(drop);
        if (drop.Side.Place is not { IsFinished: false } place || Data is not { } data || IsSending)
        {
            return;
        }

        var (before, _) = PlanRules.Ids(data, Places, Draft, place);
        if (!before.Contains(drop.RowId))
        {
            Say("The story it was dropped by is no longer there, so nothing was moved.");
            return;
        }

        var stories = dragged.Select(id => StoryOf(id, from)).OfType<PlanStory>().ToList();
        var order = OrderOffReason(place);
        var anchor = drop.RowId;
        var below = drop.Below;
        using var together = Draft.Batch();
        foreach (var story in stories)
        {
            from.Ticked.Remove(story.Id);
            if (order is not null)
            {
                Draft.Move(story, place);
                continue;
            }

            var (ids, _) = PlanRules.Ids(data, Places, Draft, place);
            var shown = ids.ToList();
            var others = shown.Where(i => i != story.Id).ToList();
            var index = others.IndexOf(anchor) + (below ? 1 : 0);
            Draft.Place(story, place, index, shown, PlanRules.Baseline(data, Places, Draft, place, story.Id));
            anchor = story.Id;
            below = true;
        }

        if (order is not null && !ReferenceEquals(from, drop.Side))
        {
            Say($"{order} They were moved without a place in the order.");
        }

        UpdateFooters();
    }

    /// <summary>Enter: the selected story beside; Shift+Enter or O: in the browser.</summary>
    public bool OpenSelected(bool inBrowser)
    {
        if (Selected?.Item.Snapshot is not { } item)
        {
            return false;
        }

        if (!inBrowser && _opener is not null)
        {
            _opener.OpenBeside(WorkItemItemTab.RefOf(item.Id, _connection.ItemProject));
        }
        else
        {
            _ = _services.Actions.RunAsync(OpenWorkItemInBrowser.Create(_connection, item, _services.Launcher));
        }

        return true;
    }

    /// <summary>Discards the plan, after a question when it holds more than one story.</summary>
    [RelayCommand]
    public async Task DiscardAsync()
    {
        if (Draft.IsEmpty || IsSending)
        {
            return;
        }

        if (Draft.Count == 1)
        {
            Draft.Clear();
            return;
        }

        await _services.Actions.RunAsync(ActionRequest.ForLocalChoice(
            "Discard the plan?",
            "The planned moves are dropped. Nothing was sent to Azure DevOps.",
            PlanStore.BarText(Draft.Count) + ".",
            "Discard",
            _ =>
            {
                Draft.Clear();
                return Task.CompletedTask;
            },
            "Discarding…",
            "Discarded the plan.") with
        {
            IsDestructive = true,
        });
    }

    /// <summary>
    /// Review and send: reads the stories and their tasks and bugs again, shows what the send does and leaves out, and
    /// sends it on confirm.
    /// </summary>
    [RelayCommand]
    public async Task ReviewAsync()
    {
        if (!CanReview)
        {
            return;
        }

        if (_services.Actions.IsBusy)
        {
            _services.Actions.ReportBusy();
            return;
        }

        IsReading = true;
        BacklogList list;
        try
        {
            _readingReview = ReadFreshAsync(CancellationToken.None);
            list = await _readingReview;
        }
        catch (Exception ex) when (ex is AdoApiException or HttpRequestException)
        {
            _services.Actions.ReportFailure(PlanReviewSend.CouldNotRead(ex));
            return;
        }
        finally
        {
            IsReading = false;
        }

        await _reviewSend.RunAsync(list, () => _disposed, Apply);
    }

    public void Dispose()
    {
        _disposed = true;
        IsPageVisible = false;
        Draft.Changed -= OnDraftChanged;
        Left.Selection.Dispose();
        Right.Selection.Dispose();
    }

    partial void OnScopeChanged(SprintsScope value) => Apply();

    partial void OnTextChanged(string? value) => Apply();

    private async Task<string> SendAsync(PlanReviewForm shown, CancellationToken cancellationToken)
    {
        var send = SendCoreAsync(shown, cancellationToken);
        Sending = send;
        try
        {
            return await send;
        }
        finally
        {
            // A send that is over is not one a later close waits for, however it ended.
            if (ReferenceEquals(Sending, send))
            {
                Sending = Task.CompletedTask;
            }
        }
    }

    // Returns the notice; throws it when something was not sent.
    private async Task<string> SendCoreAsync(PlanReviewForm shown, CancellationToken cancellationToken)
    {
        SendingItem = "your plan";
        SendProgress = "reading the stories again";
        IsSending = true;
        var sent = new List<MovedItem>();
        try
        {
            var (review, total) = await _reviewSend.ReadToSendAsync(shown, cancellationToken);
            var number = 0;
            var (message, all) = await PlanSend.SendAsync(
                _connection,
                review,
                Draft,
                () => ReferenceEquals(_connection, _services.Connection.Now(_connection)),
                ReadFreshAsync,
                items =>
                {
                    sent.AddRange(items);
                    _moved.Add(items, Lists?.Marks);
                },
                step => Ordered(step),
                item =>
                {
                    SendingItem = item;
                    SendProgress = $"{Number(++number)} of {Number(total)}";
                },
                cancellationToken);
            Report = _store.Report = message;
            if (!all)
            {
                throw new ActionFailedException(message) { PartWay = sent.Count > 0 };
            }

            return message;
        }
        finally
        {
            IsSending = false;
            SendingItem = null;
            SendProgress = null;
            if (sent.Count > 0)
            {
                Moved?.Invoke(this, sent);
            }

            Apply();
            Lists?.RefreshNow();
        }
    }

    private void Ordered(PlanOrderStep step)
    {
        if (Data is not { } data)
        {
            return;
        }

        var (ids, _) = PlanRules.Ids(data, Places, Draft, step.Place);
        _sentOrders[step.Place.Key] = (ids, Lists?.Marks.Started ?? 0);
    }

    // Everything the review needs, read now: the Backlog view's reads, and the finished sprint when the plan holds one of its stories.
    private async Task<BacklogList> ReadFreshAsync(CancellationToken cancellationToken)
    {
        var states = WorkItemStatesCache.For(_connection, _services.Sync.Store, _services.Time);

        // Nothing kept: what is reviewed here is what is sent.
        var team = TeamReads.For(_connection, _services.Time);
        team.Outdate();
        // Only the drafted moves' tasks and bugs: those of a whole backlog are more than one read holds.
        var moving = Draft.Items.Where(i => i.IsMove).Select(i => i.Id).ToHashSet();
        var list = await LoadBacklog.RunAsync(_connection, states, _services.Time, cancellationToken, childrenOf: moving, team: team);
        var finished = PlanRules.LatestFinished(list.Sprints, SprintPhaseRules.Today(_services.Time));
        if (finished is not null && NeedsFinished(PlanRules.PlaceOf(finished)))
        {
            // Not kept for the view: it holds the tasks and bugs of the planned stories only.
            var more = await LoadBacklog.RunSprintAsync(_connection, states, list, finished.Path, cancellationToken, childrenOf: moving, team: team);
            list = PlanRules.Merge(list, more);
        }

        return list;
    }

    private bool NeedsFinished(PlanPlace finished) =>
        _store.LeftKey == finished.Key || _store.RightKey == finished.Key || Draft.Items.Any(i => i.Story.Place.Key == finished.Key);

    private async Task ReadFinishedAsync(BacklogList read, PlanPlace place)
    {
        _finishedPath = place.Path;
        _finishedError = null;
        try
        {
            var states = WorkItemStatesCache.For(_connection, _services.Sync.Store, _services.Time);
            var finished = await LoadBacklog.RunSprintAsync(_connection, states, read, place.Path, CancellationToken.None, team: TeamReads.For(_connection, _services.Time));
            if (!_disposed && _finishedPath == place.Path)
            {
                _finished = finished;
                Apply();
            }
        }
        catch (Exception ex) when (ex is AdoApiException or HttpRequestException)
        {
            _finishedError = $"Could not read {place.Name}: {(ex is HttpRequestException ? "the request failed." : ex.Message)}";
            OnPropertyChanged(nameof(Error));
            Apply();
        }
    }

    private void Apply()
    {
        if (_disposed || Lists?.Value is not { } read)
        {
            UpdateBar();
            return;
        }

        var today = SprintPhaseRules.Today(_services.Time);
        Places = PlanRules.Places(read, today);
        if (!IsSending)
        {
            Draft.Rebase(Places);
        }
        var left = Places.FirstOrDefault(p => p.Key == _store.LeftKey) ?? Places[0];
        var right = Places.FirstOrDefault(p => p.Key == _store.RightKey && p.Key != left.Key)
            ?? (PlanRules.DefaultTarget(read, today) is { } next && next.Key != left.Key ? Places.First(p => p.Key == next.Key) : null)
            ?? Places.FirstOrDefault(p => p.Key != left.Key);
        Left.Place = left;
        Right.Place = right;
        _store.LeftKey = left.Key;
        _store.RightKey = right?.Key;

        var finished = Places.FirstOrDefault(p => p.IsFinished);
        var needed = finished is not null && NeedsFinished(finished);
        // Asked once for a sprint: a read that failed is tried again by F5 or by choosing it, not at every key.
        if (needed && _finishedPath != finished!.Path && _readingFinished.IsCompleted)
        {
            _readingFinished = ReadFinishedAsync(read, finished!);
        }

        var list = PlanRules.Merge(read, _finishedPath == finished?.Path ? _finished : null);
        Data = WithSent(list);

        // Until the finished sprint is read, its drafted stories are not missing: they are not read yet.
        var unread = needed && _finished is null ? finished : null;
        ApplySide(Left, Right, Data, today, unread);
        ApplySide(Right, Left, Data, today, unread);
        UpdateChoices(read, today);
        Warning = WarningOf(Data);
        UpdateFooters();
        UpdateBar();
        OnSelectionChanged(this, EventArgs.Empty);
    }

    // Said while planning, not first at Review: what the lists' own read stopped short of.
    private static string? WarningOf(BacklogList list)
    {
        return list.ChildrenMayHaveMore ? $"Not every task and bug is read here (more than {Number(LoadBacklog.MaxChildren)}), so the counts may miss some. Review and send reads those of the planned stories, and cannot send more than that of them."
            : list.MayHaveMore ? $"Showing the first {Number(LoadBacklog.MaxStories)} stories in backlog order: their order cannot be changed here."
            : null;
    }

    private BacklogList WithSent(BacklogList list)
    {
        if (!_moved.IsEmpty)
        {
            list = list with
            {
                Stories = [.. list.Stories.Select(_moved.Apply)],
                Children = [.. list.Children.Select(_moved.Apply)],
            };
        }

        foreach (var (ids, _) in _sentOrders.Values)
        {
            var stories = list.Stories.ToList();
            var slots = Enumerable.Range(0, stories.Count).Where(i => ids.Contains(stories[i].Id)).ToList();
            var ordered = slots.Select(i => stories[i]).OrderBy(s => ids.ToList().IndexOf(s.Id)).ToList();
            for (var i = 0; i < slots.Count; i++)
            {
                stories[slots[i]] = ordered[i];
            }

            list = list with { Stories = stories };
        }

        return list;
    }

    private void ApplySide(PlanSide side, PlanSide other, BacklogList list, DateOnly today, PlanPlace? unread)
    {
        if (side.Place is not { } place)
        {
            side.Rows.ReplaceAll([]);
            side.Name = "No sprint";
            return;
        }

        side.Name = place.Name;
        side.Dates = PlanRules.Dates(list, place, today, SprintRhythm.Of(_connection.Profile));
        var entries = PlanRules.Side(list, Places, Draft, place)
            .Where(e => unread is null || e.Item?.Story.Place.Key != unread.Key || e.Story is not null)
            .ToList();
        var filter = SprintFilter.None with { Text = string.IsNullOrWhiteSpace(Text) ? null : Text };
        var filtered = !filter.IsEmpty || Scope == SprintsScope.Mine;
        var items = list.AsWorkItems;
        var now = _services.Time.GetUtcNow();
        var rows = new List<(PlanEntry Story, WorkItemSnapshot? Child, bool CanFold, bool IsOpen)>();
        foreach (var entry in entries)
        {
            var children = list.Children.Where(c => c.ParentId == entry.Id && !list.Backlog.IsRequirement(c.Type)).OrderBy(c => c.Id).ToList();
            if (filtered && entry.Story is { } story && !SprintFilterRules.Matches(filter, Scope, story)
                && !children.Any(c => SprintFilterRules.Matches(filter, Scope, c)))
            {
                continue;
            }

            var open = children.Count > 0 && _store.OpenStories.Contains(entry.Id);
            rows.Add((entry, null, children.Count > 0, open));
            if (open)
            {
                rows.AddRange(children.Select(c => (entry, (WorkItemSnapshot?)c, false, false)));
            }
        }

        var shownStories = rows.Where(r => r.Child is null).Select(r => r.Story.Id).ToHashSet();
        KeyedListDiffer.ApplyRows(
            side.Rows,
            rows,
            r => r.Id,
            r => r.Child?.Id ?? r.Story.Id,
            id => new PlanRow(id, Tick, ToggleFold),
            Fill);
        side.Ticked.IntersectWith(entries.Select(e => e.Id));
        foreach (var row in side.Rows)
        {
            row.IsTicked = !row.IsChild && side.Ticked.Contains(row.Id);
        }

        var moved = Draft.Items.Where(i => i.IsMove).ToList();
        var newCount = moved.Count(i => i.Target.Key == place.Key);
        var outCount = moved.Count(i => i.Story.Place.Key == place.Key);
        var parts = new List<string> { Stories(entries.Count) };
        if (newCount > 0)
        {
            parts.Add($"{Number(newCount)} new");
        }

        if (outCount > 0)
        {
            parts.Add($"{Number(outCount)} moved out");
        }

        side.Count = string.Join(", ", parts);
        var assigned = entries.Select(e => e.Story).OfType<WorkItemSnapshot>().ToList();
        side.People = side.IsLeft
            ? []
            : [.. assigned.Where(s => s.AssignedTo is not null)
                .GroupBy(s => s.AssignedTo!)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new PlanPerson(PersonKey.Of(g.First().AssignedToId, g.Key, descriptor: g.First().AssignedToDescriptor), g.Key, g.Count()))];
        var nobody = assigned.Count(s => !s.IsAssigned);
        side.Nobody = side.IsLeft || nobody == 0 ? null : $"{Number(nobody)} without anyone";
        side.Empty = shownStories.Count > 0 ? null
            : unread?.Key == place.Key ? (_finishedError is null ? $"Reading {place.Name}…" : $"{place.Name} could not be read. F5 reads it again.")
            : entries.Count > 0 ? "No story here matches the filter."
            : place.IsFinished ? "Nothing unfinished is left here."
            : "No story here. Tick stories on the other side and press S, or drag them over.";
        var selection = side.Selection;
        selection.Keep();

        void Fill(PlanRow row, (PlanEntry Story, WorkItemSnapshot? Child, bool CanFold, bool IsOpen) r)
        {
            var story = r.Story.Story;
            var item = r.Story.Item;
            row.IsChild = r.Child is not null;
            row.CanFold = r.CanFold;
            row.IsOpen = r.IsOpen;
            var shown = r.Child ?? story
                ?? new WorkItemSnapshot(row.Id, 0, item!.Story.Type, item.Story.Title, string.Empty, null, item.Story.Person, item.Story.Path, null, null, string.Empty, false);
            row.Item.UpdateListed(
                new WorkItemEntry(shown, r.Child is null ? WorkItemRowKind.Story : WorkItemRowKind.Child), string.Empty, items, now, WorkItemRowStyle.Team);
            row.Badge = string.Empty;
            row.Note = string.Empty;
            row.Mark = string.Empty;
            row.BadgeTone = BadgeTone.Neutral;
            if (r.Child is { } child)
            {
                var target = item?.Target ?? other.Place;
                if (target is not null)
                {
                    var split = PlanRules.Split(list, r.Story.Id, target);
                    row.Note = split.Stay.Any(c => c.Id == child.Id) ? "stays"
                        : split.AlreadyThereItems.Any(c => c.Id == child.Id) ? "already there"
                        : "comes along";
                }

                return;
            }

            row.Mark = PlanRules.Words(r.Story.Issue, list, item, story);
            if (item is { IsMove: true } && item.Target.Key == place.Key)
            {
                row.Badge = $"new, from {item.Story.Place.Words}";
                row.BadgeTone = BadgeTone.Running;
            }
            else
            {
                row.Badge = WorkItemRules.Progress(items, row.Id)?.Text ?? string.Empty;
            }
        }
    }

    private void UpdateChoices(BacklogList read, DateOnly today)
    {
        foreach (var side in new[] { Left, Right })
        {
            var other = side.IsLeft ? Right : Left;
            var list = Data ?? read;
            if (!side.Choices.Select(c => c.Place).SequenceEqual(Places))
            {
                side.Choices.Clear();
                foreach (var place in Places)
                {
                    side.Choices.Add(new PlanChoice(place, c => Choose(side, c.Place)));
                }
            }

            foreach (var choice in side.Choices)
            {
                var place = choice.Place;
                choice.IsEnabled = other.Place?.Key != place.Key;
                choice.IsChosen = side.Place?.Key == place.Key;
                var count = place.IsFinished && _finished is null ? null : (int?)PlanRules.Ids(list, Places, Draft, place).Ids.Count;
                var dates = PlanRules.Dates(list, place, today, SprintRhythm.Of(_connection.Profile));
                var words = place.IsBacklog || dates.Length == 0 ? string.Empty : dates + " · ";
                choice.Detail = !choice.IsEnabled ? words + "on the other side"
                    : count is null ? words.TrimEnd(' ', '·')
                    : words + (place.IsFinished ? $"{Number(count.Value)} unfinished" : Stories(count.Value));
            }
        }
    }

    private bool Choose(PlanSide side, PlanPlace place)
    {
        var other = side.IsLeft ? Right : Left;
        if (other.Place?.Key == place.Key)
        {
            return false;
        }

        side.IsChooserOpen = false;
        if (place.IsFinished && _finishedError is not null)
        {
            _finishedPath = null;
            _finishedError = null;
            OnPropertyChanged(nameof(Error));
        }

        if (side.IsLeft)
        {
            _store.LeftKey = place.Key;
        }
        else
        {
            _store.RightKey = place.Key;
        }

        side.Ticked.Clear();
        side.Selection.Clear();
        Activate(side);
        Apply();
        return true;
    }

    private static IReadOnlyList<int> Picked(PlanSide side)
    {
        if (side.Ticked.Count > 0)
        {
            // Only what is shown: nothing moves that the user cannot see.
            return [.. side.Rows.Where(r => !r.IsChild && side.Ticked.Contains(r.Id)).Select(r => r.Id)];
        }

        return side.Selection.Selected is { IsChild: false } row ? [row.Id] : [];
    }

    private PlanStory? StoryOf(int id, PlanSide from)
    {
        var item = Draft.Find(id);
        var story = Data?.Stories.FirstOrDefault(s => s.Id == id);
        if (story is null)
        {
            return item?.Story;
        }

        var place = PlanRules.PlaceHolding(Places, Data!, story) ?? from.Place!;
        return new PlanStory(id, story.Type, story.Title, story.IterationPath ?? string.Empty, place, story.AssignedTo);
    }

    /// <summary>Why the order of a place cannot be chosen now, or null.</summary>
    public string? OrderOffReason(PlanPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return place.IsFinished ? $"{place.Name} is over: its order is not changed."
            : OrderReasons.OffReason(Text, Scope, Data is { MayHaveMore: true }, Data?.Backlog);
    }

    private void UpdateFooters()
    {
        foreach (var side in new[] { Left, Right })
        {
            var other = side.IsLeft ? Right : Left;
            var shown = side.Rows.Where(r => !r.IsChild && side.Ticked.Contains(r.Id)).Select(r => r.Id).ToList();
            var hidden = side.Ticked.Count - shown.Count;
            side.HasTicks = side.Ticked.Count > 0;
            var open = 0;
            if (Data is { } data && other.Place is { IsFinished: false } target)
            {
                open = shown.Sum(id => PlanRules.Split(data, id, target).Follow.Count);
            }

            var text = shown.Count == 0 && hidden == 0 ? "Nothing ticked here" : $"{Number(shown.Count)} ticked";
            if (open > 0)
            {
                text += $" with {Number(open)} open {(open == 1 ? "task or bug" : "tasks and bugs")}";
            }

            if (hidden > 0)
            {
                text += $" · {Number(hidden)} hidden by the filter, not moved";
            }

            side.TickedText = text;
            side.MoveText = other.Place is { } place ? $"To {place.Words}" : "Move";
            side.CanMoveTicked = shown.Count > 0 && other.Place is { IsFinished: false };
        }
    }

    private void UpdateBar()
    {
        HasDraft = !Draft.IsEmpty;
        BarText = IsSending ? $"Sending the plan: {SendProgress}…"
            : Draft.IsEmpty ? "Nothing planned: tick stories and press S, or drag them across."
            : PlanStore.BarText(Draft.Count);
        OnPropertyChanged(nameof(CanReview));
    }

    partial void OnSendProgressChanged(string? value) => UpdateBar();

    partial void OnIsSendingChanged(bool value) => UpdateBar();

    private void OnDraftChanged(object? sender, EventArgs e) => Apply();

    private void OnListsChanged(object? sender, EventArgs e)
    {
        if (Lists is { } lists)
        {
            _moved.OnApplied(lists.Marks);
            foreach (var key in _sentOrders.Where(o => lists.Marks.Applied > o.Value.After).Select(o => o.Key).ToList())
            {
                _sentOrders.Remove(key);
            }
        }

        Apply();
    }

    private void OnListsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Error));
    }

    private void OnSelectionChanged(object? sender, EventArgs e) => SelectionChanged?.Invoke(this, EventArgs.Empty);

    private void Say(string message) => Notice?.Invoke(this, message);

    private static string Number(int count) => count.ToString(CultureInfo.InvariantCulture);

    private static string Stories(int count) => count == 1 ? "1 story" : $"{Number(count)} stories";
}
