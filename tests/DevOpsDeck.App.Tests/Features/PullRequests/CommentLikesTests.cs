using System.Net;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// Likes on a pull request's comments: read with the threads (no request of their own), shown as a count with who liked
/// it, and Like / Remove like sent at once as direct actions with Undo in the toast. The fixtures' !4821: thread 1's
/// first comment has one like (Noor Sample), thread 9's two (Noor and Ivo Sample), thread 2's first is liked by the
/// signed-in user (Alex Example) and Noor, thread 7's has <c>usersLiked: null</c>, the rest none.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class CommentLikesTests
{
    private static string Likes(int thread, int comment) => $"/pullRequests/4821/threads/{thread}/comments/{comment}/likes";

    private static async Task<PullRequestPanel> SelectedAsync(DefaultFixtures fixtures, TestServices test)
    {
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        panel.Detail.ShowTab(PullRequestTab.Comments);
        return panel;
    }

    private static ThreadCommentRow Comment(PullRequestDetailViewModel detail, int thread, int comment) =>
        detail.Comments.UnresolvedThreads.Concat(detail.Comments.ResolvedThreads).Single(t => t.Id == thread).Items.OfType<ThreadCommentRow>().Single(c => c.Id == comment);

    private static List<string> LikeRequests(DefaultFixtures fixtures) =>
        [.. fixtures.Requests.Where(r => r.Contains("/likes", StringComparison.Ordinal))];

    [Test]
    public async Task Likes_come_with_the_threads_and_show_a_count_who_liked_and_your_mark()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;

        var one = Comment(detail, 1, 1);
        await Assert.That(one.LikeCount).IsEqualTo(1);
        await Assert.That(one.IsLikedByMe).IsFalse();
        await Assert.That(one.LikesToolTip).IsEqualTo("Liked by Noor Sample. Click to like it.");

        var several = Comment(detail, 9, 1);
        await Assert.That(several.LikeCount).IsEqualTo(2);
        await Assert.That(several.LikesToolTip).IsEqualTo("Liked by Noor Sample and Ivo Sample. Click to like it.");

        var mine = Comment(detail, 2, 1);
        await Assert.That(mine.LikeCount).IsEqualTo(2);
        await Assert.That(mine.IsLikedByMe).IsTrue();
        await Assert.That(mine.LikesToolTip).IsEqualTo("Liked by you and Noor Sample. Click to remove your like.");

        // usersLiked null, and none at all, read as no likes.
        await Assert.That(Comment(detail, 7, 1).LikeCount).IsEqualTo(0);
        await Assert.That(Comment(detail, 14, 1).LikeCount).IsEqualTo(0);
        await Assert.That(Comment(detail, 14, 1).LikesToolTip).IsEqualTo("No likes yet. Click to like it.");

        // Read with the threads: no request of their own.
        await Assert.That(LikeRequests(fixtures)).IsEmpty();
    }

    [Test]
    public async Task The_likes_text_names_people_never_ids_with_you_first()
    {
        var me = DefaultFixtures.Me;
        PersonKey Person(string id, string name) => new(id, name);
        var noor = Person("5a3c1e00-0000-4000-8000-000000000011", "Noor Sample");
        var ivo = Person("5a3c1e00-0000-4000-8000-000000000012", "Ivo Sample");
        var you = Person(me.ToString(), "Alex Example");
        var nameless = Person("5a3c1e00-0000-4000-8000-000000000099", "someone");

        await Assert.That(PullRequestRules.LikesText([], me)).IsNull();
        await Assert.That(PullRequestRules.LikesText([noor, ivo, you], me)).IsEqualTo("Liked by you, Noor Sample and Ivo Sample");
        await Assert.That(PullRequestRules.LikesText([you], me)).IsEqualTo("Liked by you");
        await Assert.That(PullRequestRules.LikesText([you], null)).IsEqualTo("Liked by Alex Example");
        await Assert.That(PullRequestRules.LikesText([nameless], me)).IsEqualTo("Liked by someone");
        await Assert.That(PullRequestRules.IsLikedBy([noor, you], me)).IsTrue();
        await Assert.That(PullRequestRules.IsLikedBy([noor], me)).IsFalse();
        await Assert.That(PullRequestRules.IsLikedBy([you], null)).IsFalse();
    }

    [Test]
    public async Task A_click_on_the_thumb_likes_at_once_with_one_request_and_the_count_changes_before_the_reread()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var pipeline = test.Services.Actions;
        var log = new MemoryLog();
        pipeline.Log = log;
        var row = Comment(detail, 1, 1);
        var confirming = 0;
        pipeline.PropertyChanged += (_, e) => confirming += e.PropertyName == nameof(ActionPipeline.IsConfirming) && pipeline.IsConfirming ? 1 : 0;

        // What the request states it sends (its details, the same as a dialog would show) is what goes out.
        var stated = LikeComment.Create(fixtures.Connection, detail.Comments.CommentOf(1, 1)!, null, null).Details.Split('\n')[0];

        row.ToggleLike!.Execute(row);
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        var sent = fixtures.Capture.Sent.Single(r => r.Uri.Contains("/likes", StringComparison.Ordinal));
        await Assert.That(stated).IsEqualTo($"{sent.Method} {sent.Uri}");

        // No dialog; exactly one request, the documented one; the comment shows the like at once.
        await Assert.That(confirming).IsEqualTo(0);
        await Assert.That(LikeRequests(fixtures)).IsEquivalentTo([$"POST Sample Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501{Likes(1, 1)}?api-version=7.1"]);
        await Assert.That(row.LikeCount).IsEqualTo(2);
        await Assert.That(row.IsLikedByMe).IsTrue();
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Liked Ivo Sample's comment (!4821).");
        await Assert.That(pipeline.PendingUndo).IsNotNull();

        // The log names the action by its fixed name only: no comment text, no names.
        var line = log.Lines.Single(l => l.Contains("action:", StringComparison.Ordinal));
        await Assert.That(line).IsEqualTo("Info action: like-comment: sent.");

        // Nothing else moved: the selected thread is the one it was.
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(9);
    }

    [Test]
    public async Task Undo_sends_the_opposite_and_its_own_undo_likes_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var pipeline = test.Services.Actions;

        await Assert.That(detail.Comments.StartLike(9, 1, like: true)).IsTrue();
        await pipeline.LastRun;
        pipeline.RunFollowUp();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Removed your like from Ivo Sample's comment (!4821).");

        pipeline.PendingUndo!.Run();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);

        var path = Likes(9, 1);
        await Assert.That(LikeRequests(fixtures).Select(r => r.Split(' ')[0] + (r.Contains(path, StringComparison.Ordinal) ? " ok" : " other")))
            .IsEquivalentTo(["POST ok", "DELETE ok", "POST ok"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Your_own_like_is_removed_and_a_like_you_already_gave_is_not_sent_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var row = Comment(detail, 2, 1);

        await Assert.That(detail.Comments.StartLike(2, 1, like: true)).IsFalse();
        await Assert.That(LikeRequests(fixtures)).IsEmpty();

        row.ToggleLike!.Execute(row);
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(LikeRequests(fixtures).Single()).StartsWith("DELETE ");
        await Assert.That(row.LikeCount).IsEqualTo(1);
        await Assert.That(row.IsLikedByMe).IsFalse();
        await Assert.That(row.LikesToolTip).IsEqualTo("Liked by Noor Sample. Click to like it.");
    }

    [Test]
    [Arguments(HttpStatusCode.Forbidden, "You do not have permission to like comments on this pull request.")]
    [Arguments(HttpStatusCode.Unauthorized, "You do not have permission to like comments on this pull request.")]
    [Arguments(HttpStatusCode.NotFound, "The comment was not found (it may have been deleted), so the like was not sent.")]
    [Arguments(HttpStatusCode.InternalServerError, "Azure DevOps had a problem with the like. The comment shows as it is at the next refresh.")]
    [Arguments(HttpStatusCode.BadRequest, "Azure DevOps refused the like (HTTP 400).")]
    public async Task A_refusal_is_said_in_the_app_s_words_changes_nothing_shown_and_offers_no_undo(HttpStatusCode status, string words)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var pipeline = test.Services.Actions;

        fixtures.Capture.Status = (_, uri) => uri.Contains("/likes", StringComparison.Ordinal) ? status : null;
        await Assert.That(detail.Comments.StartLike(1, 1, like: true)).IsTrue();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Failed);

        // In words, never the server's own text ("Refused by the test." is what the test's server says).
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(words);
        await Assert.That(Comment(detail, 1, 1).LikeCount).IsEqualTo(1);
        await Assert.That(Comment(detail, 1, 1).IsLikedByMe).IsFalse();
        await Assert.That(pipeline.PendingUndo).IsNull();
    }

    [Test]
    public async Task A_throttled_503_may_have_been_sent_and_says_so()
    {
        await Assert.That(() => CommentLikes.SendAsync(
                () => throw new AdoApiException(AdoErrorKind.RateLimited, "Slow down.", HttpStatusCode.ServiceUnavailable),
                "like", "Already.", () => { }))
            .Throws<ActionFailedException>()
            .WithMessage("Not known whether the like was sent: Azure DevOps asked to slow down. The comment shows as it is at the next refresh.");
    }

    [Test]
    public async Task A_success_that_cannot_be_read_counts_as_sent_and_an_answer_that_says_nothing_is_not_a_refusal()
    {
        await CommentLikes.SendAsync(
            () => throw new AdoApiException(AdoErrorKind.Unexpected, "Unreadable.", HttpStatusCode.OK), "like", "Already.", () => { });

        await Assert.That(() => CommentLikes.SendAsync(
                () => throw new AdoApiException(AdoErrorKind.Unexpected, "Moved.", HttpStatusCode.Found), "like", "Already.", () => { }))
            .Throws<ActionFailedException>()
            .WithMessage("Not known whether the like was sent. The comment shows as it is at the next refresh.");
    }

    [Test]
    public async Task No_answer_says_it_is_not_known_whether_it_was_sent_and_changes_nothing_shown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var pipeline = test.Services.Actions;

        fixtures.Capture.NoAnswer = (_, uri) => uri.Contains("/likes", StringComparison.Ordinal);
        detail.Comments.StartLike(2, 1, like: false);
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Failed);

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Not known whether the like removal was sent: Azure DevOps did not answer. The comment shows as it is at the next refresh.");
        await Assert.That(Comment(detail, 2, 1).IsLikedByMe).IsTrue();
        await Assert.That(Comment(detail, 2, 1).LikeCount).IsEqualTo(2);
        await Assert.That(pipeline.PendingUndo).IsNull();
    }

    [Test]
    public async Task Already_liked_or_not_liked_is_said_so_shown_as_it_is_and_offers_no_undo()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var pipeline = test.Services.Actions;
        fixtures.Capture.Status = (_, uri) => uri.Contains("/likes", StringComparison.Ordinal) ? HttpStatusCode.Conflict : null;

        // Liked elsewhere since the threads were read: Undo would remove a like this click did not give.
        detail.Comments.StartLike(1, 1, like: true);
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("You already like Ivo Sample's comment (!4821).");
        await Assert.That(pipeline.PendingUndo).IsNull();
        await Assert.That(Comment(detail, 1, 1).IsLikedByMe).IsTrue();

        detail.Comments.StartLike(2, 1, like: false);
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("You had not liked Noor Sample's comment (!4821), so there was no like to remove.");
        await Assert.That(pipeline.PendingUndo).IsNull();
        await Assert.That(Comment(detail, 2, 1).IsLikedByMe).IsFalse();
    }

    [Test]
    public async Task Without_the_signed_in_user_s_id_neither_like_nor_remove_is_offered()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var liked = detail.Comments.CommentOf(2, 1)!;
        var notLiked = detail.Comments.CommentOf(1, 1)!;

        // Without the id the app cannot tell whether a like is yours, so Undo could remove someone's like: neither is offered.
        foreach (var check in new[] { LikeComment.Check(notLiked, null), LikeComment.Check(liked, null), RemoveCommentLike.Check(liked, null), RemoveCommentLike.Check(notLiked, null) })
        {
            await Assert.That(check).IsEqualTo(ActionAvailability.Unavailable(LikeComment.UnknownUser));
        }

        // With it, as the threads say.
        await Assert.That(LikeComment.Check(notLiked, DefaultFixtures.Me).CanRun).IsTrue();
        await Assert.That(RemoveCommentLike.Check(liked, DefaultFixtures.Me).CanRun).IsTrue();
        await Assert.That(LikeComment.Check(liked, DefaultFixtures.Me)).IsEqualTo(ActionAvailability.Unavailable("You already like it."));
    }

    [Test]
    public async Task Likers_are_named_once_by_display_name_and_a_blank_name_reads_someone()
    {
        IdentityRef Person(string? id, string? name, string? unique = "secret.sign-in@example.test") => new(id, name, unique, null, null);
        var likers = PullRequestRules.Likers(
        [
            Person("5a3c1e00-0000-4000-8000-000000000011", "Noor Sample"),
            Person("5A3C1E00-0000-4000-8000-000000000011", "Noor Sample"),
            Person("5a3c1e00-0000-4000-8000-000000000012", ""),
            Person("5a3c1e00-0000-4000-8000-000000000013", null),
            null,
        ]);

        await Assert.That(likers.Select(p => p.Name)).IsEquivalentTo(["Noor Sample", "someone", "someone"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(PullRequestRules.LikesText(likers, DefaultFixtures.Me)).DoesNotContain("example.test");
        await Assert.That(PullRequestRules.Likers(null)).IsEmpty();
    }

    [Test]
    public async Task An_open_reply_and_its_draft_are_not_touched_by_a_like()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var pipeline = test.Services.Actions;

        await Assert.That(detail.StartAction("reply")).IsTrue();
        var asked = await pipeline.WhenConfirmingAsync();
        pipeline.Comment = "Half a thought";

        // The pipeline runs one action at a time: the like is not sent, it says so, and the reply and its draft stay.
        await Assert.That(detail.Comments.StartLike(1, 1, like: true)).IsFalse();
        await Assert.That(detail.StartAction("like-comment:1:1")).IsFalse();
        var row = Comment(detail, 1, 1);
        row.ToggleLike!.Execute(row);
        await Assert.That(LikeRequests(fixtures)).IsEmpty();
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(PullRequestComments.FinishTheOpenActionFirst);
        await Assert.That(pipeline.Pending).IsSameReferenceAs(asked);
        await Assert.That(pipeline.Comment).IsEqualTo("Half a thought");
        pipeline.Cancel();
        await pipeline.LastRun;
    }

    [Test]
    public async Task The_palette_offers_like_or_remove_for_each_comment_of_the_selected_thread_and_the_action_names_work()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        detail.Comments.SelectThread(detail.Comments.UnresolvedThreads.Single(t => t.Id == 2));
        var context = new DevOpsDeck.App.Shell.FeatureContext(test.Services, new RecordingNavigator());

        var titles = PullRequestsFeature.SubjectCommands(context, detail).Select(c => c.Title).Where(t => t.Contains("like", StringComparison.Ordinal)).ToList();
        await Assert.That(titles).IsEquivalentTo(["Pull request: remove your like from Noor Sample's comment", "Pull request: like Alex Example's reply"]);

        await Assert.That(detail.StartAction("like-comment:2:2")).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(detail.StartAction("remove-like:2:1")).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(detail.StartAction("like-comment:2:99")).IsFalse();
        await Assert.That(LikeRequests(fixtures).Select(r => r.Split(' ')[0])).IsEquivalentTo(["POST", "DELETE"]);
    }
}
