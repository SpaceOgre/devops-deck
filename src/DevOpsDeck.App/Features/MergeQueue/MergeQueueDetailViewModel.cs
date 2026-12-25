using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// The selected pull request of the queue, in the pull request slice's own detail pane (<see cref="PullRequest"/>, a
/// <see cref="PullRequestDetailViewModel"/> with its tabs and actions), which follows this selection. The page gives that
/// pane the queue's words for its attention box and its own actions for More (<see cref="PullRequestPaneTop.SetQueue"/>).
/// </summary>
public sealed partial class MergeQueueDetailViewModel : ObservableObject, IDisposable
{
    private readonly ActiveConnection _connection;
    private readonly MergeQueuePanel _panel;
    private readonly BoundActions<MergeQueueEntry> _bound;

    internal MergeQueueDetailViewModel(MergeQueuePanel panel, ActiveConnection connection, AppServices services, Func<IReadOnlyList<MergeQueueRowViewModel>> rows)
    {
        _panel = panel;
        _connection = connection;
        Selection = new RowSelection<MergeQueueRowViewModel>(rows, row => row.Id) { GoneReason = "No longer in the merge queue" };
        PullRequest = new PullRequestDetailViewModel(
            panel,
            services.Actions,
            services.Launcher,
            services.Clipboard,
            () => [.. rows().Select(r => r.PullRequest)],
            services.Settings)
        {
            Local = services.Checkouts,
            Claude = services.Claude,
            Top = { Tagging = TagContext.For(services, connection) },
            DescriptionImages = new DescriptionImages(connection.Http, services.AnonymousHttp, services.Time),
            WorkItemLinks = new LinkedWorkItems(connection, services.Sync.Store, services.Time),
            ViewedFiles = services.ViewedFiles,
            CommentDrafts = services.CommentDrafts.For(connection.CacheKey),
            DetailsReadSince = mark => Selection.Kept is not null && Selection.KeptRead.StartedSince(mark),
        };

        // The pull request pane follows this selection; it never chooses a row itself.
        PullRequest.Selection.AutoSelect = false;
        _bound = new BoundActions<MergeQueueEntry>(services.Actions, () => Selected?.Entry, panel.Picked, () => connection);
        var label = connection.Profile.MergeQueue?.PriorityLabel;
        MakePriorityAction = _bound.Add(
            MergeQueueActions.MakePriority,
            e => WhileQueued(MergeQueue.MakePriority.Check(e, label)),
            e => MergeQueue.MakePriority.Create(_connection, e, label!, _panel.Refresh) with { UndoBlocked = UndoBlockedOf(e) });
        RemovePriorityAction = _bound.Add(
            MergeQueueActions.RemovePriority,
            e => WhileQueued(MergeQueue.RemovePriority.Check(e, label)),
            e => MergeQueue.RemovePriority.Create(_connection, e, label!, _panel.Refresh) with { UndoBlocked = UndoBlockedOf(e) });
        QueueRunAction = _bound.Add(
            MergeQueueActions.OpenQueueRun,
            e => e.Queue.Status.RunUrl is null
                ? ActionAvailability.Unavailable("The queue's status carries no link to its run.")
                : ActionAvailability.Available,
            e => ActionRequest.OpenInBrowser("the queue run", "the queue run's", new Uri(e.Queue.Status.RunUrl!), services.Launcher.OpenAsync));
        Selection.SelectionChanged += OnSelectionChanged;
        Selection.SelectedRowChanged += OnSelectedRowChanged;
    }

    /// <summary>The selected row of the queue (every group's list binds to it).</summary>
    public RowSelection<MergeQueueRowViewModel> Selection { get; }

    public MergeQueueRowViewModel? Selected => Selection.Selected;

    public bool HasSelection => Selection.HasSelection;

    /// <summary>The pull request slice's detail pane, showing the selected row's pull request.</summary>
    public PullRequestDetailViewModel PullRequest { get; }

