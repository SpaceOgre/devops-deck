using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>A pull request with the latest status of each check, and when it was last known to be active.</summary>
public readonly record struct PostedStatus(int PullRequest, IReadOnlyList<GitPullRequestStatus> Latest, DateTimeOffset SeenAt);

/// <summary>What a list of pull requests proves about one that it does not hold.</summary>
internal enum PostedListing
{
    /// <summary>Nothing: the list is filtered or cut.</summary>
    Some,

    /// <summary>One it held before is no longer active: every active pull request I created (who created one never changes).</summary>
    Mine,

    /// <summary>It is not active: every active pull request of the project.</summary>
    All,
}

/// <summary>
/// The statuses on the pull requests that lists and panes have read since the app started, for Settings › Team profile: which
/// checks there are to choose the merge queue's from, and what a changed profile would make of its texts. It sends nothing:
/// every read of a pull request's statuses goes through <see cref="ReadAsync"/>, which keeps the latest one of each context.
/// One that a list proves to be completed or abandoned is dropped (<see cref="Listed"/>); where no list proves it, one not seen
/// active for <see cref="MaxBehind"/> while others were is left out. One per connection's <see cref="ActiveConnection.Memory"/>,
/// in memory only and never logged: the texts are other people's.
/// </summary>
public sealed class PostedStatuses
{
    /// <summary>The most pull requests kept; the one read longest ago goes first.</summary>
    public const int MaxPullRequests = 300;

    /// <summary>
    /// How long before the one seen last a pull request may have been seen active: the lists are read every few minutes, all
    /// at rest together while none is shown.
    /// </summary>
    public static readonly TimeSpan MaxBehind = TimeSpan.FromHours(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<int, Kept> _kept = [];
    private HashSet<int> _mine = [];
    private long _reads;
    private int _gathering;
    private bool _hasChanged;

    internal PostedStatuses(TimeProvider time) => Time = time;

    /// <summary>Raised when what is kept changed; once for all that <see cref="Gather"/> holds together.</summary>
    public event EventHandler? Changed;

    /// <summary>The clock of <see cref="PostedStatus.SeenAt"/>.</summary>
    internal TimeProvider Time { get; }

    /// <summary>The instance of <paramref name="connection"/>, which a profile applied to it does not replace.</summary>
    public static PostedStatuses For(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Memory.Get(() => new PostedStatuses(connection.Memory.Time));
    }

    /// <summary>The pull requests not known to be closed nor left behind (<see cref="MaxBehind"/>), the newest first.</summary>
    public IReadOnlyList<PostedStatus> All
    {
        get
        {
            lock (_gate)
            {
                if (_kept.Count == 0)
                {
                    return [];
                }

                var from = _kept.Values.Max(k => k.SeenAt) - MaxBehind;
                return [.. _kept.Where(k => k.Value.SeenAt >= from).OrderByDescending(k => k.Key).Select(k => new PostedStatus(k.Key, k.Value.Latest, k.Value.SeenAt))];
            }
        }
    }

    /// <summary>A pull request's statuses from Azure DevOps: one request, as the client sends it.</summary>
    internal static async Task<IReadOnlyList<GitPullRequestStatus>> ReadAsync(
        ActiveConnection connection, Guid repositoryId, int pullRequestId, CancellationToken cancellationToken)
    {
        var statuses = await connection.Git.ListStatusesAsync(connection.Project, repositoryId, pullRequestId, cancellationToken);
        For(connection).Keep(pullRequestId, statuses);
        return statuses;
    }

    /// <summary>Until it is disposed <see cref="Changed"/> waits: one refresh reads many pull requests, and is one change.</summary>
    internal IDisposable Gather()
    {
        lock (_gate)
        {
            _gathering++;
        }

        return new Gathering(this);
    }

    /// <summary>Where the reads are now: taken before a list is asked for, so that what is read after it is not judged by it.</summary>
    internal long Mark()
    {
        lock (_gate)
        {
            return _reads;
        }
    }

    /// <summary>
    /// A list of active pull requests was read: those in it are active now, and what it proves (<paramref name="listing"/>)
    /// to be closed is dropped, unless it was read after <paramref name="mark"/>.
    /// </summary>
    internal void Listed(IEnumerable<int> active, long mark, PostedListing listing)
    {
        var ids = active.ToHashSet();
        lock (_gate)
        {
            var now = Time.GetUtcNow();
            foreach (var id in ids)
            {
                if (_kept.TryGetValue(id, out var kept))
                {
                    _kept[id] = kept with { SeenAt = now };
                    _hasChanged = true;
                }
            }

            var gone = listing switch
            {
                PostedListing.All => _kept.Keys.Where(id => !ids.Contains(id)),
                PostedListing.Mine => _mine.Where(id => !ids.Contains(id)),
                PostedListing.Some => [],
            };
            foreach (var id in gone.Where(id => _kept.TryGetValue(id, out var kept) && kept.Read <= mark).ToList())
            {
                _kept.Remove(id);
                _hasChanged = true;
            }

            if (listing == PostedListing.Mine)
            {
                // One read after the mark stays to be judged by the next list.
                _mine = [.. ids, .. _mine.Where(_kept.ContainsKey)];
            }
        }

        Tell();
    }

    /// <summary>Keeps what was read of a pull request in place of what was kept before.</summary>
    internal void Keep(int pullRequestId, IReadOnlyList<GitPullRequestStatus> statuses)
    {
        IReadOnlyList<GitPullRequestStatus> latest =
        [
            .. statuses
                .Where(s => s.Context is { Name.Length: > 0 })
                .GroupBy(s => PullRequestRules.ContextKey(s.Context!.Genre, s.Context.Name), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.MaxBy(s => s.Id)!),
        ];
        lock (_gate)
        {
            _hasChanged |= !_kept.TryGetValue(pullRequestId, out var before) || !before.Latest.SequenceEqual(latest);
            _kept[pullRequestId] = new Kept(++_reads, Time.GetUtcNow(), latest);
            if (_kept.Count > MaxPullRequests)
            {
                _kept.Remove(_kept.MinBy(k => k.Value.Read).Key);
            }
        }

        Tell();
    }

    /// <summary>Drops a pull request that turned out to be completed or abandoned.</summary>
    internal void Forget(int pullRequestId)
    {
        lock (_gate)
        {
            _hasChanged |= _kept.Remove(pullRequestId);
        }

        Tell();
    }

    private void Tell()
    {
        lock (_gate)
        {
            if (_gathering > 0 || !_hasChanged)
            {
                return;
            }

            _hasChanged = false;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed record Kept(long Read, DateTimeOffset SeenAt, IReadOnlyList<GitPullRequestStatus> Latest);

    private sealed class Gathering(PostedStatuses posted) : IDisposable
    {
        private bool _isDisposed;

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            lock (posted._gate)
            {
                posted._gathering--;
            }

            posted.Tell();
        }
    }
}
