using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.MyWork;

/// <summary>
/// The "My work" home page: who is signed in, the project and team, the deploy approvals waiting for me (first, and left
/// out when none wait: the Pipelines slice's <see cref="ApprovalPanel"/>), my pull requests ("Needs my review" and
/// "Created by me", composed from the Pull requests slice's <see cref="PullRequestPanel"/>), my pipeline runs (running and
/// recently failed, from the Pipelines slice's <see cref="PipelineRunPanel"/>) and my work items in the sprints that
/// matter today (composed from the Work items slice's <see cref="WorkItemPanel"/>). One selection across the page:
/// selecting a row of one kind clears the others, and the detail pane shows whichever is selected.
/// Settings › Pages orders these blocks and turns them off (<see cref="HomeBlocks"/>): a block that is off has no panel, so
/// nothing of it is read for home. The page is built again when the user changes the blocks. A block Azure DevOps refuses to
/// show has no panel either (<see cref="AccessSettings"/>); it goes and comes back in place, so the rest stays as it is,
/// and one line says what is left out (<see cref="LeftOut"/>).
/// With several projects (<see cref="ConnectionService.Projects"/>) each has its own panels (<see cref="HomeProject"/>), and
/// the page shows their rows together (<see cref="Groups"/>) or one project's (<see cref="Choose"/>).
/// </summary>
public sealed partial class MyWorkViewModel : ObservableObject, IPageLifecycle, IRefreshable, ILoadingPage, IActionPage, IApprovalPage, IPullRequestPage, IPipelineRunPage, IWorkItemPage, IPanePage, IDisposable
{
    /// <summary><c>--action only-project:&lt;all, 1 to 4 or the project's id&gt;</c> shows only that project (<see cref="Choices"/>).</summary>
    public const string OnlyProjectPrefix = MainWindowViewModel.HomeProjectAction;

    private readonly ConnectionService _connection;
    private readonly AppServices _services;
    private readonly ActiveConnection? _current;
    private readonly List<HomeProject> _projects = [];

    // The selections in page order: project by project, each approvals, pull requests, pipeline runs, then work items.
    private IRowSelection[] _selections = [];

    // The project shown alone; null: all of them.
    private HomeProject? _chosen;
    private bool _isShown;
    private bool _isDisposed;

    /// <param name="services">The app's services.</param>
    /// <param name="panes">The window's pane focus (<c>FeatureContext.Panes</c>); a new one when left out (tests).</param>
    /// <param name="leftOut">The line on what is left out, which the page disposes; none when left out (tests).</param>
    public MyWorkViewModel(AppServices services, PaneFocus? panes = null, LeftOutLine? leftOut = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        Panes = panes ?? new PaneFocus();
        var connection = services.Connection;
        _connection = connection;
        _connection.PropertyChanged += OnConnectionChanged;
        _connection.ProjectsChanged += OnProjectsChanged;
        ListPane = new ListPaneWidth(services.Settings);

        LeftOut = leftOut;
        LeftOut?.PropertyChanged += OnLeftOutChanged;
        _services = services;
        _current = connection.Primary;
        Blocks = [];
        ShowProjects();
        services.Settings.Changed += OnSettingsChanged;
    }

    // A part of the page for each project worked with, and in it a panel for each block it shows; what stays is not touched.
    private void ShowProjects()
    {
        IReadOnlyList<ActiveConnection> wanted = _current is null ? [] : _connection.Projects;
        foreach (var gone in _projects.Where(p => !wanted.Contains(p.Connection)).ToList())
        {
            _projects.Remove(gone);
            _chosen = ReferenceEquals(_chosen, gone) ? null : _chosen;
            Drop(gone);
        }

        var known = _projects.Count;
        foreach (var connection in wanted.Where(c => _projects.All(p => !ReferenceEquals(p.Connection, c))))
        {
            var project = new HomeProject(connection, _services, Panes) { IsVisible = _isShown };
            project.RowsChanged += OnRowsChanged;
            project.SelectionChanged += OnSelectionChanged;
            project.StateChanged += OnStateChanged;
            project.RunDetailChanged += OnRunDetailChanged;
            project.PropertyChanged += OnPanelsChanged;
            _projects.Add(project);
        }

        // With one project there is no choice to undo, and one just added is shown, as its notice says.
        if (_projects.Count < 2 || _projects.Count > known)
        {
            _chosen = null;
        }

        // A new project's place among the others, before its first read asks for a turn.
        SetFront();
        var settings = _services.Settings.Current;
        foreach (var project in _projects)
        {
            project.Show(HomeBlocks.Shown(settings, project.Connection));
        }

        _selections = [.. _projects.SelectMany(p => p.Selections)];
        ShowChoices();
        ShowRows();
        KeepSelection();
        RaiseSelection();
        OnPropertyChanged(nameof(Status));
    }

