using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>A state the selected work item can move to, as a button in the detail pane.</summary>
/// <param name="Name">The state.</param>
/// <param name="Colour">Its colour from Azure DevOps; null when it gave none.</param>
/// <param name="Status">Its category's status colour, shown when there is no <paramref name="Colour"/>.</param>
/// <param name="IsNext">Whether it is the next state in the workflow (what T moves to).</param>
/// <param name="Command">Starts the change (through the confirm dialog).</param>
public sealed record WorkItemStateOption(string Name, HexColour? Colour, StatusKind Status, bool IsNext, IAsyncRelayCommand Command)
{
    /// <summary>The key hint: T on the next state, none on the others.</summary>
    public string? Shortcut => IsNext ? WorkItemActions.NextState.Shortcut : null;

    /// <summary>The button's tooltip.</summary>
    public string ToolTip => $"Move to {Name}";
}

/// <summary>
/// The selected work item and what can be done with it: part of the slice's public contract (the home page shows
/// <see cref="WorkItemDetailView"/>). Every write goes through the app's <see cref="ActionPipeline"/>; an action that
/// does not apply is disabled with its reason.
/// </summary>
public sealed partial class WorkItemDetailViewModel : ObservableObject, IPaneRefresh, IDisposable
{
    private readonly IWorkItemDetailHost _lists;
    private readonly ActionPipeline _actions;
    private readonly IUrlLauncher _launcher;
    private readonly ITextClipboard _clipboard;
    private readonly BoundActions<WorkItemSnapshot> _bound;
    private readonly WorkItemMentions _mentions = new();
    private readonly Func<IReadOnlyList<WorkItemRowViewModel>> _rows;

    public WorkItemDetailViewModel(
        IWorkItemDetailHost lists,
        ActionPipeline actions,
        IUrlLauncher launcher,
        ITextClipboard clipboard,
        Func<IReadOnlyList<WorkItemRowViewModel>> rows)
    {
        _lists = lists ?? throw new ArgumentNullException(nameof(lists));
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        Selection = new RowSelection<WorkItemRowViewModel>(rows ?? throw new ArgumentNullException(nameof(rows)), row => row.Id);
        Selection.SelectionChanged += OnSelectionChanged;
        Selection.SelectedRowChanged += OnSelectedRowChanged;

        // StartAction (palette, keys, --action) reads them; a state: action goes to StateOptions instead.
        _bound = new BoundActions<WorkItemSnapshot>(actions, () => Selected?.Snapshot, Selection.Claim, () => _lists.Connection);
        NextStateAction = _bound.Add(
            WorkItemActions.NextState,
            item => OwnProject(item, () => ChangeWorkItemState.Check(item, Selected!.States, NextState?.Name)),
            item => ChangeWorkItemState.Create(_lists.Connection, item, Selected!.States, NextState!, _lists.RefreshNow, WorkItemActions.NextState.Name));
        AssignToMeAction = _bound.Add(WorkItemActions.AssignToMe, item => OwnProject(item, () => AssignWorkItemToMe.Check(item)), AssignToMeAsync);

        // Move to sprint opens the picker of targets; the move itself starts from the picker (MoveToAsync), direct or
        // asked first as the story's children decide. Opening the picker sends nothing, so its create gives no request.
        MoveToSprintAction = _bound.Add(
            WorkItemActions.MoveToSprint,
            item => OwnProject(item, () => MoveWorkItemToSprint.Check(item, Backlog, MoveTargets)),
            item => Task.FromResult<ActionRequest?>(OpenMovePicker(item)));
        Editing = new WorkItemEditing(this, lists, actions, launcher);
        CommentEditing = new WorkItemCommentEditing(this, lists, actions, _mentions);
        EditAction = _bound.Add(WorkItemActions.Edit, item => OwnProject(item, Editing.Check), _ => Editing.RunAsync(Selected!));
        _rows = rows;
        TagEditing = new TagEditor(actions, () => _lists.Connection);
        _bound.Add(WorkItemActions.Tags, item => OwnProject(item, () => ActionAvailability.Available), _ =>
        {
            TagEditing.Open();
            return Task.FromResult<ActionRequest?>(null);
        });
        OpenAction = _bound.Add(WorkItemActions.Open, null, item => OpenWorkItemInBrowser.Create(_lists.Connection, item, _launcher));
        CopyIdAction = _bound.Add(WorkItemActions.CopyId, null, item => CopyWorkItem.Id(item, _clipboard));
        CopyLinkAction = _bound.Add(WorkItemActions.CopyLink, null, item => CopyWorkItem.Link(_lists.Connection, item, _clipboard));
        NewCommentAction = _bound.Add(
            WorkItemActions.NewComment,
            item => OwnProject(item, () => AddWorkItemComment.Check(item)),
            item => AddWorkItemComment.Create(_lists.Connection, item, ReloadDiscussionOf(Selected!), _mentions.PeopleOnly, WorkItemSuggestions.For(Selected, _lists.Connection, Services, _actions.Log)));
        Links = new LinkCursor(OpenLinkAsync, OpenLinkInBrowserAsync);
        Links.PropertyChanged += OnLinksChanged;
        OpenLinkCommand = new AsyncRelayCommand<Uri?>(OpenTextLinkAsync);
        OpenLinkInBrowserCommand = new AsyncRelayCommand<Uri?>(OpenTextLinkInBrowserAsync);
        OpenMentionCommand = new AsyncRelayCommand<MarkdownMention?>(OpenMentionAsync);
        OpenMentionInBrowserCommand = new AsyncRelayCommand<MarkdownMention?>(OpenMentionInBrowserAsync);
        Rendering = new WorkItemTextRendering(null, OpenLinkCommand, OpenLinkInBrowserCommand, _mentions, OpenMentionCommand, OpenMentionInBrowserCommand);
        Environments = new WorkItemEnvironmentsPane(
            () => _lists.Connection,
            () => Services,
            () => Selected,
            () => ShowLinks(keep: true),
            OpenChangeInBrowserAsync);
        Top = new WorkItemPaneTop(this, _lists);
        foreach (var load in AllLoads)
        {
            load.PropertyChanged += OnLoadChanged;
        }
    }

