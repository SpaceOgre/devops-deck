using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>The Pipelines view's actions on one pipeline.</summary>
public static class PipelineListActions
{
    /// <summary>Run new on the selected pipeline, at its default branch (no key: it starts a build).</summary>
    public static readonly ActionDescriptor RunNew = new("pipeline-run-new", "Pipeline: run new…", "Run new…", string.Empty)
    {
        ToolTipLabel = "Run the pipeline at a branch: opens the dialog, sends nothing yet",
        Icon = "Icon.Play",
        Main = 1,
    };

    /// <summary>The pipeline's page in the browser.</summary>
    public static readonly ActionDescriptor Open = new(MenuEntry.OpenAction, "Pipeline: open in browser", "Open in browser", "O") { Icon = "Icon.External", Main = 2 };

    /// <summary>Copies the pipeline's id (the definition's, as in its address).</summary>
    public static ActionDescriptor CopyId { get; } = CopyActions.Id("Pipeline", "the pipeline's id");

    /// <summary>Copies the link to the pipeline's page.</summary>
    public static ActionDescriptor CopyLink { get; } = CopyActions.Link("Pipeline", "the pipeline's");

    public static IReadOnlyList<ActionDescriptor> All { get; } = [RunNew, Open, CopyId, CopyLink];
}

/// <summary>
/// The selected pipeline of the Pipelines view: its latest runs as read with the list, its queue state, its recent runs
/// (one Builds - List of its own, read when it is selected), and Run new (refused for a deploy pipeline, as on a run).
/// A recent run opens beside on Enter or a click (in the browser with Shift+Enter).
/// </summary>
public sealed partial class PipelineDetailViewModel : ObservableObject, IPaneRefresh, IDisposable
{
    private readonly PipelineListPanel _panel;
    private readonly IUrlLauncher _launcher;
    private readonly BoundActions<PipelineSummary> _bound;
    private readonly RunNewStarter _runNew;
    private Task _preparing = Task.CompletedTask;

    public PipelineDetailViewModel(PipelineListPanel panel, ActionPipeline actions, IUrlLauncher launcher, ITextClipboard clipboard, Func<IReadOnlyList<PipelineRowViewModel>> rows, Func<ActiveConnection?> current)
    {
        _panel = panel ?? throw new ArgumentNullException(nameof(panel));
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(clipboard);
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        Selection = new RowSelection<PipelineRowViewModel>(rows ?? throw new ArgumentNullException(nameof(rows)), row => row.Id);
        Selection.SelectionChanged += OnSelectionChanged;
        Selection.SelectedRowChanged += OnSelectedRowChanged;
        Links = new LinkCursor(OpenRunAsync, OpenRunInBrowserAsync);
        _runNew = new RunNewStarter(() => new RunNewContext(_panel.Connection, actions, _launcher, () => _panel.Opener, current, null, ReadRuns));
        _runNew.PropertyChanged += (_, _) => OnPropertyChanged(nameof(RunNewPreparing));
        _bound = new BoundActions<PipelineSummary>(actions, () => Selected?.Summary, connection: () => _panel.Connection);
        RunNewAction = _bound.Add(
            PipelineListActions.RunNew,
            pipeline => PipelineListRules.CheckRunNew(pipeline, _panel.Connection.Profile),
            pipeline => PrepareRunNew(pipeline));
        OpenAction = _bound.Add(
            PipelineListActions.Open,
            null,
            pipeline => ActionRequest.OpenInBrowser(pipeline.Name, "the pipeline's page", RunPipelineRules.PipelinePage(_panel.Connection, pipeline.Id), _launcher.OpenAsync));
        CopyIdAction = _bound.Add(PipelineListActions.CopyId, null, pipeline =>
        {
            var id = CopiedId.Of(pipeline.Id);
            return ActionRequest.Copy($"the id of {pipeline.Name}", id, $"Copied {id}", clipboard.SetTextAsync);
        });
        CopyLinkAction = _bound.Add(PipelineListActions.CopyLink, null, pipeline => ActionRequest.Copy(
            $"the link to {pipeline.Name}",
            RunPipelineRules.PipelinePage(_panel.Connection, pipeline.Id).AbsoluteUri,
            $"Copied the link to {pipeline.Name}",
            clipboard.SetTextAsync));
    }

