using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// One deploy approval beside the selection (kind <see cref="PipelinesFeature.ApprovalItemKind"/>, id the approval's GUID):
/// its content is the home page's own <see cref="ApprovalDetailViewModel"/> with this one approval selected, so
/// <see cref="ApprovalDetailView"/> shows it. A read takes the row of the list of approvals waiting for me when it holds it
/// and is shown (no request), else reads it by id (<see cref="LoadApprovals.ByIdAsync"/>: the approval, its run, the
/// pipeline's newer runs, the timelines, its check suite and configuration: six requests without a newer run). While it waits
/// for an answer the profile's deploy targets are read too, as for the lists: they say what approving puts over what.
/// </summary>
public sealed class ApprovalItemTab : ItemTab<Snapshot<ApprovalSnapshot>>, IPipelineDetailHost
{
    private readonly AnsweredApprovals _answered;
    private ApprovalRowViewModel? _row;
    private IReadOnlyList<ApprovalRowViewModel> _rows = [];
    private ApprovalSnapshot? _shown;
    private bool _readFailed;
    private readonly IApprovalTargetsLease? _targets;

    public ApprovalItemTab(Guid id, ActiveConnection connection, AppServices services, IItemOpener? opener = null)
        : base(RefOf(id), services?.Time!, "Approval", "Approval", KindIcons.Approval)
    {
        ArgumentNullException.ThrowIfNull(services);
        Opener = opener;
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        Id = id;
        Status = StatusKind.Waiting;
        Detail = new ApprovalDetailViewModel(this, services.Actions, services.Launcher, services.Clipboard, () => _rows, AfterAnswer)
        {
            DeployTargets = services.DeployTargets,
            News = new ApprovalNews(Connection, services.ApprovalContents, services.Time, services.Sync.Visibility) { IsShown = false },
        };
        PropertyChanged += OnReadFailed;
        _answered = AnsweredApprovals.For(Connection);
        _answered.Time = services.Time;
        _answered.Changed += OnAnswered;
        _targets = services.DeployTargets.ApprovalsOf(Connection);
        _targets?.Changed += OnTargetsChanged;
        KeepUp(services.Sync.Visibility, () => connection.Http.LastRateLimit, () => services.Actions.IsBusy);
    }

    // A finished run's timeline changes only when the run is rerun: a poll does not read it again, F5 does.
    private readonly Dictionary<int, FinishedTimeline> _finishedTimelines = [];

    protected override bool CanChange => _shown?.Status is ApproverStatus.Pending or ApproverStatus.NotYet;

    /// <summary>The approval's id.</summary>
    public Guid Id { get; }

    public ActiveConnection Connection { get; }

    /// <summary>Opens the links of this tab's pane beside, right after this tab (the window's navigator); null: in the browser.</summary>
    public IItemOpener? Opener { get; }

    /// <summary>The approval pane's view model, with this approval selected once it is read.</summary>
    public ApprovalDetailViewModel Detail { get; }

    public override object Content => Detail;

    public override Shared.Panes.IPaneLinks? Links => Detail.HasSelection ? Detail.Links : null;

    protected override bool StartContentAction(string name) => Detail.StartAction(name);

    DateTimeOffset IPipelineDetailHost.Now => Now;

    /// <summary>A shown list that holds it, and this tab's own read.</summary>
    public (DateTimeOffset? At, bool Failed) LastRead => (ShownListReadAt, ErrorText is not null);

    /// <summary>The item reference of approval <paramref name="id"/>.</summary>
    public static ItemRef RefOf(Guid id) => new(PipelinesFeature.ApprovalItemKind, id.ToString("D"));

    /// <summary>After an answer: this tab reads it again, and the approvals waiting for me (if shown) refresh too.</summary>
    public void RefreshNow()
    {
        // My answer shows at once (AnsweredApprovals); the read follows the lists' refresh.
        Reload();
        ApprovalLists.Peek(Connection)?.RefreshNow();
    }

    protected override async Task<Snapshot<ApprovalSnapshot>> ReadAsync(CancellationToken cancellationToken)
    {
        var lists = ApprovalLists.Peek(Connection);
        return Listed(lists) is { } listed && lists?.Source.LastUpdated is { } fetchedAt && IsCurrent(fetchedAt)
            ? new Snapshot<ApprovalSnapshot>(listed, fetchedAt)
            : await ReadByIdAsync(cancellationToken);
    }

    protected override Task<Snapshot<ApprovalSnapshot>> ReadByIdAsync(CancellationToken cancellationToken)
    {
        _finishedTimelines.Clear();
        return ReadKeepingTimelinesAsync(cancellationToken);
    }