    /// <summary>
    /// What the pane reads for the selected item besides its row (texts, children, discussion) and how it shows them; null
    /// (a pane built alone, as some tests do): it reads nothing and shows the row's description as plain text.
    /// </summary>
    public WorkItemPaneServices? Services
    {
        get;
        init
        {
            field = value;
            Rendering = Rendering with { Images = value?.Images };
        }
    }

    /// <summary>The header, the row of buttons and the facts.</summary>
    public WorkItemPaneTop Top { get; }

    /// <summary>How the pane's Markdown views get their images, links and mentions (one object for every text and comment).</summary>
    public WorkItemTextRendering Rendering { get; private set; }

    /// <summary>The selected item's texts, kinds and formats: its description, then acceptance criteria and the others.</summary>
    [ObservableProperty]
    public partial WorkItemText Description { get; private set; } = WorkItemText.Empty;

    /// <summary>The other text fields that have text (acceptance criteria, repro steps, system info).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<WorkItemTextField> TextSections { get; private set; } = [];

    /// <summary>Whether the description is the one read for the pane (formatted), rather than the row's plain text.</summary>
    [ObservableProperty]
    public partial bool HasDetails { get; private set; }

    /// <summary>The selected item's texts and links (one <c>workitemsbatch</c>).</summary>
    public SelectionLoad Details { get; } = new();

    /// <summary>The selected item's children no running list holds (one <c>workitemsbatch</c>).</summary>
    public SelectionLoad Children { get; } = new();

    /// <summary>The selected item's comments (one Comments - Get Comments call).</summary>
    public SelectionLoad Discussion { get; } = new();

    /// <summary>The work items its texts mention that nothing else holds (one <c>workitemsbatch</c>).</summary>
    public SelectionLoad MentionedWorkItems { get; } = new();

    /// <summary>The people its texts mention that nothing else names (one Identities - Read Identities call).</summary>
    public SelectionLoad MentionedPeople { get; } = new();

    /// <summary>Its linked pull requests (one Get Pull Request By Id each, <see cref="LoadWorkItemPullRequests"/>).</summary>
    public SelectionLoad PullRequestReads { get; } = new();

    private SelectionLoad[] AllLoads => [Details, Children, Discussion, MentionedWorkItems, MentionedPeople, PullRequestReads, Top.Settings];

    // The selected row's pull requests while their read is on its way (rows fill in as each answer comes), else null.
    private (WorkItemRowViewModel Row, List<LinkedPullRequest> List)? _readingPullRequests;

    /// <summary>The Pull requests section's rows, as links on the pane's cursor (after the children).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CursorItem> PullRequestLinks { get; private set; } = [];

    /// <summary>How many pull requests the item links (the section's count), or empty without any.</summary>
    [ObservableProperty]
    public partial string PullRequestsCount { get; private set; } = string.Empty;

    /// <summary>Whether the section shows: the item's links were read and it links a pull request.</summary>
    [ObservableProperty]
    public partial bool HasPullRequests { get; private set; }

    /// <summary>Whether the item's links were read and it links no pull request ("No pull requests linked.").</summary>
    [ObservableProperty]
    public partial bool HasNoPullRequests { get; private set; }

    /// <summary>The children, as links on the pane's cursor (after the parent).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CursorItem> ChildLinks { get; private set; } = [];

    /// <summary>The parent, as a link on the pane's cursor (none, or one).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CursorItem> ParentLinks { get; private set; } = [];

    /// <summary>
    /// The Environments section's changes: not on the cursor (each pull request is, once, in the Pull requests section);
    /// a click opens it as its Pull requests row would (<see cref="OpenChangeAsync"/>).
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<CursorItem> ChangeLinks { get; private set; } = [];

    /// <summary>How many children the item has, and how many are done (<see cref="WorkItemChild.CountText"/>).</summary>
    [ObservableProperty]
    public partial string ChildrenCount { get; private set; } = string.Empty;

    /// <summary>Whether the item's links were read and it has no child.</summary>
    [ObservableProperty]
    public partial bool HasNoChildren { get; private set; }

    /// <summary>The comments shown, newest first.</summary>
    public ObservableCollection<WorkItemCommentRow> Comments { get; } = [];

    /// <summary>The Discussion tab's count: the number of comments (<c>12</c>), empty before they are read or with none.</summary>
    [ObservableProperty]
    public partial string DiscussionCount { get; private set; } = string.Empty;

    /// <summary>The tab's count in words, for its tooltip.</summary>
    [ObservableProperty]
    public partial string? DiscussionCountDescription { get; private set; }

    /// <summary>Whether the comments were read and there are none.</summary>
    [ObservableProperty]
    public partial bool HasNoComments { get; private set; }

    /// <summary>The line after the comments shown when there are more: <c>8 older comments: open the work item in the browser.</c></summary>
    [ObservableProperty]
    public partial string? MoreComments { get; private set; }

    /// <summary>The tab shown (1 and 2, <c>tab:overview</c>, <c>tab:discussion</c>); kept across selections.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverviewTab), nameof(IsDiscussionTab))]
    public partial WorkItemTab SelectedTab { get; set; }

    public bool IsOverviewTab => SelectedTab == WorkItemTab.Overview;

    public bool IsDiscussionTab => SelectedTab == WorkItemTab.Discussion;

    /// <summary>Shift+E: the title, state, assignee, parent, tags and texts in one form.</summary>
    public BoundAction EditAction { get; }

    /// <summary>Opening the Edit form, and what is said while it is read.</summary>
    public WorkItemEditing Editing { get; }

    /// <summary>N: a new comment (shows the Discussion tab, then the dialog).</summary>
    public BoundAction NewCommentAction { get; }

    /// <summary>Edit of the person's own comments.</summary>
    public WorkItemCommentEditing CommentEditing { get; }

    /// <summary>
    /// A link in a text clicked (<see cref="Shared.Design.Controls.MarkdownView"/> passes its <see cref="Uri"/>): a work item or
    /// pull request page of the connected organisation and project opens beside, any other http(s) address in the browser.
    /// </summary>
    public IAsyncRelayCommand<Uri?> OpenLinkCommand { get; }

    /// <summary>A Ctrl+click on a link in the texts: its address in the browser (only an absolute http(s) one).</summary>
    public IAsyncRelayCommand<Uri?> OpenLinkInBrowserCommand { get; }

