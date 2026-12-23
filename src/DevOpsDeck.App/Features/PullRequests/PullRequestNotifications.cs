using System.Globalization;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The slice's two kinds of notification, part of its public contract: pure rules over a fresh list (no request of their
/// own), and the feeds the shell's notification service subscribes to while a kind is on.
/// </summary>
/// <remarks>
/// <para><b>Review requested</b> (the "I review" list): a pull request in Needs my review whose key <c>review:{id}</c>
/// was not seen. The key is kept alive while the pull request is in Needs my review, or in Other (not a draft), so
/// leaving and coming back asks nothing; a draft I review is not kept alive, so publishing it the first time notifies.
/// No time applies (Azure DevOps does not say when I was added as a reviewer). My own pull requests never are in Needs
/// my review.</para>
/// <para><b>Needs my review again</b>: the effect of a vote cleared (by a push under a branch policy that resets votes,
/// or by hand), with no branch policy read and no request. While my vote on it is not 0 the key
/// <c>voted:{id}:{n}</c> is present (<c>n</c> the reset to come: 1, then 2, ...); when the pull request is back in Needs
/// my review (vote 0) and that key was seen, it notifies once under <c>again:{id}:{n}</c>, and the next vote starts
/// <c>n + 1</c>. Every reset so far is counted from the <c>again</c> keys seen, which stay present while the pull request
/// is in my lists (at most <see cref="MaxResets"/> per pull request), so it is remembered across restarts in the
/// notification memory with the other keys, kept 14 days after the pull request left my lists and deleted with the
/// connection. A first check (the baseline) records what it finds and says nothing; a vote seen at the baseline still
/// counts, so a reset after it notifies.</para>
/// <para><b>Activity on my pull request</b> (the "created by me" list, whose threads are read for the rows shown): every
/// comment shown that someone else wrote (<c>comment:{pr}:{thread}:{comment}</c>) and every vote of 10, 5, -5 or -10
/// by a person other than me (<c>vote:{pr}:{reviewer}:{vote}</c>; groups left out, as a member's vote is the one that
/// counts). New ones of one pull request make one event, however many threads and replies; a comment older than
/// <see cref="NotificationContext.MaxAge"/> is recorded without a word. A vote changed (5 to 10) notifies; a vote taken
/// back and given again within the memory's 14 days does not. My own comments and votes are never notified.</para>
/// </remarks>
public static class PullRequestNotifications
{
    /// <summary>How many vote resets of one pull request are told about; later ones are not (the keys stay bounded).</summary>
    public const int MaxResets = 20;

    /// <summary>Pull requests newly in Needs my review, and back in it after my vote was cleared.</summary>
    public static NotificationResult ReviewRequested(PullRequestList reviewing, NotificationContext context)
    {
        ArgumentNullException.ThrowIfNull(reviewing);
        ArgumentNullException.ThrowIfNull(context);
        var present = new List<string>();
        var events = new List<NotificationEvent>();
        foreach (var pr in reviewing.Items)
        {
            var key = ReviewKey(pr.Id);
            var resets = 0;
            while (resets < MaxResets && context.IsSeen(AgainKey(pr.Id, resets + 1)))
            {
                resets++;
                present.Add(AgainKey(pr.Id, resets));
            }

            var next = resets + 1;
            if (pr.Group == PullRequestGroup.NeedsMyReview)
            {
                present.Add(key);
                if (next <= MaxResets && context.IsSeen(VotedKey(pr.Id, next)))
                {
                    // I had voted on it and the vote is 0 again: once per reset.
                    present.Add(AgainKey(pr.Id, next));
                    events.Add(new NotificationEvent(
                        NotificationKind.ReviewRequested,
                        AgainKey(pr.Id, next),
                        Item(pr.Id),
                        new NotificationText("Needs your review again", $"{Id(pr.Id)} {pr.Title} · {pr.Repository}"),
                        new NotificationText("Needs your review again", $"{Id(pr.Id)} · {pr.Repository}"),
                        context.Now));
                }
                else if (!context.IsSeen(key))
                {
                    events.Add(new NotificationEvent(
                        NotificationKind.ReviewRequested,
                        key,
                        Item(pr.Id),
                        new NotificationText($"Review requested by {pr.Author}", $"{Id(pr.Id)} {pr.Title} · {pr.Repository}"),
                        new NotificationText("Review requested", $"{Id(pr.Id)} · {pr.Repository}"),
                        context.Now));
                }
            }
            else if (pr.Group == PullRequestGroup.Other && !pr.IsDraft)
            {
                present.Add(key);
                if (next <= MaxResets && pr.Reviewers.Any(r => r.IsMe && r.Vote != 0))
                {
                    present.Add(VotedKey(pr.Id, next));
                }
            }
        }

        return new NotificationResult(present, events);
    }

