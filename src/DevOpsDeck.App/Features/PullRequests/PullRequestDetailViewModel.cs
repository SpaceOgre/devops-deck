using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The selected pull request and what can be done with it: part of the slice's public contract, so the home page
/// shows the same detail pane (<see cref="PullRequestDetailView"/>). Every write goes through the app's
/// <see cref="ActionPipeline"/>; an action that does not apply is disabled with its reason.
/// </summary>
public sealed partial class PullRequestDetailViewModel : ObservableObject, IPaneRefresh, IDisposable
{
    private readonly IPullRequestDetailHost _lists;
    private readonly ActionPipeline _actions;
    private readonly IUrlLauncher _launcher;
    private readonly ITextClipboard _clipboard;
    private readonly SettingsStore _settings;
    private readonly BoundActions<PullRequestSnapshot> _bound;
    private readonly Func<IReadOnlyList<PullRequestRowViewModel>> _rows;
    private readonly BoundActions<LineCommentSubject> _lineBound;
    private readonly SelectionLoad _description = new();
    private readonly PullRequestMentions _mentions = new();
    private PullRequestFiles? _filesShown;
    private PullRequestRowViewModel? _treeRow;
    private PullRequestRowViewModel? _keptRow;
    private int? _diffRowId;

    /// <summary>
    /// A tab beside that read its pull request by id with its details and threads: whether that read started after an F5's
    /// mark (<see cref="SelectionLoad.Mark"/>), so <see cref="RefreshInPane"/> does not read them a second time.
    /// </summary>
    public Func<long, bool>? DetailsReadSince { get; set; }
    private readonly FilesTabFiles _files;

