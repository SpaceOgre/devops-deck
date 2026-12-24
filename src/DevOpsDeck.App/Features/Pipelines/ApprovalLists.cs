using System.Collections.ObjectModel;
using System.ComponentModel;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The deploy approvals of one connection, waiting for me and for others: part of the slice's public contract. One sync source (visible
/// 30 s, background 5 min) diffed in place into <see cref="Rows"/>, so selection and scroll survive a refresh. Pages
/// share one instance per connection through <see cref="Acquire"/> (a <see cref="ConnectionShared{T}"/> lease).
/// </summary>
public sealed partial class ApprovalLists : ConnectionList<ApprovalList>, IPipelineDetailHost, IDisposable
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    private static readonly ConnectionShared<ApprovalLists> _shared = new();

    private readonly AnsweredApprovals _answered;
    private readonly ApprovalRounds _rounds;
    private readonly List<IApprovalTargets> _targets = [];
    private readonly HashSet<object> _wantOthers = [];
    // The set is the UI thread's; the refresh reads only the flag.
    private volatile bool _othersWanted;
    private ApprovalList? _notificationApprovals;

    private ApprovalLists(ActiveConnection connection, SyncEngine sync)
        : base(connection, sync, new SyncSourceOptions(LoadApprovals.SourceKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.Approvals }, ApprovalsJsonContext.Default.ApprovalList, readsWhileHidden: true)
    {
        _rounds = ApprovalRounds.For(connection, sync.Time);
        _answered = AnsweredApprovals.For(connection);
        _answered.Time = sync.Time;
        _answered.Changed += OnAnswered;
    }

    // What the deploy targets just read of the pending approvals is not read again, except when a refresh was asked for.
    protected override async Task<ApprovalList> LoadAsync(CancellationToken cancellationToken)
    {
        var (round, readAt) = _rounds.Join(this);
        return await LoadApprovals.RunAsync(Connection, Value, _othersWanted, cancellationToken, round) with { ReadAt = readAt };
    }

    protected override void OnRefreshAsked() => _rounds.Outdate();

    protected override async Task<ApprovalList> LoadWhileHiddenAsync(CancellationToken cancellationToken) =>
        _notificationApprovals = await LoadApprovals.ForNotificationsAsync(Connection, _notificationApprovals, Value, cancellationToken);

    /// <summary>Raised once a refresh is applied: the moment to keep a selection.</summary>
    public event EventHandler? RowsChanged;

    /// <summary>The last list read (or cached), or null before the first.</summary>
    public ApprovalList? Value { get; private set; }

    public (DateTimeOffset? At, bool Failed) LastRead => (Source.LastUpdated, Source.LastError is not null);

    /// <summary>The approvals waiting for me, the one waiting longest first.</summary>
    public ObservableCollection<ApprovalRowViewModel> Rows { get; } = [];

    /// <summary>The approvals waiting for others, the one waiting longest first (the Deployments page's second group).</summary>
    public ObservableCollection<ApprovalRowViewModel> OtherRows { get; } = [];

    /// <summary>The read the others' group waits for, started when it opens; completed otherwise.</summary>
    public Task OthersRead { get; private set; } = Task.CompletedTask;

    /// <summary>The lists of <paramref name="connection"/> while a page shows them, else null; takes no lease (an item tab reads a row from them).</summary>
    public static ApprovalLists? Peek(ActiveConnection connection) => _shared.Peek(connection);

    /// <summary>
    /// A lease on the approvals of <paramref name="connection"/>: the first lease starts the source (call on the UI
    /// thread), the last one disposed stops it.
    /// </summary>
    public static ConnectionShared<ApprovalLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.Acquire(connection, () => new ApprovalLists(connection, sync));
    }

    /// <summary>
    /// Judges the approvals' newer runs by <paramref name="targets"/> until the returned handle is disposed;
    /// with several (each page that was opened keeps its own), the latest that is needed (<see cref="IApprovalTargets.IsNeeded"/>)
    /// wins: they read the same targets. The rows are worked out again at once and whenever the targets change.
    /// </summary>
    public IDisposable UseTargets(IApprovalTargets targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        _targets.Add(targets);
        targets.Changed += OnTargetsChanged;
        Reapply();
        return new TargetsHandle(this, targets);
    }

    /// <summary>
    /// Whether <paramref name="owner"/> shows the others' rows now (its group is open and its page shown): while someone
    /// does, a refresh reads their runs, stages and checks. The first one reads at once.
    /// </summary>
    public void WantOthers(object owner, bool wanted)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var had = _wantOthers.Count > 0;
        _ = wanted ? _wantOthers.Add(owner) : _wantOthers.Remove(owner);
        _othersWanted = _wantOthers.Count > 0;
        if (!had && _othersWanted && Value is not { OthersRead: true })
        {
            OthersRead = Source.RefreshNowAsync();
        }
    }

    protected override void Apply(ApprovalList value)
    {
        // An approval I answered waits for me no longer, whatever a list read before says.
        var list = Unanswered(value);
        Value = list;
        var now = Time.GetUtcNow();
        Apply(Rows, [.. list.Approvals.Select(a => Judged(Current(a)))], now);
        Apply(OtherRows, [.. (list.Others ?? []).Select(a => Judged(Current(a)))], now);
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>An approval as read, as every row shows it: with my answer and the deploy targets' verdict.</summary>
    public ApprovalSnapshot Judged(ApprovalSnapshot approval) =>
        // A hidden page's targets judge nothing. With none needed the approvals of a deploy pipeline count as not read.
        ApprovalRules.WithTargets(_answered.Apply(approval), _targets.LastOrDefault(t => t.IsNeeded) ?? _targets.LastOrDefault());

    private ApprovalList Unanswered(ApprovalList list)
    {
        var others = list.Others?.Where(a => !_answered.IsAnswered(a.Id)).ToList();
        var removed = (list.Others?.Count ?? 0) - (others?.Count ?? 0);
        return removed == 0 && list.Approvals.All(a => !_answered.IsAnswered(a.Id))
            ? list
            : list with
            {
                Approvals = [.. list.Approvals.Where(a => !_answered.IsAnswered(a.Id))],
                Others = others,
                OthersTotal = Math.Max(0, list.OthersTotal - removed),
            };
    }

    private void OnAnswered(object? sender, EventArgs e)
    {
        _rounds.Outdate();
        Reapply();
    }

    /// <summary>Called when the last lease lets go (<see cref="ConnectionShared{T}"/>).</summary>
    public void Dispose() => _answered.Changed -= OnAnswered;

    // Details count only from the latest refresh (ApprovalRules.WithTargets adds: only while the targets are read too).
    private ApprovalSnapshot Current(ApprovalSnapshot approval) =>
        Source.LastError is not null ? approval with { Details = ApprovalReadState.Failed } : approval;

    private void Apply(ObservableCollection<ApprovalRowViewModel> rows, IReadOnlyList<ApprovalSnapshot> approvals, DateTimeOffset now) =>
        KeyedListDiffer.ApplyRows(
            rows,
            approvals,
            row => row.Id,
            approval => approval.Id,
            id => new ApprovalRowViewModel(id, Connection.ItemProject),
            (row, approval) =>
            {
                row.Update(approval, now);
                row.RecordFetch(Source.LastUpdated);
            });

    private void Reapply()
    {
        if (Value is { } value)
        {
            Apply(value);
        }
    }

    private void OnTargetsChanged(object? sender, EventArgs e) => Reapply();

    private void StopUsing(IApprovalTargets targets)
    {
        if (_targets.Remove(targets))
        {
            targets.Changed -= OnTargetsChanged;
            Reapply();
        }
    }

    protected override void OnSourceChanged(PropertyChangedEventArgs e)
    {
        base.OnSourceChanged(e);
        if (e?.PropertyName == nameof(SyncSource<ApprovalList>.LastError))
        {
            Reapply();
        }
    }

    private sealed class TargetsHandle(ApprovalLists lists, IApprovalTargets targets) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                lists.StopUsing(targets);
            }
        }
    }
}
