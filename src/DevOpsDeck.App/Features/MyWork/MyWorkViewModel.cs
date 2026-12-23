using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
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
/// nothing of it is read for home. The page is built again when the blocks change.
/// </summary>
public sealed partial class MyWorkViewModel : ObservableObject, IPageLifecycle, IRefreshable, ILoadingPage, IActionPage, IApprovalPage, IPullRequestPage, IPipelineRunPage, IWorkItemPage, IPanePage, IDisposable
{
    private readonly ConnectionService _connection;

    // The selections in page order: approvals, pull requests, pipeline runs, then work items. j/k move across all of them.
    private readonly IRowSelection[] _selections = [];

    private bool _isShown;

    /// <param name="services">The app's services.</param>
    /// <param name="panes">The window's pane focus (<c>FeatureContext.Panes</c>); a new one when left out (tests).</param>
    public MyWorkViewModel(AppServices services, PaneFocus? panes = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        Panes = panes ?? new PaneFocus();
        var connection = services.Connection;
        _connection = connection;
        _connection.PropertyChanged += OnConnectionChanged;
        ListPane = new ListPaneWidth(services.Settings);

        Blocks = HomeBlocks.Shown(services.Settings.Current.PageOptions);
        if (connection.Current is { } current)
        {
            if (Blocks.Contains(HomeBlocks.PullRequests))
            {
                PullRequests = new PullRequestPanel(current, services, showOther: false, Panes.Opener) { AutoSelect = false };
                PullRequests.RowsChanged += OnRowsChanged;
                PullRequests.Lists.PropertyChanged += OnStatusChanged;
            }

            if (Blocks.Contains(HomeBlocks.Runs))
            {
                PipelineRuns = new PipelineRunPanel(current, services, Panes.Opener) { AutoSelect = false };
                PipelineRuns.Detail.IsPaneFocused = () => Panes.IsDetailFocused;
                PipelineRuns.RowsChanged += OnRowsChanged;
                PipelineRuns.Detail.PropertyChanged += OnRunDetailChanged;
                PipelineRuns.PropertyChanged += OnStatusChanged;
            }

            if (Blocks.Contains(HomeBlocks.Approvals))
            {
                // Decision 10: with deploy targets in the profile, the targets judge the approvals' newer run (read only
                // while an approval waits for me).
                ApprovalTargets = DeploymentApprovalTargets.For(current, services.Sync);
                Approvals = new ApprovalPanel(current, services, PipelineRuns is null ? null : PipelineRuns.Refresh, Panes.Opener, ApprovalTargets) { AutoSelect = false };
                Approvals.RowsChanged += OnRowsChanged;
            }

            if (Blocks.Contains(HomeBlocks.WorkItems))
            {
                WorkItems = new WorkItemPanel(current, services, Panes.Opener) { AutoSelect = false };
                WorkItems.RowsChanged += OnRowsChanged;
                WorkItems.PropertyChanged += OnStatusChanged;
            }

            _selections = [.. Blocks.Select(SelectionOf).OfType<IRowSelection>()];
            foreach (var selection in _selections)
            {
                // After the panel's own detail view model has seen the change (it subscribed first).
                selection.SelectionChanged += OnSelectionChanged;
            }

            KeepSelection();
        }
    }

    /// <summary>The keys of the blocks shown, in order (<see cref="HomeBlocks.Shown"/>).</summary>
    public IReadOnlyList<string> Blocks { get; }

    /// <summary>Whether every block is turned off, so the list says where to turn one on.</summary>
    public bool HasNoBlocks => Blocks.Count == 0;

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

    private IRowSelection? SelectionOf(string block) => block switch
    {
        HomeBlocks.Approvals => Approvals?.Detail.Selection,
        HomeBlocks.PullRequests => PullRequests?.Detail.Selection,
        HomeBlocks.Runs => PipelineRuns?.Detail.Selection,
        HomeBlocks.WorkItems => WorkItems?.Detail.Selection,
        _ => null,
    };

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

    /// <summary>The selected kind's detail pane, whose commands the palette lists.</summary>
    public object? SubjectContent => ShowsApproval ? Approvals!.Detail
        : ShowsPullRequest ? PullRequests!.Detail
        : ShowsPipelineRun ? PipelineRuns!.Detail
        : ShowsWorkItem ? WorkItems!.Detail
        : null;

