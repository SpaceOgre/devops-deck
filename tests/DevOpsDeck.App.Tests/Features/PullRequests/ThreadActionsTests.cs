using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>Reply, Resolve, Reactivate and New comment against the default fixtures: when each applies, its text, and what it sends.</summary>
public class ThreadActionsTests
{
    // What a 403 on Undo says (the client's words for a refused request).
    private const string RefusedText = "Azure DevOps refused access (HTTP 403). The token may be missing a scope, or your account lacks a permission.";

    private const string Pr4821 = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821";

    [Test]
    public async Task Reply_shows_the_request_as_typed_needs_text_and_sends_exactly_that()
    {
        using var fixtures = new DefaultFixtures();
        var subject = await SubjectAsync(fixtures, 1);
        var refreshed = 0;

        var action = ReplyToThread.Create(fixtures.Connection, subject, () => refreshed++);

        await Assert.That(ReplyToThread.Check(subject).CanRun).IsTrue();
        await Assert.That(action.Title).IsEqualTo("Reply to Ivo Sample's thread on src/Export/RetryBudget.cs, line 42 (!4821)?");
        await Assert.That(action.Consequence).DoesNotContain("reactivate");
        await Assert.That(action.Comment!.IsRequired).IsTrue();
        await Assert.That(action.Comment.IsMultiline).IsTrue();

        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(action);
        await Assert.That(pipeline.CanConfirm).IsFalse();
        pipeline.Comment = "   \n ";
        await Assert.That(pipeline.CanConfirm).IsFalse();
        pipeline.Confirm();
        await Assert.That(fixtures.Bodies).IsEmpty();

        pipeline.Comment = "Added a test.\n\n- two tenants\n- one budget each";
        var body = """{"parentCommentId":1,"content":"Added a test.\n\n- two tenants\n- one budget each","commentType":1}""";
        await Assert.That(pipeline.PendingDetails).StartsWith($"POST {Pr4821}/threads/1/comments?api-version=7.1\n{body}");
        await Assert.That(pipeline.PendingSubject).IsEqualTo("orders-api · Add retry budget to the export worker");
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(refreshed).IsEqualTo(1);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Replied to Ivo Sample's thread on src/Export/RetryBudget.cs, line 42 (!4821).");
        await Assert.That(fixtures.Bodies).IsEquivalentTo([("POST", $"{Pr4821}/threads/1/comments?api-version=7.1", body)]);
    }

    [Test]
    public async Task Reply_on_a_resolved_thread_says_its_status_stays()
    {
        using var fixtures = new DefaultFixtures();
        var subject = await SubjectAsync(fixtures, 3);

        var action = ReplyToThread.Create(fixtures.Connection, subject, null);

        await Assert.That(action.Consequence).Contains("Its status stays as it is; reactivate it if it needs another look.");
    }

