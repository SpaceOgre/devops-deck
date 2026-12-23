using System.Net;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>A work item's tags against the default fixtures: Task 4102 (revision 6) has "Backend; Needs design".</summary>
public class ChangeWorkItemTagsTests
{
    private const string Item = "https://dev.azure.com/fabrikam-sample/_apis/wit/workitems/4102?api-version=7.1";

    [Test]
    public async Task Adding_reads_the_item_again_and_patches_the_whole_list_with_a_rev_test()
    {
        using var fixtures = new DefaultFixtures();
        var item = await ItemAsync(fixtures);
        var pipeline = new ActionPipeline();
        var log = new MemoryLog();
        pipeline.Log = log;
        IReadOnlyList<string> shown = [];

        var sent = await pipeline.RunAsync(ChangeWorkItemTags.Add(fixtures.Connection, item, ["Backend", "Needs design"], "Överföring", t => shown = t, null));

        await Assert.That(sent).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Added the tag Överföring to Task 4102.");
        var read = fixtures.Capture.Bodies.Where(b => b.Uri.Contains("workitemsbatch", StringComparison.Ordinal)).Select(b => b.Body).ToList();
        await Assert.That(read[^2]).IsEqualTo("""{"ids":[4102],"fields":["System.Tags"],"errorPolicy":"omit"}""");
        // Then the project check, right before the PATCH.
        await Assert.That(read[^1]).IsEqualTo("""{"ids":[4102],"fields":["System.TeamProject"],"errorPolicy":"omit"}""");
        var patch = fixtures.Bodies.Single();
        await Assert.That(patch.Method).IsEqualTo("PATCH");
        await Assert.That(patch.Uri).IsEqualTo(Item);
        await Assert.That(patch.Body).IsEqualTo(
            """[{"op":"test","path":"/rev","value":6},{"op":"add","path":"/fields/System.Tags","value":"Backend; Needs design; \u00D6verf\u00F6ring"}]""");
        await Assert.That(shown).IsEquivalentTo(["Backend", "Needs design", "Överföring"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(log.ToString()).DoesNotContain("verf");
    }

    [Test]
    public async Task Removing_keeps_the_others_as_they_are_and_undo_adds_only_that_tag()
    {
        using var fixtures = new DefaultFixtures();
        var item = await ItemAsync(fixtures);
        var pipeline = new ActionPipeline();

        await pipeline.RunAsync(ChangeWorkItemTags.Remove(fixtures.Connection, item, ["Backend", "Needs design"], "needs design", _ => { }, null));

        await Assert.That(fixtures.Bodies.Single().Body).IsEqualTo(
            """[{"op":"test","path":"/rev","value":6},{"op":"add","path":"/fields/System.Tags","value":"Backend"}]""");

        // Someone added Export meanwhile and the item moved on: Undo adds only the removed tag to what is there now.
        fixtures.Capture.MapBody = (uri, body) => body.Contains("System.Tags\": \"Backend; Needs design\"", StringComparison.Ordinal)
            ? body.Replace("Backend; Needs design", "Backend; Export", StringComparison.Ordinal).Replace("\"rev\": 6", "\"rev\": 8", StringComparison.Ordinal)
            : body;
        pipeline.RunFollowUp();
        await pipeline.LastRun;

        await Assert.That(fixtures.Bodies[^1].Body).IsEqualTo(
            """[{"op":"test","path":"/rev","value":8},{"op":"add","path":"/fields/System.Tags","value":"Backend; Export; needs design"}]""");
    }

    [Test]
    public async Task Removing_the_last_tag_removes_the_field()
    {
        using var fixtures = new DefaultFixtures();
        var item = await ItemAsync(fixtures);
        fixtures.Capture.MapBody = (_, body) => body.Replace("Backend; Needs design", "Backend", StringComparison.Ordinal);
        var pipeline = new ActionPipeline();

        await pipeline.RunAsync(ChangeWorkItemTags.Remove(fixtures.Connection, item, ["Backend"], "Backend", _ => { }, null));

        await Assert.That(fixtures.Bodies.Single().Body).IsEqualTo("""[{"op":"test","path":"/rev","value":6},{"op":"remove","path":"/fields/System.Tags"}]""");
    }

    [Test]
    public async Task A_change_in_between_is_read_and_tried_once_more()
    {
        using var fixtures = new DefaultFixtures();
        var item = await ItemAsync(fixtures);
        var (reads, patches) = (0, 0);
        fixtures.Capture.Status = (method, _) => method == "PATCH" && ++patches == 1 ? HttpStatusCode.PreconditionFailed : null;
        fixtures.Capture.MapBody = (_, body) => body.Contains("System.Tags\": \"", StringComparison.Ordinal) && ++reads > 1
            ? body.Replace("\"rev\": 6", "\"rev\": 7", StringComparison.Ordinal).Replace("Needs design", "Needs design; Infra", StringComparison.Ordinal)
            : body;
        var pipeline = new ActionPipeline();

        await Assert.That(await pipeline.RunAsync(ChangeWorkItemTags.Add(fixtures.Connection, item, ["Backend"], "Export", _ => { }, null)))
            .IsEqualTo(ActionOutcome.Sent);

        await Assert.That(patches).IsEqualTo(2);
        await Assert.That(fixtures.Bodies[^1].Body).IsEqualTo(
            """[{"op":"test","path":"/rev","value":7},{"op":"add","path":"/fields/System.Tags","value":"Backend; Needs design; Infra; Export"}]""");
    }

    [Test]
    public async Task A_second_refusal_is_not_tried_again_and_the_first_one_is_reported()
    {
        using var fixtures = new DefaultFixtures();
        var item = await ItemAsync(fixtures);
        var reads = 6;
        fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.PreconditionFailed : null;
        fixtures.Capture.MapBody = (_, body) => body.Contains("System.Tags\": \"", StringComparison.Ordinal)
            ? body.Replace("\"rev\": 6", $"\"rev\": {reads++}", StringComparison.Ordinal)
            : body;
        var pipeline = new ActionPipeline();

        await Assert.That(await pipeline.RunAsync(ChangeWorkItemTags.Add(fixtures.Connection, item, ["Backend"], "Export", _ => { }, null)))
            .IsEqualTo(ActionOutcome.Failed);

        await Assert.That(pipeline.LastResult!.Message).Contains("Refused by the test.");
        await Assert.That(fixtures.Capture.Sent.Count(s => s.Method == "PATCH")).IsEqualTo(2);
    }

    [Test]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.InternalServerError)]
    public async Task A_second_try_that_fails_for_another_reason_reports_that_one(HttpStatusCode second)
    {
        using var fixtures = new DefaultFixtures();
        var item = await ItemAsync(fixtures);
        var reads = 6;
        var patches = 0;
        fixtures.Capture.Status = (method, _) => method != "PATCH" ? null
            : ++patches == 1 ? HttpStatusCode.PreconditionFailed : second;
        fixtures.Capture.MapBody = (_, body) => body.Contains("System.Tags\": \"", StringComparison.Ordinal)
            ? body.Replace("\"rev\": 6", $"\"rev\": {reads++}", StringComparison.Ordinal)
            : body;
        var pipeline = new ActionPipeline();

        await Assert.That(await pipeline.RunAsync(ChangeWorkItemTags.Add(fixtures.Connection, item, ["Backend"], "Export", _ => { }, null)))
            .IsEqualTo(ActionOutcome.Failed);

        await Assert.That(pipeline.LastResult!.Message).Contains($"{(int)second}");
        await Assert.That(patches).IsEqualTo(2);
    }

