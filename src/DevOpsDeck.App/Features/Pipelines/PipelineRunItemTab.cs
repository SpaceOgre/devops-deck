using System.Globalization;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// One pipeline run beside the selection (kind <see cref="PipelinesFeature.RunItemKind"/>, id the build id): its content is
/// the home page's own <see cref="PipelineRunDetailViewModel"/> with this one run selected, so
/// <see cref="PipelineRunDetailView"/> shows it. A read takes the row of my runs list when it holds the run and is shown
/// (no request, its stages too when the list read them), else reads the run by id
/// (<c>GET {project}/_apis/build/builds?buildIds={id}</c>, one request); a run without stages then has its timeline read
/// by the detail view model, as for a selected row (one request, plus one per approval that stopped a stage).
/// <para>
/// No list polls a run beside, so while its open job can still change (it runs, or waits to start in a run still in
/// progress: <see cref="JobLogViewModel.IsRunning"/>), the tab is shown and the window can be seen, it reads the run's timeline again every <see cref="PipelineRunLists.VisibleInterval"/> (the run list's own
/// interval; one request each time, and a running step's log when it has one), and stops when the job finishes, the job
/// is closed, the tab or the side pane is hidden, or the window is minimised. On a page the run's list does this.
/// </para>
/// </summary>
public sealed class PipelineRunItemTab : ItemTab<Snapshot<PipelineRunSnapshot>>, IPipelineDetailHost
{
    private readonly TimeProvider _time;
    private readonly AppVisibility _visibility;
    private readonly IAppLog _log;
    private readonly ListSightings _sightings;
    private PipelineRunRowViewModel? _row;
    private IReadOnlyList<PipelineRunRowViewModel> _rows = [];
    private CancellationTokenSource? _follow;