    /// <summary>A mention's chip clicked: opens the work item beside (in the browser without an opener).</summary>
    public IAsyncRelayCommand<MarkdownMention?> OpenMentionCommand { get; }

    /// <summary>A mention's chip Ctrl+clicked: opens the work item in the browser.</summary>
    public IAsyncRelayCommand<MarkdownMention?> OpenMentionInBrowserCommand { get; }

    /// <summary>The mentions the pane's texts can show (tests read it).</summary>
    public IMarkdownMentions Mentions => _mentions;

    /// <summary>Shows a tab: 1 Overview, 2 Discussion.</summary>
    [RelayCommand]
    public void SelectTab(string? name)
    {
        if (name is not null && WorkItemTabs.Parse(name) is { } tab)
        {
            SelectedTab = tab;
        }
    }

    /// <summary>Completes when every load started for the selection has ended (screenshots and tests wait for it).</summary>
    public async Task WhenIdleAsync()
    {
        for (var i = 0; i < 4; i++)
        {
            await Task.WhenAll(AllLoads.Select(l => l.Loaded).Append(Environments.WhenIdleAsync()).Append(Task.WhenAny(Moving, _moveAsked.Task)).Append(Editing.Prepared));
        }
    }

    /// <summary>
    /// The Environments section: which environment has the selected item, worked out live for it only;
    /// shown on the Overview tab after the child items.
    /// </summary>
    public WorkItemEnvironmentsPane Environments { get; }

    /// <summary>
    /// Whether the page that shows the pane is shown (home, the Sprints page; a side pane tab sets it once): the
    /// Environments section holds its leases only while it is.
    /// </summary>
    public bool IsPageVisible
    {
        get => Environments.IsPageVisible;
        set => Environments.IsPageVisible = value;
    }

    /// <summary>
    /// The pane's links, walked by j/k and opened by Enter (beside) or Shift+Enter (the browser), in reading order: the
    /// parent, the children, then the Environments section's pull requests and commits (read from the relations the details
    /// read already brings).
    /// </summary>
    public LinkCursor Links { get; }

    /// <summary>The selection, moved by j/k and kept when the lists change.</summary>
    public RowSelection<WorkItemRowViewModel> Selection { get; }

    /// <summary>The selected row; every group's list binds its selection here.</summary>
    public WorkItemRowViewModel? Selected
    {
        get => Selection.Selected;
        set => Selection.Selected = value;
    }

    public bool HasSelection => Selection.HasSelection;

    /// <summary>The states the selected item can move to, in workflow order, its own left out.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<WorkItemStateOption> StateOptions { get; private set; } = [];

    /// <summary>Why the state cannot change (states not loaded), or null.</summary>
    public string? StateUnavailableReason => Selected?.Snapshot is { } item && StateOptions.Count == 0 && OtherProjectNote is null
        ? ChangeWorkItemState.Check(item, Selected.States, null).Reason
        : null;

    /// <summary>T: moves to the next state in the workflow; off at the end of it, or while the states are not loaded.</summary>
    public BoundAction NextStateAction { get; }

    /// <summary>The work item's tags: chips, "+ Tag" and the picker.</summary>
    public TagEditor TagEditing { get; }

    /// <summary>S: the picker of sprints (and the backlog) to move the selected story to; off with its reason for a task, an epic.</summary>
    public BoundAction MoveToSprintAction { get; }

    /// <summary>The team's backlog settings, once the Sprints page read them; null before.</summary>
    public TeamBacklog? Backlog => TeamBacklog.Known(_lists.Connection);

    /// <summary>
    /// Where the selected item can move: the team's current and coming sprints, then the backlog, its own place left out
    /// (what the picker lists).
    /// </summary>
    public IReadOnlyList<MoveTarget> MoveTargets =>
        MoveWorkItemToSprint.Targets(Backlog, _lists.TeamSprints, SprintPhaseToday, Rhythm, Selected?.Snapshot);

    /// <summary>The palette's "Move to &lt;next sprint&gt;" target, or null.</summary>
    public MoveTarget? NextSprintTarget => Selected?.Snapshot is { } item && MoveToSprintAction.CanRun
        ? MoveWorkItemToSprint.NextSprint(MoveTargets, item, _lists.TeamSprints, SprintPhaseToday, Rhythm)
        : null;

    /// <summary>The palette's "Move to the backlog" target, or null (already there, or Move to sprint does not apply).</summary>
    public MoveTarget? BacklogTarget => MoveToSprintAction.CanRun ? MoveTargets.FirstOrDefault(t => t.IsBacklog) : null;

    /// <summary>The choices the picker showed last (tests read them; the window's palette shows them).</summary>
    public IReadOnlyList<ItemChoice> PickerChoices { get; private set; } = [];

    private Sprints.SprintRhythm Rhythm => Sprints.SprintRhythm.Of(_lists.Connection.Profile);

    private DateOnly SprintPhaseToday => Sprints.SprintPhaseRules.Today(Services?.Time ?? TimeProvider.System);

    /// <summary>Assigns the item to me; off (with its reason) when it is already mine.</summary>
    public BoundAction AssignToMeAction { get; }

    public BoundAction OpenAction { get; }

    /// <summary>Copies the selected row's id (Ctrl+C with no text selected).</summary>
    public BoundAction CopyIdAction { get; }

    /// <summary>Copies the link to the selected row (Ctrl+Shift+C).</summary>
    public BoundAction CopyLinkAction { get; }

    /// <summary>The next state in the workflow, what T moves to; null at the end.</summary>
    public WorkItemState? NextState => Selected?.Snapshot is { } item ? WorkItemRules.NextState(Selected.States, item.State) : null;

    /// <summary>Moves the selection by <paramref name="delta"/> rows across the groups; returns the new row.</summary>
    public WorkItemRowViewModel? MoveSelection(int delta) => Selection.Move(delta);

    internal bool CanStart(string name) => _bound.CanRun(name);

    /// <summary>
    /// Starts the action named <paramref name="name"/> on the selected row: a <see cref="WorkItemActions"/> name
    /// (<c>next-state</c>, <c>assign-to-me</c>, <c>open</c>) or <c>state:&lt;name&gt;</c>. False when the name is unknown
    /// or the action does not apply.
    /// </summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (WorkItemOtherProject.Refuses(name, OtherProjectNote, _actions))
        {
            return false;
        }

