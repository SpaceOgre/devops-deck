using System.Net;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// A pull request's tags against the default fixtures: !4821 has Frontend and Backend (and an inactive Needs-design).
/// </summary>
public class TagPullRequestTests
{
    private const string Labels = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821/labels";

    [Test]
    public async Task Adding_a_tag_posts_its_name_and_undo_removes_that_tag_only()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await PrAsync(fixtures);
        var pipeline = new ActionPipeline();
        var log = new MemoryLog();
        pipeline.Log = log;
        IReadOnlyList<string> shown = [];

        var action = TagPullRequest.Add(fixtures.Connection, pr, "Export", t => shown = t, () => null, null);

        await Assert.That(action.Kind).IsEqualTo(ActionKind.Direct);
        await Assert.That(await pipeline.RunAsync(action)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Added the tag Export to !4821.");
        await Assert.That(fixtures.Bodies.Single()).IsEqualTo(("POST", $"{Labels}?api-version=7.1", """{"name":"Export"}"""));
        await Assert.That(shown).IsEquivalentTo(["Frontend", "Backend", "Export"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        // The labels as they are after it, so Undo finds the tag (a list refresh in between changes nothing of this).
        fixtures.Capture.MapBody = WithExport;
        pipeline.RunFollowUp();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Removed the tag Export from !4821.");
        await Assert.That(fixtures.Capture.Sent[^1]).IsEqualTo(("DELETE", $"{Labels}/5a3c1e00-0000-4000-8000-000000000932?api-version=7.1"));
        await Assert.That(shown).IsEquivalentTo(["Frontend", "Backend"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(log.ToString()).DoesNotContain("Export");
    }

    [Test]
    public async Task A_tag_already_there_sends_nothing_and_offers_no_undo_whatever_its_case()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await PrAsync(fixtures);
        var pipeline = new ActionPipeline();

        await Assert.That(await pipeline.RunAsync(TagPullRequest.Add(fixtures.Connection, pr, "backend", _ => { }, () => null, null))).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(pipeline.LastResult!.Succeeded).IsTrue();
        await Assert.That(pipeline.LastResult.Message).IsEqualTo("!4821 has the tag backend already.");
        await Assert.That(fixtures.Bodies).IsEmpty();
        await Assert.That(pipeline.PendingUndo).IsNull();
    }

    [Test]
    public async Task Removing_a_tag_deletes_it_by_id_and_undo_adds_it_again()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await PrAsync(fixtures);
        var pipeline = new ActionPipeline();

        await pipeline.RunAsync(TagPullRequest.Remove(fixtures.Connection, pr, "Backend", _ => { }, () => null, null));

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Removed the tag Backend from !4821.");
        await Assert.That(fixtures.Capture.Sent[^1]).IsEqualTo(("DELETE", $"{Labels}/5a3c1e00-0000-4000-8000-000000000902?api-version=7.1"));

        fixtures.Capture.MapBody = WithoutBackend;
        pipeline.RunFollowUp();
        await pipeline.LastRun;

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Added the tag Backend to !4821.");
        await Assert.That(fixtures.Bodies[^1].Body).IsEqualTo("""{"name":"Backend"}""");
    }

    [Test]
    public async Task Removing_a_tag_that_is_gone_is_no_error()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await PrAsync(fixtures);
        var pipeline = new ActionPipeline();

        await pipeline.RunAsync(TagPullRequest.Remove(fixtures.Connection, pr, "Export", _ => { }, () => null, null));

        await Assert.That(pipeline.LastResult!.Succeeded).IsTrue();
        await Assert.That(pipeline.LastResult.Message).IsEqualTo("!4821 no longer has the tag Export.");
        await Assert.That(fixtures.Capture.Sent.Where(s => s.Method == "DELETE")).IsEmpty();
    }

    [Test]
    public async Task Undo_is_not_sent_once_the_pull_request_takes_no_writes()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await PrAsync(fixtures);
        var pipeline = new ActionPipeline();
        string? closed = null;

        await pipeline.RunAsync(TagPullRequest.Add(fixtures.Connection, pr, "Export", _ => { }, () => closed, null));
        closed = "This pull request is completed.";
        var sent = fixtures.Capture.Sent.Count;
        pipeline.RunFollowUp();

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Undo is not sent: This pull request is completed.");
        await Assert.That(fixtures.Capture.Sent.Count).IsEqualTo(sent);
    }

    [Test]
    public async Task Creating_a_tag_asks_first_in_plain_words_then_reads_the_tags_and_posts()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await PrAsync(fixtures);
        var pipeline = new ActionPipeline();

        var action = TagPullRequest.Create(fixtures.Connection, pr, " exp ", _ => { }, () => null, null);

        await Assert.That(action.RequiresConfirmation).IsTrue();
        await Assert.That(action.Name).IsEqualTo("create-tag");
        await Assert.That(action.Title).IsEqualTo("Create the tag “exp”?");
        await Assert.That(action.Consequence).IsEqualTo(
            "A new tag is created in the project and added to !4821, and everyone in the project will see it in their lists. "
            + "Removing it from the pull request does not delete the tag at once: Azure DevOps deletes a tag that has not been used for three days. "
            + "If you may not create tags in this project, Azure DevOps refuses and nothing changes.");
        await Assert.That(action.Details).StartsWith($"POST {Labels}?api-version=7.1\n" + """{"name":"exp"}""");