    [Test]
    public async Task A_refusal_with_no_change_in_between_is_said_and_not_sent_again()
    {
        using var fixtures = new DefaultFixtures();
        var item = await ItemAsync(fixtures);
        fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.BadRequest : null;
        var pipeline = new ActionPipeline();

        await Assert.That(await pipeline.RunAsync(ChangeWorkItemTags.Add(fixtures.Connection, item, ["Backend"], "Export", _ => { }, null)))
            .IsEqualTo(ActionOutcome.Failed);

        await Assert.That(pipeline.LastResult!.Message).Contains("Refused by the test.");
        await Assert.That(fixtures.Capture.Sent.Count(s => s.Method == "PATCH")).IsEqualTo(1);
    }

    [Test]
    public async Task A_read_that_fails_after_a_refusal_reports_the_refusal()
    {
        using var fixtures = new DefaultFixtures();
        var item = await ItemAsync(fixtures);
        var patched = false;
        fixtures.Capture.Status = (method, uri) =>
        {
            if (method == "PATCH")
            {
                patched = true;
                return HttpStatusCode.BadRequest;
            }

            return patched && uri.Contains("workitemsbatch", StringComparison.Ordinal) ? HttpStatusCode.InternalServerError : null;
        };
        var pipeline = new ActionPipeline();

        await Assert.That(await pipeline.RunAsync(ChangeWorkItemTags.Add(fixtures.Connection, item, ["Backend"], "Export", _ => { }, null)))
            .IsEqualTo(ActionOutcome.Failed);

        await Assert.That(pipeline.LastResult!.Message).Contains("Refused by the test.");
        await Assert.That(pipeline.LastResult.Message).DoesNotContain("500");
        await Assert.That(fixtures.Capture.Sent.Count(s => s.Method == "PATCH")).IsEqualTo(1);
    }

    [Test]
    public async Task Creating_asks_first_and_a_refusal_names_the_permission()
    {
        using var fixtures = new DefaultFixtures();
        var item = await ItemAsync(fixtures);
        fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.Forbidden : null;
        var pipeline = new ActionPipeline();

        var action = ChangeWorkItemTags.Create(fixtures.Connection, item, ["Backend"], "exp", _ => { }, null);
        await Assert.That(action.RequiresConfirmation).IsTrue();
        await Assert.That(action.Consequence).Contains("added to Task 4102");
        var run = pipeline.RunAsync(action);
        pipeline.Confirm();

        await Assert.That(await run).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).Contains("“Create tag definition”");
    }

    private static async Task<WorkItemSnapshot> ItemAsync(DefaultFixtures fixtures)
    {
        var list = await LoadWorkItems.RunAsync(
            fixtures.Connection,
            new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time),
            fixtures.Time,
            CancellationToken.None);
        return list.Items.Single(i => i.Id == 4102);
    }
}
