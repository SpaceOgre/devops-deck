using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.MyWork;

/// <summary>
/// One project's part of home: a panel for each block it shows (<see cref="HomeBlocks.Shown(AppSettings, ActiveConnection)"/>),
/// all on that project's own connection. A block it does not show has no panel, so nothing of it is read.
/// </summary>
public sealed partial class HomeProject(ActiveConnection connection, AppServices services, PaneFocus panes) : ObservableObject, IDisposable
{
    private IRowSelection[] _selections = [];

    /// <summary>Raised after a whole refresh of one of its lists was applied and the panel kept its selection.</summary>
    public event EventHandler? RowsChanged;

    /// <summary>Raised by one of its selections, which is the sender.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Raised when a panel says something else than before: its status, its failure, its hidden runs.</summary>
    public event PropertyChangedEventHandler? StateChanged;

    /// <summary>Raised when a run's detail pane does.</summary>
    public event PropertyChangedEventHandler? RunDetailChanged;

    public ActiveConnection Connection { get; } = connection;

    public string Name => Connection.Project;

    /// <summary>The keys of the blocks it shows, in the user's order.</summary>
    public IReadOnlyList<string> Blocks { get; private set; } = [];

    /// <summary>Its blocks' selections, in order.</summary>
    public IReadOnlyList<IRowSelection> Selections => _selections;

    /// <summary>The deploy approvals waiting for me and the selected one. Null for a block that is not shown.</summary>
    [ObservableProperty]
    public partial ApprovalPanel? Approvals { get; private set; }

    /// <summary>The deploy targets that judge the approvals' newer run, when the profile has some; they are read only while an approval waits for me. Null for a block that is not shown.</summary>
    [ObservableProperty]
    public partial DeploymentApprovalTargets? ApprovalTargets { get; private set; }

    /// <summary>My pull requests and the selected one. Null for a block that is not shown.</summary>
    [ObservableProperty]
    public partial PullRequestPanel? PullRequests { get; private set; }

    /// <summary>My running and recently failed pipeline runs and the selected one. Null for a block that is not shown.</summary>
    [ObservableProperty]
    public partial PipelineRunPanel? PipelineRuns { get; private set; }

    /// <summary>My work items by sprint and the selected one. Null for a block that is not shown.</summary>
    [ObservableProperty]
    public partial WorkItemPanel? WorkItems { get; private set; }

    /// <summary>The one selection of it with a row, or null.</summary>
    public IRowSelection? Selected => _selections.FirstOrDefault(s => s.HasSelection);

    /// <summary>What waits for me here: approvals, reviews and failed runs of the blocks shown.</summary>
    public (int Approvals, int Reviews, int FailedRuns) Needs =>
        (Approvals?.Rows.Listed ?? 0, PullRequests?.NeedsMyReview.Listed ?? 0, PipelineRuns?.FailedCount ?? 0);

    /// <summary>Whether a list that <see cref="Needs"/> counts was never read, so the number says too little.</summary>
    public bool IsUnread => Approvals?.IsUnread == true || PullRequests?.IsUnread == true || PipelineRuns?.IsUnread == true;

    /// <summary>What <see cref="Needs"/> leaves out because its list failed the last time (what was read before is still counted).</summary>
    public IReadOnlyList<string> NotRead =>
    [
        .. Approvals?.Error is not null ? [AccessArea.Approvals.Name] : Array.Empty<string>(),
        .. PullRequests?.Error is not null ? [AccessArea.PullRequests.Name] : Array.Empty<string>(),
        .. PipelineRuns?.Error is not null ? [AccessArea.Runs.Name] : Array.Empty<string>(),
    ];

    /// <summary>What <see cref="Needs"/> leaves out because Azure DevOps refuses it here.</summary>
    public IReadOnlyList<string> NoAccess =>
        [.. HomeBlocks.LeftOut(services.Settings.Current, Connection.Key).Where(b => b.Key != HomeBlocks.WorkItems).Select(b => b.Area.Name)];

    /// <summary>When the first of its blocks whose time the toolbar shows was read, and whether that is under way: the work items, else the runs, else the pull requests.</summary>
    public (DateTimeOffset? At, bool IsRefreshing) Updated =>
        WorkItems is { } items ? (items.Lists.Source.LastUpdated, items.Lists.IsRefreshing)
        : PipelineRuns is { } runs ? (runs.Lists.Source.LastUpdated, runs.Lists.IsRefreshing)
        : PullRequests is { } pulls ? (new[] { pulls.Lists.CreatedSource.LastUpdated, pulls.Lists.ReviewingSource.LastUpdated }.Where(d => d is not null).Min(), pulls.Lists.IsRefreshing)
        : (null, false);

    /// <summary>Whether home is shown.</summary>
    public bool IsVisible
    {
        get;
        set
        {
            field = value;
            ApprovalTargets?.IsPageVisible = value;
            Approvals?.IsPageVisible = value;
            PullRequests?.IsPageVisible = value;
            PipelineRuns?.IsPageVisible = value;
            WorkItems?.IsPageVisible = value;
        }
    }

    /// <summary>Whether another project comes first on the page: this one's lists are then read less often and in turn.</summary>
    public bool IsBeside
    {
        get;
        set
        {
            field = value;
            ApprovalTargets?.IsBeside = value;
            Approvals?.IsBeside = value;
            PullRequests?.IsBeside = value;
            PipelineRuns?.IsBeside = value;
            WorkItems?.IsBeside = value;
        }
    }