    private void Drop(HomeProject project)
    {
        project.RowsChanged -= OnRowsChanged;
        project.SelectionChanged -= OnSelectionChanged;
        project.StateChanged -= OnStateChanged;
        project.RunDetailChanged -= OnRunDetailChanged;
        project.PropertyChanged -= OnPanelsChanged;
        project.Dispose();
    }

    // The project the person looks at is read as with one project; the others in turn (ProjectPace).
    private void SetFront()
    {
        var front = _chosen ?? _projects.FirstOrDefault();
        foreach (var project in _projects)
        {
            project.IsBeside = !ReferenceEquals(project, front);
        }
    }

    private void ShowChoices()
    {
        var names = HasSeveralProjects ? _projects.Select(p => p.Name).Prepend("All").ToList() : [];
        if (!names.SequenceEqual(Choices.Select(c => c.Name)))
        {
            Choices.Clear();
            foreach (var (i, name) in names.Index())
            {
                Choices.Add(new HomeProjectChoice(name, i + 1, new RelayCommand(() => Choose(i + 1))));
            }
        }

        OnPropertyChanged(nameof(HasSeveralProjects));
        OnPropertyChanged(nameof(OneProject));
    }

    // The blocks, the groups over several projects and what each project needs, as the panels are now.
    private void ShowRows()
    {
        var shown = _chosen is null ? _projects : [_chosen];
        IReadOnlyList<string> blocks = _current is null
            ? HomeBlocks.Shown(_services.Settings.Current)
            : [.. HomeBlocks.SwitchedOn(_services.Settings.Current.PageOptions).Where(b => shown.Any(p => p.Blocks.Contains(b)))];
        if (!blocks.SequenceEqual(Blocks))
        {
            Blocks = blocks;
        }

        // Another project may have none of them for another reason.
        OnPropertyChanged(nameof(AllLeftOut));
        OnPropertyChanged(nameof(OnlyWhatNeedsMeText));
        if (!HasSeveralProjects)
        {
            Groups.All.Clear();
            return;
        }

        Groups.Show(blocks, shown);
        foreach (var (i, choice) in Choices.Index())
        {
            choice.Update(i == 0 ? _projects : [_projects[i - 1]]);
            choice.IsSelected = i == 0 ? _chosen is null : ReferenceEquals(_chosen, _projects[i - 1]);
        }
    }

    /// <summary>Whether the page shows more than one project: then with the row of <see cref="Choices"/>, and each row says its project.</summary>
    public bool HasSeveralProjects => _projects.Count > 1;

    /// <summary>The page while it shows one project, for the blocks that are its alone; null with several.</summary>
    public MyWorkViewModel? OneProject => HasSeveralProjects ? null : this;

    /// <summary>All of the projects and each one, with how much needs me there; empty with one project.</summary>
    public ObservableCollection<HomeProjectChoice> Choices { get; } = [];

    int IPanePage.ProjectChoices => Choices.Count;

    // As a view's key: the row that had the keyboard may be gone, and the page's keys with it.
    bool IPanePage.ChooseProject(int number)
    {
        if (!Choose(number))
        {
            return false;
        }

        Panes.FocusRows();
        return true;
    }

    /// <summary>The rows over several projects; empty with one.</summary>
    public HomeGroups Groups { get; } = new();