    /// <param name="id">The build id.</param>
    /// <param name="connection">The connection it is read from.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="opener">What opens links beside, or null.</param>
    /// <param name="panes">The window's pane focus: Ctrl+C copies a failed test's name only while the tab's pane has the
    /// keyboard. Null (a tab built alone): never.</param>
    public PipelineRunItemTab(int id, ActiveConnection connection, AppServices services, IItemOpener? opener = null, PaneFocus? panes = null)
        : base(RefOf(id, connection?.ItemProject), services?.Time!, $"Run {IdText(id)}", IdText(id), KindIcons.PipelineRun)
    {
        ArgumentNullException.ThrowIfNull(services);
        Opener = opener;
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        Id = id;
        _time = services.Time;
        _visibility = services.Sync.Visibility;
        _log = services.Log;
        _visibility.Changed += OnVisibilityChanged;
        KeepUp(_visibility, () => connection.Http.LastRateLimit, () => services.Actions.IsBusy);
        _sightings = ListSightings.For(connection);
        _sightings.ItemsSeen += OnSeen;
        Detail = new PipelineRunDetailViewModel(this, services.Actions, services.Launcher, services.Clipboard, () => _rows, services.Settings, () => services.Connection.Now(connection))
        {
            // A tab's cursor gets Ctrl+C only while its pane has the keyboard (beside, or in the main area).
            IsPaneFocused = panes is null ? null : () => panes.Side?.HasFocus(Ref) ?? panes.IsSideFocused,
            Claude = services.Claude,
            DeployTargets = services.DeployTargets,
            Top = { Tagging = TagContext.For(services, connection) },
        };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ErrorText))
            {
                Detail.Top.RefreshRead();
            }
        };
        Detail.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PipelineRunDetailViewModel.FooterKeys) or nameof(PipelineRunDetailViewModel.HasSelection))
            {
                OnPropertyChanged(nameof(FooterKeys));
            }

            if (e.PropertyName is nameof(PipelineRunDetailViewModel.EscHint))
            {
                OnPropertyChanged(nameof(EscHint));
            }
        };
        Detail.JobLog.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(JobLogViewModel.IsRunning) or nameof(JobLogViewModel.IsOpen))
            {
                Follow();
            }
        };
    }

    /// <summary>The run's keys for the footer while this tab is shown in the side pane with the focus.</summary>
    public override IReadOnlyList<FooterKey> FooterKeys => Detail.FooterKeys;

    /// <summary>What Esc does first here: back to the stages while a job's log is open.</summary>
    public override string? EscHint => Detail.EscHint;

    /// <summary>The run's build id.</summary>
    public int Id { get; }

    public override ActiveConnection Connection { get; }

    /// <summary>Opens the links of this tab's pane beside, right after this tab (the window's navigator); null: in the browser.</summary>
    public IItemOpener? Opener { get; }

    /// <summary>The run pane's view model, with this run selected once it is read.</summary>
    public PipelineRunDetailViewModel Detail { get; }

    public override object Content => Detail;

    /// <summary>The run pane's jobs, or the open job's steps (j/k and Enter in the side pane).</summary>
    public override IPaneLinks? Links => Detail.HasSelection ? Detail.Links : null;

    protected override bool StartContentAction(string name) => Detail.StartAction(name);

    protected override async Task ContentLoaded()
    {
        await Task.WhenAll(Detail.TimelineLoaded, Detail.PullRequestRead.Loaded);
        // Read only once the stages are known.
        await Detail.Picture.Loaded;
    }

    protected override void ShownChanged()
    {
        base.ShownChanged();
        if (IsShown)
        {
            // Shown again: a picture held back while the list was touched shows now.
            Detail.Picture.Release();
        }
        else
        {
            Detail.StopPreparing();
        }

        Follow();
    }

    protected override bool CanChange => _row?.Snapshot is { IsActive: true };

    // A list read with its stages brings them; a run read by id has its timeline read here, as the run list's poll would.
    protected override void ApplyBeat(Snapshot<PipelineRunSnapshot> data)
    {
        ArgumentNullException.ThrowIfNull(data);
        // The stages shown stay until the timeline is read again, also when the run has just finished, so nothing blinks,
        // moves or loses its place.
        var kept = data.Value.Stages is null ? _row?.Snapshot?.Stages : null;
        Apply(kept is null ? data : data with { Value = data.Value with { Stages = kept } });
        if (kept is null)
        {
            return;
        }

        if (data.Value.IsActive)
        {
            if (!IsFollowing && !Detail.IsLoadingTimeline)
            {
                Detail.ReadTimelineAgain();
            }
        }
        else if (Detail.IsLoadingTimeline)
        {
            // That read may have been answered before the run finished.
            Detail.ReadTimelineAgain(end =>
            {
                if (end != SelectionLoadEnd.Stopped && !IsDisposed)
                {
                    Detail.ReadTimelineAgain();
                }
            });
        }
        else
        {
            Detail.ReadTimelineAgain();
        }
    }

    // A run list saw this run: the dot and title follow at once; a change of state is read now (or when next shown).
    private void OnSeen(object? sender, IReadOnlyCollection<ItemRef> items)
    {
        if (!items.Contains(Ref) || _row?.Snapshot is not { } shown || _sightings.Latest(Ref) is not { Snapshot: PipelineRunSnapshot seen } sighting
            || sighting.At <= (_row.FetchedAt ?? DateTimeOffset.MinValue))
        {
            return;
        }

        if (!IsShown)
        {
            var row = new PipelineRunRowViewModel(Id, Connection.ItemProject);
            row.Update(seen, Now);
            Title = row.Title;
            Status = row.Status;
        }

        // A finished run may run again (its failed jobs rerun), so any other state counts.
        if (seen.State != shown.State || seen.Result != shown.Result)
        {
            CatchUp();
        }
    }

    DateTimeOffset IPipelineDetailHost.Now => Now;

    /// <inheritdoc />
    public (DateTimeOffset? At, bool Failed) LastRead => (ShownListReadAt, ErrorText is not null);

    /// <summary>Whether the tab reads its open job's timeline on the interval now.</summary>
    public bool IsFollowing => _follow is not null;

    /// <summary>The following loop: done once it stopped (no read can come from it after that). Tests wait on it.</summary>
    public Task Following { get; private set; } = Task.CompletedTask;

    private readonly ParkSignal _followPark = new();

    /// <summary>For tests: see <see cref="ParkSignal.ParkedAsync"/>, on the following loop's waits.</summary>
    internal Task<long> ParkedAsync(long after = 0) => _followPark.ParkedAsync(after);

    /// <summary>The item reference of the run with build id <paramref name="id"/>.</summary>
    public static ItemRef RefOf(int id, Guid? project = null) => new(PipelinesFeature.RunItemKind, IdText(id)) { Project = project };

    /// <summary>After an action on it: this tab reads it again, and my runs and the project's runs (those shown) refresh too.</summary>
    public void RefreshNow()
    {
        // Not Refresh(): a list row is from before the write, so the tab reads once the lists have refreshed.
        Reload();
        PipelineRunLists.Peek(Connection)?.RefreshNow();
        ProjectPipelineRunLists.Peek(Connection)?.RefreshNow();
    }

    protected override async Task<Snapshot<PipelineRunSnapshot>> ReadAsync(CancellationToken cancellationToken)
    {
        var lists = PipelineRunLists.Peek(Connection);
        return Listed(lists) is { } listed && lists?.Source.LastUpdated is { } fetchedAt && IsCurrent(fetchedAt) && MayTakeFrom(lists.Source, fetchedAt)
            ? new Snapshot<PipelineRunSnapshot>(listed, fetchedAt)
            : await ReadByIdAsync(cancellationToken);
    }

    protected override DateTimeOffset? ShownListReadAt =>
        PipelineRunLists.Peek(Connection) is { Source.IsInFront: true } lists && Listed(lists) is not null ? lists.Source.LastUpdated : null;

    protected override IEnumerable<Shared.Sync.ISyncSource> ShownListsHolding() =>
        PipelineRunLists.Peek(Connection) is { Source.IsInFront: true } lists && Listed(lists) is not null ? [lists.Source] : [];

    protected override async Task<Snapshot<PipelineRunSnapshot>> ReadByIdAsync(CancellationToken cancellationToken)
    {
        var runs = await Connection.Builds.ListRunsByIdAsync(Connection.Project, [Id], cancellationToken);
        return runs.FirstOrDefault(r => r.Id == Id) is { } run
            ? new Snapshot<PipelineRunSnapshot>(LoadPipelineRuns.Map(run), Now)
            : throw new AdoApiException(AdoErrorKind.NotFound, $"Azure DevOps returned no run {IdText(Id)}: it was deleted, or you may not read it.");
    }

    private PipelineRunSnapshot? Listed(PipelineRunLists? lists) => lists?.Find(Id);

    protected override void Apply(Snapshot<PipelineRunSnapshot> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        ItemFetchedAt = read.FetchedAt;
        var data = read.Value;
        var first = _row is null;
        var row = _row ??= new PipelineRunRowViewModel(Id, Connection.ItemProject);

        // A run read again without its stages has them read again by the pane (its NeedsTimeline).
        row.Update(data, Now, read.FetchedAt);
        row.RecordFetch(read.FetchedAt);
        if (first)
        {
            _rows = [row];
            Detail.Selected = row;
        }

        Name = row.Name;
        Title = row.Title;
        Status = row.Status;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            _visibility.Changed -= OnVisibilityChanged;
            _sightings.ItemsSeen -= OnSeen;
            StopFollowing();
            Detail.Dispose();
        }

        base.Dispose(disposing);
    }

    private void OnVisibilityChanged(object? sender, EventArgs e) => Follow();

    // Starts or stops reading the timeline on the run list's interval, as the open job runs and the tab is seen.
    private void Follow()
    {
        var wanted = IsShown && !IsDisposed && _visibility.IsWindowVisible && Detail.JobLog.IsRunning;
        if (wanted == _follow is not null)
        {
            return;
        }

        if (wanted)
        {
            _follow = new CancellationTokenSource();
            var token = _follow.Token;
            Following = _followPark.RunAsync(() => FollowAsync(token));
        }
        else
        {
            StopFollowing();
        }
    }

    private void StopFollowing()
    {
        _follow?.Cancel();
        _follow?.Dispose();
        _follow = null;
    }

    private async Task FollowAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                // The timer is set before the park is told, so a test that advances the clock once parked ends this wait.
                await _followPark.WaitAsync(Task.Delay(PipelineRunLists.VisibleInterval, _time, cancellationToken));
            }
            catch (OperationCanceledException)
            {
                return; // Stopped: hidden, closed, finished or disposed.
            }

            // The delay may have ended just as the tab was hidden or the window minimised: its continuation then waited
            // for the UI thread behind the stop. No read then (a review finding).
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                if (!Detail.IsLoadingTimeline)
                {
                    Detail.ReadTimelineAgain();
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A read that throws must not end following: the next interval reads again (a failed request is the
                // pane's error line, not a throw; this is anything else).
                _log.Warning("pipelines", $"Following run {IdText(Id)}'s job: {ex.GetType().Name}");
            }
        }
    }

    private static string IdText(int id) => id.ToString(CultureInfo.InvariantCulture);
}