    /// <summary>Gives each block that shows its panel and takes the panel of one that no longer does; the others are not touched. Whether anything changed.</summary>
    public bool Show(IReadOnlyList<string> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        if (shown.SequenceEqual(Blocks))
        {
            return false;
        }

        foreach (var selection in _selections)
        {
            selection.SelectionChanged -= OnSelectionChanged;
        }

        foreach (var key in Blocks.Except(shown))
        {
            Remove(key);
        }

        foreach (var key in shown.Except(Blocks))
        {
            Add(key);
        }

        Blocks = shown;
        _selections = [.. shown.Select(SelectionOf).OfType<IRowSelection>()];
        foreach (var selection in _selections)
        {
            // After the panel's own detail view model has seen the change (it subscribed first).
            selection.SelectionChanged += OnSelectionChanged;
        }

        return true;
    }

    public void Refresh()
    {
        WorkItems?.Refresh();
        Approvals?.Refresh();
        PipelineRuns?.Refresh();
        PullRequests?.Refresh();
    }

    public async Task WhenLoadedAsync()
    {
        await Task.WhenAll(
            WorkItems?.WhenLoadedAsync() ?? Task.CompletedTask,
            PullRequests?.WhenLoadedAsync() ?? Task.CompletedTask,
            PipelineRuns?.WhenLoadedAsync() ?? Task.CompletedTask,
            Approvals?.WhenLoadedAsync() ?? Task.CompletedTask);

        // Read once an approval waits: until then it cannot be answered.
        await (ApprovalTargets?.WhenReadAsync() ?? Task.CompletedTask);
    }

    public void Dispose() => Show([]);

    private void Add(string key)
    {
        switch (key)
        {
            case HomeBlocks.PullRequests:
                PullRequests = new PullRequestPanel(Connection, services, showOther: false, panes.Opener) { AutoSelect = false, IsBeside = IsBeside, IsPageVisible = IsVisible };
                PullRequests.RowsChanged += OnRowsChanged;
                PullRequests.Lists.PropertyChanged += OnStateChanged;
                break;
            case HomeBlocks.Runs:
                PipelineRuns = new PipelineRunPanel(Connection, services, panes.Opener) { AutoSelect = false, IsBeside = IsBeside, IsPageVisible = IsVisible };
                PipelineRuns.Detail.IsPaneFocused = () => panes.IsDetailFocused;
                PipelineRuns.RowsChanged += OnRowsChanged;
                PipelineRuns.Detail.PropertyChanged += OnRunDetailChanged;
                PipelineRuns.PropertyChanged += OnStateChanged;
                break;
            case HomeBlocks.Approvals:
                // Decision 10: with deploy targets in the profile, the targets judge the approvals' newer run (read only
                // while an approval waits for me).
                ApprovalTargets = DeploymentApprovalTargets.For(Connection, services.Sync, services.Settings);
                ApprovalTargets?.IsBeside = IsBeside;
                ApprovalTargets?.IsPageVisible = IsVisible;

                // The runs before the approvals' own block or after it: an answered approval refreshes whichever is there.
                Approvals = new ApprovalPanel(Connection, services, () => PipelineRuns?.Refresh(), panes.Opener, ApprovalTargets) { AutoSelect = false, IsBeside = IsBeside, IsPageVisible = IsVisible };
                Approvals.RowsChanged += OnRowsChanged;
                Approvals.PropertyChanged += OnStateChanged;
                break;
            case HomeBlocks.WorkItems:
                WorkItems = new WorkItemPanel(Connection, services, panes.Opener) { AutoSelect = false, IsBeside = IsBeside, IsPageVisible = IsVisible };
                WorkItems.RowsChanged += OnRowsChanged;
                WorkItems.PropertyChanged += OnStateChanged;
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
                panel.Lists.PropertyChanged -= OnStateChanged;
                panel.Dispose();
                break;
            case HomeBlocks.Runs when PipelineRuns is { } panel:
                PipelineRuns = null;
                panel.RowsChanged -= OnRowsChanged;
                panel.Detail.PropertyChanged -= OnRunDetailChanged;
                panel.PropertyChanged -= OnStateChanged;
                panel.Dispose();
                break;
            case HomeBlocks.Approvals when Approvals is { } panel:
                var targets = ApprovalTargets;
                (Approvals, ApprovalTargets) = (null, null);
                panel.RowsChanged -= OnRowsChanged;
                panel.PropertyChanged -= OnStateChanged;
                panel.Dispose();
                targets?.Dispose();
                break;
            case HomeBlocks.WorkItems when WorkItems is { } panel:
                WorkItems = null;
                panel.RowsChanged -= OnRowsChanged;
                panel.PropertyChanged -= OnStateChanged;
                panel.Dispose();
                break;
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

    // The deploy targets are read while an approval waits (they judge its newer run), and let go when none does.
    private void OnRowsChanged(object? sender, EventArgs e)
    {
        ApprovalTargets?.IsNeeded = Approvals?.Rows.Listed > 0;
        RowsChanged?.Invoke(this, e);
    }

    private void OnSelectionChanged(object? sender, EventArgs e) => SelectionChanged?.Invoke(sender, e);

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e) => StateChanged?.Invoke(sender, e);

    private void OnRunDetailChanged(object? sender, PropertyChangedEventArgs e) => RunDetailChanged?.Invoke(sender, e);
}
