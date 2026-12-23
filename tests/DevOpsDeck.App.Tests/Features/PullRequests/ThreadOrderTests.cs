using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// The order of a pull request's threads on the Comments tab: newest first by default (a thread's latest comment), oldest
/// first on request, remembered for every pull request, switched from the palette; a refresh that reorders keeps the
/// thread under the cursor and an open reply with its draft. The fixtures' !4821 has threads whose latest reply is newer
/// than a thread created after them (9, replied 09:05, before 14, created 09:00; 2 and 8 at 08:40).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ThreadOrderTests
{
    // !4821's unresolved threads by latest comment, newest first; equal times by thread id, the higher (later) one first.
    private static readonly int[] _newestFirst = [9, 14, 11, 8, 2, 7, 1, 17, 15, 13, 12];

    private static async Task<PullRequestPanel> SelectedAsync(DefaultFixtures fixtures, TestServices test)
    {
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        panel.Detail.ShowTab(PullRequestTab.Comments);
        return panel;
    }

    private static async Task RefreshAsync(PullRequestPanel panel)
    {
        var source = panel.Lists.CreatedSource;
        var parked = await source.ParkedAsync();
        var next = source.ParkedAsync(parked.Number);
        source.RefreshNow();
        await next;
        await panel.Detail.AllLoaded;
    }

    // Answers !4821's threads with one more comment in a thread, written after every other one.
    private static void ReplyArrives(DefaultFixtures fixtures, int thread) =>
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (!uri.Contains("/pullRequests/4821/threads", StringComparison.Ordinal) || uri.Contains("/comments", StringComparison.Ordinal))
            {
                return body;
            }

            var json = JsonNode.Parse(body)!;
            var comments = json["value"]!.AsArray().Single(t => t!["id"]!.GetValue<int>() == thread)!["comments"]!.AsArray();
            var reply = comments[0]!.DeepClone();
            reply["id"] = 99;
            reply["parentCommentId"] = 1;
            reply["content"] = "A late reply.";
            reply["publishedDate"] = "2026-12-14T10:00:00Z";
            reply["lastUpdatedDate"] = "2026-12-14T10:00:00Z";
            comments.Add(reply);
            return json.ToJsonString();
        };

    [Test]
    public async Task By_default_the_threads_are_newest_first_by_their_latest_comment_and_the_first_is_selected()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;

        await Assert.That(detail.Comments.ThreadOrder).IsEqualTo(ThreadOrder.NewestFirst);
        await Assert.That(detail.Comments.UnresolvedThreads.Select(t => t.Id)).IsEquivalentTo(_newestFirst, CollectionOrdering.Matching);
        await Assert.That(detail.Comments.ResolvedThreads.Select(t => t.Id)).IsEquivalentTo([16, 10, 5, 3], CollectionOrdering.Matching);
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(9);

        // Within a thread the comments stay oldest first: a conversation reads downwards.
        var nine = detail.Comments.UnresolvedThreads[0].Thread.Comments;
        await Assert.That(nine.Select(c => c.Id)).IsEquivalentTo([1, 2], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_thread_s_date_is_its_newest_comment_else_its_own_dates()
    {
        static ThreadComment Comment(int id, string? at) => new(id, "Ivo Sample", "text", at is null ? null : DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture), null, null);
        var replied = new PullRequestThread(1, ThreadStatus.Active, null, null, [Comment(1, "2026-12-14T08:00:00Z"), Comment(2, "2026-12-14T09:30:00Z")]);
        var updated = new PullRequestThread(2, ThreadStatus.Active, null, null, [Comment(1, null)])
        {
            LastUpdated = DateTimeOffset.Parse("2026-12-14T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            Published = DateTimeOffset.Parse("2026-12-14T07:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
        };
        var published = new PullRequestThread(3, ThreadStatus.Active, null, null, [Comment(1, null)])
        {
            Published = DateTimeOffset.Parse("2026-12-14T08:30:00Z", System.Globalization.CultureInfo.InvariantCulture),
        };
        var none = new PullRequestThread(4, ThreadStatus.Active, null, null, [Comment(1, null)]);
        var tie = new PullRequestThread(5, ThreadStatus.Active, null, null, [Comment(1, "2026-12-14T09:30:00Z")]);

        await Assert.That(replied.LastActivity).IsEqualTo(DateTimeOffset.Parse("2026-12-14T09:30:00Z", System.Globalization.CultureInfo.InvariantCulture));
        await Assert.That(updated.LastActivity).IsEqualTo(DateTimeOffset.Parse("2026-12-14T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        await Assert.That(published.LastActivity).IsEqualTo(DateTimeOffset.Parse("2026-12-14T08:30:00Z", System.Globalization.CultureInfo.InvariantCulture));
        await Assert.That(none.LastActivity).IsNull();

        PullRequestThread[] all = [none, published, tie, updated, replied];
        await Assert.That(PullRequestRules.InOrder(all, ThreadOrder.NewestFirst, t => t).Select(t => t.Id)).IsEquivalentTo([5, 1, 2, 3, 4], CollectionOrdering.Matching);
        await Assert.That(PullRequestRules.InOrder(all, ThreadOrder.OldestFirst, t => t).Select(t => t.Id)).IsEquivalentTo([4, 3, 2, 1, 5], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Oldest_first_is_the_reverse_is_remembered_for_every_pull_request_and_the_palette_switches_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using (var panel = await SelectedAsync(fixtures, test))
        {
            var detail = panel.Detail;
            var commands = PullRequestsFeature.SubjectCommands(null!, detail).Where(c => c.Title.Contains("comments", StringComparison.Ordinal) && c.Title.Contains("first", StringComparison.Ordinal)).ToList();
            await Assert.That(commands.Select(c => c.Title)).IsEquivalentTo(["Pull request: show the comments oldest first"]);

            commands.Single().Run();

            await Assert.That(detail.Comments.ThreadOrder).IsEqualTo(ThreadOrder.OldestFirst);
            await Assert.That(detail.Comments.SelectedThreadOrder.Order).IsEqualTo(ThreadOrder.OldestFirst);
            await Assert.That(detail.Comments.UnresolvedThreads.Select(t => t.Id)).IsEquivalentTo(_newestFirst.Reverse(), CollectionOrdering.Matching);
            await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(9);
            await Assert.That(test.Services.Settings.Current.CommentOptions.Order).IsEqualTo(ThreadOrder.OldestFirst);
            await Assert.That(PullRequestsFeature.SubjectCommands(null!, detail).Select(c => c.Title)).Contains("Pull request: show the comments newest first");
        }

        // Another panel (another page, the next start) reads the choice: one for all pull requests.
        using var again = await SelectedAsync(fixtures, test);
        using var beside = await SelectedAsync(fixtures, test);
        await Assert.That(again.Detail.Comments.UnresolvedThreads.Select(t => t.Id)).IsEquivalentTo(_newestFirst.Reverse(), CollectionOrdering.Matching);

        // The drop-down sets it back, and --action names both.
        again.Detail.Comments.SelectedThreadOrder = again.Detail.Comments.ThreadOrderChoices.Single(c => c.Order == ThreadOrder.NewestFirst);
        await Assert.That(test.Services.Settings.Current.CommentOptions.Order).IsEqualTo(ThreadOrder.NewestFirst);
        await Assert.That(again.Detail.Comments.UnresolvedThreads.Select(t => t.Id)).IsEquivalentTo(_newestFirst, CollectionOrdering.Matching);

        // A pane open at the same time (home's, one beside) follows at once, its drop-down too.
        await Assert.That(beside.Detail.Comments.UnresolvedThreads.Select(t => t.Id)).IsEquivalentTo(_newestFirst, CollectionOrdering.Matching);
        await Assert.That(beside.Detail.Comments.SelectedThreadOrder.Order).IsEqualTo(ThreadOrder.NewestFirst);
        await Assert.That(again.Detail.StartAction(PullRequestActions.CommentsOldestFirst)).IsTrue();
        await Assert.That(again.Detail.Comments.ThreadOrder).IsEqualTo(ThreadOrder.OldestFirst);
        await Assert.That(again.Detail.StartAction(PullRequestActions.CommentsNewestFirst)).IsTrue();
        await Assert.That(again.Detail.Comments.ThreadOrder).IsEqualTo(ThreadOrder.NewestFirst);
    }

    [Test]
    public async Task The_drop_down_says_what_newest_means()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);

        await Assert.That(panel.Detail.Comments.ThreadOrderChoices.Select(c => c.Label)).IsEquivalentTo(["Newest first", "Oldest first"], CollectionOrdering.Matching);
        await Assert.That(PullRequestComments.ThreadOrderToolTip).Contains("latest comment");
    }

    [Test]
    public async Task A_refresh_that_brings_a_reply_moves_its_thread_and_keeps_the_thread_under_the_cursor()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        detail.Comments.SelectThread(detail.Comments.UnresolvedThreads.Single(t => t.Id == 13));
        var thirteen = detail.Comments.SelectedThread;
        var rows = detail.Comments.UnresolvedThreads.ToDictionary(t => t.Id);
        var reordered = 0;
        detail.Comments.ThreadsReordered += (_, _) => reordered++;

        ReplyArrives(fixtures, 12);
        await RefreshAsync(panel);

        // 12 got the newest comment: first now; 13 is still the selected one, the same row object (its state kept).
        await Assert.That(detail.Comments.UnresolvedThreads.Select(t => t.Id)).IsEquivalentTo([12, 9, 14, 11, 8, 2, 7, 1, 17, 15, 13], CollectionOrdering.Matching);
        await Assert.That(detail.Comments.SelectedThread).IsSameReferenceAs(thirteen);
        await Assert.That(detail.Comments.UnresolvedThreads.All(t => t.Id == 12 || ReferenceEquals(rows[t.Id], t))).IsTrue();
        await Assert.That(reordered).IsGreaterThanOrEqualTo(1);

        // Shift+J goes on from 13 in the order shown.
        await Assert.That(detail.StartAction(PullRequestActions.NextThread)).IsTrue();
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(16);
    }

    [Test]
    public async Task A_reply_you_just_sent_brings_its_thread_first_and_it_stays_selected()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        detail.Comments.SelectThread(detail.Comments.UnresolvedThreads.Single(t => t.Id == 13));
        var parked = await panel.Lists.CreatedSource.ParkedAsync();

        await Assert.That(detail.StartAction("reply")).IsTrue();
        await test.Services.Actions.WhenConfirmingAsync();
        test.Services.Actions.Comment = "Done.";
        ReplyArrives(fixtures, 13);
        test.Services.Actions.Confirm();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await panel.Lists.CreatedSource.ParkedAsync(parked.Number);
        await detail.AllLoaded;

        await Assert.That(detail.Comments.UnresolvedThreads[0].Id).IsEqualTo(13);
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(13);
    }

    [Test]
    public async Task An_open_reply_and_its_draft_stay_through_a_refresh_that_reorders()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        detail.Comments.SelectThread(detail.Comments.UnresolvedThreads.Single(t => t.Id == 13));

        await Assert.That(detail.StartAction("reply")).IsTrue();
        var asked = await test.Services.Actions.WhenConfirmingAsync();
        test.Services.Actions.Comment = "Half a thought";
        ReplyArrives(fixtures, 12);
        await RefreshAsync(panel);

        await Assert.That(detail.Comments.UnresolvedThreads[0].Id).IsEqualTo(12);
        await Assert.That(test.Services.Actions.IsConfirming).IsTrue();
        await Assert.That(test.Services.Actions.Pending).IsSameReferenceAs(asked);
        await Assert.That(test.Services.Actions.Comment).IsEqualTo("Half a thought");
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(13);
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun;
    }

    [Test]
    public async Task The_unresolved_count_and_the_diff_s_threads_do_not_follow_the_order()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        await Assert.That(detail.CommentsTab).IsEqualTo(new TabCount("15", "11", "11 unresolved of 15 threads"));

        // The diff places threads by line, whatever the Comments tab's order.
        detail.StartAction("open-file:/src/Export/RetryBudget.cs");
        await detail.AllLoaded;
        var byLine = detail.FileDiff.ThreadOrder.Select(t => t.Thread.Id).ToList();
        detail.Comments.SetThreadOrder(ThreadOrder.OldestFirst);
        await Assert.That(detail.FileDiff.ThreadOrder.Select(t => t.Thread.Id)).IsEquivalentTo(byLine, CollectionOrdering.Matching);
        await Assert.That(detail.CommentsTab).IsEqualTo(new TabCount("15", "11", "11 unresolved of 15 threads"));
    }
}
