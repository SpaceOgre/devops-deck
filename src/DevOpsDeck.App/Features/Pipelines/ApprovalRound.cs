using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// What the approvals and the deploy targets both read of the pending approvals in one round of polling: the list itself,
/// the runs waiting and their timelines, each sent once. Which round a list reads in is <see cref="ApprovalRounds.Join"/>'s.
/// A failed read reaches both and is not kept.
/// </summary>
public sealed class ApprovalRound
{
    private readonly ActiveConnection _connection;
    private readonly SharedRead<IReadOnlyList<Approval>> _pending;
    private readonly Lock _lock = new();
    private readonly Dictionary<int, Task<IReadOnlyList<Build>>> _runs = [];
    private readonly Dictionary<int, SharedRead<Timeline>> _timelines = [];
    private readonly TimeProvider _time;

    public ApprovalRound(ActiveConnection connection, TimeProvider time)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        StartedAt = time.GetUtcNow();
        _pending = new(async () =>
        {
            try
            {
                return Pending = await connection.Approvals.ListPendingAsync(connection.Project, ApprovalRules.ListTop, CancellationToken.None);
            }
            catch
            {
                HasFailed = true;
                throw;
            }
        }, time);
    }

    /// <summary>When its first list asked: nothing in it was read before.</summary>
    public DateTimeOffset StartedAt { get; }

    /// <summary>Whether its list of pending approvals could not be read: nobody joins it any more.</summary>
    internal bool HasFailed { get; private set; }

    /// <summary>The pending approvals it read; null before.</summary>
    internal IReadOnlyList<Approval>? Pending { get; private set; }

    /// <summary>The project's pending approvals (at most <see cref="ApprovalRules.ListTop"/>).</summary>
    public Task<IReadOnlyList<Approval>> PendingAsync(CancellationToken cancellationToken) => _pending.GetAsync(cancellationToken);

    /// <summary>The runs <paramref name="ids"/>: in one call, or none when this round read each of them already. One Azure DevOps does not have is left out.</summary>
    public async Task<IReadOnlyList<Build>> RunsAsync(IReadOnlyCollection<int> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        List<Task<IReadOnlyList<Build>>> reads;
        lock (_lock)
        {
            if (ids.Any(id => !_runs.TryGetValue(id, out var known) || known.IsFaulted || known.IsCanceled))
            {
                var read = _connection.Builds.ListRunsByIdAsync(_connection.Project, ids, CancellationToken.None);
                foreach (var id in ids)
                {
                    _runs[id] = read;
                }

                // A failure is seen here too: everyone who waited may have stopped waiting.
                _ = read.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            }

            reads = [.. ids.Select(id => _runs[id]).Distinct()];
        }

        var runs = new List<Build>();
        foreach (var read in reads)
        {
            runs.AddRange(await read.WaitAsync(cancellationToken));
        }

        return [.. runs.Where(r => ids.Contains(r.Id)).DistinctBy(r => r.Id)];
    }

    /// <summary>
    /// A run's timeline. A finished run's (<paramref name="isCompleted"/>) is always read anew: the lists keep it for good,
    /// and one read earlier in the round may be from before it finished.
    /// </summary>
    public Task<Timeline> TimelineAsync(int runId, bool isCompleted, CancellationToken cancellationToken)
    {
        if (isCompleted)
        {
            return _connection.Builds.GetTimelineAsync(_connection.Project, runId, cancellationToken);
        }

        SharedRead<Timeline>? read;
        lock (_lock)
        {
            if (!_timelines.TryGetValue(runId, out read))
            {
                _timelines[runId] = read = new(() => _connection.Builds.GetTimelineAsync(_connection.Project, runId, CancellationToken.None), _time);
            }
        }

        return read.GetAsync(cancellationToken);
    }
}

/// <summary>
/// Which <see cref="ApprovalRound"/> each list of a connection reads in: <see cref="ApprovalLists"/> and the deploy
/// targets, which both poll every 30 s. One instance per connection.
/// </summary>
public sealed class ApprovalRounds
{
    /// <summary>
    /// How long a round may be joined: half of the lists' interval, so whatever the time between their polls, one of them
    /// comes soon enough after the other.
    /// </summary>
    public static readonly TimeSpan JoinWithin = ApprovalLists.VisibleInterval / 2;

    private static readonly ConditionalWeakTable<ActiveConnection, ApprovalRounds> _shared = [];

    private readonly ActiveConnection _connection;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly HashSet<object> _readers = [];
    private ApprovalRound? _round;

    private ApprovalRounds(ActiveConnection connection, TimeProvider time) => (_connection, _time) = (connection, time);

    /// <summary>The instance of <paramref name="connection"/>, created on first use.</summary>
    public static ApprovalRounds For(ActiveConnection connection, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(time);
        return _shared.GetValue(connection, c => new ApprovalRounds(c, time));
    }

    /// <summary>The instance of <paramref name="connection"/> once a list has made it, else null.</summary>
    public static ApprovalRounds? Peek(ActiveConnection connection) => _shared.TryGetValue(connection, out var rounds) ? rounds : null;

    /// <summary>
    /// The round <paramref name="reader"/>'s refresh reads in: the one the other list started less than
    /// <see cref="JoinWithin"/> ago, else a new one. A list never gets the same round twice, so every refresh of it reads.
    /// </summary>
    /// <returns>The round, and when it started if another list started it (that part of the answer is so old), else null.</returns>
    public (ApprovalRound Round, DateTimeOffset? ReadAt) Join(object reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        lock (_lock)
        {
            if (_round is { HasFailed: false } round && _time.GetUtcNow() - round.StartedAt <= JoinWithin && _readers.Add(reader))
            {
                return (round, round.StartedAt);
            }

            _round = new ApprovalRound(_connection, _time);
            _readers.Clear();
            _readers.Add(reader);
            return (_round, null);
        }
    }

    /// <summary>
    /// The next refresh starts a new round: someone asked for a read (F5, a confirm on production), an approval was
    /// answered, or the app started, cancelled or reran a run, so nothing read before counts.
    /// </summary>
    public void Outdate()
    {
        lock (_lock)
        {
            _round = null;
        }
    }

    /// <summary>As <see cref="Outdate"/>, when the round's list of pending approvals does not hold <paramref name="approvalId"/>.</summary>
    public void OutdateWithout(Guid approvalId)
    {
        lock (_lock)
        {
            if (_round?.Pending is { } pending && pending.All(a => a.Id != approvalId))
            {
                _round = null;
            }
        }
    }
}