    /// <summary>The selection, moved by j/k and kept when the list changes.</summary>
    public RowSelection<PipelineRowViewModel> Selection { get; }

    public PipelineRowViewModel? Selected => Selection.Selected;

    public bool HasSelection => Selection.HasSelection;

    /// <summary>The selected pipeline's recent runs, newest first (each opens beside).</summary>
    public ObservableCollection<PipelineRunRowViewModel> RecentRuns { get; } = [];

    /// <summary>The recent runs' read: loading, or why it failed.</summary>
    public SelectionLoad Recent { get; } = new();

    /// <summary>"No runs yet." once read and empty; else null.</summary>
    public string? NoRecentRunsText => !Recent.IsLoading && Recent.Error is null && Selected is not null && RecentRuns.Count == 0 && _recentFor == Selected.Id
        ? "No runs yet."
        : null;

    /// <summary>The recent runs as links (j/k in the pane, Enter opens beside).</summary>
    public LinkCursor Links { get; }

    public BoundAction RunNewAction { get; }

    public BoundAction OpenAction { get; }

    public BoundAction CopyIdAction { get; }

    public BoundAction CopyLinkAction { get; }

    /// <summary>While Run new reads the pipeline: "Reading … for Run new…".</summary>
    public string? RunNewPreparing => _runNew.Preparing;

    /// <summary>What needs attention first: that it is paused or disabled; else null.</summary>
    public PaneAttention? Attention => Selected?.Summary is { } pipeline
        ? PaneAttention.Of(pipeline.QueueState == PipelineQueueState.Paused ? StatusKind.Waiting : StatusKind.Neutral, [PipelineListRules.QueueStateText(pipeline.QueueState)])
        : null;

    /// <summary>The latest read of the list or of the recent runs failed: the time in the header stands out.</summary>
    public bool IsReadOld => HasSelection && (_panel.LastReadFailed || Recent.Failed);

    /// <summary>The pane's own line of More.</summary>
    public IReadOnlyList<MenuEntry> More => HasSelection ? [MenuEntry.For(CopyIdAction), MenuEntry.For(CopyLinkAction), MenuEntry.For(OpenAction)] : [];

    /// <summary>The selected pipeline's folder, as its group is titled.</summary>
    public string FolderText => Selected is { } row ? PipelineListRules.FolderTitle(row.Folder) : string.Empty;

    private int? _recentFor;

    // The latest run the recent runs were read with: a list refresh that shows another reads them again.
    private (int Id, RunState State, RunResult Result)? _recentLatest;

    // The row's time once they were read: a later one is a list refresh.
    private DateTimeOffset _recentReadAt;

    private static (int, RunState, RunResult)? LatestOf(PipelineRowViewModel? row) =>
        row?.Summary?.Latest is { } run ? (run.Id, run.State, run.Result) : null;

    /// <summary>Starts a named action on the selected pipeline; false when unknown or not possible.</summary>
    public bool StartAction(string name) => _bound.Start(name);

    internal bool CanStart(string name) => _bound.CanRun(name);

    /// <summary>Completes once Run new's read and the recent runs' read have ended (tests and screenshots wait for it).</summary>
    public async Task WhenLoadedAsync()
    {
        await _preparing;
        await Recent.Loaded;
    }

    /// <summary>Stops Run new's read of its pipeline, if one is under way (the view or page left).</summary>
    public void StopRunNew() => _runNew.Stop();

    public void Dispose()
    {
        _runNew.Dispose();
        Recent.Dispose();
        Selection.SelectionChanged -= OnSelectionChanged;
        Selection.SelectedRowChanged -= OnSelectedRowChanged;
        Selection.Dispose();
    }

    private Task<ActionRequest?> PrepareRunNew(PipelineSummary pipeline)
    {
        var preparing = _runNew.Prepare(pipeline.Id, pipeline.Name, null, _panel.RefreshAfterRunNew);
        _preparing = preparing;
        return preparing;
    }

    /// <summary>
    /// Reads the selected pipeline's recent runs again (Refresh, F5, after Run new; a failed read is tried again), keeping
    /// those shown until the answer replaces them.
    /// </summary>
    public void ReadRecentRunsAgain() => ReadRecentRuns(again: true);

