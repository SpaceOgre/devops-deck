using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The statuses on the pull requests that lists and panes have read since the app started, for Settings › Team profile: which
/// checks there are to choose the merge queue's from, and what a changed profile would make of its texts. It sends nothing:
/// every read of a pull request's statuses goes through <see cref="ReadAsync"/>, which keeps the latest one of each context.
/// One per organisation and project (<see cref="ActiveConnection.Memory"/>), in memory only and never logged: the texts are
/// other people's.
/// </summary>
public sealed class PostedStatuses
{
    /// <summary>The most pull requests kept; the one read longest ago goes first.</summary>
    public const int MaxPullRequests = 300;

    private readonly Lock _gate = new();
    private readonly Dictionary<int, (long Read, IReadOnlyList<GitPullRequestStatus> Latest)> _kept = [];
    private long _reads;

    private PostedStatuses()
    {
    }

    /// <summary>Raised when what is kept changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The instance of <paramref name="connection"/>, which a profile applied to it does not replace.</summary>
    public static PostedStatuses For(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Memory.Get(() => new PostedStatuses());
    }

    /// <summary>Each pull request with the latest status of each context, the newest pull request first.</summary>
    public IReadOnlyList<(int PullRequest, IReadOnlyList<GitPullRequestStatus> Latest)> All
    {
        get
        {
            lock (_gate)
            {
                return [.. _kept.OrderByDescending(k => k.Key).Select(k => (k.Key, k.Value.Latest))];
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
            var isSame = _kept.TryGetValue(pullRequestId, out var before) && before.Latest.SequenceEqual(latest);
            _kept[pullRequestId] = (++_reads, latest);
            if (_kept.Count > MaxPullRequests)
            {
                _kept.Remove(_kept.MinBy(k => k.Value.Read).Key);
            }

            if (isSame)
            {
                return;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Drops a pull request that turned out to be completed or abandoned.</summary>
    internal void Forget(int pullRequestId)
    {
        lock (_gate)
        {
            if (!_kept.Remove(pullRequestId))
            {
                return;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