    /// <summary>The detail pane's links: the selected kind's (a pull request's tab, a run's, an approval's, a work item's).</summary>
    public IPaneLinks? Links => ShowsPullRequest ? PullRequests!.Detail.PaneLinks
        : ShowsPipelineRun ? PipelineRuns!.Detail.Links
        : ShowsApproval ? Approvals!.Detail.Links
        : ShowsWorkItem ? WorkItems!.Detail.Links
        : null;

    /// <summary>The deploy approvals waiting for me and the selected one; null without a connection.</summary>
    public ApprovalPanel? Approvals { get; }

    /// <summary>
    /// The deploy targets that judge the approvals' newer run, when the profile has some; they are read only
    /// while an approval waits for me. Null without a connection or deploy targets.
    /// </summary>
    public DeploymentApprovalTargets? ApprovalTargets { get; }

    /// <summary>My pull requests and the selected one; null without a connection.</summary>
    public PullRequestPanel? PullRequests { get; }

    /// <summary>My running and recently failed pipeline runs and the selected one; null without a connection.</summary>
    public PipelineRunPanel? PipelineRuns { get; }

    /// <summary>My work items by sprint and the selected one; null without a connection.</summary>
    public WorkItemPanel? WorkItems { get; }

    WorkItemDetailViewModel? IWorkItemPage.WorkItemDetail => WorkItems?.Detail;

    public string SignedInAs => _connection.SignedInAs ?? "…";

    /// <summary>The signed-in user, for their avatar.</summary>
    public PersonKey Me => PersonKey.Of(
        _connection.Current?.UserId, _connection.SignedInAs ?? string.Empty, descriptor: _connection.SignedInDescriptor ?? _connection.Current?.UserDescriptor);

    public string Organization => _connection.Current?.Organization.Name ?? string.Empty;

    public string Project => _connection.Current?.Project ?? string.Empty;

    public string Team => _connection.Current?.Team ?? string.Empty;

    public bool IsChecking => _connection.State == ConnectionState.Checking;

    /// <summary>Why the connection check failed (wrong token, offline), or null.</summary>
    public string? ConnectionError => _connection.State == ConnectionState.Failed ? _connection.Error : null;

    /// <summary>
    /// "Updated 09:41" for the work items (the pull request groups show their own errors), or "Loading…"; with that block
    /// off, for the runs, else the pull requests.
    /// </summary>
    public string Status => WorkItems?.Status ?? PipelineRuns?.Status ?? PullRequests?.Lists.Status ?? string.Empty;

    /// <summary>Whether the detail pane shows a pull request.</summary>
    public bool ShowsPullRequest => PullRequests?.Detail.HasSelection == true;

    /// <summary>Whether the detail pane shows a work item.</summary>
    public bool ShowsWorkItem => WorkItems?.Detail.HasSelection == true;

    /// <summary>Whether the detail pane shows a pipeline run.</summary>
    public bool ShowsPipelineRun => PipelineRuns?.Detail.HasSelection == true;

    /// <summary>Whether the detail pane shows a deploy approval.</summary>
    public bool ShowsApproval => Approvals?.Detail.HasSelection == true;

    /// <summary>What Esc does first in the detail pane, for the footer: <c>stages</c> while a selected run's job log is open.</summary>
    public string? DetailEsc => ShowsPipelineRun ? PipelineRuns!.Detail.EscHint : null;

    /// <summary>Whether the footer names the work item's key (T): neither a run nor an approval is selected.</summary>
    public bool ShowsWorkItemKeys => WorkItems is not null && !ShowsPipelineRun && !ShowsApproval;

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
        PipelineRuns?.ShowHidden = false;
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
        if (WorkItemPanel.IsSelectAction(name))
        {
            return WorkItems?.StartAction(name) ?? false;
        }

        if (PipelineRunPanel.IsSelectAction(name) || PipelineRunPanel.IsHideAction(name))
        {
            return PipelineRuns?.StartAction(name) ?? false;
        }

        if (ApprovalPanel.IsSelectAction(name))
        {
            return Approvals?.StartAction(name) ?? false;
        }

