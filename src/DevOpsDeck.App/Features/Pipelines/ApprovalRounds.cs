using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.Pipelines;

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