    /// <param name="lists">What holds the rows: the shared lists, or one pull request's tab (for refreshing after an action).</param>
    /// <param name="actions">The app's action pipeline.</param>
    /// <param name="launcher">Opens the browser.</param>
    /// <param name="clipboard">Copy id and Copy link write to it.</param>
    /// <param name="rows">The rows in the order the page shows them, for j/k and the arrow keys.</param>
    /// <param name="settings">The app settings (the user's auto-complete options, read when the action starts).</param>
    public PullRequestDetailViewModel(
        IPullRequestDetailHost lists,
        ActionPipeline actions,
        IUrlLauncher launcher,
        ITextClipboard clipboard,
        Func<IReadOnlyList<PullRequestRowViewModel>> rows,
        SettingsStore settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _lists = lists ?? throw new ArgumentNullException(nameof(lists));
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        Selection = new RowSelection<PullRequestRowViewModel>(rows ?? throw new ArgumentNullException(nameof(rows)), row => row.Id);
        Selection.SelectionChanged += OnSelectionChanged;
        Selection.SelectedRowChanged += OnSelectedRowChanged;
        OverviewCursor = new LinkCursor(OpenOverviewLinkAsync, OpenOverviewLinkInBrowserAsync);
        OverviewCursor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LinkCursor.Current))
            {
                Checks!.RefreshActions();
            }
        };
        FileTree = new FileTreeViewModel(
            f => new FileRow(f, OpenFileCommand, ShowFileCommentsCommand)
            {
                OpenInBrowser = OpenFileInBrowserCommand,
                OpenInEditor = HasEditor ? OpenFileInEditorCommand : null,
                ToggleViewed = ToggleFileViewedCommand,
            },
            SetViewed,
            OpenFileInBrowserAsync)
        {
            // Esc in the tree beside a diff (nothing to clear) gives the keys back to the diff.
            Back = () =>
            {
                if (!IsDiffOpen || !IsFileTreeFocused)
                {
                    return false;
                }

                if (IsFullPageDiff)
                {
                    ExitFullPageDiff();
                    return true;
                }

                IsFileTreeFocused = false;
                FileTreeFocusRequested?.Invoke(this, false);
                return true;
            },
        };
        FileTree.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FileTreeViewModel.ViewedCount))
            {
                OnPropertyChanged(nameof(FilesSummaryText));
            }
        };
        // Enter (or a click) shows a commit's changes in the pane; Shift+Enter opens its page in the browser.
        CommitCursor = new LinkCursor(
            item =>
            {
                OpenCommitDiff(item as CommitRow);
                return Task.CompletedTask;
            },
            item => OpenCommitInBrowserAsync(item as CommitRow));
        CommitCursor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LinkCursor.Current))
            {
                foreach (var row in CommitRows)
                {
                    row.IsCursor = ReferenceEquals(CommitCursor.Current?.Value, row);
                }
            }
        };
        Top = new PullRequestPaneTop(this, _lists);
        _files = new FilesTabFiles(this);
        FileDiff = new FileDiffViewModel(_files, settings.Current.DiffOptions.Mode);
        _commitFiles = new OpenCommitFiles(this);
        CommitDiff = CreateCommitDiff(settings.Current.DiffOptions.Mode);
        UpdateTreeColumn();

        // The palette's order (PullRequestActions.All); StartAction (palette, keys, --action) reads them.
        _bound = new BoundActions<PullRequestSnapshot>(actions, () => Selected?.Snapshot, Selection.Claim, () => _lists.Connection);
        // The row is shown active at once, and the lists read again (also when it was no longer abandoned).
        ReactivateAction = _bound.Add(PullRequestActions.Reactivate, ReactivatePullRequest.Check, pr =>
        {
            var row = Selected!;
            return ReactivatePullRequest.Create(_lists.Connection, pr, () => MarkReactivated(row), () => _lists.Reactivated(row));
        });
        PublishAction = _bound.Add(PullRequestActions.Publish, PublishPullRequest.Check, pr => PublishPullRequest.Create(_lists.Connection, pr, RefreshOf(Selected!)));
        ApproveAction = AddVote(PullRequestVote.Approve);
        ApproveWithSuggestionsAction = AddVote(PullRequestVote.ApproveWithSuggestions);
        WaitForAuthorAction = AddVote(PullRequestVote.WaitForAuthor);
        RejectAction = AddVote(PullRequestVote.Reject);
        ResetVoteAction = AddVote(PullRequestVote.Reset);
        // The row shows the flag as soon as Azure DevOps took it (MarkFlagged), until the refresh confirms or corrects it.
        FlagAction = _bound.Add(PullRequestActions.Flag, FlagPullRequest.CheckFlag, async pr =>
        {
            var row = Selected!;
            return await _actions.UserIdAsync(_lists.Connection) is { } me
                ? FlagPullRequest.Flag(_lists.Connection, pr, me, RefreshOf(row), flagged => MarkFlagged(row, flagged, me)) with { UndoBlocked = UndoBlockedOf(row) }
                : null;
        });
        RemoveFlagAction = _bound.Add(PullRequestActions.RemoveFlag, FlagPullRequest.CheckRemove, async pr =>
        {
            var row = Selected!;
            return await _actions.UserIdAsync(_lists.Connection) is { } me
                ? FlagPullRequest.Remove(_lists.Connection, pr, me, RefreshOf(row), flagged => MarkFlagged(row, flagged, me)) with { UndoBlocked = UndoBlockedOf(row) }
                : null;
        });
        SetAutoCompleteAction = _bound.Add(PullRequestActions.SetAutoComplete, SetAutoComplete.Check, async pr =>
        {
            var refresh = RefreshOf(Selected!);
            return await _actions.UserIdAsync(_lists.Connection) is { } me && await FreshPolicies.ForAutoCompleteAsync(_lists.Connection, pr, () => Selection.IsShown ? Selected?.Id : null, _actions) is { } read
                ? Comments!.Drafts.Naming(SetAutoComplete.Create(_lists.Connection, read, me, _settings.Current.AutoCompleteOptions, refresh), "Setting auto-complete")
                : null;
        });
        CancelAutoCompleteAction = _bound.Add(PullRequestActions.CancelAutoComplete, CancelAutoComplete.Check, pr => CancelAutoComplete.Create(_lists.Connection, pr, RefreshOf(Selected!)));
        MarkAsDraftAction = _bound.Add(PullRequestActions.MarkAsDraft, MarkPullRequestAsDraft.Check, pr => MarkPullRequestAsDraft.Create(_lists.Connection, pr, RefreshOf(Selected!)));
        NewCommentAction = _bound.Add(PullRequestActions.NewComment, AddPullRequestComment.Check, pr => AddPullRequestComment.Create(_lists.Connection, pr, RefreshOf(Selected!), _mentions.PeopleOnly, MentionLookup()).WithDraft(Comments!.Drafts.ForNewComment(pr)));
        _rows = rows;
        TagEditing = new TagEditor(actions, () => _lists.Connection);
        _bound.Add(PullRequestActions.Tags, pr => PullRequestRules.Closed(pr) ?? ActionAvailability.Available, _ =>
        {
            OpenTags(null);
            return Task.FromResult<ActionRequest?>(null);
        });
        Top.AddNewTag(_bound, () => _lists.Connection);
        OpenAction = _bound.Add(PullRequestActions.Open, null, pr => OpenInBrowser.Create(_lists.Connection, pr, _launcher));
        CopyIdAction = _bound.Add(PullRequestActions.CopyId, null, pr => CopyPullRequest.Id(pr, _clipboard));
        CopyLinkAction = _bound.Add(PullRequestActions.CopyLink, null, pr => CopyPullRequest.Link(_lists.Connection, pr, _clipboard));

        Comments = new PullRequestComments(this, _lists, _actions, _settings, _mentions);
        Checks = new PullRequestChecks(this, _lists, _actions, _launcher);

        // The third subject: the lines under the diff's cursor (or the text selected in it), while a diff is open.
        _lineBound = new BoundActions<LineCommentSubject>(actions, () =>
            IsDiffOpen && Selected?.Snapshot is { } pr && FileDiff.CommentAnchor is { } anchor
                ? new LineCommentSubject(pr, anchor, FileDiff.LineTextOf(anchor)) { Since = FileDiff.File?.Since }
                : null, Selection.Claim, () => _lists.Connection);
        CommentOnLineAction = _lineBound.Add(PullRequestActions.CommentOnLine, AddPullRequestLineComment.Check, l => AddPullRequestLineComment.Create(_lists.Connection, l, RefreshOf(Selected!), _mentions.PeopleOnly, MentionLookup()).WithDraft(Comments.Drafts.ForLine(l)));
        FileDiff.Threads.Drafts = Comments.Drafts.On;
        FileDiff.CommentAction = CommentOnLineAction;
        FileDiff.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FileDiffViewModel.CommentAnchor) or nameof(FileDiffViewModel.Layout) or nameof(FileDiffViewModel.CursorRow))
            {
                _lineBound.Refresh();
            }
        };

        foreach (var load in (SelectionLoad[])[Details, .. Comments.Loads, Commits, WorkItems, Files, Tags])
        {
            load.PropertyChanged += (_, _) => OnLoadsChanged();
        }

        SinceChanges.PropertyChanged += (_, _) => OnSinceChanged();
    }

    /// <summary>Comment on line (N in a diff, a line's "+"): a new thread on the cursor's line or the text selected.</summary>
    public BoundAction CommentOnLineAction { get; }

    /// <summary>
    /// What the description's and comments' mentions name (<c>#4102</c>, <c>!4817</c>), for the selected pull request;
    /// a mention it does not know stays as written.
    /// </summary>
    public IMarkdownMentions Mentions => _mentions;

    /// <summary>
    /// Loads the images of the description and the comments (<see cref="Shared.Connection.DescriptionImages"/>); none:
    /// placeholders.
    /// </summary>
    public IMarkdownImages? DescriptionImages { get; init; }

    /// <summary>What the pane says and offers above its tabs.</summary>
    public PullRequestPaneTop Top { get; }

    /// <summary>The selection, moved by j/k and kept when the lists change.</summary>
    public RowSelection<PullRequestRowViewModel> Selection { get; }

    /// <summary>The selected row; every list on the page binds its selection here.</summary>
    public PullRequestRowViewModel? Selected
    {
        get => Selection.Selected;
        set => Selection.Selected = value;
    }

    public bool HasSelection => Selection.HasSelection;

    /// <summary>Reads the linked work items (the Work items slice's contract); none: the section stays empty.</summary>
    public LinkedWorkItems? WorkItemLinks { get; init; }

    /// <summary>The checks, comments and policies of a row the list did not load in full (Other, or past the limit).</summary>
    public SelectionLoad Details { get; } = new();

    /// <summary>The selected pull request's commits.</summary>
    public SelectionLoad Commits { get; } = new();

    /// <summary>The selected pull request's linked work items.</summary>
    public SelectionLoad WorkItems { get; } = new();

    /// <summary>The selected pull request's changed files (read when the Files tab is first shown).</summary>
    public SelectionLoad Files { get; } = new();

    /// <summary>The selected pull request's viewed marks, read from this machine's store with its files (no request).</summary>
    public SelectionLoad ViewedMarks { get; } = new();

    /// <summary>Where the viewed marks are kept (the app's <c>snapshots.db</c>; in memory when not given).</summary>
    public Shared.Sync.IViewedFileStore ViewedFiles { get; init; } = new Shared.Sync.InMemoryViewedFileStore();

    /// <summary>The connection's draft comments; none given: the pane offers no drafts.</summary>
    public Shared.Drafts.ConnectionDrafts? CommentDrafts { init => Comments.Drafts.Store = value; }

    /// <summary>The pull requests mentioned in the selected pull request's description and comments.</summary>
    public SelectionLoad MentionedPullRequests { get; } = new();

    /// <summary>
    /// The names of the people mentioned in the selected pull request that nothing it carries names, read by id on the
    /// identity service (one request per selection at most; none when every one is known or was asked for before).
    /// </summary>
    public SelectionLoad MentionedPeople { get; } = new();

    /// <summary>The selected pull request's tags, when the list's answer left them out.</summary>
    public SelectionLoad Tags { get; } = new();

    /// <summary>The description load started by selecting a row, for tests.</summary>
    internal Task DescriptionLoaded => _description.Loaded;

    /// <summary>The details load started by selecting a row the list did not load in full, for tests.</summary>
    internal Task DetailsLoaded => Details.Loaded;

    /// <summary>Every load the selected row started (details, description, threads, commits, work items), for tests and screenshots.</summary>
    public Task AllLoaded => WhenAllLoadedAsync();

    // What is read for the selected pull request: stopped by another selection, disposed with the pane.
    private SelectionLoad[] Loads => [Details, _description, .. Comments.Loads, Commits, WorkItems, Files, SinceChanges, ViewedMarks, MentionedPullRequests, MentionedPeople, Tags, .. Checks.Loads];

    private SelectionLoad[] AllLoads => [.. Loads, FileDiff.Load, CommitDiff.Files, CommitDiff.FileDiff.Load, _fileCheckout, _commitCheckout];

    // A load may start another when it is applied (the files, then a file's diff asked for before they came): wait until
    // none runs.
    private async Task WhenAllLoadedAsync()
    {
        for (var round = 0; round < 10; round++)
        {
            await _editorResolving;
            await Task.WhenAll(AllLoads.Select(l => l.Loaded));
            if (!AllLoads.Any(l => l.IsLoading))
            {
                return;
            }
        }
    }

    /// <summary>The selected row's checks, comments and policies are being loaded (it is in Other, or was past the limit).</summary>
    public bool IsLoadingDetails => Details.IsLoading;

    /// <summary>Why the selected row's details could not be loaded; the row stays as it was.</summary>
    public string? DetailsError => Details.Error;

    /// <summary>
    /// The tab shown below the header and the actions: Overview for a pull request not looked at yet in this pane, else
    /// the one it was left on (<see cref="PaneMemory"/>). A list refresh never changes it.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverviewTab), nameof(IsCommentsTab), nameof(IsFilesTab), nameof(IsCommitsTab), nameof(ShowsCommentKeys),
        nameof(ShowsNewCommentKey), nameof(ShowsOverviewBody), nameof(ShowsCommentsBody), nameof(ShowsCommitsBody), nameof(IsFilesAreaShown))]
    public partial PullRequestTab Tab { get; private set; }

    public bool IsOverviewTab => Tab == PullRequestTab.Overview;

    // Q acts on the check under the Overview's cursor only while the Overview shows.
    partial void OnTabChanged(PullRequestTab value) => Checks.RefreshActions();

    /// <summary>
    /// The tab and scroll positions each pull request was left on, for as long as this pane lives (the page's view model,
    /// so a connection change, which recreates the page, drops it).
    /// </summary>
    public PullRequestPaneMemory PaneMemory { get; } = new();

    public bool IsCommentsTab => Tab == PullRequestTab.Comments;

    public bool IsFilesTab => Tab == PullRequestTab.Files;

    public bool IsCommitsTab => Tab == PullRequestTab.Commits;

    /// <summary>
    /// The changed files as a collapsible tree: on the Files tab, and beside an open diff while the pane has room
    /// (<see cref="TreeColumn"/>).
    /// </summary>
    public FileTreeViewModel FileTree { get; }

    /// <summary>The line above the files: their kinds, and <c>37 of 112 viewed</c> once any are; null while not loaded.</summary>
    public string? FilesSummaryText => ShownSet is { Read: > 0 } files
        ? files.SummaryText + (FileTree.ViewedCount > 0
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $" · {FileTree.ViewedCount} of {FileTree.FileRows.Count} viewed")
            : string.Empty)
        : null;

    /// <summary>The line under the files when Azure DevOps has more than were read (<c>More files than the 1000 read: …</c>), or null.</summary>
    public string? FilesMoreText => ShownSet?.MoreText;

    public string? NoFilesText => ShownSet is not { Read: 0 } || Files.IsLoading || Files.Error is not null ? null
        : !IsShowingSinceReview ? "No changed files."
        : _review is { } review ? $"Nothing has changed since your review {Ago(review)}" : null;

    // The set the Files tab shows: the comparison once it shows, else the selected row's own files.
    private PullRequestFiles? ShownSet => IsShowingSinceReview ? _filesShown : Selected?.Files;

    private string Ago(DateTimeOffset at) => TimeText.Age(at, _lists.Now) is var age && age == "now" ? "just now" : age + " ago";

    /// <summary>The commits shown, newest first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CommitRow> CommitRows { get; private set; } = [];

    /// <summary>The line under the commits when there are more than shown, or null.</summary>
    [ObservableProperty]
    public partial string? CommitsMoreText { get; private set; }

    /// <summary>The linked work items.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<LinkedWorkItem> LinkedWorkItems { get; private set; } = [];

    /// <summary>
    /// The Overview's links, in the order shown: the checks that link somewhere (a run, a page), then the linked work
    /// items. j/k in the focused detail pane move the cursor over them, Enter opens the one under it (beside, as a click
    /// does), Shift+Enter in the browser. Each section lists its own (<see cref="PullRequestChecks.Entries"/>,
    /// <see cref="WorkItemCursorItems"/>) from these items.
    /// </summary>
    public LinkCursor OverviewCursor { get; }

    /// <summary>The comment threads: the Comments tab, the selected thread, likes.</summary>
    public PullRequestComments Comments { get; }

    /// <summary>The checks: their rows, what is read about them, opening and re-queueing one.</summary>
    public PullRequestChecks Checks { get; }

    /// <summary>The linked work items' links on the cursor, as the Work items section lists them.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CursorItem> WorkItemCursorItems { get; internal set; } = [];

    /// <summary>
    /// The commits as the detail pane's links on the Commits tab: j/k move the cursor over them, Enter and Shift+Enter
    /// open the commit's page in the browser (a commit has no tab).
    /// </summary>
    public LinkCursor CommitCursor { get; }

    /// <summary>The diff of a changed file, shown in the Files tab while <see cref="IsDiffOpen"/>.</summary>
    /// <summary>The pull request's tags: chips, "+ Tag" and the picker.</summary>
    public TagEditor TagEditing { get; }

    public FileDiffViewModel FileDiff { get; }

    /// <summary>Whether a file's diff is shown (a file clicked, Enter on one, <c>open-file:</c>); Esc goes back to the files.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaneLinks), nameof(IsTabsShown), nameof(ShowsCommentKeys), nameof(ShowsNewCommentKey), nameof(IsFileTreeBeside),
        nameof(IsDiffGridShown), nameof(IsAnyDiffShown), nameof(ShowsEditorKey), nameof(ShowsFullPrHeader), nameof(ShowsCompactPrHeader),
        nameof(IsFileTreeShown), nameof(CanEnterFullPageDiff), nameof(IsDiffAreaShown), nameof(ShowsEscToFiles))]
    public partial bool IsDiffOpen { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTabsShown), nameof(CanEnterFullPageDiff), nameof(ShowsEscToFiles))]
    public partial bool IsFullPageDiff { get; private set; }

    public bool CanEnterFullPageDiff => IsDiffOpen && !IsFullPageDiff;

    /// <summary>The footer's "Esc files": a diff is shown, and not full page (there Esc goes back to where it came from).</summary>
    public bool ShowsEscToFiles => IsAnyDiffShown && !IsFullPageDiff;

    [RelayCommand]
    private void EnterFullPageDiff()
    {
        if (CanEnterFullPageDiff)
        {
            IsFullPageDiff = true;
        }
    }

    /// <summary>The full-page button and Z: in while a file's diff is open, out again.</summary>
    [RelayCommand]
    private void ToggleFullPageDiff()
    {
        if (IsFullPageDiff)
        {
            ExitFullPageDiff();
        }
        else
        {
            EnterFullPageDiff();
        }
    }

    internal void ExitFullPageDiff() => IsFullPageDiff = false;

    /// <summary>
    /// The tree beside an open diff has the keys (a click in it, F, Tab into it): j/k walk its rows instead of the diff's
    /// lines. Esc there (nothing to clear), F again, or a click in the diff gives them back.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaneLinks))]
    public partial bool IsFileTreeFocused { get; set; }

    /// <summary>Raised when F (or Esc in the tree) moved the keys between the tree and the diff: the view moves the keyboard focus (true: into the tree).</summary>
    public event EventHandler<bool>? FileTreeFocusRequested;

    /// <summary>The pull request pane's width, from the view: the tree's column needs room beside the diff.</summary>
    [ObservableProperty]
    public partial double PaneWidth { get; set; } = double.NaN;

    /// <summary>The tree's sizes from the tokens (the view sets them).</summary>
    [ObservableProperty]
    public partial FileTreeLimits TreeLimits { get; set; } = FileTreeLimits.Standard;

    /// <summary>The tree's column beside an open diff, as <see cref="FileTreeLayout"/> lays it out now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFileTreeBeside), nameof(IsFileTreeShown), nameof(PaneLinks))]
    public partial FileTreeColumn TreeColumn { get; private set; }

    /// <summary>The tree shows beside the diff now.</summary>
    public bool IsFileTreeBeside => (IsDiffOpen || IsCommitDiffOpen) && TreeColumn.Shown;

    public bool IsFileTreeShown => IsFileTreeBeside || !IsDiffGridShown;

    public bool IsFilesAreaShown => IsCommitDiffOpen || (HasSelection && IsFilesTab && !IsCommitOpen);

    /// <summary>The footer names the Comments tab's keys (not while a diff is open, which names its own).</summary>
    public bool ShowsCommentKeys => IsCommentsTab && !IsDiffOpen && !IsCommitOpen;

    /// <summary>The footer names N (new comment) on the other tabs.</summary>
    public bool ShowsNewCommentKey => !IsCommentsTab && !IsDiffOpen && !IsCommitOpen;

    public bool IsTabsShown => HasSelection && !IsFullPageDiff && !IsCommitOpen;

    public bool ShowsFullPrHeader => HasSelection && !IsDiffOpen && !IsCommitOpen;

    public bool ShowsCompactPrHeader => HasSelection && IsDiffOpen;

    public bool ShowsOverviewBody => HasSelection && IsOverviewTab && !IsCommitOpen;

    public bool ShowsCommentsBody => HasSelection && IsCommentsTab && !IsCommitOpen;

    public bool ShowsCommitsBody => HasSelection && IsCommitsTab && !IsCommitOpen;

    /// <summary>
    /// The detail pane's links on what it shows: an open diff's changes, the linked work items on Overview, the files on
    /// Files, the threads on Comments (j/k select them, Enter shows one on a file in its diff), the commits on Commits.
    /// </summary>
    public IPaneLinks? PaneLinks => !HasSelection ? null
        : IsCommitOpen ? CommitLinks
        : IsDiffOpen ? (IsFileTreeFocused && TreeColumn.Shown ? FileTree : FileDiff)
        : IsOverviewTab ? OverviewCursor
        : IsFilesTab ? FileTree
        : IsCommentsTab ? _commentLinks ??= new CommentLinks(this)
        : IsCommitsTab ? CommitCursor
        : null;

    private CommentLinks? _commentLinks;

    /// <summary>The Comments tab's count (<see cref="PullRequestTabs.CommentsCount"/>).</summary>
    public TabCount CommentsTab => PullRequestTabs.CommentsCount(Selected?.Threads, Selected?.Snapshot?.UnresolvedComments);

    /// <summary>The Files tab's count: the files read (<c>1000+</c> when there are more), empty until the tab loaded them.</summary>
    public string FilesTabCount => ShownSet is { } files ? files.CountText : string.Empty;

    public string CommitsCount => Selected?.Commits is { } commits
        ? (commits.Shown.Count + commits.More).ToString(System.Globalization.CultureInfo.InvariantCulture) + (commits.MayHaveMore ? "+" : string.Empty)
        : string.Empty;

    public string WorkItemsCount => Selected?.WorkItems is { } items ? items.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;

    public string? NoCommitsText => Selected?.Commits is { Shown.Count: 0 } && !Commits.IsLoading && Commits.Error is null ? "No commits." : null;

    public string? NoWorkItemsText => Selected?.WorkItems is { Count: 0 } && !WorkItems.IsLoading && WorkItems.Error is null ? "No linked work items." : null;

    /// <summary>The checks section's text when it has no rows: loading, not loaded, or none.</summary>
    public bool ShowNoChecksText => Selected is { HasChecks: false } && !IsLoadingDetails;

    /// <summary>
    /// The muted line under the buttons: on a draft, that votes and auto-complete wait for it to be published (and by
    /// whom); else why auto-complete can neither be set nor cancelled, or null.
    /// </summary>
    public string? AutoCompleteUnavailableReason => Selected?.Snapshot is not { } pr ? null : pr.State switch
    {
        PullRequestState.Abandoned => PullRequestRules.AbandonedReason,
        PullRequestState.Active or PullRequestState.Completed => pr switch
        {
            { IsDraft: true, CreatedByMe: true } => "Votes and auto-complete are off on a draft; publish it first.",
            { IsDraft: true } => $"Votes and auto-complete are off on a draft until {pr.Author} publishes it.",
            _ => SetAutoCompleteAction.CanRun || CancelAutoCompleteAction.CanRun ? null : SetAutoCompleteAction.UnavailableReason,
        },
    };

    /// <summary>Reactivate, on an abandoned pull request only: always asks first.</summary>
    public BoundAction ReactivateAction { get; }

    public BoundAction PublishAction { get; }

    public BoundAction ApproveAction { get; }

    public BoundAction ApproveWithSuggestionsAction { get; }

    public BoundAction WaitForAuthorAction { get; }

    public BoundAction RejectAction { get; }

    public BoundAction ResetVoteAction { get; }

    /// <summary>Flag (G): direct when I review it, asked first when it would add me as a reviewer.</summary>
    public BoundAction FlagAction { get; }

    /// <summary>Remove flag (Shift+G): direct.</summary>
    public BoundAction RemoveFlagAction { get; }

    public BoundAction SetAutoCompleteAction { get; }

    public BoundAction CancelAutoCompleteAction { get; }

    public BoundAction MarkAsDraftAction { get; }

    public BoundAction OpenAction { get; }

    /// <summary>Copies the pull request's id (Ctrl+C with no text selected).</summary>
    public BoundAction CopyIdAction { get; }

    /// <summary>Copies the link to the pull request (Ctrl+Shift+C).</summary>
    public BoundAction CopyLinkAction { get; }

    /// <summary>Starts a new thread on the pull request (N).</summary>
    public BoundAction NewCommentAction { get; }

    public bool IsAutoCompleteSet => Selected?.Snapshot?.AutoCompleteSetBy is not null;

    /// <summary>
    /// The selected pull request is completed or abandoned: every write action is off (<see cref="PullRequestRules.Closed"/>),
    /// so the footer leaves out their keys (A, N, R, E).
    /// </summary>
    // A direct write's Undo is refused once the pull request is completed or abandoned: asked when Undo is pressed, of
    // the row's snapshot then and of every list that holds the pull request (PullRequestLists.Latest).
    internal Func<string?> UndoBlockedOf(PullRequestRowViewModel row) =>
        PullRequestLists.UndoBlocked(_lists.Connection, row.Id, () => row.Snapshot);

    public bool IsReadOnly => Selected?.Snapshot is { } pr && PullRequestRules.Closed(pr) is not null;

    /// <summary>Whether I flagged the selected pull request: the pane shows Remove flag instead of Flag.</summary>
    public bool IsFlaggedByMe => Selected?.Snapshot?.FlaggedByMe ?? false;

    /// <summary>Whether the selected pull request is a draft: votes are off, and Mark as draft is hidden.</summary>
    public bool IsDraft => Selected?.Snapshot?.IsDraft == true;

    /// <summary>Abandoned: Reactivate is then the main button.</summary>
    public bool IsAbandoned => Selected?.Snapshot?.State == PullRequestState.Abandoned;

    /// <summary>
    /// Whether Mark as draft shows: on a published pull request of mine. On someone else's it would be disabled on
    /// every row I review, so it is left out there; the palette and <c>--action</c> still get its reason from
    /// <see cref="MarkPullRequestAsDraft.Check"/>.
    /// </summary>
    public bool ShowMarkAsDraft => Selected?.Snapshot is { IsDraft: false, CreatedByMe: true };

    /// <summary>Moves the selection by <paramref name="delta"/> rows across the page's groups; returns the new row.</summary>
    public PullRequestRowViewModel? MoveSelection(int delta) => Selection.Move(delta);

    internal bool CanStart(string name) => _bound.CanRun(name);

    /// <summary>
    /// Starts the action named <paramref name="name"/> on the selected row (a <see cref="PullRequestActions"/> name:
    /// <c>approve</c>, <c>open</c>, ...). False when the name is unknown or the action does not apply.
    /// </summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (StartClaudeAction(name) is { } claude)
        {
            return claude;
        }

        if (TagEditing.StartAction(name, OpenTags) is { } tagged)
        {
            return tagged;
        }

        if (StartEditorAction(name) is { } editor)
        {
            return editor;
        }

        if (StartCommitAction(name) is { } commit)
        {
            return commit;
        }

        if (StartDiffAction(name) is { } started)
        {
            return started;
        }

        if (Comments.StartAction(name) is { } commented)
        {
            return commented;
        }

        if (name.StartsWith(PullRequestActions.RequeueCheckPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(name.AsSpan(PullRequestActions.RequeueCheckPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var place)
                && Checks.RequeueAt(place);
        }

        if (PullRequestTabs.TryParseAction(name, out var tab))
        {
            if (!HasSelection)
            {
                return false;
            }

            ChooseTab(tab);
            return true;
        }

        // The comment keys act on the Comments tab. From another tab, moving or expanding a thread first only shows
        // the tab (the selected thread is then in view), so nothing changes unseen; the actions with a dialog show the
        // tab and open their dialog, which names the thread.
        var moves = string.Equals(name, PullRequestActions.NextThread, StringComparison.OrdinalIgnoreCase) ? 1
            : string.Equals(name, PullRequestActions.PreviousThread, StringComparison.OrdinalIgnoreCase) ? -1
            : 0;
        var expands = PullRequestActions.ExpandThread.Is(name);

        // In a diff the thread keys act on the file's threads: Shift+J / Shift+K go along them, and R, E, Shift+E and V
        // act on the selected thread only while it shows in this diff (never on one out of sight). N comments on the line.
        if (IsDiffOpen)
        {
            if (moves != 0)
            {
                return FileDiff.MoveThread(moves) is not null;
            }

            if (PullRequestActions.NewComment.Is(name))
            {
                return _lineBound.Start(PullRequestActions.CommentOnLine.Name);
            }

            var onThread = expands || PullRequestActions.ThreadActions.Any(a => a.Is(name));
            if (onThread)
            {
                if (!FileDiff.Shows(Comments.SelectedThread))
                {
                    return false;
                }

                return expands ? FileDiff.ToggleSelected() || Comments.ToggleSelectedThread() : Comments.StartOnThread(name);
            }
        }

        if (moves != 0 || expands)
        {
            if (!HasSelection)
            {
                return false;
            }

            if (!IsCommentsTab)
            {
                ShowTab(PullRequestTab.Comments);
                return true;
            }

            return expands ? Comments.ToggleSelectedThread() : Comments.MoveThread(moves) is not null;
        }

        if (PullRequestComments.IsSentAtOnceOnThread(name) && HasSelection && !IsCommentsTab)
        {
            // Resolve and Reactivate are sent at once: from another tab the key only shows the Comments tab, with the
            // selected thread under the cursor; the next press acts on it, in view (never on a thread out of sight).
            ShowTab(PullRequestTab.Comments);
            return true;
        }

        if (PullRequestActions.CommentActions.Any(a => a.Is(name)) && HasSelection)
        {
            ShowTab(PullRequestTab.Comments);
        }

        return _bound.Start(name) || Comments.StartOnThread(name) || Checks.StartAction(name);
    }

    // The tags sit in the full header: a full-page diff or an open commit is left first.
    private bool OpenTags(string? query)
    {
        if (!HasSelection)
        {
            return false;
        }

        if (TagEditing.CanEdit)
        {
            if (IsFullPageDiff)
            {
                ExitFullPageDiff();
            }

            if (IsCommitOpen)
            {
                CloseCommitCommand.Execute(null);
            }
        }

        return TagEditing.Open(query);
    }

    private void ShowTags()
    {
        if (Selected is not { Snapshot: { } pr } row)
        {
            TagEditing.Show(null);
            return;
        }

        var connection = _lists.Connection;
        var closed = UndoBlockedOf(row);
        Action<IReadOnlyList<string>> shown = tags => row.MarkTags(tags, _lists.Now);
        var refresh = RefreshOf(row);
        TagEditing.Show(
            new TagTarget
            {
                Key = $"pr:{pr.Id}",
                Words = $"!{pr.Id}",
                Noun = "pull request",
                Tags = row.Tags,
                Seen = () => _rows().SelectMany(r => r.Tags),
                PriorityLabel = connection.Profile.MergeQueue?.PriorityLabel,
                Add = tag => TagPullRequest.Add(connection, pr, tag, shown, closed, refresh),
                Remove = tag => TagPullRequest.Remove(connection, pr, tag, shown, closed, refresh),
                Create = tag => TagPullRequest.Create(connection, pr, tag, shown, closed, refresh),
                TagsUnknown = row.NeedsTags && PullRequestRules.Closed(pr) is null,
            },
            PullRequestRules.Closed(pr)?.Reason ?? (row.NeedsTags ? "The pull request's tags are not read yet." : null));
    }

    // A tab the user picked (1 to 4, a click, the palette). Files while its diff is open is the tab already shown: the diff
    // stays.
    private void ChooseTab(PullRequestTab tab)
    {
        if (tab != PullRequestTab.Files || !IsFilesTab || !IsDiffOpen)
        {
            ShowTab(tab);
        }
    }

    /// <summary>Shows <paramref name="tab"/>, and loads its data for the selected pull request when it is not loaded (or is outdated).</summary>
    public void ShowTab(PullRequestTab tab)
    {
        CloseDiff();
        CloseCommit();
        Tab = tab;
        if (Selected is { } row)
        {
            PaneMemory.SetTab(row.Id, tab);
            StartTabLoad(row);
        }
    }

    /// <summary>A tab clicked: <c>overview</c>, <c>comments</c>, <c>files</c> or <c>commits</c>.</summary>
    [RelayCommand]
    public void SelectTab(string? name)
    {
        if (name is not null && PullRequestTabs.TryParseAction(PullRequestTabs.ActionPrefix + name, out var tab))
        {
            ChooseTab(tab);
        }
    }

    /// <summary>
    /// Opens the diff of <paramref name="thread"/>'s file at the thread (the Comments tab's "Show in diff", Enter on it);
    /// false when it is on no file shown in the Files tab. Reads the files first when they are not read.
    /// </summary>
    public bool ShowInDiff(ThreadRow? thread)
    {
        if (thread?.Thread.FilePath is not { } path || !HasSelection)
        {
            return false;
        }

        Comments.SelectThread(thread);
        _pendingThread = thread.Id;

        // A file unchanged since my review is opened in All changes; so is any while the comparison is being read, as the
        // shown list does not say what it will hold.
        if (_sinceChosen && (!IsShowingSinceReview || SinceChanges.IsLoading || !ShownFiles().Any(f => DiffThreads.IsOn(thread.Thread, f.File))))
        {
            ChooseChanges(sinceReview: false);
        }

        return _files.OpenNamed(path);
    }

    // The thread Show in diff goes to once its file's diff is read.
    private int? _pendingThread;

    /// <summary>Show in diff on a thread of the Comments tab (its link, Enter on it).</summary>
    [RelayCommand]
    public void ShowThreadInDiff(ThreadRow? thread) => ShowInDiff(thread);

    // The next file (after the one open, else from the first) with an unresolved thread, opened at its first one.
    private bool NextUnresolvedFile()
    {
        var files = ShownFiles();
        if (!HasSelection || files.Count == 0)
        {
            return false;
        }

        var at = IsDiffOpen && FileDiff.File is { } open ? files.FindIndex(f => f.File == open) : -1;
        for (var i = 1; i <= files.Count; i++)
        {
            var file = files[(at + i + files.Count) % files.Count];
            if (file.UnresolvedThreads > 0 && (at < 0 || i < files.Count))
            {
                var thread = Comments.FirstUnresolvedOn(file.File);
                if (!IsFilesTab)
                {
                    ShowTab(PullRequestTab.Files);
                }

                if (thread is not null)
                {
                    Comments.SelectThread(thread);
                    _pendingThread = thread.Id;
                }

                _ = OpenDiff(file);
                return true;
            }
        }

        return false;
    }

    /// <summary>A file clicked: opens its diff inside the Files tab.</summary>
    [RelayCommand]
    public Task OpenFile(FileRow? file) => OpenDiff(file);

    /// <summary>A file's browser button: opens its diff in the pull request's files view in the browser (nothing is sent).</summary>
    [RelayCommand]
    public Task OpenFileInBrowserAsync(FileRow? file) => file is null ? Task.CompletedTask : OpenChangedFileInBrowserAsync(file.File);

    /// <summary>Opens the diff of <paramref name="file"/> in the app (the file list's order gives "3 of 9" and F8).</summary>
    public Task OpenDiff(FileRow? file)
    {
        var files = ShownFiles();
        var index = file is null ? -1 : files.IndexOf(file);
        if (index < 0 || Selected is null)
        {
            return Task.CompletedTask;
        }

        if (!IsFilesTab)
        {
            ShowTab(PullRequestTab.Files);
        }

        // One selected thread per pull request: in a file with threads it is one of them (its first unresolved one,
        // unless the selected thread is already on this file).
        if (Comments.SelectedThread is null || !DiffThreads.IsOn(Comments.SelectedThread.Thread, file!.File))
        {
            if (Comments.FirstUnresolvedOn(file!.File) is { } first)
            {
                Comments.SelectThread(first);
            }
        }

        // Reading a file of it makes the pull request the user's pick, also one the page had chosen by itself: a refresh
        // that moves it must not give its place to the list's first row, which would close the diff.
        ((IRowSelection)Selection).SelectRow(Selected);
        FileDiff.SetThreads(Comments.DiffThreadRows(), LatestIteration, Comments.SelectedThread, ThreadsAhead);

        // The mode may have been switched in a commit's diff since.
        FileDiff.SetMode(_settings.Current.DiffOptions.Mode);
        FileDiff.ApplyWholeFile(_settings.Current.DiffOptions.WholeFile);
        FileDiff.Show(file!.File, index, files.Count);
        FileDiff.Viewed = FileTree.Viewed.StateOf(file.File);
        IsDiffOpen = true;
        FileTree.SetOpen(file.Path);
        _lineBound.Refresh();
        return Task.CompletedTask;
    }

    /// <summary>Back to the file list (Esc, the back button, another tab).</summary>
    public void CloseDiff()
    {
        if (IsDiffOpen)
        {
            ExitFullPageDiff();
            IsDiffOpen = false;
            IsFileTreeFocused = false;
            FileDiff.Load.Stop();
            FileDiff.ReleaseThreads();
            FileTree.SetOpen(null);
        }
    }

    private void BackFromFileDiff()
    {
        if (IsFullPageDiff)
        {
            ExitFullPageDiff();
            return;
        }

        CloseDiff();
        FileTreeFocusRequested?.Invoke(this, true);
    }

    internal ChangedFile? ShownFile(string path) => ShownFiles().Find(f => f.File.Path == path)?.File;

    internal Task<bool> CopyTextAsync(string text) => _clipboard.SetTextAsync(text);

    private List<FileRow> ShownFiles() => [.. FileTree.FileRows];

    // The iteration the files (and so the diffs) are of; 0 while unknown.
    internal int LatestIteration => ShownVersions?.IterationId ?? 0;

    // A refresh tracked the threads to an iteration whose content is not shown yet (the comparison is still read): their
    // lines are not this diff's.
    internal bool ThreadsAhead => LatestIteration > 0 && Selected is { } row && row.ThreadsIteration > LatestIteration;

    // The versions the shown files are of: those of the set shown (which a re-created row of the same pull request keeps
    // until it has read its files, ShowFiles), else the selected row's.
    private FileVersions? ShownVersions =>
        Selected is { } row && row.Id == _treeRow?.Id && _filesShown is { } shown ? shown.Versions : Selected?.Files?.Versions;

    private Task OpenChangedFileInBrowserAsync(ChangedFile file) =>
        Selected?.Snapshot is not { } pr
            ? Task.CompletedTask
            : _actions.RunAsync(ActionRequest.OpenInBrowser(
                file.Path.TrimStart('/'), "the file's diff on the pull request's", LoadPullRequestFiles.FilesUrl(_lists.Connection, pr, file.Path), _launcher.OpenAsync));

    // The diff's actions (keys, palette, --action); null for a name that is not one of them.
    private bool? StartDiffAction(string name)
    {
        if (name.Equals(PullRequestActions.ShowChangeChoices, StringComparison.OrdinalIgnoreCase))
        {
            if (!HasChangeSets)
            {
                return false;
            }

            ShowTab(PullRequestTab.Files);
            IsChangeChoiceOpen = true;
            return true;
        }

        if (name.Equals(PullRequestActions.ShowAllChanges, StringComparison.OrdinalIgnoreCase)
            || name.Equals(PullRequestActions.ShowSinceReview, StringComparison.OrdinalIgnoreCase))
        {
            var since = name.Equals(PullRequestActions.ShowSinceReview, StringComparison.OrdinalIgnoreCase);
            if (!HasSelection)
            {
                return false;
            }

            if (!ChooseChanges(since))
            {
                return false;
            }

            if (!IsFilesTab)
            {
                ShowTab(PullRequestTab.Files);
            }

            return true;
        }

        if (PullRequestActions.ShowInDiff.Is(name))
        {
            return ShowInDiff(Comments.SelectedThread);
        }

        if (StartFileTreeAction(name) is { } tree)
        {
            return tree;
        }

        if (_files.StartAction(name) is { } common)
        {
            return common;
        }

        // What only the pull request's own diff has: its threads and the full page.
        if (PullRequestActions.NextUnresolvedFile.Is(name))
        {
            return NextUnresolvedFile();
        }

        if (PullRequestActions.FullPageDiff.Is(name))
        {
            if (IsDiffOpen)
            {
                ToggleFullPageDiff();
            }

            return IsDiffOpen;
        }

        if (PullRequestActions.CommentOnLine.Is(name))
        {
            return IsDiffOpen && _lineBound.Start(PullRequestActions.CommentOnLine.Name);
        }

        if (PullRequestActions.ToggleResolvedInDiff.Is(name))
        {
            if (IsDiffOpen)
            {
                FileDiff.ToggleResolved();
            }

            return IsDiffOpen;
        }

        return null;
    }

    private static bool Started(Task task)
    {
        _ = task;
        return true;
    }

    // The Files tab's files and the diff of one of them.
    private sealed class FilesTabFiles(PullRequestDetailViewModel owner) : DiffFiles(owner, owner._actions, owner._clipboard, owner._settings)
    {
        public override FileTreeViewModel Tree => Pane.FileTree;

        public override FileDiffViewModel Diff => Pane.FileDiff;

        protected override bool HasFiles => Pane.HasSelection;

        protected override bool IsRead => Pane.Selected?.Files is not null;

        protected override bool IsOpen => Pane.IsDiffOpen;

        protected override bool StaysAtEnds => true;

        protected override void ShowList(bool again = false)
        {
            if (again || !Pane.IsFilesTab)
            {
                Pane.ShowTab(PullRequestTab.Files);
            }
        }

        protected override void Open(FileRow file) => Pane.OpenDiff(file);

        protected override bool GoBack()
        {
            if (!Pane.IsDiffOpen)
            {
                return false;
            }

            Pane.BackFromFileDiff();
            return true;
        }

        public override Task<LoadedFileDiff> LoadAsync(ChangedFile file, CancellationToken cancellationToken) =>
            Pane.Selected?.Snapshot is { } pr
                ? LoadFileDiff.LoadAsync(Pane._lists.Connection, pr, file, Pane.ShownVersions, cancellationToken)
                : Task.FromCanceled<LoadedFileDiff>(new CancellationToken(canceled: true));

        public override Task OpenInBrowserAsync(ChangedFile file) => Pane.OpenChangedFileInBrowserAsync(file);

        public override void ToggleViewed(ChangedFile file) => Pane.SetViewed([file], !Pane.FileTree.Viewed.IsViewed(file));

        public override Task OpenInEditorAsync(ChangedFile file) => Pane.OpenInEditorAsync(file, Pane.FileDiff.EditorLine);

        public override void SendSelectionToClaude(ChangedFile file) => Pane.SendSelectionToClaude(file, Pane.FileDiff, null);

        public override void SelectThread(ThreadRow thread) => Pane.Comments.SelectThread(thread);

        public override void CommentOnLine() => Pane._lineBound.Start(PullRequestActions.CommentOnLine.Name);

        public override void Shown()
        {
            if (Pane._pendingThread is { } id)
            {
                Pane._pendingThread = null;
                Pane.FileDiff.GoToThread(id);
            }

            Pane.Comments.Drafts.DiffRead();
        }
    }

    /// <summary>The "more files" line clicked: the pull request's files view in the browser.</summary>
    [RelayCommand]
    public Task OpenAllFilesAsync() =>
        Selected?.Snapshot is not { } pr
            ? Task.CompletedTask
            : _actions.RunAsync(ActionRequest.OpenInBrowser($"!{pr.Id}", "the pull request's files", LoadPullRequestFiles.FilesUrl(_lists.Connection, pr, null), _launcher.OpenAsync));

    /// <summary>A commit row clicked: the cursor goes there and the commit's changes show in the pane.</summary>
    [RelayCommand]
    public void OpenCommit(CommitRow? commit) => OpenCommitDiff(commit);

    /// <summary>Opens <paramref name="commit"/>'s page in its repository in the browser, through the pipeline (its button, Shift+Enter).</summary>
    [RelayCommand]
    public Task OpenCommitInBrowserAsync(CommitRow? commit)
    {
        if (commit is null)
        {
            return Task.CompletedTask;
        }

        CommitCursor.MoveTo(commit);
        return OpenCommitIdInBrowserAsync(commit.Id, commit.ShortId);
    }

    /// <summary>"and N more" under the commits clicked: the pull request's commits in the browser.</summary>
    [RelayCommand]
    public Task OpenAllCommitsAsync() =>
        Selected?.Snapshot is not { } pr
            ? Task.CompletedTask
            : _actions.RunAsync(ActionRequest.OpenInBrowser($"!{pr.Id}", "the pull request's commits", OpenInBrowser.CommitsUrl(_lists.Connection, pr), _launcher.OpenAsync));

    /// <summary>Copies a commit's full id (the row's menu).</summary>
    [RelayCommand]
    public Task CopyCommitId(CommitRow? commit) =>
        commit is null
            ? Task.CompletedTask
            : _actions.RunAsync(ActionRequest.Copy($"the commit id {commit.ShortId}", commit.Id, $"Copied {commit.Id}", _clipboard.SetTextAsync));

    /// <summary>A file's comment count clicked.</summary>
    [RelayCommand]
    public void ShowFileComments(FileRow? file)
    {
        if (file is not null)
        {
            Comments.ShowFileThreads(file.Path);
        }
    }

    /// <summary>
    /// A linked work item clicked (or Enter on it): opens it beside the selection, through the host's
    /// <see cref="IPullRequestDetailHost.Opener"/> (in the browser without one).
    /// </summary>
    public Task OpenWorkItemAsync(LinkedWorkItem? item) =>
        item is null ? Task.CompletedTask : ItemLinks.OpenAsync(_lists.Opener, item.RefIn(_lists.Connection), () => OpenWorkItemInBrowserAsync(item));

    /// <summary>A linked work item Ctrl+clicked (or Shift+Enter on it): opens it in the browser (nothing is sent to Azure DevOps).</summary>
    public Task OpenWorkItemInBrowserAsync(LinkedWorkItem? item) =>
        item is null ? Task.CompletedTask : _actions.RunAsync(OpenWorkItemInBrowser.Create(_lists.Connection, item.Snapshot, _launcher));

    /// <summary>
    /// A mention's chip clicked: opens the work item or pull request beside the selection (in the browser without an
    /// opener). Only a mention the pane knows is a chip; the others are text.
    /// </summary>
    [RelayCommand]
    public Task OpenMentionAsync(MarkdownMention? mention) => mention is null ? Task.CompletedTask : mention.Kind switch
    {
        MentionKind.WorkItem => _mentions.WorkItem(mention.Id) is { } item
            ? ItemLinks.OpenAsync(_lists.Opener, item.RefIn(_lists.Connection), () => OpenMentionInBrowserAsync(mention)) : Task.CompletedTask,
        MentionKind.PullRequest => _mentions.PullRequest(mention.Id) is { } pr
            ? ItemLinks.OpenAsync(_lists.Opener, PullRequestItemTab.RefOf(pr.Snapshot.Id, _lists.Connection.ItemProject), () => OpenMentionInBrowserAsync(mention)) : Task.CompletedTask,
    };

    /// <summary>A mention's chip Ctrl+clicked: opens the work item or pull request in the browser through the pipeline.</summary>
    [RelayCommand]
    public Task OpenMentionInBrowserAsync(MarkdownMention? mention) => mention is null ? Task.CompletedTask : mention.Kind switch
    {
        MentionKind.WorkItem => _mentions.WorkItem(mention.Id) is { } item
            ? _actions.RunAsync(OpenWorkItemInBrowser.Create(_lists.Connection, item.Snapshot, _launcher)) : Task.CompletedTask,
        MentionKind.PullRequest => _mentions.PullRequest(mention.Id) is { } pr
            ? _actions.RunAsync(OpenInBrowser.Create(_lists.Connection, pr.Snapshot, _launcher)) : Task.CompletedTask,
    };

    /// <summary>
    /// After a list refresh: the selected row's threads and work items were loaded before it, so they load again (the row
    /// keeps showing them meanwhile), and so do its commits or files when their tab is shown (else when it is next shown).
    /// The pane reuses untracked threads from a fresh list row or the tab's by-id read (<paramref name="threads"/>).
    /// <paramref name="useListedThreads"/> is false when a tab rereads the same list row without refreshing the list.
    /// </summary>
    public void ReloadOutdated(IReadOnlyList<PullRequestThread>? threads = null, bool useListedThreads = true)
    {
        if (Selected is not { } row)
        {
            return;
        }

        if (threads is not null)
        {
            Comments.ApplyThreads(row, threads, 0);
        }

        if (row.ConversationOutdated)
        {
            row.ConversationOutdated = false;
            StartConversationLoads(row, all: true, threadsRead: threads is not null,
                listedThreads: useListedThreads ? row.Snapshot?.ListedThreads : null);
        }

        StartTabLoad(row);
    }

    /// <summary>
    /// After a tab's poll: shows the threads it read when they changed (tracked ones are read again, one request) and
    /// reads the shown tab's commits or files when the row says they are outdated.
    /// </summary>
    public void ApplyPolled(IReadOnlyList<PullRequestThread>? threads)
    {
        if (Selected is not { } row)
        {
            return;
        }

        if (threads is not null)
        {
            Comments.ApplyPolled(row, threads);
        }

        StartTabLoad(row);
        Checks.StartNewerRuns(row);
    }

    /// <summary>
    /// F5 (<see cref="IPaneRefresh"/>), once the page's lists and the tab's read it asked for are in: reads again what the
    /// pane read for the selected pull request, keeping what it shows until the answers are in: its threads, linked and
    /// mentioned work items, mentioned pull requests and people (as a list refresh reloads them), a cut description, its
    /// commits and files (at once while their tab shows, else when it is next shown; never a tab not opened), why a failed
    /// check failed where that read failed, and an open diff or commit whose read failed. A file's diff or a commit's
    /// changes once read are not read again: they are fixed by the commits they name, and the files read again show a new
    /// iteration (whose open file is read afresh). A load started since <paramref name="since"/> (by that list refresh, a
    /// new selection, the tab's read by id) is this F5's and is not started again; one started before it and still running
    /// is started again, as its answer may be older than the F5.
    /// </summary>
    public bool RefreshInPane(long since)
    {
        if (Selected is not { Snapshot: { } pr } row)
        {
            return false;
        }

        // A row whose checks and threads were read for it alone reads them so again (its threads with them), unless the
        // tab beside just read them by id.
        var detailsRead = Details.StartedSince(since) || DetailsReadSince?.Invoke(since) == true;
        if ((row.NeedsDetails || row.HasDetailsOnDemand || Details.Failed || Details.IsLoading) && !detailsRead)
        {
            StartDetails(row, pr);
            detailsRead = true;
        }

        if ((pr.MayBeTruncated || MakeCheckOptional.NeedsCompletionRead(pr)) && !_description.StartedSince(since) && !detailsRead)
        {
            StartPrFields(row, pr);
        }

        row.ConversationOutdated = false;
        StartConversationLoads(row, all: true, since: since, detailsRead: detailsRead);
        if (row.Commits is not null || Commits.Failed || Commits.IsLoading)
        {
            row.CommitsOutdated |= !Commits.StartedSince(since);
        }

        if (row.Files is not null || Files.Failed || Files.IsLoading)
        {
            row.FilesOutdated |= !Files.StartedSince(since);
        }

        StartTabLoad(row, since);
        Checks.RefreshInPane(row, since);

        if (IsDiffOpen)
        {
            FileDiff.RetryIfFailed(since);
        }

        RereadCheckouts();

        RetryCommit(since);
        TagEditing.Reread();
        return true;
    }

    /// <summary>
    /// A link clicked in a text: a wiki page of a project the app works with opens beside, any other http(s) address in
    /// the browser (fixture mode prints it); anything else does nothing. Links never open by themselves.
    /// </summary>
    [RelayCommand]
    public Task OpenLinkAsync(Uri? uri)
    {
        return WorkItemTextLinks.ItemOf(_lists.Connection, uri) is { Kind: WikiLink.ItemKind }
            ? WorkItemTextLinks.OpenAsync(_lists.Connection, _lists.Opener, uri, InBrowserAsync) : InBrowserAsync();
        Task InBrowserAsync() => MarkdownLinks.IsWeb(uri) ? _launcher.OpenAsync(uri!) : Task.CompletedTask;
    }

    public void Dispose()
    {
        Comments.Detach();
        foreach (var load in Loads)
        {
            load.Dispose();
        }

        TagEditing.Detach();
        DisposeCheckouts();
        FileDiff.Dispose();
        CommitDiff.Dispose();

        _lists.Shows(this, null);
        if (_keptRow is not null)
        {
            _keptRow.KeepDetailsOnRefresh = false;
        }

        Selection.SelectionChanged -= OnSelectionChanged;
        Selection.SelectedRowChanged -= OnSelectedRowChanged;
        Selection.Dispose();
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        var value = Selected;
        Refresh();
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(IsTabsShown));
        OnPropertyChanged(nameof(ShowsFullPrHeader));
        OnPropertyChanged(nameof(ShowsCompactPrHeader));
        OnPropertyChanged(nameof(IsFilesAreaShown));
        OnPropertyChanged(nameof(ShowsOverviewBody));
        OnPropertyChanged(nameof(ShowsCommentsBody));
        OnPropertyChanged(nameof(ShowsCommitsBody));
        if (_keptRow is not null && !ReferenceEquals(_keptRow, value))
        {
            _keptRow.KeepDetailsOnRefresh = false;
        }

        _keptRow = value;
        _lists.Shows(this, value?.Id);
        if (value is not null)
        {
            value.KeepDetailsOnRefresh = true;
        }

        // A load for the row left behind is not needed any more, nor its files' diffs. The changes since my review are read
        // for the pull request, not its row: ForgetReview stops them once it is another one.
        foreach (var load in Loads.Where(l => l != SinceChanges))
        {
            load.Stop();
        }

        Checks.SelectionChanged(value);

        // Another pull request closes the open diff or commit and forgets what was read of them. The same pull request
        // again keeps them, also as another row object (a refresh that moves it between groups re-creates its row) or
        // after the selection passed through none (they are only hidden meanwhile: ShowFiles). Full-page mode survives that
        // too; the view ends it once the pull request is really gone.
        if (value is not null && value.Id != _diffRowId)
        {
            CloseDiff();
            FileDiff.Forget();
            ForgetCommit();
            ForgetReview();
        }
        if (value is not null)
        {
            _diffRowId = value.Id;
        }

        OnPropertyChanged(nameof(IsDiffAreaShown));
        _files.Pending = null;

        // Each pull request shows the tab it was left on, Overview the first time; the same one again (a refresh that
        // re-selects it) keeps the tab it has.
        if (value is not null)
        {
            Tab = PaneMemory.TabOf(value.Id);
        }

        StartLoads(value);
        Comments.ShowThreads(value, newSelection: true);
        ShowCommits(value);
        ShowFiles(value);
        ShowWorkItems(value);
        ShowMentions(value);
        if (value is not null)
        {
            value.ConversationOutdated = false;
            StartConversationLoads(value, all: false, listedThreads: value.Snapshot?.ListedThreads);
            StartTabLoad(value);
        }

        OnPropertyChanged(nameof(ShowNoChecksText));
    }

    // The list loads threads, statuses and policies only for the rows it shows in full: a selected Other row (or one
    // past the limit) loads its own, once until the list's next refresh. Else only a cut description is loaded whole.
    private void StartLoads(PullRequestRowViewModel? row)
    {
        Comments.Editing.TellSaved(row);
        if (row is { NeedsDetails: true, Snapshot: { } snapshot })
        {
            StartDetails(row, snapshot);
        }
        else if (row?.Snapshot is { } pr && !_description.IsLoading
            && ((row.FullDescription is null && pr.MayBeTruncated) || MakeCheckOptional.NeedsCompletionRead(pr)))
        {
            StartPrFields(row, pr);
        }
    }

    // Both the full description and the completion options come from the same selected-PR read.
    private void StartPrFields(PullRequestRowViewModel row, PullRequestSnapshot pr)
    {
        var (connection, read) = (_lists.Connection, ReadMarks.Take());
        _description.Start(
            ct => connection.Git.GetPullRequestAsync(connection.Project, row.Id, ct),
            latest =>
            {
                row.ShowWhole(latest.Description ?? string.Empty, read);
                if (ReferenceEquals(row.Snapshot, pr) && MakeCheckOptional.NeedsCompletionRead(pr))
                {
                    var completion = MakeCheckOptional.MatchesActivePullRequest(pr, latest) && latest.CompletionOptions is { } options
                        ? CompletionSettings.From(options) : pr.Completion;
                    row.ApplyCompletionSettings(completion, _lists.Now);
                }
            },
            "Could not load the pull request");
    }

    // The checks and threads of a row the list does not show in full (its threads come with them).
    private void StartDetails(PullRequestRowViewModel row, PullRequestSnapshot snapshot)
    {
        Details.Start(
            ct => LoadPullRequests.DetailsAsync(_lists.Connection, snapshot, ct),
            detailed =>
            {
                row.ApplyDetails(detailed.Snapshot, _lists.Now, detailed.Read);
                row.RecordFetch(_lists.Now);
                Comments.ApplyThreads(row, detailed.Threads, 0);
                if (row.NeedsTags && ReferenceEquals(row, Selected))
                {
                    Tags.Start(ct => LoadPullRequests.TagsAsync(_lists.Connection, snapshot, ct), tags => row.LoadedTags = tags, "Could not load the tags");
                }
            },
            "Could not load the checks and comments");
    }

    // The threads and linked work items of the selected row: each its own load, so one failing leaves the other standing.
    // Kept on the row until the list's next refresh; all: load them again even when kept (after a refresh). The threads
    // load on selection whatever the tab, because the Comments tab's count and the Files tab's per-file counts need them.
    // since: F5's mark; a load started since then reads for it already and is not started again (detailsRead: the details,
    // which bring the threads, were read since).
    private void StartConversationLoads(
        PullRequestRowViewModel row, bool all, bool threadsRead = false, long? since = null, bool detailsRead = false,
        Lazy<IReadOnlyList<PullRequestThread>>? listedThreads = null)
    {
        if (row.Snapshot is not { } pr)
        {
            return;
        }

        var connection = _lists.Connection;
        bool Fresh(SelectionLoad load) => since is { } mark && load.StartedSince(mark);

        // A row whose details load reads its threads with them (StartLoads), so they are not read twice.
        if ((all || row.Threads is null) && !Details.IsLoading && !threadsRead && !detailsRead && !Fresh(Comments.Threads) && !Fresh(Comments.TrackedThreads))
        {
            Comments.ReadThreads(row, pr, listedThreads);
        }
        else if (threadsRead)
        {
            // The refresh read them untracked (a tab beside): read them tracked again when they were before.
            Comments.TrackThreads(row, force: true);
        }

        // The description and comments must be in before their mentions are known: the work items mentioned are read in
        // the same batch call as the linked ones (an id in both is read once), and the pull requests mentioned after.
        // The texts are parsed once, off the UI thread (a long description takes a while), for both loads.
        var textsIn = Task.WhenAll(Details.Loaded, _description.Loaded, Comments.Threads.Loaded);
        var mentionIds = new Lazy<Task<(IReadOnlyList<int> WorkItems, IReadOnlyList<int> PullRequests)>>(async () =>
        {
            await textsIn;
            var description = row.Description;
            var threads = row.Threads;
            return await Task.Run(() => PullRequestMentions.Ids(description, threads));
        });
        if ((all || row.WorkItems is null) && WorkItemLinks is { } links && !Fresh(WorkItems))
        {
            WorkItems.Start(async ct =>
            {
                var linked = await LoadPullRequestConversation.WorkItemIdsAsync(connection, pr, ct);
                var mentioned = (await mentionIds.Value).WorkItems;
                var items = await links.LoadAsync([.. linked.Concat(mentioned).Distinct()], ct);
                return (Linked: (IReadOnlyList<LinkedWorkItem>)[.. items.Where(i => linked.Contains(i.Id))],
                    Mentioned: (IReadOnlyList<LinkedWorkItem>)[.. items.Where(i => mentioned.Contains(i.Id))]);
            }, items =>
            {
                row.WorkItems = items.Linked;
                row.MentionedWorkItems = items.Mentioned;
                ShowWorkItems(row);
                ShowMentions(row);
            }, "Could not load the linked work items");
        }

        if ((all || row.MentionedPullRequests is null) && !Fresh(MentionedPullRequests))
        {
            MentionedPullRequests.Start(async ct =>
            {
                var ids = (await mentionIds.Value).PullRequests;
                return await PullRequestMentions.LoadPullRequestsAsync(connection, ids, _lists.Find, ct);
            }, prs =>
            {
                row.MentionedPullRequests = prs;
                ShowMentions(row);
            }, "Could not load the mentioned pull requests");
        }

        // People the pull request does not carry are read by id once its texts are in: one request at most, none when
        // each is known or was asked for before on this connection. A failure stays quiet (@unknown user).
        if (!Fresh(MentionedPeople))
        {
            StartMentionedPeople(row, textsIn);
        }

        if (row.NeedsTags && !Details.IsLoading && !Fresh(Tags))
        {
            Tags.Start(ct => LoadPullRequests.TagsAsync(connection, pr, ct), tags => row.LoadedTags = tags, "Could not load the tags");
        }
    }

    private void StartMentionedPeople(PullRequestRowViewModel row, Task textsIn)
    {
        var connection = _lists.Connection;
        MentionedPeople.Start(async ct =>
        {
            await textsIn;
            var description = row.Description;
            var threads = row.Threads;
            var mentioned = await Task.Run(() => PullRequestMentions.PeopleIds(description, threads), ct);
            var known = PullRequestMentions.People(row.Snapshot, row.Threads, connection.UserId, connection.UserName, connection.UserDescriptor).Select(p => p.Id);
            return await PullRequestMentions.ReadPeopleAsync(connection, mentioned, known, _actions.Log, ct);
        }, read =>
        {
            if (read)
            {
                ShowMentions(row);
            }
        }, "Could not load the names of the mentioned people");
    }

    // What a comment or reply suggests while @, # and ! are typed: people are read from the selection when the first @ is typed.
    internal MentionLookup MentionLookup() => SuggestedPullRequests.For(Selected, _lists.Connection, WorkItemLinks, _actions.Log);

    // The mentions the selected row's texts can show: the work items mentioned or linked, the pull requests mentioned,
    // and the people the pull request and its threads carry (no request).
    internal void ShowMentions(PullRequestRowViewModel? row)
    {
        if (!ReferenceEquals(row, Selected))
        {
            return;
        }

        var connection = _lists.Connection;
        SuggestedPullRequests.Shown(connection, row?.Snapshot);
        _mentions.Show(
            [.. row?.MentionedWorkItems ?? [], .. row?.WorkItems ?? []],
            row?.MentionedPullRequests,
            PullRequestMentions.People(row?.Snapshot, row?.Threads, connection.UserId, connection.UserName, connection.UserDescriptor, connection.Descriptors, connection.IdentityNames));
    }

    // The commits and the files load when their tab is shown: once per selection, and again after a refresh made them
    // outdated (only while the tab is shown, else when it is next shown).
    // since: F5's mark, when F5 asks; a read still running from before it is started again (its answer may be older).
    private void StartTabLoad(PullRequestRowViewModel row, long? since = null)
    {
        bool Idle(SelectionLoad load) => !load.IsLoading || since is { } mark && !load.StartedSince(mark);
        if (row.Snapshot is not { } pr || !ReferenceEquals(row, Selected))
        {
            return;
        }

        var connection = _lists.Connection;
        if (IsCommitsTab && (row.Commits is null || row.CommitsOutdated) && Idle(Commits))
        {
            row.CommitsOutdated = false;
            Commits.Start(ct => LoadPullRequestConversation.CommitsAsync(connection, pr, ct), commits =>
            {
                row.Commits = commits;
                ShowCommits(row);
            }, "Could not load the commits");
        }

        if (IsFilesTab && (row.Files is null || row.FilesOutdated) && Idle(Files))
        {
            row.FilesOutdated = false;
            Files.Start(ct => LoadPullRequestFiles.LoadAsync(connection, pr, ct), files =>
            {
                row.Files = files;
                ShowFiles(row);
                Comments.TrackThreads(row, force: false);
                TakeKeptReview(row);
            }, "Could not load the changed files");
        }
        else if (IsFilesTab && row.Files is not null)
        {
            TakeKeptReview(row);
        }
    }

    // No threads read is coming for this selection (they are kept, and as new as the rest of the pane: a list refresh
    // drops them from a row that is not selected): the review is taken from them, without a request.
    private void TakeKeptReview(PullRequestRowViewModel row)
    {
        if (!_reviewTaken && row.Threads is { } kept && !Comments.Threads.IsLoading && !Comments.TrackedThreads.IsLoading && !Details.IsLoading)
        {
            TakeReview(row, kept);
            ShowChangeSets();
        }
    }

    private void ShowCommits(PullRequestRowViewModel? row)
    {
        if (!ReferenceEquals(row, Selected))
        {
            return;
        }

        var now = _lists.Now;
        CommitRows = [.. (row?.Commits?.Shown ?? []).Select(c => new CommitRow(c, now) { Open = OpenCommitCommand, OpenInBrowser = OpenCommitInBrowserCommand, CopyId = CopyCommitIdCommand })];
        CommitsMoreText = row?.Commits?.MoreText;
        CommitCursor.Reset(CommitRows, keep: true, (a, b) => string.Equals(((CommitRow)a).Id, ((CommitRow)b).Id, StringComparison.Ordinal));
        OnLoadsChanged();
        OpenPendingCommit();
    }

    // The files, as a tree. A reload of the same files keeps the rows (and the folders collapsed); only the comment counts
    // follow the threads. Another pull request's tree starts as FileTree.InitialCollapsed says, and its viewed marks are
    // read from the store (this machine's: no request).
    private void ShowFiles(PullRequestRowViewModel? row)
    {
        if (!ReferenceEquals(row, Selected))
        {
            return;
        }

        // An open diff stays, with its tree, while the selection passes through none and while the same pull request is a new
        // row (a refresh moved it to another group) whose files are not read yet.
        if (IsDiffOpen && (row is null || (row.Files is null && row.Id == _treeRow?.Id)))
        {
            _treeRow = row ?? _treeRow;
            UpdateFileComments(row);
            OnLoadsChanged();
            return;
        }

        var files = SetToShow(row);
        if (!ReferenceEquals(row, _treeRow))
        {
            _treeRow = row;
            FileTree.Clear();
            _filesShown = null;
        }

        if (!ReferenceEquals(files, _filesShown))
        {
            var previous = _filesShown;
            _filesShown = files;
            var collapsed = row is null ? null : PaneMemory.CollapsedOf(row.Id);
            var used = FileTree.Show(files?.Shown ?? [], collapsed, _files.Pending is { } pending ? "/" + pending.TrimStart('/') : null);
            if (row is not null && files is not null && collapsed is null)
            {
                PaneMemory.SetCollapsed(row.Id, used);
            }

            if (previous is null && row?.Snapshot is { } pr && files is not null)
            {
                var connection = _lists.Connection.CacheKey;
                var key = ViewedKey(pr);
                ViewedMarks.Start(ct => ViewedFiles.GetViewedFilesAsync(connection, key, ct), ApplyViewedMarks, "Could not read the viewed marks");
            }

            var shown = ShownFiles();

            // The same iteration read again (a refresh after a write): the open diff and the kept ones stay as they are,
            // scroll position and cursor included. Another iteration: they are forgotten and the open file read afresh,
            // or the diff closes when the file is gone.
            var open = FileDiff.File;
            var sameVersion = previous?.Versions is { } before && files?.Versions == before;
            if (sameVersion && _files.Pending is null && IsDiffOpen && open is not null && shown.FirstOrDefault(f => f.File == open) is { } still)
            {
                FileTree.SetOpen(still.Path);
                UpdateFileComments(row);
                OnLoadsChanged();
                ShowChangeSets();
                StartSinceRead(row);
                return;
            }

            FileDiff.Forget();
            if (_files.Pending is not null)
            {
                _files.OpenPending();
            }
            else if (IsDiffOpen)
            {
                if (open is not null && shown.FirstOrDefault(f => f.Path == open.Path) is { } again)
                {
                    _ = OpenDiff(again);
                }
                else
                {
                    CloseDiff();
                }
            }
        }

        UpdateFileComments(row);
        ShowChangeSets();
        OnLoadsChanged();
        StartSinceRead(row);
    }

    // The store's key of a pull request's viewed marks: its repository and id (unique in the organisation).
    private static string ViewedKey(PullRequestSnapshot pr) =>
        pr.RepositoryId.ToString() + "/" + pr.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private void ApplyViewedMarks(IReadOnlyList<Shared.Sync.ViewedFileMark> marks)
    {
        FileTree.SetViewedMarks(marks);
        if (IsDiffOpen && FileDiff.File is { } open)
        {
            FileDiff.Viewed = FileTree.Viewed.StateOf(open);
        }
    }

    // Marks files viewed or not: the tree and the diff's header follow at once, the store is written behind (a failure
    // leaves the mark for this run only: nothing is sent anywhere, so nothing is reported).
    private void SetViewed(IReadOnlyList<ChangedFile> files, bool viewed)
    {
        if (Selected?.Snapshot is not { } pr || files.Count == 0)
        {
            return;
        }

        var (set, cleared) = FileTree.Viewed.Set(files, viewed, _lists.Now);
        FileTree.ViewedChanged();
        if (IsDiffOpen && FileDiff.File is { } open)
        {
            FileDiff.Viewed = FileTree.Viewed.StateOf(open);
        }

        // One write after another, so marking and clearing a file quickly is stored in that order.
        ViewedWrites = WriteViewedAsync(ViewedWrites, _lists.Connection.CacheKey, ViewedKey(pr), set, cleared, _lists.Now);
    }

    /// <summary>The viewed marks' writes so far (for tests: complete once every mark given is stored).</summary>
    internal Task ViewedWrites { get; private set; } = Task.CompletedTask;

    private async Task WriteViewedAsync(Task before, string connection, string pullRequest, IReadOnlyList<Shared.Sync.ViewedFileMark> set, IReadOnlyList<string> cleared, DateTimeOffset now)
    {
        await before;
        try
        {
            if (set.Count > 0)
            {
                await ViewedFiles.SetViewedFilesAsync(connection, pullRequest, set, now);
            }

            if (cleared.Count > 0)
            {
                await ViewedFiles.ClearViewedFilesAsync(connection, pullRequest, cleared);
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException or OperationCanceledException)
        {
            // The store is closing (the app exits) or cannot be written: the mark stays for this run.
        }
    }

    /// <summary>A file's Viewed box: marks it viewed, or not.</summary>
    [RelayCommand]
    public void ToggleFileViewed(FileRow? file) => FileTree.ToggleViewed(file);

    /// <summary>B (and the diff header's button): hides a shown tree, pins one that gave way to side by side, shows a hidden one.</summary>
    public bool ToggleFileTree()
    {
        if (!TreeColumn.CanToggle)
        {
            return false;
        }

        var choice = FileTreeLayout.Toggle(_settings.Current.DiffOptions.FileTree, TreeColumn);
        _settings.Update(s => s with { Diff = s.DiffOptions with { FileTree = choice } });
        UpdateTreeColumn();
        return true;
    }

    /// <summary>The keys go from the diff to the tree beside it, or back; false when there is none beside it.</summary>
    internal bool SwitchFileTreeFocus()
    {
        if (!IsFileTreeBeside)
        {
            return false;
        }

        IsFileTreeFocused = !IsFileTreeFocused;
        FileTreeFocusRequested?.Invoke(this, IsFileTreeFocused);
        return true;
    }

    /// <summary>A drag of the divider between the tree and the diff: saved for every pull request.</summary>
    public void SaveTreeWidth(double width)
    {
        _settings.Update(s => s with { Diff = s.DiffOptions with { FileTreeWidth = Math.Round(width) } });
        UpdateTreeColumn();
    }

    /// <summary>The keyboard focus went into the tree (true) or the diff (false) by a click or Tab: the keys follow it.</summary>
    public void FollowFileTreeFocus(bool tree) => IsFileTreeFocused = tree && IsFileTreeBeside;

    partial void OnPaneWidthChanged(double value) => UpdateTreeColumn();

    partial void OnTreeLimitsChanged(FileTreeLimits value) => UpdateTreeColumn();

    partial void OnTreeColumnChanged(FileTreeColumn value)
    {
        FileDiff.TreeColumn = value;
        CommitDiff?.FileDiff.TreeColumn = value;
        if (!value.Shown && IsFileTreeFocused)
        {
            IsFileTreeFocused = false;
        }
    }

    internal void UpdateTreeColumn()
    {
        var options = _settings.Current.DiffOptions;
        TreeColumn = FileTreeLayout.Compute(PaneWidth, options.FileTreeWidth, options.FileTree, options.Mode == DiffMode.SideBySide, TreeLimits);
    }

    // The tree's actions (keys, palette, --action); null for a name that is not one of them.
    private bool? StartFileTreeAction(string name)
    {
        if (name.StartsWith(PullRequestActions.HideViewedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var value = name[PullRequestActions.HideViewedPrefix.Length..].ToLowerInvariant();
            if (value is not ("on" or "off"))
            {
                return false;
            }

            FileTree.HideViewed = value == "on";
            return true;
        }

        if (PullRequestActions.FileTreeActions.FirstOrDefault(a => a.Is(name)) is not { } action || !HasSelection)
        {
            return null;
        }

        if (action == PullRequestActions.ToggleViewed)
        {
            // The open diff's file, unless the tree beside it has the keys; on the Files tab, the cursor's row.
            if (IsDiffOpen && !(IsFileTreeFocused && TreeColumn.Shown))
            {
                if (FileDiff.File is not { } open)
                {
                    return false;
                }

                SetViewed([open], !FileTree.Viewed.IsViewed(open));
                return true;
            }

            return (IsDiffOpen || IsFilesTab) && FileTree.ToggleViewedAtCursor();
        }

        if (action == PullRequestActions.NextUnviewedFile)
        {
            if (FileTree.NextNotViewed(IsDiffOpen ? FileDiff.File?.Path : (FileTree.Current as FileRow)?.Path) is not { } next)
            {
                return false;
            }

            if (!IsDiffOpen && !IsFilesTab)
            {
                ShowTab(PullRequestTab.Files);
            }

            _ = OpenDiff(next);
            return true;
        }

        return null;
    }

    /// <summary>The threads show: the files' counts, what changed since my review and the tabs' counts follow.</summary>
    internal void ThreadsShown(PullRequestRowViewModel? row)
    {
        UpdateFileComments(row);
        ShowChangeSets();
        OnLoadsChanged();
    }

    private void UpdateFileComments(PullRequestRowViewModel? row)
    {
        var counts = (row?.Threads ?? [])
            .Where(t => t.IsUnresolved && t.FilePath is not null)
            .GroupBy(t => t.FilePath!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        FileTree.SetUnresolved(counts);
    }

    // The row whose work items the cursor walks: the same row again (a reload) keeps the cursor on its item.
    private PullRequestRowViewModel? _cursorRow;

    private void ShowWorkItems(PullRequestRowViewModel? row)
    {
        if (!ReferenceEquals(row, Selected))
        {
            return;
        }

        var same = ReferenceEquals(row, _cursorRow);
        _cursorRow = row;
        LinkedWorkItems = row?.WorkItems ?? [];
        if (!same)
        {
            Checks.ClearOpenError();
        }

        Checks.Show(same);
        OnLoadsChanged();
    }

    // A link of the Overview opened (Enter, a click): a check's run beside (its first failed job when it failed), a check's
    // page in the browser, a work item beside.
    private Task OpenOverviewLinkAsync(object link) => link switch
    {
        CheckLink check => Checks.OpenAsync(check),
        LinkedWorkItem item => OpenWorkItemAsync(item),
        _ => Task.CompletedTask,
    };

    private Task OpenOverviewLinkInBrowserAsync(object link) => link switch
    {
        CheckLink check => Checks.OpenInBrowserAsync(check),
        LinkedWorkItem item => OpenWorkItemInBrowserAsync(item),
        _ => Task.CompletedTask,
    };

    private void OnLoadsChanged()
    {
        OnPropertyChanged(nameof(IsLoadingDetails));
        OnPropertyChanged(nameof(DetailsError));
        Top.RefreshRead();
        OnPropertyChanged(nameof(ShowNoChecksText));
        OnPropertyChanged(nameof(CommentsTab));
        OnPropertyChanged(nameof(FilesTabCount));
        OnPropertyChanged(nameof(CommitsCount));
        OnPropertyChanged(nameof(WorkItemsCount));
        Comments.LoadsChanged();
        OnPropertyChanged(nameof(NoCommitsText));
        OnPropertyChanged(nameof(NoWorkItemsText));
        OnPropertyChanged(nameof(FilesSummaryText));
        OnPropertyChanged(nameof(FilesMoreText));
        OnPropertyChanged(nameof(NoFilesText));
        OnPropertyChanged(nameof(IsShowingSinceReview));
        OnPropertyChanged(nameof(MergedSinceText));
        ShowChangeSets();
    }

    private BoundAction AddVote(PullRequestVote vote) =>
        _bound.Add(PullRequestActions.ForVote(vote), pr => VotePullRequest.Check(pr, vote), async pr =>
        {
            var refresh = RefreshOf(Selected!);
            return await _actions.UserIdAsync(_lists.Connection) is { } me && await FreshPolicies.ForVoteAsync(_lists.Connection, pr, vote, () => Selection.IsShown ? Selected?.Id : null) is { } read
                ? Comments.Drafts.Naming(VotePullRequest.Create(_lists.Connection, read.PullRequest, me, vote, read.Count, refresh), vote == PullRequestVote.Approve ? "Approving" : "Your vote")
                : null;
        });

    // Refreshes the list the row was in when the action started.
    internal Action RefreshOf(PullRequestRowViewModel row) => () =>
    {
        // A write of mine before the review was taken: what is known from before it, so it does not count.
        if (Selected is { Threads: { } threads } selected && selected.Id == row.Id)
        {
            TakeReview(selected, threads);
        }

        _lists.RefreshFor(row);
    };

    // The flag as Azure DevOps took it, on the row the action started from and on the selected row when it is the same
    // pull request as another row (a refresh in between moved it to another group and re-created its row).
    private void MarkFlagged(PullRequestRowViewModel row, bool flagged, Guid me)
    {
        row.MarkFlagged(flagged, me, _lists.Now);
        if (Selected is { } selected && selected.Id == row.Id && !ReferenceEquals(selected, row))
        {
            selected.MarkFlagged(flagged, me, _lists.Now);
        }
    }

    // Azure DevOps reactivated it: the row the action started from, and the selected one when it is the same pull request,
    // show it active until the lists read again say what it is.
    private void MarkReactivated(PullRequestRowViewModel row)
    {
        row.MarkReactivated(_lists.Now);
        if (Selected is { } selected && selected.Id == row.Id && !ReferenceEquals(selected, row))
        {
            selected.MarkReactivated(_lists.Now);
        }
    }

    // A refresh replaces the selected row's snapshot: re-check what applies.
    private void OnSelectedRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PullRequestRowViewModel.Checks))
        {
            // The checks shown again (a refresh, the details loaded): their links too, the cursor kept on the same check.
            Checks.Show(keep: true);
            Top.Refresh();
            if (Selected is { NeedsDetails: false, Snapshot: { } pr } selected && MakeCheckOptional.NeedsCompletionRead(pr) && !_description.IsLoading)
            {
                StartPrFields(selected, pr);
            }
        }

        if (e.PropertyName == nameof(PullRequestRowViewModel.FetchedAt))
        {
            Top.RefreshRead();
        }

        // Somebody changed it: the list has only its beginning, so the rest is read.
        if (e.PropertyName == nameof(PullRequestRowViewModel.FullDescription) && !IsLoadingDetails
            && Selected is { FullDescription: null, NeedsDetails: false, Snapshot.MayBeTruncated: true } changed)
        {
            StartLoads(changed);
        }

        if (e.PropertyName == nameof(PullRequestRowViewModel.Tags))
        {
            ShowTags();
        }

        if (e.PropertyName == nameof(PullRequestRowViewModel.Snapshot))
        {
            Refresh();
            RereadCheckoutsIfBranchMoved();
            OnPropertyChanged(nameof(ShowNoChecksText));
            // A refresh replaced the details loaded for it: load them again (once per refresh), unless a load runs.
            if (!IsLoadingDetails && Selected is { NeedsDetails: true } row)
            {
                StartLoads(row);
            }
        }
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(AutoCompleteUnavailableReason));
        OnPropertyChanged(nameof(IsAutoCompleteSet));
        OnPropertyChanged(nameof(IsReadOnly));
        OnPropertyChanged(nameof(IsFlaggedByMe));
        OnPropertyChanged(nameof(IsDraft));
        OnPropertyChanged(nameof(IsAbandoned));
        OnPropertyChanged(nameof(ShowMarkAsDraft));
        ShowTags();
        _bound.Refresh();
        Comments.RefreshActions();
        Top.Refresh();
    }
}
