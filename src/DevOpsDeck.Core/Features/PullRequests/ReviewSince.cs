using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The rule of "Since my last review": when my last review was, and the iteration that was latest then. No Avalonia types.
/// </summary>
public static class ReviewSince
{
    /// <summary>
    /// My last review: the newest of my latest vote (from its system thread) and my latest comment or reply; null when
    /// there is neither. Likes, thread status changes and viewed marks do not count, nor do deleted comments.
    /// </summary>
    public static DateTimeOffset? LastReview(IReadOnlyList<PullRequestThread> threads, IReadOnlyList<ReviewVote> votes, Guid me)
    {
        ArgumentNullException.ThrowIfNull(threads);
        ArgumentNullException.ThrowIfNull(votes);
        bool Mine(string? id) => PersonKey.IsSame(id, me);

        return votes.Where(v => Mine(v.VoterId)).Select(v => (DateTimeOffset?)v.At)
            .Concat(threads.SelectMany(t => t.Comments).Where(c => Mine(c.AuthorId)).Select(c => c.PublishedAt))
            .Max();
    }

    /// <summary>
    /// The newest iteration created at or before <paramref name="review"/>; null when none was, or when one after it has no
    /// date (it may have been there too, so the answer would be a guess).
    /// </summary>
    public static GitPullRequestIteration? Base(IReadOnlyList<GitPullRequestIteration> iterations, DateTimeOffset review)
    {
        ArgumentNullException.ThrowIfNull(iterations);
        var found = iterations.Where(i => i.CreatedDate is { } at && at <= review).MaxBy(i => i.Id);
        return found is null || iterations.Any(i => i.Id > found.Id && i.CreatedDate is null) ? null : found;
    }
}