        var run = pipeline.RunAsync(action);
        await Assert.That(fixtures.Bodies).IsEmpty();
        pipeline.Confirm();
        await Assert.That(await run).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Created the tag exp and added it to !4821.");
        await Assert.That(fixtures.Capture.Sent.Select(s => s.Method + " " + new Uri(s.Uri).AbsolutePath.Split('/')[^1]).Where(s => s.EndsWith("tags", StringComparison.Ordinal) || s.StartsWith("POST", StringComparison.Ordinal)))
            .IsEquivalentTo(["GET tags", "POST labels"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_name_another_case_of_an_existing_tag_is_not_created()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await PrAsync(fixtures);
        var pipeline = new ActionPipeline();

        var run = pipeline.RunAsync(TagPullRequest.Create(fixtures.Connection, pr, "ÖVERFÖRING", _ => { }, () => null, null));
        pipeline.Confirm();

        await Assert.That(await run).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("The tag “Överföring” exists already: nothing was sent. Pick it from the list.");
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task A_refused_create_says_Azure_DevOps_s_words_and_the_permission()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await PrAsync(fixtures);
        fixtures.Capture.Status = (method, _) => method == "POST" ? HttpStatusCode.Forbidden : null;
        var pipeline = new ActionPipeline();

        var run = pipeline.RunAsync(TagPullRequest.Create(fixtures.Connection, pr, "exp", _ => { }, () => null, null));
        pipeline.Confirm();

        await Assert.That(await run).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).StartsWith("Could not create the tag “exp”. Azure DevOps said:");
        await Assert.That(pipeline.LastResult.Message).Contains("“Create tag definition”");
    }

    [Test]
    public async Task A_pull_request_closed_since_the_choice_takes_no_add_remove_or_create()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await PrAsync(fixtures);
        var pipeline = new ActionPipeline();
        static string Closed() => "This pull request is completed.";

        ActionRequest[] actions =
        [
            TagPullRequest.Add(fixtures.Connection, pr, "Export", _ => { }, Closed, null),
            TagPullRequest.Remove(fixtures.Connection, pr, "Backend", _ => { }, Closed, null),
            TagPullRequest.Create(fixtures.Connection, pr, "exp", _ => { }, Closed, null),
        ];
        foreach (var action in actions)
        {
            var run = pipeline.RunAsync(action);
            pipeline.Confirm();

            await Assert.That(await run).IsEqualTo(ActionOutcome.NotSent);
            await Assert.That(pipeline.LastResult!.Message).IsEqualTo("This pull request is completed. Nothing was sent.");
        }

        await Assert.That(fixtures.Capture.Sent.Where(s => s.Method != "GET")).IsEmpty();
    }

    [Test]
    public async Task A_pull_request_completed_while_its_labels_are_read_gets_no_write()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await PrAsync(fixtures);
        var pipeline = new ActionPipeline();
        string? closed = null;
        fixtures.Capture.Hold = uri =>
        {
            if (uri.Contains("/4821/labels", StringComparison.Ordinal))
            {
                closed = "This pull request is completed.";
            }

            return Task.CompletedTask;
        };

        await Assert.That(await pipeline.RunAsync(TagPullRequest.Add(fixtures.Connection, pr, "Export", _ => { }, () => closed, null)))
            .IsEqualTo(ActionOutcome.NotSent);

        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task A_create_is_not_sent_when_the_project_s_tags_cannot_be_read()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await PrAsync(fixtures);
        fixtures.Capture.Status = (_, uri) => uri.Contains("/_apis/wit/tags", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        var pipeline = new ActionPipeline();

        var run = pipeline.RunAsync(TagPullRequest.Create(fixtures.Connection, pr, "exp", _ => { }, () => null, null));
        pipeline.Confirm();

        await Assert.That(await run).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("The project's tags could not be read, so nothing was sent. F5 reads them again.");
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    private static string WithExport(string uri, string body) =>
        uri.Contains("/4821/labels?", StringComparison.Ordinal) && body.Contains("Frontend", StringComparison.Ordinal)
            ? body.Replace("\"value\": [", "\"value\": [ {\"id\": \"5a3c1e00-0000-4000-8000-000000000932\", \"name\": \"Export\", \"active\": true},", StringComparison.Ordinal)
            : body;

    private static string WithoutBackend(string uri, string body) =>
        uri.Contains("/4821/labels?", StringComparison.Ordinal) ? body.Replace("\"Backend\"", "\"Other\"", StringComparison.Ordinal) : body;

    private static async Task<PullRequestSnapshot> PrAsync(DefaultFixtures fixtures) =>
        (await LoadPullRequests.AllActiveAsync(fixtures.Connection, null, CancellationToken.None)).Items.Single(p => p.Id == 4821);
}
