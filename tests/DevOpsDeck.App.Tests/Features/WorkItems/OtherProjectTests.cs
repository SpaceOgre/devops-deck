using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Features.Sprints;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// A work item of another project of the organisation is read-only: however it is reached it is read by id (a link, a
/// parent or child, <c>#id</c>, the palette), and the connected project's states, team and profile are not its own.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class OtherProjectTests
{
    private const string Other = "Other Project";

    private const string Why = "This work item is in Other Project. It is read-only here: open it in the browser to change it.";

    [Test]
    public async Task A_work_item_of_another_project_is_read_only_beside()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        InOtherProject(fixtures, 4102);
        using var tab = new WorkItemItemTab(4102, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var detail = tab.Detail;

        await Assert.That(detail.OtherProjectNote).IsEqualTo(Why);
        await Assert.That(detail.Selected!.States).IsEmpty();
        await Assert.That(detail.Selected.TypeColour).IsNull();
        await Assert.That(detail.Selected.Snapshot!.Deployed).IsNull();
        await Assert.That(detail.StateOptions).IsEmpty();
        await Assert.That(detail.StateUnavailableReason).IsNull();
        await Assert.That(detail.Environments.IsShown).IsFalse();
        await Assert.That(detail.TagEditing.CanEdit).IsFalse();
        await Assert.That(detail.TagEditing.UnavailableReason).IsEqualTo(Why);
        foreach (var action in new[] { detail.NextStateAction, detail.AssignToMeAction, detail.MoveToSprintAction, detail.EditAction, detail.NewCommentAction })
        {
            await Assert.That(action.CanRun).IsFalse();
            await Assert.That(action.UnavailableReason).IsEqualTo(Why);
        }

        await Assert.That(detail.OpenAction.CanRun).IsTrue();
        await Assert.That(OpenWorkItemInBrowser.Url(fixtures.Connection, detail.Selected.Snapshot).AbsoluteUri)
            .EndsWith("/Other%20Project/_workitems/edit/4102");

        // Its own project's comments, and no states asked for its type (its parent, in this project, has another).
        await Assert.That(fixtures.Requests.Any(r => r.Contains("GET Other Project/_apis/wit/workItems/4102/comments", StringComparison.Ordinal))).IsTrue();
        await Assert.That(fixtures.Requests.Any(r => r.Contains("/workitemtypes/Task", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task The_fixtures_item_of_another_project_shows_its_own_facts_and_nothing_of_this_team()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new WorkItemItemTab(4190, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var row = tab.Detail.Selected!;

        await Assert.That(tab.ErrorText).IsNull();
        await Assert.That(tab.Detail.OtherProjectNote).Contains("Billing Engine").And.Contains("open it in the browser");
        await Assert.That(row.Type).IsEqualTo("Requirement");
        await Assert.That(row.State).IsEqualTo("In analysis");
        // A sprint of this team's has the same name: no phase and no days left are taken from it.
        await Assert.That(row.Sprint).IsEqualTo("Sprint 23");
        await Assert.That(row.Snapshot!.Deployed).IsNull();
        await Assert.That(tab.Detail.StateOptions).IsEmpty();
        await Assert.That(tab.Detail.MoveTargets).IsEmpty();

        // Nothing of this team or its process is asked for it, and every request had an answer.
        await Assert.That(fixtures.Requests.Where(r => r.Contains("/_apis/work/", StringComparison.Ordinal) || r.Contains("/workitemtypes/", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    [Test]
    [Arguments("next-state")]
    [Arguments("assign-to-me")]
    [Arguments("new-comment")]
    [Arguments("tags")]
    [Arguments("edit")]
    [Arguments("state:Closed")]
    [Arguments("move-to-sprint:Sprint 24")]
    public async Task A_key_or_palette_command_that_would_change_it_says_why_and_sends_nothing(string name)
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        InOtherProject(fixtures, 4102);
        using var tab = new WorkItemItemTab(4102, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        await Assert.That(tab.Detail.StartAction(name)).IsFalse();

        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo(Why);
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task An_own_item_beside_stays_writable_and_a_parent_elsewhere_gets_no_colour_of_this_project()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var first = new WorkItemItemTab(4102, fixtures.Connection, test.Services);
        first.OnShown();
        await first.WhenIdleAsync();
        var parent = first.Detail.Selected!.Snapshot!.ParentId!.Value;
        InOtherProject(fixtures, parent);

        using var tab = new WorkItemItemTab(4102, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        await Assert.That(tab.Detail.OtherProjectNote).IsNull();
        await Assert.That(tab.Detail.StateOptions).IsNotEmpty();
        await Assert.That(tab.Detail.Selected!.ParentTypeColour).IsNull();
    }

    [Test]
    public async Task A_state_change_of_an_item_that_is_elsewhere_by_now_is_not_sent()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new WorkItemItemTab(4113, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        // The pane still holds what it read; the item has been moved since.
        InOtherProject(fixtures, 4113);
        await Assert.That(tab.Detail.StartAction("next-state")).IsTrue();
        await test.Services.Actions.LastRun;

        await Assert.That(test.Services.Actions.LastResult!.Message).Contains("work item 4113 is in Other Project");
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task Undo_of_an_item_that_is_elsewhere_by_now_is_not_sent()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new WorkItemItemTab(4113, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await Assert.That(tab.Detail.StartAction("next-state")).IsTrue();
        await test.Services.Actions.LastRun;
        var undo = test.Services.Actions.PendingUndo;
        await Assert.That(undo).IsNotNull();
        var patches = fixtures.Bodies.Count;

        InOtherProject(fixtures, 4113);
        test.Services.Actions.RunUndo(undo!);
        await test.Services.Actions.LastRun;

        await Assert.That(test.Services.Actions.LastResult!.Message).Contains("is in Other Project");
        await Assert.That(fixtures.Bodies.Count).IsEqualTo(patches);
    }

    [Test]
    public async Task A_run_of_another_project_does_not_open_beside()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.MapBody = (uri, text) =>
        {
            if (!uri.Contains("buildIds=", StringComparison.Ordinal))
            {
                return text;
            }

            var answer = JsonNode.Parse(text)!;
            foreach (var run in answer["value"]!.AsArray())
            {
                run!["project"] = new JsonObject { ["id"] = "00000000-0000-0000-0000-000000000002", ["name"] = Other };
            }

            return answer.ToJsonString();
        };
        using var tab = new PipelineRunItemTab(9132, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        await Assert.That(tab.ErrorText).Contains("returned no run 9132");
        await Assert.That(tab.Detail.Selected).IsNull();
    }

    [Test]
    public async Task A_renamed_projects_items_carry_the_saved_name_again()
    {
        var routes = new RouteHandler().Json(
            $"_apis/projects/{SampleConnection.ProjectId:D}",
            """{"id":"00000000-0000-0000-0000-000000000003","name":"Renamed","state":"wellFormed"}""");
        var connection = new ActiveConnection(
            new AdoHttp(new HttpClient(routes), AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(SampleJson.Token)),
            "Sample Project", SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId, DefaultFixtures.Me);
        var own = new WorkItemSnapshot(7, 1, "Task", "Spike", "New", null, null, "Sample Project", null, null, string.Empty, false) { Project = "Renamed" };

        var named = await LoadWorkItems.OwnNamesAsync(connection, [own, own with { Id = 8, Project = Other }], CancellationToken.None);

        await Assert.That(named.Select(i => i.Project!)).IsEquivalentTo(["Sample Project", Other]);
        await Assert.That(routes.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task An_item_elsewhere_takes_no_colour_or_state_from_a_parent_of_its_type_here()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var own = new WorkItemItemTab(4102, fixtures.Connection, test.Services);
        own.OnShown();
        await own.WhenIdleAsync();
        var item = own.Detail.Selected!.Snapshot!;
        var type = new WorkItemRowViewModel(1);
        var parent = item with { Id = item.Id + 1 };
        var elsewhere = item with { Project = Other, ParentId = parent.Id };
        var states = new WorkItemTypeStates(item.Type, [], "009ccc", WorkItemTypeStates.CurrentVersion);

        type.UpdateAlone(elsewhere, null, test.Time.GetUtcNow(), null, parent, states);

        await Assert.That(type.TypeColour).IsNull();
        await Assert.That(type.States).IsEmpty();
    }

    [Test]
    public async Task A_move_whose_check_is_refused_says_so_and_not_that_the_move_was()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        await Assert.That(page.StartAction("select-work-item:4165")).IsTrue();

        fixtures.Capture.Status = (_, uri) => uri.Contains("workitemsbatch", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        await Assert.That(page.StartAction("move-to-sprint:Sprint 24")).IsTrue();
        await page.Backlog.Detail.Moving;
        await test.Services.Actions.LastRun;

        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("Nothing was sent: could not check which project work item 4165 is in.");
    }

    [Test]
    public async Task An_own_item_whose_project_name_differs_only_in_case_stays_writable()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new WorkItemItemTab(4103, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        await Assert.That(tab.Detail.Selected!.Snapshot!.Project).IsEqualTo("sample project");
        await Assert.That(tab.Detail.OtherProjectNote).IsNull();
        await Assert.That(tab.Detail.NewCommentAction.CanRun).IsTrue();
        await Assert.That(tab.Detail.StateOptions).IsNotEmpty();
    }

    // Every batch read answers that this item is in the other project.
    private static void InOtherProject(DefaultFixtures fixtures, int id) => fixtures.Capture.MapBody = (uri, text) =>
        uri.Contains("workitemsbatch", StringComparison.Ordinal) ? WithProject(text, id, Other) : text;

    /// <summary>A batch answer in which item <paramref name="id"/> is in <paramref name="project"/>; null: the answer names none.</summary>
    internal static string WithProject(string text, int id, string? project)
    {
        var answer = JsonNode.Parse(text)!;
        foreach (var item in answer["value"]!.AsArray().Where(i => (int)i!["id"]! == id))
        {
            var fields = item!["fields"]!.AsObject();
            fields.Remove("System.TeamProject");
            if (project is not null)
            {
                fields["System.TeamProject"] = project;
            }
        }

        return answer.ToJsonString();
    }
}
