using System.ComponentModel;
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
/// </summary>
public sealed partial class MyWorkViewModel : ObservableObject, IPageLifecycle, IRefreshable, ILoadingPage, IActionPage, IApprovalPage, IPullRequestPage, IPipelineRunPage, IWorkItemPage, IPanePage, IDisposable
{
    private readonly ConnectionService _connection;

    // The selections in page order: approvals, pull requests, pipeline runs, then work items. j/k move across all of them.
    private IRowSelection[] _selections = [];

    private readonly AppServices _services;
    private readonly ActiveConnection? _current;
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
        ListPane = new ListPaneWidth(services.Settings);

        LeftOut = leftOut;
        LeftOut?.PropertyChanged += OnLeftOutChanged;
        _services = services;
        _current = connection.Primary;
        Blocks = [];
        ShowBlocks(services.Settings.Current);
        KeepSelection();
        services.Settings.Changed += OnSettingsChanged;
    }

    // Gives each block that shows its panel and takes the panel of one that no longer does; the others are not touched.
    private void ShowBlocks(AppSettings settings)
    {
        var shown = HomeBlocks.Shown(settings);
        if (shown.SequenceEqual(Blocks))
        {
            return;
        }

        foreach (var selection in _selections)
        {
            selection.SelectionChanged -= OnSelectionChanged;
        }

        foreach (var key in Blocks.Except(shown))
        {
            Remove(key);
        }

        if (_current is { } connection)
        {
            // The runs before the approvals' own block or after it: an answered approval refreshes whichever is there.
            foreach (var key in shown.Except(Blocks))
            {
                Add(key, connection);
            }
        }

        Blocks = shown;
        _selections = [.. shown.Select(SelectionOf).OfType<IRowSelection>()];
        foreach (var selection in _selections)
        {
            // After the panel's own detail view model has seen the change (it subscribed first).
            selection.SelectionChanged += OnSelectionChanged;
        }
    }

    private void Add(string key, ActiveConnection connection)
    {
        switch (key)
        {
            case HomeBlocks.PullRequests:
                PullRequests = new PullRequestPanel(connection, _services, showOther: false, Panes.Opener) { AutoSelect = false, IsPageVisible = _isShown };
                PullRequests.RowsChanged += OnRowsChanged;
                PullRequests.Lists.PropertyChanged += OnStatusChanged;
                break;
            case HomeBlocks.Runs:
                PipelineRuns = new PipelineRunPanel(connection, _services, Panes.Opener) { AutoSelect = false, IsPageVisible = _isShown };
                PipelineRuns.Detail.IsPaneFocused = () => Panes.IsDetailFocused;
                PipelineRuns.RowsChanged += OnRowsChanged;
                PipelineRuns.Detail.PropertyChanged += OnRunDetailChanged;
                PipelineRuns.PropertyChanged += OnStatusChanged;
                break;
            case HomeBlocks.Approvals:
                // Decision 10: with deploy targets in the profile, the targets judge the approvals' newer run (read only
                // while an approval waits for me).
                ApprovalTargets = DeploymentApprovalTargets.For(connection, _services.Sync, _services.Settings);
                ApprovalTargets?.IsPageVisible = _isShown;
                Approvals = new ApprovalPanel(connection, _services, () => PipelineRuns?.Refresh(), Panes.Opener, ApprovalTargets) { AutoSelect = false, IsPageVisible = _isShown };
                Approvals.RowsChanged += OnRowsChanged;
                break;
            case HomeBlocks.WorkItems:
                WorkItems = new WorkItemPanel(connection, _services, Panes.Opener) { AutoSelect = false, IsPageVisible = _isShown };
                WorkItems.RowsChanged += OnRowsChanged;
                WorkItems.PropertyChanged += OnStatusChanged;
                break;
        }
    }

    private void Remove(string key)
    {
        switch (key)
        {
            case HomeBlocks.PullRequests when PullRequests is { } panel:
                PullRequests = null;
                panel.RowsChanged -= OnRowsChanged;
                panel.Lists.PropertyChanged -= OnStatusChanged;
                panel.Dispose();
                break;
            case HomeBlocks.Runs when PipelineRuns is { } panel:
                PipelineRuns = null;
                panel.RowsChanged -= OnRowsChanged;
                panel.Detail.PropertyChanged -= OnRunDetailChanged;
                panel.PropertyChanged -= OnStatusChanged;
                panel.Dispose();
                break;
            case HomeBlocks.Approvals when Approvals is { } panel:
                var targets = ApprovalTargets;
                (Approvals, ApprovalTargets) = (null, null);
                panel.RowsChanged -= OnRowsChanged;
                panel.Dispose();
                targets?.Dispose();
                break;
            case HomeBlocks.WorkItems when WorkItems is { } panel:
                WorkItems = null;
                panel.RowsChanged -= OnRowsChanged;
                panel.PropertyChanged -= OnStatusChanged;
                panel.Dispose();
                break;
        }
    }

    // What Azure DevOps refuses changed. The user's own change of the blocks builds the page again instead.
    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (_isDisposed || !ReferenceEquals(_current, _connection.Primary))
        {
            return;
        }

        ShowBlocks(settings);
        KeepSelection();
        RaiseSelection();
        OnPropertyChanged(nameof(Status));
    }

    /// <summary>The line on what is left out of the app; null in tests that build the page alone.</summary>
    public LeftOutLine? LeftOut { get; }

    /// <summary>The keys of the blocks shown, in order (<see cref="HomeBlocks.Shown"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoBlocks), nameof(AllLeftOut), nameof(SelectHint), nameof(ShowsWorkItemKeys))]
    public partial IReadOnlyList<string> Blocks { get; private set; }

    /// <summary>Whether the user turned every block off, so the list says where to turn one on.</summary>
    public bool HasNoBlocks => HomeBlocks.SwitchedOn(_services.Settings.Current.PageOptions).Count == 0;

    /// <summary>Whether every block the user has on is left out for lack of access, and the line that says so was closed.</summary>
    public bool AllLeftOut => _current is not null && Blocks.Count == 0 && !HasNoBlocks && LeftOut?.Text is null;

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

    public void ClaimSelection() => _selections.FirstOrDefault(s => s.HasSelection)?.Claim();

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

    /// <summary>The deploy approvals waiting for me and the selected one; null without a connection, and for a block that is not shown.</summary>
    [ObservableProperty]
    public partial ApprovalPanel? Approvals { get; private set; }

    /// <summary>
    /// The deploy targets that judge the approvals' newer run, when the profile has some; they are read only
    /// while an approval waits for me. Null without a connection or deploy targets.
    /// </summary>
    [ObservableProperty]
    public partial DeploymentApprovalTargets? ApprovalTargets { get; private set; }

    /// <summary>My pull requests and the selected one; null without a connection.</summary>
    [ObservableProperty]
    public partial PullRequestPanel? PullRequests { get; private set; }

    /// <summary>My running and recently failed pipeline runs and the selected one; null without a connection.</summary>
    [ObservableProperty]
    public partial PipelineRunPanel? PipelineRuns { get; private set; }

    /// <summary>My work items by sprint and the selected one; null without a connection.</summary>
    [ObservableProperty]
    public partial WorkItemPanel? WorkItems { get; private set; }

    WorkItemDetailViewModel? IWorkItemPage.WorkItemDetail => WorkItems?.Detail;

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
        _isDisposed = true;
        _services.Settings.Changed -= OnSettingsChanged;
        LeftOut?.PropertyChanged -= OnLeftOutChanged;
        LeftOut?.Dispose();
        _connection.PropertyChanged -= OnConnectionChanged;
        foreach (var selection in _selections)
        {
            selection.SelectionChanged -= OnSelectionChanged;
        }

        foreach (var key in Blocks)
        {
            Remove(key);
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

        // Nothing left to show: the keys go back to the list.
        if (_isShown && Selected is null && Panes.IsDetailFocused)
        {
            Panes.Focus(Pane.List);
        }
    }

    private void RaiseSelection()
    {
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

    private void OnStatusChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkItemPanel.Status))
        {
            OnPropertyChanged(nameof(Status));
        }
    }
}
