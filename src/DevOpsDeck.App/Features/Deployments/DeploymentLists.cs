using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// The deploy targets of one connection: part of the slice's public contract (the Deployments page, the Releases page and
/// the Sprints page lease it; home does not). One sync source (visible 30 s, background 5 min, key
/// <c>deployments/{projectId}</c>) reads the targets' runs and stages (<see cref="LoadDeployments"/>), and
/// <see cref="Targets"/> is each target's state worked out from them (<see cref="DeploymentRules"/>). Pages share one
/// instance per connection through <see cref="Acquire"/> (a <see cref="ConnectionShared{T}"/> lease). A connection
/// whose profile has no deploy targets reads nothing: its targets stay empty.
/// </summary>
public sealed partial class DeploymentLists : ConnectionList<DeploymentList>, IDisposable
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    /// <summary>How old what an action is compared with may be: a page that shows the targets reads them twice as often.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(1);

    /// <summary>How long a read for that may take (the rate limit can hold it back) before nothing is compared.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    private const string NotReadText = "The deploy targets were not read.";

    private static readonly ConnectionShared<DeploymentLists> _shared = new();

    private readonly SyncEngine _sync;
    private readonly StartedRuns _started;
    private readonly Func<CancellationToken, Task<DeploymentList>> _load;
    private readonly AnsweredApprovals _answered;
    private readonly ApprovalRounds _rounds;
    private readonly Dictionary<Guid, long> _firstAsked = [];
    private DeploymentList? _read;

    private DeploymentLists(ActiveConnection connection, SyncEngine sync)
        : base(connection, sync, new SyncSourceOptions(LoadDeployments.SourceKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.Runs, ReadsPartOfArea = true }, DeploymentsJsonContext.Default.DeploymentList)
    {
        _sync = sync;
        _started = StartedRuns.For(connection);
        _started.Time = sync.Time;
        _rounds = ApprovalRounds.For(connection, sync.Time);
        _load = _started.Marks.Wrap(ReadAsync);
        _answered = AnsweredApprovals.For(connection);
        _answered.Changed += OnAnswered;
        Source.Refreshed += (_, _) => HasRead = true;
        Hurry();
    }

    protected override Task<DeploymentList> LoadAsync(CancellationToken cancellationToken) =>
        _load(cancellationToken);

    // What the approvals' list just read of the pending approvals is not read again, except when a refresh was asked for.
    private async Task<DeploymentList> ReadAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset? readAt = null;
        var list = await LoadDeployments.RunAsync(Connection, Value, _started, cancellationToken, Join, _sync.IsRefused(Connection.Key, AccessArea.Approvals));
        return list with { ReadAt = readAt };

        ApprovalRound Join()
        {
            (var round, readAt) = _rounds.Join(this);
            return round;
        }
    }

    protected override void OnRefreshAsked() => _rounds.Outdate();

    /// <summary>Raised once a refresh (or the cached list) is applied to <see cref="Targets"/>.</summary>
    public event EventHandler? TargetsChanged;

    /// <summary>The last list read (or cached), or null before the first.</summary>
    public DeploymentList? Value { get; private set; }

    /// <summary>Each target's state, in profile order; empty before the first list.</summary>
    public IReadOnlyList<TargetDeployments> Targets { get; private set; } = [];

    /// <summary>Whether Azure DevOps was read since this instance started: until then <see cref="Value"/> is the cache's.</summary>
    public bool HasRead { get; private set; }

    /// <summary>The state of the target whose key is <paramref name="key"/> (ignoring case), or null.</summary>
    public TargetDeployments? Target(string? key) =>
        Targets.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The targets of <paramref name="connection"/> while a page shows them, else null; takes no lease.</summary>
    public static DeploymentLists? Peek(ActiveConnection connection) => _shared.Peek(connection);

    /// <summary>
    /// A lease on the targets of <paramref name="connection"/>: the first lease starts the source (call on the UI thread),
    /// the last one disposed stops it.
    /// </summary>
    public static ConnectionShared<DeploymentLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.Acquire(connection, () => new DeploymentLists(connection, sync));
    }

    /// <summary>
    /// Whether the targets shown were read after <paramref name="approvalId"/> was first asked about here: an earlier read
    /// says nothing about an approval that came after it. When none was, one is asked for at once.
    /// </summary>
    public bool IsReadSince(Guid approvalId)
    {
        if (!_firstAsked.TryGetValue(approvalId, out var before))
        {
            _firstAsked[approvalId] = before = _started.Marks.Started;

            // Nor does a list of approvals without it: the next read asks for them again.
            _rounds.OutdateWithout(approvalId);
        }

        if (!HasRead)
        {
            return false;
        }

        if (_started.Marks.Applied > before)
        {
            return true;
        }

        // One that started since is on its way (or failed, and the next one is on the schedule).
        if (_started.Marks.Started == before)
        {
            Source.RefreshNow();
        }

        return false;
    }

    /// <summary>
    /// Has the targets read at most <see cref="MaxAge"/> ago, reading them now when they are older or only the cache's, or
    /// <paramref name="readNow"/> says so whatever their age (Confirm on production). Null once they are; else why they are
    /// not, in words.
    /// </summary>
    public async Task<string?> ReadLatelyAsync(bool readNow, CancellationToken cancellationToken)
    {
        var isFresh = !readNow && HasRead && Source.LastError is null && Source.LastUpdated is { } read && Time.GetUtcNow() - read <= MaxAge;
        try
        {
            return isFresh || await Source.RefreshNowAsync().WaitAsync(MaxWait, Time, cancellationToken)
                ? Value is null ? NotReadText : null
                : Source.LastError ?? NotReadText;
        }
        catch (TimeoutException)
        {
            return "Reading the deploy targets took too long.";
        }
    }

    /// <summary>Shows a run the app just sent (<see cref="StartedRuns"/>) without waiting for a read.</summary>
    public void ShowStarted()
    {
        // What was read of a run before the app sent something to it says nothing any more.
        _rounds.Outdate();

        // Before the first list there is nothing to add to: it would show every target as empty.
        if (_read is not null)
        {
            Show(_read);
        }
    }

    /// <summary>Called when the last lease lets go (<see cref="ConnectionShared{T}"/>).</summary>
    public void Dispose() => _answered.Changed -= OnAnswered;

    private void OnAnswered(object? sender, EventArgs e) => ShowStarted();

    // While a run the app sent is unfinished, the list is read more often (only while a page shows it).
    private void Hurry() => Source.Hurry(StartedRuns.FastInterval, _started.FastUntil);

    protected override void Apply(DeploymentList value)
    {
        _started.Marks.OnApplied();
        Show(value);
    }

    private void Show(DeploymentList read)
    {
        // A list cached by an older version of the app holds stages that mean something else: show none until the
        // refresh reads them again (the loader keeps nothing of it either).
        var list = read.IsCurrent ? read : DeploymentList.Empty;
        _read = read;
        Value = read;
        var shown = DeploymentOverlay.WithAnswers(DeploymentOverlay.Apply(list, Connection.Profile, _started), _answered.Answer);
        Targets = DeploymentRules.StateOfAll(shown, Connection.Profile);
        Hurry();
        OnPropertyChanged(nameof(Targets));
        TargetsChanged?.Invoke(this, EventArgs.Empty);
    }
}