        if (name.Equals(SendToClaudeAction, StringComparison.OrdinalIgnoreCase))
        {
            SendToClaude();
            return Services?.Claude?.IsOpen == true;
        }

        if (CommentEditing.StartAction(name) is { } edited)
        {
            return edited;
        }

        if (TagEditing.StartAction(name, query => HasSelection && TagEditing.Open(query)) is { } tagged)
        {
            return tagged;
        }

        if (name.StartsWith(WorkItemTabs.ActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!HasSelection || WorkItemTabs.Parse(name[WorkItemTabs.ActionPrefix.Length..]) is not { } tab)
            {
                return false;
            }

            SelectedTab = tab;
            return true;
        }

        if (WorkItemActions.NewComment.Is(name) && HasSelection)
        {
            // Never write about a discussion the user cannot see: show it first.
            SelectedTab = WorkItemTab.Discussion;
        }

        if (name.StartsWith(MoveWorkItemToSprint.ActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var wanted = name[MoveWorkItemToSprint.ActionPrefix.Length..].Trim();
            if (!MoveToSprintAction.CanRun)
            {
                return false;
            }

            // A name two sprints share is refused, never guessed.
            var (target, refusal) = MoveWorkItemToSprint.Find(MoveTargets, wanted);
            if (target is null)
            {
                _actions.ReportFailure($"Move to sprint: {refusal} Nothing was moved.");
                return false;
            }

            Moving = MoveToAsync(target);
            return true;
        }

        if (name.StartsWith(WorkItemActions.StatePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var state = name[WorkItemActions.StatePrefix.Length..];
            var option = StateOptions.FirstOrDefault(o => string.Equals(o.Name, state, StringComparison.OrdinalIgnoreCase));
            if (option is null)
            {
                return false;
            }

            option.Command.Execute(null);
            return true;
        }

        return _bound.Start(name);
    }

    /// <summary>Why the selected item is read-only here (it is in another project); null for this project's.</summary>
    public string? OtherProjectNote => Selected?.Snapshot is { } item ? WorkItemOtherProject.NoteOf(item, _lists.Connection) : null;

    private ActionAvailability OwnProject(WorkItemSnapshot item, Func<ActionAvailability> check) =>
        WorkItemOtherProject.Check(item, _lists.Connection, check);

    /// <summary>The tags of every item read for the pane so far.</summary>
    internal IEnumerable<string> SeenTags() => _rows().SelectMany(r => r.PaneData?.Tags ?? r.PaneData?.Details?.Tags ?? []);

    private void ShowTags()
    {
        if (Selected is not { Snapshot: { } item } row)
        {
            TagEditing.Show(null);
            return;
        }

        var connection = _lists.Connection;
        var read = row.PaneData?.Tags ?? row.PaneData?.Details?.Tags;
        var target = ChangeWorkItemTags.Target(connection, item, read, SeenTags, _lists.RefreshNow, now =>
        {
            if (row.PaneData is { } data)
            {
                data.Tags = now;
            }

            if (ReferenceEquals(row, Selected))
            {
                ShowTags();
            }
        });
        TagEditing.Show(target, OtherProjectNote ?? (read is null ? "The work item's tags are not read yet." : null));
    }

    public void Dispose()
    {
        TagEditing.Detach();
        Editing.Stop();
        Selection.SelectionChanged -= OnSelectionChanged;
        Selection.SelectedRowChanged -= OnSelectedRowChanged;
        Top.Dispose();
        Links.PropertyChanged -= OnLinksChanged;
        foreach (var load in AllLoads)
        {
            load.PropertyChanged -= OnLoadChanged;
            load.Dispose();
        }

        Environments.Dispose();

        Selection.Dispose();
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        Editing.Stop();
        Refresh();

        // The team's settings are not the item's: their read goes on.
        foreach (var load in AllLoads.Where(l => l != Top.Settings))
        {
            load.Stop();
        }

        Environments.Reset();
        ShowPaneData(Selected, keepCursor: false);
        StartLoads(Selected);
        Environments.Start();
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelection));
    }

    private async Task<ActionRequest?> AssignToMeAsync(WorkItemSnapshot item)
    {
        if (await _actions.SignedInUserAsync(_lists.Connection) is not { } user)
        {
            return null;
        }

        var me = user.UniqueName;
        if (string.IsNullOrWhiteSpace(me))
        {
            _actions.ReportFailure("Azure DevOps did not say which account you are signed in with, so nothing was sent.");
            return null;
        }

        return AssignWorkItemToMe.Create(_lists.Connection, item, me, _lists.RefreshNow);
    }

    // The picker: the window's palette listing only the targets; without one (a pane built alone) the choices are kept for
    // the caller (tests).
    private ActionRequest? OpenMovePicker(WorkItemSnapshot item)
    {
        var choices = MoveTargets.Select(t => new ItemChoice(t.Display, t.Detail, () => Moving = MoveToAsync(t))).ToList();
        PickerChoices = choices;
        _lists.Opener?.ShowChoices($"Move {item.Name} to…", choices);
        return null;
    }

    /// <summary>Starts a move to <paramref name="target"/> (the palette's entries): <see cref="MoveToAsync"/>, kept as <see cref="Moving"/>.</summary>
    public void StartMove(MoveTarget target) => Moving = MoveToAsync(target);

    /// <summary>
    /// The last move started, until its children are read and the action is handed to the pipeline (its outcome is the
    /// pipeline's <c>LastRun</c>); for <see cref="WhenIdleAsync"/>. Done when none runs.
    /// </summary>
    public Task Moving { get; private set; } = Task.CompletedTask;

    // Done once the move asks about the plan: being idle never waits for the user's answer.
    private TaskCompletionSource _moveAsked = new();

    /// <summary>
    /// Moves the selected story to <paramref name="target"/>: what it depends on is read fresh, on every
    /// surface, never taken from a list (<see cref="MoveWorkItemToSprint.ReadAsync"/>), and the move is direct when no
    /// child follows, else the dialog that lists them. A failed read sends nothing and says so.
    /// </summary>
    public async Task MoveToAsync(MoveTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var asked = _moveAsked = new TaskCompletionSource();
        // The item chosen for: j/k during the wait below must not move another.
        var chosen = Selected?.Snapshot;
        await _lists.BeforeMoveAsync();
        if (chosen is not { } item || Backlog is not { } backlog
            || !MoveWorkItemToSprint.Check(item, backlog, MoveWorkItemToSprint.Targets(backlog, _lists.TeamSprints, SprintPhaseToday, Rhythm, item)).CanRun)
        {
            return;
        }

        // A story the plan holds: which of the two counts is the user's to say.
        if (Services?.Drafts?.FirstOrDefault(d => d.PlannedFor(item.Id) is not null) is { } draft)
        {
            var answer = _actions.RunAsync(ActionRequest.ForQuestion(
                $"{item.Name} is in your plan. Which counts?",
                $"Your plan has it {draft.PlannedFor(item.Id)}, not sent yet. Move it to {target.Words} now instead and it leaves your plan; or keep the plan and nothing is moved. Nothing of your plan has been sent.",
                item.Title,
                "Move now instead") with
            {
                CancelText = "Keep the plan",
                Connection = _lists.Connection,
            });
            asked.TrySetResult();
            var outcome = await answer;
            if (outcome != ActionOutcome.Sent)
            {
                return;
            }
        }

        var connection = _lists.Connection;
        IReadOnlyList<Sprints.Sprint> sprints;
        ChildSplit split;
        try
        {
            (backlog, sprints, split) = await MoveWorkItemToSprint.ReadAsync(connection, item, target, Services?.Store, Services?.Time ?? TimeProvider.System);
        }
        catch (ActionFailedException ex)
        {
            _actions.ReportFailure(ex.Message);
            _lists.RefreshNow();
            return;
        }

        // Handed to the pipeline, not awaited: a confirmed move waits for the user, and Moving says only that the read is done.
        _ = _actions.RunAsync(MoveWorkItemToSprint.Create(
            connection,
            item,
            split,
            path => MoveWorkItemToSprint.PlaceOf(path, backlog, sprints),
            target,
            _lists.RefreshNow,
            moved =>
            {
                _lists.Moved(moved);
                if (moved.Any(m => m.Id == item.Id))
                {
                    foreach (var planned in Services?.Drafts ?? [])
                    {
                        planned.Remove(item.Id);
                    }
                }
            }).On(connection));
    }

    private async Task ChangeStateAsync(WorkItemState target)
    {
        if (Selected?.Snapshot is { } item && ChangeWorkItemState.Check(item, Selected.States, target.Name).CanRun)
        {
            await _actions.RunAsync(ChangeWorkItemState.Create(_lists.Connection, item, Selected.States, target, _lists.RefreshNow, WorkItemActions.MoveToState).On(_lists.Connection));
        }
    }

    // A refresh replaces the selected row's snapshot (or its type's states): re-check what applies.
    private void OnSelectedRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkItemRowViewModel.Snapshot) or nameof(WorkItemRowViewModel.States))
        {
            Refresh();
            if (e.PropertyName == nameof(WorkItemRowViewModel.Snapshot) && Selected is { } row
                && row.PaneData is { } data && row.Snapshot is { } item && data.Rev != item.Rev)
            {
                // Another revision: what the pane showed stays until the new read replaces it.
                StartLoads(row);
            }
        }
        else if (e.PropertyName is nameof(WorkItemRowViewModel.ParentLabel) or nameof(WorkItemRowViewModel.ParentTitle)
            or nameof(WorkItemRowViewModel.ParentTypeColour))
        {
            ShowLinks(keep: true);
        }
    }

    /// <summary>
    /// Works out again what the actions on the selection allow, after something they read changed outside the row (the
    /// team's backlog settings or the team's sprints, which Move to sprint reads).
    /// </summary>
    public void ActionsChanged() => Refresh();

    /// <summary>Lists the selected item's links again (its data was read again), keeping the cursor where it was.</summary>
    public void RefreshLinks() => ShowLinks(keep: true);

    /// <summary>
    /// F5 (<see cref="IPaneRefresh"/>), once the lists and the tab's read it asked for are in: reads the selected item's
    /// texts and relations again, then its child items, its discussion, and the Environments section's pull requests and
    /// commits (the deploy targets and tags it compares them with poll by themselves). What the pane shows, the cursor and
    /// the tab stay until the answers replace them. A read started since F5 (for a new revision the list or the tab's read
    /// brought, or a new selection) is not started again; one started before and still running is started again.
    /// </summary>
    public bool RefreshInPane(long since)
    {
        TagEditing.Reread();
        Top.ReadSettingsAgain();
        if (Services is null || Selected is not { Snapshot: not null, PaneData: { } data } row)
        {
            return false;
        }

        if (!Details.StartedSince(since))
        {
            // The Environments section reads the item's pull requests and commits again once the details are in; a read of
            // it still running would write back what it read before.
            Environments.Load.Stop();
            PullRequestReads.Stop();
            _readingPullRequests = null;
            data.ForgetPullRequests();
            ShowLinks(keep: true);
            StartDetails(row, data, data);
        }

        if (!Discussion.StartedSince(since))
        {
            StartDiscussion(row, data, null);
        }

        return true;
    }

    private void ShowLinks(bool keep)
    {
        var links = new List<object>();
        if (Selected is { Snapshot.ParentId: { } parentId } row)
        {
            links.Add(new ItemLink(
                WorkItemItemTab.RefOf(parentId, LinkedWorkItem.ProjectOf(row.ParentSnapshot, _lists.Connection).ItemProject),
                row.ParentIconKey ?? KindIcons.WorkItem,
                row.ParentTypeColour,
                row.ParentLabel,
                row.ParentTitle,
                "parent",
                () => _actions.RunAsync(OpenWorkItemInBrowser.Create(_lists.Connection, row.ParentSnapshot, parentId, row.ParentLabel, _launcher))));
        }

        var children = Selected?.PaneData?.Children;
        links.AddRange(children ?? []);
        var pullRequests = PullRequestsOf(Selected);
        if (pullRequests is not null)
        {
            var connection = _lists.Connection;
            var shows = WorkItemPullRequestsRule.ShowsRepository(pullRequests, connection.Profile.Versioning?.Repository);
            links.AddRange(pullRequests.Select(p => new WorkItemPullRequestRow(p, shows(p), connection, () => OpenPullRequestInBrowserAsync(p))));
        }

        Links.Reset(links, keep, (a, b) => RefOfLink(a) is { } x && x == RefOfLink(b));
        ShowLinkLists();
        PullRequestsCount = pullRequests is { Count: > 0 } ? pullRequests.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
        HasPullRequests = pullRequests is { Count: > 0 };
        HasNoPullRequests = Selected?.PaneData?.Details is { } read && LoadWorkItemPullRequests.LinksOf(read.GitLinks ?? WorkItemGitLinks.None).Count == 0;
        ChildrenCount = Selected?.PaneData is { Details: { } linked } known ? WorkItemChild.CountText(linked.ChildIds, children, known.AreChildrenRead) : string.Empty;
        HasNoChildren = Selected?.PaneData?.Details is { ChildIds.Count: 0 };
        Top.Refresh();
    }

    private ItemRef? RefOfLink(object link) => link switch
    {
        ItemLink item => item.Ref,
        WorkItemChild child => child.RefIn(_lists.Connection),
        // One in another project has no tab: its key names the project, so two with the same id stay apart.
        WorkItemPullRequestRow pullRequest => pullRequest.Ref
            ?? new ItemRef("pullrequest-elsewhere", $"{pullRequest.PullRequest.Artifact.ProjectId:D}/{pullRequest.PullRequest.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)}"),
        _ => null,
    };

    // The selected row's pull requests: read, or being read (each row as it stands, only while the read runs: a stopped
    // read never leaves "Reading…" behind), or what was read last (before F5 or another revision), or null before its
    // links are known.
    private IReadOnlyList<LinkedPullRequest>? PullRequestsOf(WorkItemRowViewModel? row) =>
        row?.PaneData?.PullRequests
        ?? (PullRequestReads.IsLoading && _readingPullRequests is { } reading && ReferenceEquals(reading.Row, row) ? reading.List : null)
        ?? row?.PaneData?.LastPullRequests;

    /// <summary>
    /// A change of the Environments section clicked: its pull request as its row in the Pull requests section opens it (the
    /// cursor goes there), else (not listed there) beside or in the browser.
    /// </summary>
    public Task OpenChangeAsync(EnvironmentChangeRow change, bool inBrowser)
    {
        ArgumentNullException.ThrowIfNull(change);
        var item = Links.Items.FirstOrDefault(i => i.Value is WorkItemPullRequestRow row && row.PullRequest.Artifact == change.Change.Artifact);
        return item is not null ? (inBrowser ? Links.OpenInBrowserAsync(item) : Links.OpenAsync(item))
            : inBrowser || change.Ref is not { } pullRequest ? change.OpenInBrowserAsync()
            : ItemLinks.OpenAsync(_lists.Opener, pullRequest, change.OpenInBrowserAsync);
    }

    private void OnLinksChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LinkCursor.Items))
        {
            ShowLinkLists();
        }
    }

    private void ShowLinkLists()
    {
        ParentLinks = [.. Links.Items.Where(i => i.Value is ItemLink)];
        ChildLinks = [.. Links.Items.Where(i => i.Value is WorkItemChild)];
        PullRequestLinks = [.. Links.Items.Where(i => i.Value is WorkItemPullRequestRow)];
        ChangeLinks = [.. Environments.Rows.Select(r => new CursorItem(r))];
    }

    private Task OpenLinkAsync(object value) => value switch
    {
        ItemLink link => ItemLinks.OpenAsync(_lists.Opener, link.Ref, link.OpenInBrowser),
        WorkItemChild child => ItemLinks.OpenAsync(_lists.Opener, child.RefIn(_lists.Connection), () => OpenLinkInBrowserAsync(child)),
        WorkItemPullRequestRow { Ref: { } pullRequest } row => ItemLinks.OpenAsync(_lists.Opener, pullRequest, row.OpenInBrowserAsync),
        WorkItemPullRequestRow row => row.OpenInBrowserAsync(),
        _ => Task.CompletedTask,
    };

    private Task OpenLinkInBrowserAsync(object value) => value switch
    {
        ItemLink link => link.OpenInBrowser(),
        WorkItemChild child => _actions.RunAsync(OpenWorkItemInBrowser.Create(_lists.Connection, child.Item.Snapshot, _launcher)),
        WorkItemPullRequestRow row => row.OpenInBrowserAsync(),
        _ => Task.CompletedTask,
    };

    // A pull request of the Pull requests section in the browser: its page, named by the repository its read gave.
    private Task OpenPullRequestInBrowserAsync(LinkedPullRequest pullRequest) =>
        OpenChangeInBrowserAsync(new WorkItemChange(pullRequest.Artifact, ChangeStatus.Open, Repository: pullRequest.Repository));

    // A change of the Environments section in the browser: a pull request's page, or a commit's.
    private async Task OpenChangeInBrowserAsync(WorkItemChange change) =>
        await
        _actions.RunAsync(ActionRequest.OpenInBrowser(
            change.Label,
            change.IsPullRequest ? "the pull request's" : "the commit's",
            WorkItemEnvironmentsRule.WebUrl(_lists.Connection, change),
            _launcher.OpenAsync));

    // A click on a link in the texts (MarkdownView passes the Uri): a page of a work item or pull request of the connected
    // organisation and a project the app works with opens that item beside (WorkItemTextLinks); any other http(s) address the browser.
    private Task OpenTextLinkAsync(Uri? uri) =>
        WorkItemTextLinks.OpenAsync(_lists.Connection, _lists.Opener, uri, () => OpenTextLinkInBrowserAsync(uri));

    private Task OpenTextLinkInBrowserAsync(Uri? uri) =>
        MarkdownLinks.IsWeb(uri) ? _actions.Pages.OpenAsync(uri!, _launcher.OpenAsync) : Task.CompletedTask;

    private Task OpenMentionAsync(MarkdownMention? mention) =>
        mention is { Kind: MentionKind.WorkItem } && _mentions.WorkItem(mention.Id) is { } item
            ? ItemLinks.OpenAsync(_lists.Opener, item.RefIn(_lists.Connection), () => OpenMentionInBrowserAsync(mention))
            : Task.CompletedTask;

    private Task OpenMentionInBrowserAsync(MarkdownMention? mention) =>
        mention is { Kind: MentionKind.WorkItem } && _mentions.WorkItem(mention.Id) is { } item
            ? _actions.RunAsync(OpenWorkItemInBrowser.Create(_lists.Connection, item.Snapshot, _launcher))
            : Task.CompletedTask;

    // ---- What the pane reads for the selected item ----

    // Starts what the selected row lacks: its texts and links, and its discussion, then its children and mentions. Kept
    // on the row (its PaneData) while its revision stays; another revision reads everything again.
    private void StartLoads(WorkItemRowViewModel? row)
    {
        if (Services is null || row?.Snapshot is not { } item)
        {
            return;
        }

        Top.StartSettings();
        if (row.PaneData is not { } data || data.Rev != item.Rev)
        {
            var previous = row.PaneData;
            data = new WorkItemPaneData(item.Rev);
            data.CarryPullRequestsFrom(previous);
            data.Tags = previous?.Tags ?? previous?.Details?.Tags;
            row.PaneData = data;
            StartDetails(row, data, previous);
            StartDiscussion(row, data, previous);
            return;
        }

        if (data.Details is null)
        {
            StartDetails(row, data, null);
        }
        else if (data.Children is null && data.Details.ChildIds.Count > 0)
        {
            StartChildren(row, data);
        }

        if (data.Details is not null && data.PullRequestsAreOld(Services.Time.GetUtcNow()))
        {
            // Selected again after a while: a pull request's state changes without the item's revision changing.
            data.ForgetPullRequests();
        }

        if (data.Details is not null && data.PullRequests is null)
        {
            StartPullRequests(row, data);
        }

        if (data.Discussion is null)
        {
            StartDiscussion(row, data, null);
        }

        StartMentions(row, data);
    }

    private void StartDetails(WorkItemRowViewModel row, WorkItemPaneData data, WorkItemPaneData? previous)
    {
        var connection = _lists.Connection;
        var id = row.Id;
        Details.Start(ct => LoadWorkItemDetails.RunAsync(connection, id, ct), details =>
        {
            data.Details = details;
            data.Tags = details.Tags;
            data.Children = details.ChildIds.Count == 0 ? [] : previous?.Children;
            data.AreChildrenRead = false;
            StartPullRequests(row, data);
            ShowPaneData(row, keepCursor: true);
            if (ReferenceEquals(row, Selected))
            {
                Environments.Start();
            }

            if (details.ChildIds.Count > 0)
            {
                StartChildren(row, data);
            }

            StartMentions(row, data);
        }, $"Could not load the details of {row.Snapshot?.Name ?? id.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
    }

    // Reads the item's pull requests (one each, in the order it links them); its rows show at once and fill in as each read
    // comes in. The Environments section waits for this read and makes none of its own.
    private void StartPullRequests(WorkItemRowViewModel row, WorkItemPaneData data)
    {
        if (data.Details is not { } details)
        {
            return;
        }

        var links = LoadWorkItemPullRequests.LinksOf(details.GitLinks ?? WorkItemGitLinks.None);
        var readAt = Services?.Time.GetUtcNow() ?? DateTimeOffset.UtcNow;
        if (links.Count == 0)
        {
            data.SetPullRequests([], readAt);
            return;
        }

        var connection = _lists.Connection;
        // After F5, what was read shows until each new answer replaces it.
        var last = data.LastPullRequests;
        var reading = LoadWorkItemPullRequests.Before(links, connection.ProjectId)
            .Select(p => last?.FirstOrDefault(l => l.Artifact == p.Artifact && l.State != LinkedPullRequestState.Reading) ?? p)
            .ToList();
        _readingPullRequests = (row, reading);
        PullRequestReads.Start(
            ct => LoadWorkItemPullRequests.ReadAsync(connection, links, (index, read) =>
            {
                reading[index] = read;
                ShowLinksOf(row);
            }, ct),
            pullRequests =>
            {
                data.SetPullRequests(pullRequests, readAt);
                if (_readingPullRequests is { } now && ReferenceEquals(now.Row, row))
                {
                    _readingPullRequests = null;
                }

                ShowLinksOf(row);
            },
            "Could not read the pull requests");
    }

    private void ShowLinksOf(WorkItemRowViewModel row)
    {
        if (ReferenceEquals(row, Selected))
        {
            ShowLinks(keep: true);
        }
    }

    private void StartChildren(WorkItemRowViewModel row, WorkItemPaneData data)
    {
        if (Services is not { } services || data.Details is not { } details)
        {
            return;
        }

        var connection = _lists.Connection;
        var reader = new LinkedWorkItems(connection, services.Store, services.Time);
        Children.Start(ct => LoadWorkItemChildren.RunAsync(connection, details.ChildIds, reader, ct), children =>
        {
            data.Children = children;
            data.AreChildrenRead = true;
            ShowPaneData(row, keepCursor: true);
            StartMentions(row, data);
        }, "Could not load the child items");
    }

    private void StartDiscussion(WorkItemRowViewModel row, WorkItemPaneData data, WorkItemPaneData? previous)
    {
        var connection = _lists.Connection;
        var id = row.Id;
        _ = previous;
        var project = row.Snapshot?.Project;
        Discussion.Start(ct => LoadWorkItemDiscussion.RunAsync(connection, id, ct, project), discussion =>
        {
            data.Discussion = discussion;
            CommentEditing.Read(id, discussion);
            ShowPaneData(row, keepCursor: true);
            StartMentions(row, data);
        }, "Could not load the discussion");
    }

    /// <summary>After a comment was sent: the discussion of <paramref name="row"/> is read again (the list refreshes too).</summary>
    internal Action ReloadDiscussionOf(WorkItemRowViewModel row) => () =>
    {
        _lists.RefreshNow();
        if (row.PaneData is { } data && ReferenceEquals(row, Selected))
        {
            StartDiscussion(row, data, null);
        }
        else if (row.PaneData is { } other)
        {
            other.Discussion = null;
        }
    };

    // Once the texts and the discussion are in: the work items they mention that nothing holds (one batch) and the
    // people nothing names (one identities read). Each at most once per row and revision.
    internal void StartMentions(WorkItemRowViewModel row, WorkItemPaneData data)
    {
        ShowMentions(row);
        if (Services is not { } services || data.Details is not { } details || data.Discussion is not { } discussion || !ReferenceEquals(row, Selected))
        {
            return;
        }

        var connection = _lists.Connection;
        var texts = TextsOf(details, discussion);
        if (data.MentionedWorkItems is null && !MentionedWorkItems.IsLoading)
        {
            var known = _mentions.KnownWorkItems.ToHashSet();
            var reader = new LinkedWorkItems(connection, services.Store, services.Time);
            MentionedWorkItems.Start(async ct =>
            {
                var ids = (await Task.Run(() => WorkItemMentions.Ids(texts), ct)).WorkItems.Where(id => !known.Contains(id)).ToList();
                return ids.Count == 0 ? [] : await reader.LoadAsync(ids, ct);
            }, items =>
            {
                data.MentionedWorkItems = items;
                ShowMentions(row);
            }, "Could not load the mentioned work items");
        }

        if (!data.PeopleRead && !MentionedPeople.IsLoading)
        {
            var known = PeopleOf(row).Ids.ToList();
            MentionedPeople.Start(async ct =>
            {
                var mentioned = (await Task.Run(() => WorkItemMentions.Ids(texts), ct)).People;
                return await Shared.People.MentionedPeople.ReadAsync(connection, mentioned, known, _actions.Log, ct);
            }, _ =>
            {
                data.PeopleRead = true;
                ShowMentions(row);
            }, "Could not load the names of the mentioned people");
        }
    }

    private static List<string> TextsOf(WorkItemDetails details, WorkItemDiscussion discussion) =>
        [details.Description.Markdown, .. details.Sections.Select(s => s.Text.Markdown), .. discussion.Comments.Select(c => c.Text.Markdown)];

    // The people the selected item carries, at no cost: its assignee and the comments' authors.
    private static Shared.People.MentionedPeople PeopleOf(WorkItemRowViewModel? row)
    {
        var people = new Shared.People.MentionedPeople();
        if (row?.Snapshot is { } item)
        {
            people.Add(WorkItemChild.PersonOf(item));
        }

        foreach (var comment in row?.PaneData?.Discussion?.Comments ?? [])
        {
            people.Add(comment.Author);
        }

        return people;
    }

    // What the texts can mention now: the parent, the children, what the running lists hold, the work items read by id;
    // and the people the item carries, the signed-in user and the people read by id.
    private void ShowMentions(WorkItemRowViewModel? row)
    {
        if (!ReferenceEquals(row, Selected))
        {
            return;
        }

        var connection = _lists.Connection;
        var items = new List<LinkedWorkItem>();
        foreach (var list in RunningWorkItems.Of(connection).Select(r => r.List))
        {
            items.AddRange(list.Items.Concat(list.Parents).Select(i => LinkedWorkItem.Create(
                i,
                WorkItemRules.TypeOfOwn(list, i, connection.Project))));
        }

        items.AddRange(row?.PaneData?.Children?.Select(c => c.Item) ?? []);
        items.AddRange(row?.PaneData?.MentionedWorkItems ?? []);
        if (row is not null)
        {
            SuggestedItems.Shown(connection, row);
        }

        _mentions.Show(items, PeopleOf(row).ToList(connection));
    }

    // Shows what the row's pane data holds (or the row's plain description before it is read).
    internal void ShowPaneData(WorkItemRowViewModel? row, bool keepCursor)
    {
        if (!ReferenceEquals(row, Selected))
        {
            return;
        }

        var data = row?.PaneData;
        if (data?.Details is { } details)
        {
            Description = details.Description;
            TextSections = details.Sections;
            HasDetails = true;
        }
        else
        {
            // Until the texts are read (or without the pane's services): the row's description as plain text.
            var plain = row?.Description ?? string.Empty;
            Description = plain.Length == 0 ? WorkItemText.Empty : new WorkItemText(string.Empty, plain, WorkItemTextFormat.Html, false, true);
            TextSections = [];
            HasDetails = false;
        }

        Top.Show(row, data?.Details?.Facts);
        ShowTags();
        ShowLinks(keepCursor);
        ShowDiscussion(row, data?.Discussion);
        ShowMentions(row);
    }

    private void ShowDiscussion(WorkItemRowViewModel? row, WorkItemDiscussion? discussion)
    {
        var now = Services?.Time.GetUtcNow() ?? DateTimeOffset.UtcNow;
        KeyedListDiffer.ApplyRows(
            Comments,
            discussion?.Comments ?? [],
            c => c.Id,
            c => c.Id,
            id => new WorkItemCommentRow(id),
            (r, c) =>
            {
                r.Update(c, now);
                CommentEditing.Show(r, c);
            });
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        DiscussionCount = discussion is { Total: > 0 } ? discussion.Total.ToString(culture) : string.Empty;
        DiscussionCountDescription = discussion is null
            ? null
            : discussion.Total switch
            {
                0 => "No comments",
                1 => "1 comment",
                var n => $"{n.ToString(culture)} comments",
            };
        HasNoComments = discussion is { Comments.Count: 0 } && row is not null;
        MoreComments = discussion is { NotShown: > 0 } more
            ? $"{more.NotShown.ToString(culture)} older {(more.NotShown == 1 ? "comment" : "comments")}: open the work item in the browser to read {(more.NotShown == 1 ? "it" : "them")}."
            : null;
    }

    private void OnLoadChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(IsLoadingDetails));

    /// <summary>The texts are being read and nothing formatted shows yet.</summary>
    public bool IsLoadingDetails => Details.IsLoading && !HasDetails;

    private void Refresh()
    {
        var next = NextState;
        StateOptions = Selected?.Snapshot is { } item && OtherProjectNote is null
            ? [.. Selected.States
                .Where(s => !string.Equals(s.Name, item.State, StringComparison.OrdinalIgnoreCase))
                .Select(s => new WorkItemStateOption(
                    s.Name,
                    HexColour.Parse(s.Color),
                    WorkItemRules.Status(s.Category),
                    ReferenceEquals(s, next),
                    new AsyncRelayCommand(() => ChangeStateAsync(s))))]
            : [];
        OnPropertyChanged(nameof(StateUnavailableReason));
        OnPropertyChanged(nameof(NextState));
        OnPropertyChanged(nameof(MoveTargets));
        ShowTags();
        _bound.Refresh();
        OnPropertyChanged(nameof(OtherProjectNote));
        Top.Refresh();
    }
}
