using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>"Since my last review": when my last review was, and which iteration it saw.</summary>
public sealed class ReviewSinceTests
{
    private const string Other = "5a3c1e00-0000-4000-8000-000000000002";

    private static DateTimeOffset At(int hour, int day = 14) => new(2026, 12, day, hour, 0, 0, TimeSpan.Zero);

    private static PullRequestThread Thread(int id, params (string Author, DateTimeOffset? At)[] comments) =>
        new(id, ThreadStatus.Active, null, null, [.. comments.Select((c, i) => new ThreadComment(i + 1, "Someone", "text", c.At, c.Author))]);

    private static GitPullRequestIteration Iteration(int id, DateTimeOffset? created) =>
        new(id, null, null, null, null, created);

    [Test]
    public async Task No_vote_or_comment_of_mine_is_no_review()
    {
        var review = ReviewSince.LastReview([Thread(1, (Other, At(9)))], [new ReviewVote(Other, At(10))], DefaultFixtures.Me);

        await Assert.That(review).IsNull();
    }

    [Test]
    public async Task The_newest_of_my_vote_comment_and_reply_counts()
    {
        var myId = DefaultFixtures.Me.ToString();
        var comment = Thread(1, (myId, At(9)), (Other, At(12)));
        var reply = Thread(2, (Other, At(8)), (myId.ToUpperInvariant(), At(11)));

        await Assert.That(ReviewSince.LastReview([comment], [], DefaultFixtures.Me)).IsEqualTo(At(9));
        await Assert.That(ReviewSince.LastReview([comment, reply], [new ReviewVote(myId, At(10))], DefaultFixtures.Me)).IsEqualTo(At(11));
        await Assert.That(ReviewSince.LastReview([comment, reply], [new ReviewVote(myId, At(13)), new ReviewVote(Other, At(15))], DefaultFixtures.Me))
            .IsEqualTo(At(13));
    }

    [Test]
    public async Task The_base_is_the_newest_iteration_there_was_at_the_review()
    {
        // The last one is my own later push: it came after the review, so it is part of what changed.
        GitPullRequestIteration[] iterations = [Iteration(1, At(8)), Iteration(2, At(10)), Iteration(3, At(12)), Iteration(4, At(14))];

        await Assert.That(ReviewSince.Base(iterations, At(11))!.Id).IsEqualTo(2);
        await Assert.That(ReviewSince.Base(iterations, At(10))!.Id).IsEqualTo(2);
        await Assert.That(ReviewSince.Base(iterations, At(20))!.Id).IsEqualTo(4);
        await Assert.That(ReviewSince.Base(iterations, At(7))).IsNull();
        await Assert.That(ReviewSince.Base([Iteration(1, null)], At(20))).IsNull();
    }

    [Test]
    public async Task An_undated_iteration_after_the_base_leaves_no_base_rather_than_a_guess()
    {
        await Assert.That(ReviewSince.Base([Iteration(1, At(8)), Iteration(2, null), Iteration(3, At(12))], At(10))).IsNull();
        await Assert.That(ReviewSince.Base([Iteration(1, At(8)), Iteration(2, null)], At(10))).IsNull();
        await Assert.That(ReviewSince.Base([Iteration(1, null), Iteration(2, At(9)), Iteration(3, At(12))], At(10))!.Id).IsEqualTo(2);
    }

    [Test]
    public async Task A_cut_or_repeated_list_says_so_and_does_not_throw()
    {
        static GitPullRequestChange Change(string path) => new(1, 1, VersionControlChangeType.Edit, new GitChangeItem(path, false, "0001"), null);
        var all = LoadPullRequestFiles.Map(new GitPullRequestIterationChanges([Change("/a.cs"), Change("/a.cs")], 1000, 1000))
            with
        { Iterations = [Iteration(1, At(8)), Iteration(2, At(12))] };
        var since = LoadPullRequestFiles.MapSince(
            new GitPullRequestIterationChanges([Change("/a.cs"), Change("/b.cs"), Change("/b.cs")], 1000, 1000), all, all.Iterations[0], "refs/heads/main");

        await Assert.That(since.Shown.Select(f => f.Path)).IsEquivalentTo(["/a.cs", "/b.cs"]);
        await Assert.That(since.MoreText).IsNotNull();
        var past = since.Shown.Single(f => f.Path == "/b.cs").Since!;
        await Assert.That(past.InAllChanges).IsFalse();
        await Assert.That(past.AllChangesCut).IsTrue();
    }

    [Test]
    public async Task Votes_come_from_vote_threads_and_a_reset_or_deleted_one_does_not_count()
    {
        static ThreadPropertyValue Value(string text) => new(System.Text.Json.JsonElement.Parse($"\"{text}\""));
        static GitPullRequestCommentThread Vote(int id, string? voter, string result, bool deleted = false) => new(
            id,
            CommentThreadStatus.Unknown,
            deleted,
            [new GitPullRequestComment(1, CommentType.System, false, new IdentityRef(Other, "Service", null, null, null)) { PublishedDate = At(9) }],
            new GitPullRequestThreadProperties(new ConnectionIdentityProperty("VoteUpdate"))
            {
                CodeReviewVotedByTfId = voter is null ? null : Value(voter),
                CodeReviewVoteResult = Value(result),
            },
            At(10));

        var votes = PullRequestRules.Votes([Vote(1, DefaultFixtures.Me.ToString(), "10"), Vote(2, DefaultFixtures.Me.ToString(), "0"), Vote(3, DefaultFixtures.Me.ToString(), "5", deleted: true), Vote(4, null, "-5")]);

        await Assert.That(votes.Count).IsEqualTo(2);
        await Assert.That(votes[0]).IsEqualTo(new ReviewVote(DefaultFixtures.Me.ToString(), At(10)));
        await Assert.That(votes[1].VoterId).IsEqualTo(Other);
    }
}
