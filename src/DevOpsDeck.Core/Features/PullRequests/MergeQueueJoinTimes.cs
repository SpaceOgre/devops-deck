using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// When each pull request in the merge queue joined it (its threads, one request), kept per connection for the app's
/// session (across the Merge queue page's leases, so a return to the page reads no threads again) and keyed by
/// <see cref="KeyOf"/>: the answer is used again only while the key is the same. The list does not say when auto-complete
/// was set, so the key is what it does say that can change with it: who set it, the completion options, and the queue's
/// latest status id. Cancelling and setting auto-complete again with the same person and options between two reads is
/// seen only once the queue posts on it again (a new status id); until then the earlier join time stays. A pull request
/// that leaves the queue is forgotten (<see cref="Retain"/>), so the cache holds at most the queued pull requests.
/// </summary>
public sealed class MergeQueueJoinTimes
{
    /// <summary>The system thread type Azure DevOps writes when auto-complete is set or cancelled.</summary>
    public const string AutoCompleteUpdate = "AutoCompleteUpdate";

    private static readonly ConditionalWeakTable<ActiveConnection, MergeQueueJoinTimes> _shared = [];

    private readonly ConcurrentDictionary<int, (string Key, DateTimeOffset? Joined)> _known = new();

    /// <summary>How many pull requests' join times are known.</summary>
    public int Count => _known.Count;

    /// <summary>The connection's join times, the same for as long as the connection lives.</summary>
    public static MergeQueueJoinTimes For(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return _shared.GetValue(connection, _ => new MergeQueueJoinTimes());
    }

    /// <summary>The join time read before under the same <paramref name="key"/>, if any (null: read, no thread found).</summary>
    public bool TryGet(int pullRequestId, string key, out DateTimeOffset? joined)
    {
        if (_known.TryGetValue(pullRequestId, out var known) && string.Equals(known.Key, key, StringComparison.Ordinal))
        {
            joined = known.Joined;
            return true;
        }

        joined = null;
        return false;
    }

    /// <summary>Keeps a join time under its key.</summary>
    public void Set(int pullRequestId, string key, DateTimeOffset? joined) => _known[pullRequestId] = (key, joined);

    /// <summary>Forgets every pull request not in <paramref name="inQueue"/>: it left the queue.</summary>
    public void Retain(IEnumerable<int> inQueue)
    {
        var keep = inQueue.ToHashSet();
        foreach (var id in _known.Keys.Where(id => !keep.Contains(id)).ToList())
        {
            _known.TryRemove(id, out _);
        }
    }

    /// <summary>What a cached join time is valid for: who set auto-complete, its options, and the queue's latest status id.</summary>
    public static string KeyOf(GitPullRequest pr, int? latestQueueStatusId)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var options = pr.CompletionOptions;
        return string.Join(
            '|',
            pr.AutoCompleteSetBy?.Id?.ToUpperInvariant() ?? string.Empty,
            options?.MergeStrategy.ToString() ?? string.Empty,
            options?.DeleteSourceBranch?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            options?.TransitionWorkItems?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            latestQueueStatusId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
    }

    /// <summary>
    /// When the pull request joined the queue: the published date of the last system thread that set auto-complete
    /// (<c>CodeReviewThreadType</c> <c>AutoCompleteUpdate</c> with <c>CodeReviewAutoCompleteNowSet</c> 1,
    /// see "Quirks found"); null without one (not known: never the creation date).
    /// </summary>
    public static DateTimeOffset? JoinedFrom(IReadOnlyList<GitPullRequestCommentThread> threads)
    {
        ArgumentNullException.ThrowIfNull(threads);
        return threads
            .Where(t => t.Properties is { } p
                && string.Equals(p.CodeReviewThreadType?.Value, AutoCompleteUpdate, StringComparison.OrdinalIgnoreCase)
                && p.CodeReviewAutoCompleteNowSet?.Text == "1"
                && t.PublishedDate is not null)
            .Max(t => t.PublishedDate);
    }
}