    [Test]
    public async Task Resolve_applies_to_an_unresolved_thread_and_sets_it_fixed()
    {
        using var fixtures = new DefaultFixtures();
        var active = await SubjectAsync(fixtures, 1);
        var pending = await SubjectAsync(fixtures, 2);
        var fixedOne = await SubjectAsync(fixtures, 3);
        var wontFix = await SubjectAsync(fixtures, 5);

        await Assert.That(ResolveThread.Check(active).CanRun).IsTrue();
        await Assert.That(ResolveThread.Check(pending).CanRun).IsTrue();
        await Assert.That(ResolveThread.Check(fixedOne).Reason).IsEqualTo("It is already resolved.");
        await Assert.That(ResolveThread.Check(wontFix).Reason).IsEqualTo("It is already won't fix.");

        // Direct: sent at once, no dialog; Undo sets the status it had (pending), and its own Undo resolves it again.
        var refreshed = 0;
        var action = ResolveThread.Create(fixtures.Connection, pending, () => refreshed++);
        await Assert.That(action.RequiresConfirmation).IsFalse();
        await Assert.That(action.Name).IsEqualTo("resolve-thread");
        await Assert.That(action.Details).IsEqualTo($"PATCH {Pr4821}/threads/2?api-version=7.1\n{{\"status\":2}}");

        var pipeline = new ActionPipeline();
        await Assert.That(await pipeline.RunAsync(action)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Resolved Noor Sample's thread (!4821).");
        await Assert.That(refreshed).IsEqualTo(1);

        pipeline.PendingUndo!.Run();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Set Noor Sample's thread (!4821) back to Pending.");
        pipeline.PendingUndo!.Run();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(fixtures.Bodies).IsEquivalentTo(
        [
            ("PATCH", $"{Pr4821}/threads/2?api-version=7.1", "{\"status\":2}"),
            ("PATCH", $"{Pr4821}/threads/2?api-version=7.1", "{\"status\":6}"),
            ("PATCH", $"{Pr4821}/threads/2?api-version=7.1", "{\"status\":2}"),
        ], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(refreshed).IsEqualTo(3);
    }

    [Test]
    public async Task Reactivate_applies_to_a_resolved_thread_and_sets_it_active()
    {
        using var fixtures = new DefaultFixtures();
        var active = await SubjectAsync(fixtures, 1);
        var wontFix = await SubjectAsync(fixtures, 5);

        await Assert.That(ReactivateThread.Check(active).Reason).IsEqualTo("It is active, not resolved.");
        await Assert.That(ReactivateThread.Check(wontFix).CanRun).IsTrue();

        // Direct: Undo sets the resolved status it had (won't fix), not plain resolved.
        var action = ReactivateThread.Create(fixtures.Connection, wontFix, null);
        await Assert.That(action.RequiresConfirmation).IsFalse();
        await Assert.That(action.Name).IsEqualTo("reactivate-thread");

        var pipeline = new ActionPipeline();
        await Assert.That(await pipeline.RunAsync(action)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Reactivated Noor Sample's thread (!4821).");
        pipeline.PendingUndo!.Run();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Set Noor Sample's thread (!4821) back to Won't fix.");

        await Assert.That(fixtures.Bodies).IsEquivalentTo(
        [
            ("PATCH", $"{Pr4821}/threads/5?api-version=7.1", "{\"status\":1}"),
            ("PATCH", $"{Pr4821}/threads/5?api-version=7.1", "{\"status\":3}"),
        ], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_thread_without_a_known_status_is_asked_first_and_offers_no_undo()
    {
        using var fixtures = new DefaultFixtures();
        var active = await SubjectAsync(fixtures, 1);
        var unknown = active with { Thread = active.Thread with { Status = ThreadStatus.Unknown } };

        var action = ResolveThread.Create(fixtures.Connection, unknown, null);

        await Assert.That(action.RequiresConfirmation).IsTrue();
        await Assert.That(action.Consequence).StartsWith("Azure DevOps did not say its status, so the app could not set it back afterwards.");
        await Assert.That(await RunConfirmedAsync(action)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies).IsEquivalentTo([("PATCH", $"{Pr4821}/threads/1?api-version=7.1", "{\"status\":2}")]);
    }

    [Test]
    public async Task Undo_that_azure_devops_refuses_says_so_and_offers_no_further_undo()
    {
        using var fixtures = new DefaultFixtures();
        var pending = await SubjectAsync(fixtures, 2);
        var pipeline = new ActionPipeline();
        await pipeline.RunAsync(ResolveThread.Create(fixtures.Connection, pending, null));

        fixtures.Capture.Status = (_, _) => System.Net.HttpStatusCode.Forbidden;
        pipeline.PendingUndo!.Run();

        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).StartsWith(RefusedText);
        await Assert.That(pipeline.PendingUndo).IsNull();
    }

    [Test]
    public async Task An_answer_with_another_status_than_the_one_sent_offers_no_undo()
    {
        using var fixtures = new DefaultFixtures();
        var pending = await SubjectAsync(fixtures, 2);
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/threads/2?", StringComparison.Ordinal)
            ? body.Replace("\"id\": 7,", "\"id\": 2, \"status\": \"active\",", StringComparison.Ordinal)
            : body;
        var pipeline = new ActionPipeline();

        await Assert.That(await pipeline.RunAsync(ResolveThread.Create(fixtures.Connection, pending, null))).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(
            "Sent, but Azure DevOps answered that Noor Sample's thread (!4821) is Active, not what was sent; so Undo is not offered.");
        await Assert.That(pipeline.PendingUndo).IsNull();
    }

    [Test]
    public async Task Undo_is_refused_when_a_read_since_shows_someone_changed_the_thread()
    {
        using var fixtures = new DefaultFixtures();
        var pending = await SubjectAsync(fixtures, 2);
        ThreadStatus? read = null;
        var pipeline = new ActionPipeline();
        await pipeline.RunAsync(ResolveThread.Create(fixtures.Connection, pending, null, _ => read));

        // Read since as won't fix: neither what this action left (resolved) nor what Undo sets (pending).
        read = ThreadStatus.WontFix;
        pipeline.PendingUndo!.Run();

        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(
            "Undo was not sent: Noor Sample's thread (!4821) is Won't fix now, not Resolved as you left it, so someone changed it since.");
        await Assert.That(pipeline.PendingUndo).IsNull();
        await Assert.That(fixtures.Bodies).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(ThreadStatus.Fixed)]
    [Arguments(ThreadStatus.Pending)]
    public async Task Undo_is_sent_when_a_read_since_shows_the_status_left_or_the_one_undo_sets(ThreadStatus read)
    {
        using var fixtures = new DefaultFixtures();
        var pending = await SubjectAsync(fixtures, 2);
        var pipeline = new ActionPipeline();
        await pipeline.RunAsync(ResolveThread.Create(fixtures.Connection, pending, null, _ => read));

        pipeline.PendingUndo!.Run();

        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies[^1].Body).IsEqualTo("{\"status\":6}");
    }

    [Test]
    public async Task New_comment_starts_an_active_thread_on_the_pull_request()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await FindAsync(fixtures, 4821);

        var action = AddPullRequestComment.Create(fixtures.Connection, pr, null);

        await Assert.That(AddPullRequestComment.Check(pr).CanRun).IsTrue();
        await Assert.That(action.Title).IsEqualTo("Comment on !4821?");
        await Assert.That(action.Comment!.IsRequired).IsTrue();

        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(action);
        pipeline.Comment = "Ready for another look.";
        var body = """{"comments":[{"parentCommentId":0,"content":"Ready for another look.","commentType":1}],"status":1}""";
        await Assert.That(pipeline.PendingDetails).IsEqualTo($"POST {Pr4821}/threads?api-version=7.1\n{body}");
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Commented on !4821.");
        await Assert.That(fixtures.Bodies).IsEquivalentTo([("POST", $"{Pr4821}/threads?api-version=7.1", body)]);
    }

    [Test]
    public async Task Every_thread_action_is_in_the_palette_list_with_its_key()
    {
        var names = PullRequestActions.All.ToDictionary(a => a.Name, a => a.Shortcut);

        await Assert.That(names["new-comment"]).IsEqualTo("N");
        await Assert.That(names["reply"]).IsEqualTo("R");
        await Assert.That(names["resolve-thread"]).IsEqualTo("E");
        await Assert.That(names["reactivate-thread"]).IsEqualTo("Shift+E");
    }

    private static async Task<ThreadSubject> SubjectAsync(DefaultFixtures fixtures, int threadId)
    {
        var pr = await FindAsync(fixtures, 4821);
        var threads = await LoadPullRequestConversation.ThreadsAsync(fixtures.Connection, pr, CancellationToken.None);
        return new ThreadSubject(pr, threads.Single(t => t.Id == threadId));
    }

    private static async Task<PullRequestSnapshot> FindAsync(DefaultFixtures fixtures, int id)
    {
        var created = await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);
        var reviewing = await LoadPullRequests.ReviewingAsync(fixtures.Connection, CancellationToken.None);
        return created.Items.Concat(reviewing.Items).Single(p => p.Id == id);
    }

    private static async Task<ActionOutcome> RunConfirmedAsync(ActionRequest action)
    {
        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(action);
        pipeline.Confirm();
        return await running;
    }
}