        return ShowsWorkItem ? WorkItems!.StartAction(name)
            : ShowsPipelineRun ? PipelineRuns!.StartAction(name)
            : ShowsApproval ? Approvals!.StartAction(name)
            : PullRequests?.StartAction(name) ?? false;
    }

    /// <summary>The selected row: an approval, a pull request, a pipeline run or a work item, or null.</summary>
    public object? Selected => _selections.FirstOrDefault(s => s.HasSelection)?.SelectedItem;

    /// <summary>Moves the selection by <paramref name="delta"/> rows across approvals, pull requests, runs and work items; returns the new row.</summary>
    public object? MoveSelection(int delta) => RowSelection.Move(_selections, delta);

    [RelayCommand]
    public void Refresh()
    {
        WorkItems?.Refresh();
        Approvals?.Refresh();
        PipelineRuns?.Refresh();
        PullRequests?.Refresh();
        if (_connection.State == ConnectionState.Failed)
        {
            _ = _connection.VerifyAsync();
        }
    }

    public async Task WhenLoadedAsync()
    {
        await ListsLoadedAsync();

        // Read once an approval waits: until then it cannot be answered.
        await (ApprovalTargets?.WhenReadAsync() ?? Task.CompletedTask);
    }

    private Task ListsLoadedAsync() => Task.WhenAll(
        WorkItems?.WhenLoadedAsync() ?? Task.CompletedTask,
        PullRequests?.WhenLoadedAsync() ?? Task.CompletedTask,
        PipelineRuns?.WhenLoadedAsync() ?? Task.CompletedTask,
        Approvals?.WhenLoadedAsync() ?? Task.CompletedTask,
        _connection.Verification);

    public void Dispose()
    {
        _connection.PropertyChanged -= OnConnectionChanged;
        foreach (var selection in _selections)
        {
            selection.SelectionChanged -= OnSelectionChanged;
        }

        if (Approvals is not null)
        {
            Approvals.RowsChanged -= OnRowsChanged;
            Approvals.Dispose();
        }

        ApprovalTargets?.Dispose();

        if (PullRequests is not null)
        {
            PullRequests.RowsChanged -= OnRowsChanged;
            PullRequests.Lists.PropertyChanged -= OnStatusChanged;
            PullRequests.Dispose();
        }

        if (PipelineRuns is not null)
        {
            PipelineRuns.RowsChanged -= OnRowsChanged;
            PipelineRuns.Detail.PropertyChanged -= OnRunDetailChanged;
            PipelineRuns.PropertyChanged -= OnStatusChanged;
            PipelineRuns.Dispose();
        }

        if (WorkItems is not null)
        {
            WorkItems.RowsChanged -= OnRowsChanged;
            WorkItems.PropertyChanged -= OnStatusChanged;
            WorkItems.Dispose();
        }
    }

    private void SetVisible(bool visible)
    {
        ApprovalTargets?.IsPageVisible = visible;
        Approvals?.IsPageVisible = visible;
        PullRequests?.IsPageVisible = visible;
        PipelineRuns?.IsPageVisible = visible;
        WorkItems?.IsPageVisible = visible;
    }

    // The first row is selected until the user picks one or acts on it; from then on it is theirs, and stays when it
    // leaves the lists (RowSelection.Kept).
    private void KeepSelection()
    {
        if (!_selections.Any(s => s.IsPicked))
        {
            _selections.FirstOrDefault(s => s.Count > 0)?.SelectFirst();
        }
    }

    // After a whole refresh is applied and the panel kept its selection, never in the middle of a collection change. The
    // deploy targets are read while an approval waits (they judge its newer run), and let go when none does.
    private void OnRowsChanged(object? sender, EventArgs e)
    {
        ApprovalTargets?.IsNeeded = Approvals?.Rows.Listed > 0;
        KeepSelection();
    }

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

        // Nothing left to show: the keys go back to the list.
        if (_isShown && Selected is null && Panes.IsDetailFocused)
        {
            Panes.Focus(Pane.List);
        }
    }

    private void OnConnectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(SignedInAs));
        OnPropertyChanged(nameof(Me));
        OnPropertyChanged(nameof(IsChecking));
        OnPropertyChanged(nameof(ConnectionError));
    }

    private void OnStatusChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkItemPanel.Status))
        {
            OnPropertyChanged(nameof(Status));
        }
    }
}