    public BoundAction MakePriorityAction { get; }

    public BoundAction RemovePriorityAction { get; }

    /// <summary>Opens the queue run that posted the status (its target address) in the browser.</summary>
    public BoundAction QueueRunAction { get; }

    /// <summary>
    /// The queue's line in the attention box: the queue's own sentence (<c>Car 2: inspection under way</c>). A pull request that left the queue
    /// while it was read says so, with the queue's last word when that is why.
    /// </summary>
    public string? QueueLine => Selected switch
    {
        { IsKept: true, PullRequest.Snapshot.MergeQueue: { Kind: MergeQueueStatusKind.Removed or MergeQueueStatusKind.NotInQueue, Sentence: { } said } } =>
            $"No longer in the merge queue. Its last word: {said}",
        { IsKept: true } => "No longer in the merge queue",
        { Entry: { } entry } => entry.Queue.Describe(_panel.Now),
        { Entry: null } or null => null,
    };

    /// <summary>The queue's second line: the queue it is in and since when.</summary>
    public string? QueueNote => Selected?.Entry is { } entry
        ? $"{MergeQueueRules.QueueKey(entry.PullRequest)} · {MergeQueueRules.AgeToolTip(entry, _panel.Now)}"
        : null;

    /// <summary>Starts a priority action, else the pull request pane's action by that name.</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return MergeQueueActions.All.Any(a => a.Is(name)) ? _bound.Start(name) : PullRequest.StartAction(name);
    }

    /// <summary>Completes once the selected pull request's own loads are done.</summary>
    public Task WhenLoadedAsync() => PullRequest.AllLoaded;

    /// <summary>Moves the selection by <paramref name="delta"/> rows; returns the new row.</summary>
    public MergeQueueRowViewModel? MoveSelection(int delta) => Selection.Move(delta);

    public void Dispose()
    {
        Selection.SelectionChanged -= OnSelectionChanged;
        Selection.SelectedRowChanged -= OnSelectedRowChanged;
        PullRequest.Dispose();
        Selection.Dispose();
    }

    // Undo of a priority change is refused once the pull request is completed or abandoned: asked when Undo is pressed, of
    // the entry's pull request then (the selected row's, when it is the same one) and of the lists that hold it.
    private Func<string?> UndoBlockedOf(MergeQueueEntry entry) =>
        PullRequestLists.UndoBlocked(
            _connection,
            entry.PullRequest.Id,
            () => Selected?.Entry is { } now && now.PullRequest.Id == entry.PullRequest.Id ? now.PullRequest : entry.PullRequest);

    private ActionAvailability WhileQueued(ActionAvailability availability) =>
        Selected is { IsKept: true } ? ActionAvailability.Unavailable("This pull request is no longer in the merge queue.") : availability;

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        PullRequest.Selected = Selected?.PullRequest;
        Changed();
    }

    private void OnSelectedRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MergeQueueRowViewModel.Entry) or nameof(MergeQueueRowViewModel.KeptReason) or null)
        {
            Changed();
        }
    }

    /// <summary>Shows the queue's words and actions again: another row, or the selected one was read.</summary>
    internal void Changed()
    {
        _bound.Refresh();
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(QueueLine));
        OnPropertyChanged(nameof(QueueNote));
        if (Selected is not { Entry: { } entry } row || QueueLine is not { } line)
        {
            PullRequest.Top.SetQueue(null, []);
            return;
        }

        // From the entry, never the row's own texts: the row sets those after the entry, whose change brings us here.
        PullRequest.Top.SetQueue(
            new PullRequestQueueWords(row.IsKept ? StatusKind.Neutral : PullRequestAttention.ToStatus(entry.Queue.Tone), line, QueueNote, entry.IsPriority),
            [MenuEntry.For(entry.IsPriority ? RemovePriorityAction : MakePriorityAction), MenuEntry.For(QueueRunAction)]);
    }
}