    /// <summary>New comments and votes by others on my pull requests: one event per pull request.</summary>
    public static NotificationResult Activity(PullRequestList created, NotificationContext context)
    {
        ArgumentNullException.ThrowIfNull(created);
        ArgumentNullException.ThrowIfNull(context);
        var present = new List<string>();
        var events = new List<NotificationEvent>();
        foreach (var pr in created.Items.Where(p => p.CreatedByMe))
        {
            var comments = new List<CommentMark>();
            foreach (var comment in pr.OthersComments ?? [])
            {
                var key = CommentKey(pr.Id, comment);
                present.Add(key);
                if (!context.IsSeen(key) && context.IsRecent(comment.PublishedAt))
                {
                    comments.Add(comment);
                }
            }

            var votes = new List<ReviewerSnapshot>();
            foreach (var reviewer in pr.Reviewers.Where(r => !r.IsMe && !r.IsGroup && r.Vote != 0))
            {
                var key = VoteKey(pr.Id, reviewer);
                present.Add(key);
                if (!context.IsSeen(key))
                {
                    votes.Add(reviewer);
                }
            }

            if (comments.Count > 0 || votes.Count > 0)
            {
                events.Add(ActivityEvent(pr, comments, votes, context.Now));
            }
        }

        return new NotificationResult(present, events);
    }

    /// <summary>The two feeds, registered by <see cref="PullRequestsFeature"/>; a summary opens the Pull requests page.</summary>
    public static IEnumerable<NotificationFeed> Feeds()
    {
        yield return new NotificationFeed(
            NotificationKind.ReviewRequested,
            PullRequestsFeature.PageKey,
            (connection, sync, _) =>
            {
                var lease = PullRequestLists.Acquire(connection, sync);
                return NotificationFeed.FromSource(lease, lease.Value.ReviewingSource, ReviewRequested);
            })
        {
            OtherPages = [MainWindowViewModel.HomePage],
            HomeBlock = HomeBlocks.PullRequests,
            Area = AccessArea.PullRequests,
        };
        yield return new NotificationFeed(
            NotificationKind.MyPullRequestActivity,
            PullRequestsFeature.PageKey,
            (connection, sync, _) =>
            {
                var lease = PullRequestLists.Acquire(connection, sync);
                return NotificationFeed.FromSource(lease, lease.Value.CreatedSource, Activity);
            })
        {
            OtherPages = [MainWindowViewModel.HomePage],
            HomeBlock = HomeBlocks.PullRequests,
            Area = AccessArea.PullRequests,
        };
    }

    internal static string ReviewKey(int id) => string.Create(CultureInfo.InvariantCulture, $"review:{id}");

    // My vote was not 0 before reset n of this pull request.
    internal static string VotedKey(int id, int reset) => string.Create(CultureInfo.InvariantCulture, $"voted:{id}:{reset}");

    // Reset n was told ("needs your review again").
    internal static string AgainKey(int id, int reset) => string.Create(CultureInfo.InvariantCulture, $"again:{id}:{reset}");

    internal static string CommentKey(int pr, CommentMark comment) =>
        string.Create(CultureInfo.InvariantCulture, $"comment:{pr}:{comment.ThreadId}:{comment.CommentId}");

    internal static string VoteKey(int pr, ReviewerSnapshot reviewer) =>
        string.Create(CultureInfo.InvariantCulture, $"vote:{pr}:{(reviewer.Id ?? reviewer.Name).ToLowerInvariant()}:{reviewer.Vote}");

    private static NotificationEvent ActivityEvent(PullRequestSnapshot pr, List<CommentMark> comments, List<ReviewerSnapshot> votes, DateTimeOffset now)
    {
        string withNames;
        string idsOnly;
        if (votes.Count == 0)
        {
            var authors = comments.Select(c => c.Author).Distinct(StringComparer.Ordinal).ToList();
            withNames = comments.Count == 1
                ? $"{authors[0]} commented on your pull request"
                : $"{comments.Count} new comments on your pull request ({string.Join(", ", authors)})";
            idsOnly = comments.Count == 1 ? "New comment on your pull request" : $"{comments.Count} new comments on your pull request";
        }
        else if (comments.Count == 0 && votes.Count == 1)
        {
            withNames = $"{votes[0].Name} {VoteVerb(votes[0].Vote)}";
            idsOnly = $"A reviewer {VoteVerb(votes[0].Vote)}";
        }
        else
        {
            var parts = new List<string>();
            if (comments.Count > 0)
            {
                parts.Add(comments.Count == 1 ? "1 new comment" : $"{comments.Count} new comments");
            }

            parts.Add(votes.Count == 1 ? "1 new vote" : $"{votes.Count} new votes");
            withNames = idsOnly = $"{string.Join(" and ", parts)} on your pull request";
        }

        var newest = comments.Select(c => c.PublishedAt).OfType<DateTimeOffset>().DefaultIfEmpty(now).Max();
        var key = comments.Count > 0 ? CommentKey(pr.Id, comments[^1]) : VoteKey(pr.Id, votes[^1]);
        return new NotificationEvent(
            NotificationKind.MyPullRequestActivity,
            key,
            Item(pr.Id),
            new NotificationText(withNames, $"{Id(pr.Id)} {pr.Title} · {pr.Repository}"),
            new NotificationText(idsOnly, $"{Id(pr.Id)} · {pr.Repository}"),
            votes.Count > 0 ? now : newest);
    }

    private static string VoteVerb(int vote) => vote switch
    {
        10 => "approved your pull request",
        5 => "approved your pull request with suggestions",
        -5 => "is waiting for you on your pull request",
        -10 => "rejected your pull request",
        _ => "voted on your pull request",
    };

    private static ItemRef Item(int id) => new(PullRequestsFeature.ItemKind, id.ToString(CultureInfo.InvariantCulture));

    private static string Id(int id) => string.Create(CultureInfo.InvariantCulture, $"!{id}");
}