    public bool RefreshInPane(long since)
    {
        if (Selected is null || Recent.StartedSince(since))
        {
            return false;
        }

        ReadRecentRunsAgain();
        return true;
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelection));
        Shown();
        ReadRecentRuns(again: false);
    }

    private void OnSelectedRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        Shown();

        // A list refresh that shows another latest run, or the same in another state, reads the recent runs again; a
        // poll that shows the same reads nothing, unless one of the runs shown is still going.
        if (Selected is not { } row || _recentFor != row.Id || Recent.IsLoading)
        {
            return;
        }

        if ((e.PropertyName == nameof(PipelineRowViewModel.Summary) && LatestOf(row) != _recentLatest)
            || (e.PropertyName == nameof(PipelineRowViewModel.FetchedAt)
                && row.FetchedAt > _recentReadAt
                && RecentRuns.Any(r => r.Snapshot is { IsActive: true })))
        {
            ReadRecentRuns(again: true);
        }
    }

    // The pane's facts and actions follow the selected row (a refresh updates it in place).
    private void Shown()
    {
        OnPropertyChanged(nameof(Attention));
        OnPropertyChanged(nameof(More));
        RefreshRead();
        OnPropertyChanged(nameof(FolderText));
        _bound.Refresh();
    }

    // The runs Run new offers branches from beside the lists the app holds: the recent runs read for this pipeline.
    private IEnumerable<PipelineRunSnapshot> ReadRuns() =>
        _recentFor is { } id && id == Selected?.Id ? [.. RecentRuns.Select(r => r.Snapshot).OfType<PipelineRunSnapshot>()] : [];

    private void ReadRecentRuns(bool again)
    {
        if (!again || Selected?.Id != _recentFor)
        {
            RecentRuns.Clear();
            Links.Reset([]);
            _recentFor = null;
            RecentChanged();
        }

        if (Selected is not { } row)
        {
            Recent.Stop();
            return;
        }

        var connection = _panel.Connection;
        var id = row.Id;
        var latest = LatestOf(row);

        // Chosen by the filter as it is typed in: wait until the box has been still, so a keystroke sends no request.
        var waitForFilter = _panel.SelectingByFilter;
        Recent.Start(
            async ct =>
            {
                while (waitForFilter && _panel.FilterQuietAt - _panel.Now is { Ticks: > 0 } wait)
                {
                    await Task.Delay(wait, _panel.Time, ct);
                }

                return await connection.Builds.ListDefinitionRunsAsync(connection.Project, [id], null, PipelineListRules.RecentRuns, cancellationToken: ct);
            },
            builds =>
            {
                var now = _panel.Now;
                RecentRuns.Clear();
                foreach (var build in builds)
                {
                    var run = new PipelineRunRowViewModel(build.Id, connection.ItemProject);
                    run.Update(LoadPipelineRuns.Map(build), now);
                    RecentRuns.Add(run);
                }

                _recentFor = id;
                _recentReadAt = row.FetchedAt > now ? row.FetchedAt.Value : now;
                _recentLatest = latest;
                row.RecordFetch(now);
                Links.Reset(RecentRuns, keep: true, sameLink: (a, b) => a is PipelineRunRowViewModel x && b is PipelineRunRowViewModel y && x.Id == y.Id);
                RecentChanged();
            },
            "Could not read the pipeline's recent runs",
            _ => RecentChanged());
    }

    /// <summary>The list was read again, or could not be.</summary>
    internal void RefreshRead() => OnPropertyChanged(nameof(IsReadOld));

    private void RecentChanged()
    {
        OnPropertyChanged(nameof(NoRecentRunsText));
        RefreshRead();
    }

    private Task OpenRunAsync(object value)
    {
        if (value is PipelineRunRowViewModel run)
        {
            if (_panel.Opener is { } opener)
            {
                opener.OpenBeside(((IPaneSubject)run).Ref);
                return Task.CompletedTask;
            }

            return OpenRunInBrowserAsync(value);
        }

        return Task.CompletedTask;
    }

    private Task OpenRunInBrowserAsync(object value) =>
        value is PipelineRunRowViewModel { Snapshot: { } run }
            ? _launcher.OpenAsync(PipelineRunAddress.Url(_panel.Connection, run))
            : Task.CompletedTask;
}
