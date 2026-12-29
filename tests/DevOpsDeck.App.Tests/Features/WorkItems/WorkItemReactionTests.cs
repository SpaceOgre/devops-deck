using System.Net;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// Reactions on the fixtures' work item 4101: read with the comments (no request of their own), shown as chips, and given or
/// taken back at once as direct actions with Undo. 205 has like 3 (mine) and party 1, 204 heart 2, 202 a kind the app does
/// not know and confused 1 (mine), 201 none, 203 is deleted.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class WorkItemReactionTests
{
    private static List<string> Sent(DefaultFixtures fixtures) =>
        [.. fixtures.Requests.Where(r => r.Contains("/reactions/", StringComparison.Ordinal))];

    private static WorkItemCommentRow Comment(WorkItemDetailViewModel detail, int id) => detail.Comments.Single(c => c.Id == id);

    private static List<string> Chips(WorkItemCommentRow row) =>
        [.. row.Chips.Select(c => $"{c.Kind} {c.Count}{(c.IsMine ? " mine" : string.Empty)}")];

    [Test]
    public async Task They_come_with_the_comments_in_the_app_s_order_without_a_kind_it_does_not_know()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var detail = panel.Detail;

        await Assert.That(Chips(Comment(detail, 205))).IsEquivalentTo(["Like 3 mine", "Hooray 1"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(Chips(Comment(detail, 204))).IsEquivalentTo(["Heart 2"]);
        await Assert.That(Chips(Comment(detail, 202))).IsEquivalentTo(["Confused 1 mine"]);
        await Assert.That(Comment(detail, 201).HasReactions).IsFalse();
        await Assert.That(Comment(detail, 201).CanReact).IsTrue();
        // A deleted comment is not listed, so there is nothing to press on it.
        await Assert.That(detail.Comments.Any(c => c.Id == 203)).IsFalse();
        await Assert.That(Comment(detail, 205).Chips[0].Spoken).IsEqualTo("Thumb up, 3, one is yours");
        await Assert.That(Comment(detail, 204).Chips[0].Spoken).IsEqualTo("Heart, 2");
        await Assert.That(Comment(detail, 205).Choices.Select(c => c.Kind)).IsEquivalentTo(CommentReactions.Kinds, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(Comment(detail, 205).Choices.Where(c => c.IsMine).Select(c => c.Kind)).IsEquivalentTo([ReactionKind.Like]);
        await Assert.That(Sent(fixtures)).IsEmpty();
    }

    [Test]
    public async Task A_press_sends_one_request_at_once_and_changes_the_chip_once_accepted_with_Undo()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var detail = panel.Detail;
        var pipeline = test.Services.Actions;
        var log = new MemoryLog();
        pipeline.Log = log;
        var confirming = 0;
        pipeline.PropertyChanged += (_, e) => confirming += e.PropertyName == nameof(ActionPipeline.IsConfirming) && pipeline.IsConfirming ? 1 : 0;
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/reactions/", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        var row = Comment(detail, 204);
        var chip = row.Chips.Single();

        chip.Toggle.Execute(null);
        await Wait.UntilAsync(() => fixtures.Capture.Sent.Any(r => r.Uri.Contains("/reactions/", StringComparison.Ordinal)));
        await Assert.That(Chips(row)).IsEquivalentTo(["Heart 2"]);
        release.SetResult();
        await detail.WhenIdleAsync();

        await Assert.That(confirming).IsEqualTo(0);
        await Assert.That(Sent(fixtures)).IsEquivalentTo(
            ["PUT Sample Project/_apis/wit/workItems/4101/comments/204/reactions/heart?api-version=7.1-preview.1"]);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Added Heart to Noor Sample's comment (" + detail.Selected!.Snapshot!.Name + ").");
        await Assert.That(pipeline.PendingUndo).IsNotNull();
        await Assert.That(log.Lines.Single(l => l.Contains("action:", StringComparison.Ordinal))).IsEqualTo("Info action: add-reaction: sent.");
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task What_was_accepted_stays_when_the_reread_fails()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var detail = panel.Detail;
        var row = Comment(detail, 201);
        fixtures.Capture.Status = (method, uri) => method == "GET" && uri.Contains("/comments?", StringComparison.Ordinal) ? HttpStatusCode.InternalServerError : null;

        await Assert.That(detail.StartAction("add-reaction:201:smile")).IsTrue();
        await detail.WhenIdleAsync();

        await Assert.That(Chips(Comment(detail, 201))).IsEquivalentTo(["Smile 1 mine"]);
        await Assert.That(Comment(detail, 201)).IsSameReferenceAs(row);
    }

    [Test]
    public async Task Undo_takes_it_back()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var detail = panel.Detail;
        var pipeline = test.Services.Actions;

        await Assert.That(detail.StartAction("remove-reaction:202:confused")).IsTrue();
        await detail.WhenIdleAsync();
        await Assert.That(pipeline.LastResult!.Message).StartsWith("Took back your Confused from ");
        pipeline.PendingUndo!.Run();
        await pipeline.LastRun;

        await Assert.That(Sent(fixtures).Select(r => r.Split(' ')[0])).IsEquivalentTo(["DELETE", "PUT"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Several_quickly_after_each_other_are_all_sent_one_at_a_time_and_none_twice()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var detail = panel.Detail;
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/reactions/", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;

        await Assert.That(detail.StartAction("add-reaction:201:like")).IsTrue();
        await Assert.That(detail.StartAction("add-reaction:201:like")).IsFalse();
        await Assert.That(detail.StartAction("add-reaction:204:smile")).IsTrue();
        await Assert.That(detail.StartAction("add-reaction:205:heart")).IsTrue();
        release.SetResult();
        await detail.WhenIdleAsync();

        await Assert.That(Sent(fixtures).Select(r => r.Split("/comments/")[1].Split('?')[0]))
            .IsEquivalentTo(["201/reactions/like", "204/reactions/smile", "205/reactions/heart"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Each_costs_the_project_check_the_write_and_one_read_of_the_comments()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var detail = panel.Detail;
        await detail.WhenIdleAsync();
        var before = fixtures.Requests.Count;

        await Assert.That(detail.StartAction("add-reaction:201:like")).IsTrue();
        await detail.WhenIdleAsync();

        await Assert.That(fixtures.Requests.Skip(before).Select(r => r.Split('?')[0])).IsEquivalentTo(
            [
                "POST _apis/wit/workitemsbatch",
                "PUT Sample Project/_apis/wit/workItems/4101/comments/201/reactions/like",
                "GET Sample Project/_apis/wit/workItems/4101/comments",
            ],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_comment_that_did_not_change_keeps_its_drawn_content()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var detail = panel.Detail;
        var (untouched, reacted) = (Comment(detail, 204), Comment(detail, 205));
        var (text, other) = (untouched.Text, reacted.Text);
        var chip = untouched.Chips.Single();

        await Assert.That(detail.StartAction("add-reaction:205:heart")).IsTrue();
        await detail.WhenIdleAsync();

        await Assert.That(Comment(detail, 204)).IsSameReferenceAs(untouched);
        await Assert.That(untouched.Text).IsSameReferenceAs(text);
        await Assert.That(reacted.Text).IsSameReferenceAs(other);
        await Assert.That(untouched.Chips.Single()).IsSameReferenceAs(chip);
    }

    [Test]
    public async Task A_refused_write_says_why_and_leaves_nothing_to_press_until_F5()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        // Connected, so that the app keeps what it saw the token refused.
        await Assert.That(test.Services.Connection.LoadSaved()).IsTrue();
        using var panel = await OpenAsync(fixtures, test, test.Services.Connection.Primary);
        var detail = panel.Detail;
        var pipeline = test.Services.Actions;
        fixtures.Capture.Status = (method, _) => method == "PUT" ? HttpStatusCode.Forbidden : null;

        await Assert.That(detail.StartAction("add-reaction:201:like")).IsTrue();
        await detail.WhenIdleAsync();
        await test.Services.Connection.TokenAccess.Saved;
        await detail.WhenIdleAsync();

        await Assert.That(pipeline.LastResult!.Succeeded).IsFalse();
        await Assert.That(pipeline.LastResult.Message).DoesNotContain("Refused by the test");
        await Assert.That(pipeline.PendingUndo).IsNull();
        await Wait.UntilAsync(() => !Comment(detail, 201).CanReact);
        await Assert.That(Comment(detail, 204).Chips.Single().CanPress).IsFalse();
        await Assert.That(Comment(detail, 204).Chips.Single().Count).IsEqualTo("2");
        await Assert.That(detail.StartAction("add-reaction:201:heart")).IsFalse();

        detail.RefreshInPane(long.MaxValue);
        await detail.WhenIdleAsync();
        await Wait.UntilAsync(() => Comment(detail, 201).CanReact);
    }

    [Test]
    public async Task Already_so_is_shown_as_it_is_and_offers_no_undo()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var detail = panel.Detail;
        var pipeline = test.Services.Actions;
        fixtures.Capture.Status = (method, _) => method == "PUT" ? HttpStatusCode.Conflict : null;

        await Assert.That(detail.StartAction("add-reaction:201:like")).IsTrue();
        await detail.WhenIdleAsync();

        await Assert.That(pipeline.LastResult!.Message).StartsWith("Your Thumb up is already on ");
        await Assert.That(pipeline.PendingUndo).IsNull();
    }

    [Test]
    public async Task The_box_opens_by_name_and_sends_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var detail = panel.Detail;

        await Assert.That(detail.StartAction("reactions:205")).IsTrue();
        await Assert.That(Comment(detail, 205).IsPickerOpen).IsTrue();
        await Assert.That(detail.StartAction("reactions:999")).IsFalse();
        await Assert.That(Sent(fixtures)).IsEmpty();

        Comment(detail, 205).Choices.Single(c => c.Kind == ReactionKind.Heart).Choose.Execute(null);
        await detail.WhenIdleAsync();
        await Assert.That(Comment(detail, 205).IsPickerOpen).IsFalse();
        await Assert.That(Sent(fixtures)).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_queued_reaction_keeps_what_the_one_before_it_failed_with(bool refused)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var detail = panel.Detail;
        var pipeline = test.Services.Actions;
        var release = new TaskCompletionSource();
        static bool IsFirst(string uri) => uri.Contains("/201/reactions/like", StringComparison.Ordinal);
        fixtures.Capture.Hold = uri => IsFirst(uri) ? release.Task : Task.CompletedTask;
        if (refused)
        {
            fixtures.Capture.Status = (_, uri) => IsFirst(uri) ? HttpStatusCode.InternalServerError : null;
        }
        else
        {
            fixtures.Capture.NoAnswer = (_, uri) => IsFirst(uri);
        }

        await Assert.That(detail.StartAction("add-reaction:201:like")).IsTrue();
        await Assert.That(detail.StartAction("add-reaction:204:smile")).IsTrue();
        release.SetResult();
        await detail.WhenIdleAsync();

        var result = pipeline.LastResult!;
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Message).StartsWith("Thumb up on Robin Sample's comment");
        await Assert.That(result.Message).Contains(refused ? "had a problem with the reaction" : "Not known whether the reaction was sent");
        await Assert.That(result.Message).Contains("Added Smile to Noor Sample's comment");
        await Assert.That(pipeline.PendingUndos).Count().IsEqualTo(1);
    }

    [Test]
    public async Task Two_queued_reactions_keep_both_Undos_and_a_later_one_brings_nothing_back()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var detail = panel.Detail;
        var pipeline = test.Services.Actions;
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/201/reactions/like", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;

        await Assert.That(detail.StartAction("add-reaction:201:like")).IsTrue();
        await Assert.That(detail.StartAction("add-reaction:204:smile")).IsTrue();
        release.SetResult();
        await detail.WhenIdleAsync();

        await Assert.That(pipeline.PendingUndos.Select(u => u.Label)).IsEquivalentTo(["Undo Smile", "Undo Thumb up"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        pipeline.RunUndo(pipeline.PendingUndos[1]);
        await pipeline.LastRun;
        // The other one is still offered beside the way back of this one.
        await Wait.UntilAsync(() => pipeline.PendingUndos.Any(u => u.Label == "Undo Smile"));
        pipeline.RunUndo(pipeline.PendingUndos.Single(u => u.Label == "Undo Smile"));
        await pipeline.LastRun;
        await Assert.That(Sent(fixtures).Skip(2).Select(r => r.Split("/comments/")[1].Split('?')[0] + " " + r.Split(' ')[0]))
            .IsEquivalentTo(["201/reactions/like DELETE", "204/reactions/smile DELETE"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        pipeline.DismissResult();
        await Assert.That(detail.StartAction("add-reaction:205:heart")).IsTrue();
        await detail.WhenIdleAsync();
        await Assert.That(pipeline.PendingUndos).Count().IsEqualTo(1);
        await Assert.That(pipeline.LastResult!.Message).StartsWith("Added Heart to ");
    }

    [Test]
    public async Task The_same_item_in_another_pane_shows_what_was_accepted_without_a_request_of_its_own()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        using var beside = new WorkItemItemTab(4101, fixtures.Connection, test.Services);
        beside.OnShown();
        await beside.WhenIdleAsync();
        await Assert.That(Comment(beside.Detail, 201).HasReactions).IsFalse();
        var before = fixtures.Requests.Count;

        await Assert.That(panel.Detail.StartAction("add-reaction:201:like")).IsTrue();
        await panel.Detail.WhenIdleAsync();

        await Assert.That(Chips(Comment(beside.Detail, 201))).IsEquivalentTo(["Like 1 mine"]);
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(3);
        await Assert.That(beside.Detail.StartAction("add-reaction:201:like")).IsFalse();
    }

    [Test]
    public async Task The_model_reads_only_known_kinds_and_changes_one_person_s_count()
    {
        var mapped = CommentReactions.Map(
        [
            new WorkItemCommentReaction("confused", 1, false),
            new WorkItemCommentReaction("rocket", 4, true),
            new WorkItemCommentReaction(null, 1, false),
            new WorkItemCommentReaction("LIKE", 2, true),
            new WorkItemCommentReaction("heart", 0, false),
        ]);

        await Assert.That(mapped.Select(r => r.Kind)).IsEquivalentTo([ReactionKind.Like, ReactionKind.Confused], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(CommentReactions.Map(null)).IsEmpty();
        await Assert.That(CommentReactions.Check(isDeleted: false, readOnly: null).CanRun).IsTrue();
        await Assert.That(CommentReactions.Check(isDeleted: true, readOnly: null).CanRun).IsFalse();
        await Assert.That(CommentReactions.Check(isDeleted: false, "Read-only here.").CanRun).IsFalse();
        await Assert.That(CommentReactions.With(mapped, ReactionKind.Like, give: false)[0]).IsEqualTo(new CommentReaction(ReactionKind.Like, 1, false));
        await Assert.That(CommentReactions.With(mapped, ReactionKind.Like, give: true)).IsEquivalentTo(mapped);
        await Assert.That(CommentReactions.With(mapped, ReactionKind.Confused, give: false).Count).IsEqualTo(2);
        await Assert.That(CommentReactions.With(mapped, ReactionKind.Heart, give: true).Select(r => r.Kind))
            .IsEquivalentTo([ReactionKind.Like, ReactionKind.Heart, ReactionKind.Confused], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    private static async Task<WorkItemPanel> OpenAsync(DefaultFixtures fixtures, TestServices test, ActiveConnection? connection = null)
    {
        var panel = new WorkItemPanel(connection ?? fixtures.Connection, test.Services);
        await panel.WhenLoadedAsync();
        panel.Detail.Selection.SelectRow(panel.VisibleRows().Single(r => r.Id == 4101));
        await Wait.UntilAsync(() => panel.Detail.Comments.Count > 0);
        await panel.Detail.WhenIdleAsync();
        return panel;
    }
}