    protected override async Task<Snapshot<ApprovalSnapshot>> BeatReadAsync(CancellationToken cancellationToken) =>
        ApprovalLists.Peek(Connection) is { Source: { IsPageVisible: true, LastUpdated: { } at } } lists && Listed(lists) is { } listed && IsCurrent(at)
            ? new Snapshot<ApprovalSnapshot>(listed, at)
            : await ReadKeepingTimelinesAsync(cancellationToken);

    private async Task<Snapshot<ApprovalSnapshot>> ReadKeepingTimelinesAsync(CancellationToken cancellationToken) =>
        new(await LoadApprovals.ByIdAsync(Connection, Id, cancellationToken, _finishedTimelines), Now);

    protected override DateTimeOffset? ShownListReadAt =>
        ApprovalLists.Peek(Connection) is { Source.IsPageVisible: true } lists && Listed(lists) is not null ? lists.Source.LastUpdated : null;

    protected override IEnumerable<Shared.Sync.ISyncSource> ShownListsHolding() =>
        ApprovalLists.Peek(Connection) is { Source.IsPageVisible: true } lists && Listed(lists) is not null ? [lists.Source] : [];

    // Only one the latest refresh read in full, which can then be answered; else the tab reads it by id.
    private ApprovalSnapshot? Listed(ApprovalLists? lists) => lists is { Value: { } value, Source.LastError: null }
        ? value.Approvals.Concat(value.Others ?? []).FirstOrDefault(a => a.Id == Id && a.Details == ApprovalReadState.Read)
        : null;

    // The targets' verdict belongs to what is shown: without it the approval cannot be answered.
    protected override Task ContentLoaded() => _targets?.WhenReadAsync() ?? Task.CompletedTask;

    protected override void ShownChanged()
    {
        base.ShownChanged();
        _targets?.IsPageVisible = IsShown;
        Detail.News.IsShown = IsShown;
    }

    // As the lists show it: my answer, and the deploy targets' verdict (ApprovalRules.WithTargets, the one place for it).
    private ApprovalSnapshot Judged(ApprovalSnapshot read)
    {
        var data = ApprovalRules.WithTargets(_answered.Apply(read), _targets);
        return _readFailed ? data with { Details = ApprovalReadState.Failed, TargetsNotRead = false } : data;
    }

    // A failed read keeps what the tab showed, which then no longer counts as read.
    private void OnReadFailed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ErrorText) && ErrorText is not null && _shown is { } shown && _row is { } row)
        {
            _readFailed = true;
            row.Update(Judged(shown), Now);
        }

        if (e.PropertyName == nameof(ErrorText))
        {
            Detail.Top.RefreshRead();
        }
    }

    protected override void Apply(Snapshot<ApprovalSnapshot> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        _readFailed = false;
        Show(read);
    }

    private void Show(Snapshot<ApprovalSnapshot> read)
    {
        ItemFetchedAt = read.FetchedAt;
        _shown = _answered.Apply(read.Value);

        // The targets are read while it waits for an answer, more often while this tab is shown.
        _targets?.IsNeeded = _shown is { Status: ApproverStatus.Pending, Answer: null };
        var data = Judged(_shown);
        var first = _row is null;
        var row = _row ??= new ApprovalRowViewModel(Id);
        row.Update(data, Now);
        row.RecordFetch(read.FetchedAt);
        if (first)
        {
            _rows = [row];
            Detail.Selected = row;
        }

        Name = row.Name;
        ShortLabel = data.ShortLabel;
        Title = row.Title;
        Status = data.Status switch
        {
            ApproverStatus.Pending or ApproverStatus.NotYet => StatusKind.Waiting,
            ApproverStatus.Approved => StatusKind.Succeeded,
            ApproverStatus.TimedOut => StatusKind.Waiting,
            _ => StatusKind.Neutral,
        };
    }

    // My answer (from this tab or any other view) shows at once, also when no read follows or it fails.
    private void OnAnswered(object? sender, EventArgs e) => ShowAgain();

    private void OnTargetsChanged(object? sender, EventArgs e) => ShowAgain();

    private void ShowAgain()
    {
        if (_shown is { } shown && _row is { } row && !IsDisposed)
        {
            Show(new Snapshot<ApprovalSnapshot>(shown, row.FetchedAt ?? Now));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            _answered.Changed -= OnAnswered;
            _targets?.Changed -= OnTargetsChanged;
            _targets?.Dispose();
            Detail.Dispose();
        }

        base.Dispose(disposing);
    }

    // An answer can start the run's next stage: my runs list (if shown) refreshes too.
    private void AfterAnswer() => PipelineRunLists.Peek(Connection)?.RefreshNow();
}