    /// <summary>
    /// Shows all projects (1) or only one of them (2 and up, as <see cref="Choices"/>), as Alt with that digit does; false
    /// when there is no such choice. What is selected stays when it is still shown.
    /// </summary>
    public bool Choose(int number)
    {
        if (number < 1 || number > Choices.Count)
        {
            return false;
        }

        _chosen = number == 1 ? null : _projects[number - 2];
        if (_chosen is not null)
        {
            // The pages of one project show the same one next.
            _services.Shown.Show(_chosen.Connection);
        }

        SetFront();
        if (_chosen is not null)
        {
            foreach (var selection in _projects.Where(p => !ReferenceEquals(p, _chosen)).SelectMany(p => p.Selections))
            {
                selection.Clear();
            }
        }

        ShowRows();
        KeepSelection();
        RaiseSelection();
        OnPropertyChanged(nameof(Status));
        return true;
    }

    // What Azure DevOps refuses changed. The user's own change of the blocks builds the page again instead.
    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (!_isDisposed && ReferenceEquals(_current, _connection.Primary))
        {
            ShowProjects();
        }
    }

    // A project was added or removed, or shows more or less than before (another first project builds the page again).
    private void OnProjectsChanged(object? sender, ActiveConnection? removed) => OnSettingsChanged(sender, _services.Settings.Current);

    /// <summary>The line on what is left out of the app; null in tests that build the page alone.</summary>
    public LeftOutLine? LeftOut { get; }

    /// <summary>The keys of the blocks shown, in order (<see cref="HomeBlocks.Shown"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoBlocks), nameof(AllLeftOut), nameof(OnlyWhatNeedsMeText), nameof(SelectHint), nameof(ShowsWorkItemKeys))]
    public partial IReadOnlyList<string> Blocks { get; private set; }

    /// <summary>Whether the user turned every block off, so the list says where to turn one on.</summary>
    public bool HasNoBlocks => HomeBlocks.SwitchedOn(_services.Settings.Current.PageOptions).Count == 0;

    /// <summary>Whether nothing shows, something of it for lack of access, and the line that says so was closed.</summary>
    public bool AllLeftOut => _current is not null && Blocks.Count == 0 && LeftOut?.Text is null
        && (_chosen is null ? _projects : [_chosen]).Any(p => HomeBlocks.LeftOut(_services.Settings.Current, p.Connection.Key).Any());

    /// <summary>
    /// Why nothing shows of the chosen project when only its work items would: it shows what needs me. Null otherwise.
    /// <see cref="ShowEverythingCommand"/> changes it.
    /// </summary>
    public string? OnlyWhatNeedsMeText =>
        Blocks.Count == 0 && _chosen is { Connection: { IsFirst: false, Follow: ProjectFollow.WhatNeedsMe } } chosen
            && HomeBlocks.SwitchedOn(_services.Settings.Current.PageOptions).Contains(HomeBlocks.WorkItems)
            ? $"{chosen.Name} shows only what needs you, so your work items there are not shown." : null;

    /// <summary>Shows the chosen project's work items too, as Settings › Connection does.</summary>
    [RelayCommand]
    private void ShowEverything()
    {
        if (_chosen is { } chosen)
        {
            _connection.SetFollow(chosen.Connection.Key, ProjectFollow.Everything);
        }
    }

    /// <summary>What the detail pane says with nothing selected: the kinds whose blocks are on; empty with none.</summary>
    public string SelectHint
    {
        get
        {
            var kinds = Blocks.Select(block => block switch
            {
                HomeBlocks.Approvals => "an approval",
                HomeBlocks.PullRequests => "a pull request",
                HomeBlocks.Runs => "a pipeline run",
                _ => "a work item",
            }).ToList();
            return kinds.Count == 0 ? string.Empty : $"Select {WordText.Join(kinds, "or")} to see its details.";
        }
    }

    /// <summary>The list pane's saved width, shared with the other pages that have one.</summary>
    public ListPaneWidth ListPane { get; }

    /// <summary>Which pane has the focus: the list or the detail pane (the window's).</summary>
    public PaneFocus Panes { get; }

    /// <summary>
    /// What the keys act on, as the footer's chip and the notices name it: <c>!4821</c>, <c>Task 4102</c>, a run or an
    /// approval by its name; null when nothing is selected.
    /// </summary>
    public string? SubjectName => Selected switch
    {
        PullRequestRowViewModel pr => pr.IdText,
        WorkItemRowViewModel item => item.Name,
        PipelineRunRowViewModel run => run.Name,
        ApprovalRowViewModel approval => approval.Name,
        _ => null,
    };

    /// <summary>The selected row, for the side pane's selection tab in a narrow window.</summary>
    public IPaneSubject? Subject => Selected as IPaneSubject;

    public void ClaimSelection() => _selections.FirstOrDefault(s => s.HasSelection)?.Claim();

    /// <summary>The project of the selected row, whose panels the detail pane shows; without a selection the first shown. Null without a connection.</summary>
    public HomeProject? Showing => _projects.Find(p => p.Selected is not null) ?? _chosen ?? _projects.FirstOrDefault();

    /// <summary>The selected kind's detail pane, whose commands the palette lists.</summary>
    public object? SubjectContent => ShowsApproval ? Showing!.Approvals!.Detail
        : ShowsPullRequest ? Showing!.PullRequests!.Detail
        : ShowsPipelineRun ? Showing!.PipelineRuns!.Detail
        : ShowsWorkItem ? Showing!.WorkItems!.Detail
        : null;

    /// <summary>The detail pane's links: the selected kind's (a pull request's tab, a run's, an approval's, a work item's).</summary>
    public IPaneLinks? Links => ShowsPullRequest ? Showing!.PullRequests!.Detail.PaneLinks
        : ShowsPipelineRun ? Showing!.PipelineRuns!.Detail.Links
        : ShowsApproval ? Showing!.Approvals!.Detail.Links
        : ShowsWorkItem ? Showing!.WorkItems!.Detail.Links
        : null;

    private HomeProject? First => _projects.FirstOrDefault();

    /// <summary>The first project's deploy approvals waiting for me; null without a connection, and for a block that is not shown.</summary>
    public ApprovalPanel? Approvals => First?.Approvals;

    /// <summary>The deploy targets that judge the first project's approvals (<see cref="HomeProject.ApprovalTargets"/>).</summary>
    public DeploymentApprovalTargets? ApprovalTargets => First?.ApprovalTargets;

    /// <summary>The first project's pull requests of mine; null as <see cref="Approvals"/>.</summary>
    public PullRequestPanel? PullRequests => First?.PullRequests;

    /// <summary>The first project's pipeline runs of mine; null as <see cref="Approvals"/>.</summary>
    public PipelineRunPanel? PipelineRuns => First?.PipelineRuns;

    /// <summary>The first project's work items of mine; null as <see cref="Approvals"/>.</summary>
    public WorkItemPanel? WorkItems => First?.WorkItems;

    PipelineRunPanel? IPipelineRunPage.PipelineRuns => Showing?.PipelineRuns;

    WorkItemDetailViewModel? IWorkItemPage.WorkItemDetail => Showing?.WorkItems?.Detail;

    public string SignedInAs => _connection.SignedInAs ?? "…";

    /// <summary>The signed-in user, for their avatar.</summary>
    public PersonKey Me => PersonKey.Of(
        _connection.Primary?.UserId, _connection.SignedInAs ?? string.Empty, descriptor: _connection.SignedInDescriptor ?? _connection.Primary?.UserDescriptor);

    public string Organization => _connection.Primary?.Organization.Name ?? string.Empty;

    public string Project => _connection.Primary?.Project ?? string.Empty;

    public string Team => _connection.Primary?.Team ?? string.Empty;

    /// <summary>The three whole, for the line's tooltip: a narrow list cuts them.</summary>
    public string ConnectionLine => $"{Organization} / {Project} · {Team}";

    public bool IsChecking => _connection.State == ConnectionState.Checking;

    /// <summary>Why the connection check failed (wrong token, offline), or null.</summary>
    public string? ConnectionError => _connection.State == ConnectionState.Failed ? _connection.Error : null;

    /// <summary>
    /// "Updated 09:41" for the work items (the pull request groups show their own errors), or "Loading…"; with that block
    /// off, for the runs, else the pull requests. Over several projects the oldest of them.
    /// </summary>
    public string Status
    {
        get
        {
            var updated = (_chosen is null ? _projects : [_chosen]).Select(p => p.Updated).ToList();
            return TimeText.Status(updated.Select(u => u.At).Where(at => at is not null).Min(), updated.Any(u => u.IsRefreshing), _services.Time);
        }
    }

    /// <summary>Whether the detail pane shows a pull request.</summary>
    public bool ShowsPullRequest => Showing?.PullRequests?.Detail.HasSelection == true;

    /// <summary>Whether the detail pane shows a work item.</summary>
    public bool ShowsWorkItem => Showing?.WorkItems?.Detail.HasSelection == true;

    /// <summary>Whether the detail pane shows a pipeline run.</summary>
    public bool ShowsPipelineRun => Showing?.PipelineRuns?.Detail.HasSelection == true;

    /// <summary>Whether the detail pane shows a deploy approval.</summary>
    public bool ShowsApproval => Showing?.Approvals?.Detail.HasSelection == true;

    /// <summary>What Esc does first in the detail pane, for the footer: <c>stages</c> while a selected run's job log is open.</summary>
    public string? DetailEsc => ShowsPipelineRun ? Showing!.PipelineRuns!.Detail.EscHint : null;

    /// <summary>Whether the footer names the work item's key (T): neither a run nor an approval is selected.</summary>
    public bool ShowsWorkItemKeys => _current is not null && Blocks.Contains(HomeBlocks.WorkItems) && !ShowsPipelineRun && !ShowsApproval;

    /// <summary>Whether nothing is selected (nothing to show yet).</summary>
    public bool ShowsNothing => !ShowsPullRequest && !ShowsWorkItem && !ShowsPipelineRun && !ShowsApproval;

    public void OnShown()
    {
        _isShown = true;
        SetVisible(true);
        KeepSelection();
    }

    public void OnHidden()
    {
        _isShown = false;
        foreach (var project in _projects)
        {
            project.PipelineRuns?.ShowHidden = false;
        }

        SetVisible(false);
    }

    /// <summary>
    /// Starts an action on the selection: a work item action when a work item is selected, a run action when a run is, an
    /// approval action when an approval is, else a pull request action. <c>select-work-item</c> selects the first work
    /// item, <c>select-failed-run</c> the first failed run, <c>select-running-run</c> the first run in progress,
    /// <c>select-rejected-run</c> the first rejected run, <c>select-approval</c> the first approval and
    /// <c>select-superseded-approval</c> the first approval with a newer run.
    /// </summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(OnlyProjectPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var which = name[OnlyProjectPrefix.Length..];
            return Choose(string.Equals(which, "all", StringComparison.OrdinalIgnoreCase) ? 1
                : Guid.TryParse(which, out var id) ? _projects.FindIndex(p => p.Connection.ProjectId == id) is >= 0 and var at ? at + 2 : 0
                : int.TryParse(which, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number + 1 : 0);
        }

        // The first project shown that has such a row.
        IEnumerable<HomeProject> shown = _chosen is null ? _projects : [_chosen];
        if (WorkItemPanel.IsSelectAction(name))
        {
            return shown.Any(p => p.WorkItems?.StartAction(name) == true);
        }

        if (PipelineRunPanel.IsSelectAction(name))
        {
            return shown.Any(p => p.PipelineRuns?.StartAction(name) == true);
        }

        if (ApprovalPanel.IsSelectAction(name))
        {
            return shown.Any(p => p.Approvals?.StartAction(name) == true);
        }

        if (name.StartsWith(PullRequestPanel.SelectPullRequestAction, StringComparison.Ordinal))
        {
            return shown.Any(p => p.PullRequests?.StartAction(name) == true);
        }

        if (PipelineRunPanel.IsHideAction(name))
        {
            return Showing?.PipelineRuns?.StartAction(name) ?? false;
        }

        return ShowsWorkItem ? Showing!.WorkItems!.StartAction(name)
            : ShowsPipelineRun ? Showing!.PipelineRuns!.StartAction(name)
            : ShowsApproval ? Showing!.Approvals!.StartAction(name)
            : Showing?.PullRequests?.StartAction(name) ?? false;
    }

    /// <summary>The selected row: an approval, a pull request, a pipeline run or a work item, or null.</summary>
    public object? Selected => _selections.FirstOrDefault(s => s.HasSelection)?.SelectedItem;

    /// <summary>Moves the selection by <paramref name="delta"/> rows as the page shows them, across kinds and projects; returns the new row.</summary>
    public object? MoveSelection(int delta) => HasSeveralProjects ? Groups.Move(delta) : RowSelection.Move(_selections, delta);

    [RelayCommand]
    public void Refresh()
    {
        foreach (var project in _projects)
        {
            project.Refresh();
        }

        if (_connection.State == ConnectionState.Failed)
        {
            _ = _connection.VerifyAsync();
        }
    }

    public Task WhenLoadedAsync() => Task.WhenAll(_projects.Select(p => p.WhenLoadedAsync()).Append(_connection.Verification));

    public void Dispose()
    {
        _isDisposed = true;
        _services.Settings.Changed -= OnSettingsChanged;
        LeftOut?.PropertyChanged -= OnLeftOutChanged;
        LeftOut?.Dispose();
        _connection.PropertyChanged -= OnConnectionChanged;
        _connection.ProjectsChanged -= OnProjectsChanged;
        foreach (var project in _projects)
        {
            Drop(project);
        }
    }

    private void SetVisible(bool visible)
    {
        foreach (var project in _projects)
        {
            project.IsVisible = visible;
        }
    }

    // The first row is selected until the user picks one or acts on it; from then on it is theirs, and stays when it
    // leaves the lists (RowSelection.Kept).
    private void KeepSelection()
    {
        if (!_selections.Any(s => s.IsPicked))
        {
            (HasSeveralProjects ? Groups.First : _selections.FirstOrDefault(s => s.Count > 0))?.SelectFirst();
        }
    }

    // After a whole refresh is applied and the panel kept its selection, never in the middle of a collection change.
    private void OnRowsChanged(object? sender, EventArgs e)
    {
        ShowRows();
        KeepSelection();
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        ShowRows();
        OnPropertyChanged(nameof(Status));
    }

    // The first project's panels are the page's own by the same names.
    private void OnPanelsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (ReferenceEquals(sender, First))
        {
            OnPropertyChanged(e);
        }
    }

    private void OnLeftOutChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(AllLeftOut));

    private void OnRunDetailChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PipelineRunDetailViewModel.EscHint))
        {
            OnPropertyChanged(nameof(DetailEsc));
        }
    }

    // One selection across the page: a row selected in one list clears the others.
    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (sender is IRowSelection { HasSelection: true } selected)
        {
            foreach (var other in _selections.Where(s => !ReferenceEquals(s, selected)))
            {
                other.Clear();
            }
        }

        RaiseSelection();
        if (HasSeveralProjects)
        {
            // A row kept in its place has gone with the selection, and with it perhaps its project's last in the group.
            ShowRows();
        }

        // Nothing left to show: the keys go back to the list.
        if (_isShown && Selected is null && Panes.IsDetailFocused)
        {
            Panes.Focus(Pane.List);
        }
    }

    private void RaiseSelection()
    {
        OnPropertyChanged(nameof(Showing));
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(ShowsPullRequest));
        OnPropertyChanged(nameof(ShowsWorkItem));
        OnPropertyChanged(nameof(ShowsPipelineRun));
        OnPropertyChanged(nameof(DetailEsc));
        OnPropertyChanged(nameof(ShowsApproval));
        OnPropertyChanged(nameof(ShowsWorkItemKeys));
        OnPropertyChanged(nameof(ShowsNothing));
        OnPropertyChanged(nameof(SubjectName));
        OnPropertyChanged(nameof(Subject));
    }

    private void OnConnectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(SignedInAs));
        OnPropertyChanged(nameof(Me));
        OnPropertyChanged(nameof(IsChecking));
        OnPropertyChanged(nameof(ConnectionError));
    }
}
