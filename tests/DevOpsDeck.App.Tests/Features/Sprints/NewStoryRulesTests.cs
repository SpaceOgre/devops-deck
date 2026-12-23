using System.Net;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>The rules of New user story's fields, and what the form narrows to when a read fails.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class NewStoryRulesTests
{
    private static readonly TeamBacklog _backlog = new(
        ["User Story", "Bug"], ["Task"], "Microsoft.VSTS.Common.StackRank", "Sample Project", "asRequirements",
        [new("Feature", "Closed", WorkItemStateCategory.Completed)], "Bug", ["Feature"]);

    private static readonly MoveTarget _onBacklog = new("Backlog", "Sample Project", true, "no sprint");

    private static readonly MoveTarget _sprint = new("Sprint 25", @"Sample Project\Sprint 25", false, "starts Mon 28 Dec");

    [Test]
    public async Task The_type_is_the_teams_default_requirement_type_else_the_first()
    {
        await Assert.That(NewStoryRules.TypeOf(_backlog)).IsEqualTo("Bug");
        await Assert.That(NewStoryRules.TypeOf(_backlog with { DefaultRequirementType = null })).IsEqualTo("User Story");
        await Assert.That(NewStoryRules.TypeOf(_backlog with { DefaultRequirementType = "Epic" })).IsEqualTo("User Story");
        await Assert.That(NewStoryRules.TypeOf(_backlog with { RequirementTypes = [] })).IsNull();
    }

    [Test]
    public async Task Place_is_off_with_its_reason_for_a_sprint_no_order_field_or_an_empty_backlog()
    {
        var ends = new BacklogEnds(10, 20);

        await Assert.That(NewStoryRules.PlaceOffReason(_onBacklog, _backlog, ends)).IsNull();
        await Assert.That(NewStoryRules.PlaceOffReason(_sprint, _backlog, ends)).IsEqualTo(NewStoryRules.PlaceOffSprint);
        await Assert.That(NewStoryRules.PlaceOffReason(_onBacklog, _backlog with { OrderField = null }, ends)).IsEqualTo(NewStoryRules.PlaceOffOrder);
        await Assert.That(NewStoryRules.PlaceOffReason(_onBacklog, _backlog, new(null, null))).IsEqualTo(NewStoryRules.PlaceOffEmpty);
        await Assert.That(NewStoryRules.Placing(5, 0, StoryPlace.Top, new(null, null))).IsNull();
    }

    [Test]
    public async Task People_are_nobody_me_and_each_other_assignee_once_by_name()
    {
        WorkItemSnapshot Item(int id, string? name, string? unique) =>
            new(id, 1, "Task", "t", "New", null, name, null, null, DateTimeOffset.UnixEpoch, string.Empty, false, null, null, null, unique, name is not null);

        var people = NewStoryRules.People("me@example.com",
            [Item(1, "Zoe Zed", "zoe@example.com"), Item(2, "Me Myself", "ME@example.com"), Item(3, "Ann Ash", "ann@example.com"), Item(4, "Zoe Zed", "ZOE@example.com"), Item(5, null, null)]);

        await Assert.That(people.Select(p => p.Name)).IsEquivalentTo(["Nobody", "Me", "Ann Ash", "Zoe Zed"], CollectionOrdering.Matching);
        await Assert.That(people[0].UniqueName).IsNull();
        await Assert.That(NewStoryRules.People(null, []).Select(p => p.Name)).IsEquivalentTo(["Nobody"]);
    }

    [Test]
    public async Task Parents_are_the_open_items_of_the_level_above_in_the_teams_areas()
    {
        await Assert.That(NewStoryRules.ParentsWiql(_backlog, " AND ([System.AreaPath] UNDER 'Sample Project\\Web')")).IsEqualTo(
            "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.WorkItemType] IN ('Feature') "
            + "AND [System.State] NOT IN ('Closed') AND ([System.AreaPath] UNDER 'Sample Project\\Web') ORDER BY [System.ChangedDate] DESC");
        await Assert.That(NewStoryRules.ParentsWiql(_backlog with { ParentTypes = [] }, string.Empty)).IsNull();
    }

    [Test]
    public async Task Texts_of_only_white_space_are_not_sent()
    {
        var operations = NewStoryRules.Operations(
            new StoryDraft("T", Description: " \n ", AcceptanceCriteria: ""), "System.AreaPath", "A", "I", null);

        await Assert.That(operations.Select(o => o.Path)).IsEquivalentTo(
            ["/fields/System.Title", "/fields/System.AreaPath", "/fields/System.IterationPath"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_title_longer_than_255_characters_cannot_be_sent()
    {
        var (form, dispose) = await OpenAsync(null);
        using var _ = dispose;

        form.TitleText = new string('a', NewStoryRules.MaxTitle);
        await Assert.That(form.Problem).IsNull();
        form.TitleText += "a";
        await Assert.That(form.Problem).Contains("255");
    }

    [Test]
    [Arguments("workitemtypes/User%20Story/fields", "acceptance")]
    [Arguments("_apis/wit/wiql", "parents")]
    public async Task A_read_that_fails_narrows_the_form_and_says_why(string refused, string what)
    {
        var (form, dispose) = await OpenAsync(refused);
        using var _ = dispose;

        if (what == "acceptance")
        {
            await Assert.That(form.HasAcceptanceCriteria).IsFalse();
            await Assert.That(form.AcceptanceNote).Contains("could not be read");
            await Assert.That(form.Fill("acceptance:x")).IsFalse();
        }
        else
        {
            await Assert.That(form.Parents.All.Select(p => p.ToString())).IsEquivalentTo(["None"]);
            await Assert.That(form.ParentNote).Contains("only None is offered");
        }
    }

    [Test]
    public async Task Areas_that_cannot_be_read_open_no_form()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        fixtures.Capture.Status = (_, uri) => uri.Contains("teamfieldvalues", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        TeamReads.For(page.Backlog.Connection, test.Services.Time).Outdate();

        await page.Backlog.CreateStory();

        await Assert.That(test.Services.Actions.Pending).IsNull();
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("Could not open new user story.");
    }

    // The form, with requests whose address holds <paramref name="refused"/> answered 403 once the list is read. The
    // returned object closes the dialog and the page.
    private static async Task<(NewStoryForm Form, IDisposable Close)> OpenAsync(string? refused)
    {
        var fixtures = new DefaultFixtures(withApprovals: false);
        var test = fixtures.Services();
        var page = await BacklogViewTests.OpenBacklogAsync(test);
        if (refused is not null)
        {
            await page.Backlog.Lists!.Source.ParkedAsync();
            fixtures.Capture.Status = (_, uri) => uri.Contains(refused, StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        }

        var run = page.Backlog.CreateStory();
        await page.Backlog.StoryPrepared;
        var actions = test.Services.Actions;
        return ((NewStoryForm)actions.PendingForm!, new Closer(() =>
        {
            actions.CancelCommand.Execute(null);
            _ = run;
            page.Dispose();
            test.Dispose();
            fixtures.Dispose();
        }));
    }

    private sealed class Closer(Action close) : IDisposable
    {
        public void Dispose() => close();
    }
}
