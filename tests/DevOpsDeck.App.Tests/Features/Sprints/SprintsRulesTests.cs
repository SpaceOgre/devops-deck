using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>
/// The Sprints page's rules as plain functions: grouping the team's items with a filter (a story kept as the header of
/// matching children, a story heading children in another sprint), a story's progress from state categories, the
/// scope and filters, the group counts and the team's WIQL.
/// </summary>
public class SprintsRulesTests
{
    private static readonly Sprint _test = new(Guid.NewGuid(), "Sprint 23", @"P\Sprint 23", null, null);
    private static readonly Sprint _dev = new(Guid.NewGuid(), "Sprint 24", @"P\Sprint 24", null, null);

    private static readonly IReadOnlyList<SprintInPhase> _phases =
    [
        new(_test, SprintPhase.Test, default, default, default, 5),
        new(_dev, SprintPhase.Development, default, default, default, 13),
    ];

    private static readonly WorkItemTypeStates _taskStates = new(
        "Task",
        [new("New", WorkItemStateCategory.Proposed), new("Active", WorkItemStateCategory.InProgress), new("Done", WorkItemStateCategory.Completed), new("Cut", WorkItemStateCategory.Removed)]);

    private static WorkItemSnapshot Item(int id, string type, string sprint, int? parent = null, string? who = "Robin Sample", bool mine = false, string state = "Active", string? title = null) =>
        new(id, 1, type, title ?? $"Item {id}", state, null, who, $@"P\{sprint}", parent, null, string.Empty, mine);

    private static string Describe(WorkItemSection section) =>
        string.Join(" ", section.Entries.Select(e => $"{e.Kind.ToString()[0]}{e.Item.Id}{(e.IsContext ? "*" : string.Empty)}"));

    // Story 10 in Sprint 23 with a task there and one in Sprint 24; story 20 in Sprint 24; a lone task in each.
    private static WorkItemList Team() => new(
        [_test, _dev],
        [
            Item(10, "User Story", "Sprint 23", who: "Noor Sample"),
            Item(11, "Task", "Sprint 23", parent: 10, who: "Alex Example", mine: true, state: "Done"),
            Item(12, "Task", "Sprint 24", parent: 10, who: null, state: "New"),
            Item(13, "Task", "Sprint 23", parent: 10, who: "Ivo Sample", state: "Cut"),
            Item(20, "User Story", "Sprint 24", who: "Alex Example", mine: true, title: "Pay with a saved card"),
            Item(21, "Task", "Sprint 24", parent: 20, who: "Ivo Sample", state: "Active"),
            Item(30, "Task", "Sprint 23", who: null, state: "New", title: "Rotate the signing key"),
        ],
        [],
        [_taskStates]);

    [Test]
    public async Task A_story_with_children_in_two_sprints_heads_them_in_both()
    {
        var sections = WorkItemRules.Group(Team(), _phases);

        await Assert.That(Describe(sections[0])).IsEqualTo("S10 C11 C13 S30");
        await Assert.That(Describe(sections[1])).IsEqualTo("S10 C12 S20 C21");

        // The count leaves out the story that belongs to the other sprint.
        await Assert.That(SprintGroup.CountOf(sections[0])).IsEqualTo(4);
        await Assert.That(SprintGroup.CountOf(sections[1])).IsEqualTo(3);
    }

    [Test]
    public async Task A_filter_keeps_a_story_only_as_the_header_of_children_that_match()
    {
        var team = Team();
        var unassigned = WorkItemRules.Group(team, _phases, i => SprintFilterRules.Matches(new SprintFilter(Assignee: "unassigned"), SprintsScope.Everyone, i));

        await Assert.That(Describe(unassigned[0])).IsEqualTo("S30");
        await Assert.That(Describe(unassigned[1])).IsEqualTo("S10* C12");
        await Assert.That(SprintGroup.CountOf(unassigned[1])).IsEqualTo(1);

        // Mine: my task under Noor's story (context), and my own story (kept) without Ivo's task.
        var mine = WorkItemRules.Group(team, _phases, i => SprintFilterRules.Matches(SprintFilter.None, SprintsScope.Mine, i));
        await Assert.That(Describe(mine[0])).IsEqualTo("S10* C11");
        await Assert.That(Describe(mine[1])).IsEqualTo("S20");
        await Assert.That(SprintGroup.CountOf(mine[0])).IsEqualTo(1);
    }

    [Test]
    public async Task Progress_counts_completed_children_and_leaves_removed_ones_out()
    {
        var team = Team();

        // Story 10: 11 Done, 12 New, 13 Cut (removed): 1 of 2, in any relevant sprint and whatever a filter shows.
        await Assert.That(WorkItemRules.Progress(team, 10)).IsEqualTo(new StoryProgress(1, 2));
        await Assert.That(WorkItemRules.Progress(team, 10)!.Text).IsEqualTo("1/2 done");
        await Assert.That(WorkItemRules.Progress(team, 10)!.Description).IsEqualTo(
            "1 of 2 child items done. Only those read for this page count; removed items and items you cannot see do not.");
        await Assert.That(new StoryProgress(0, 1).Description).StartsWith("0 of 1 child item done. ");
        await Assert.That(WorkItemRules.Progress(team, 20)).IsEqualTo(new StoryProgress(0, 1));
        await Assert.That(WorkItemRules.Progress(team, 30)).IsNull();

        // A state the states call does not list is not done, and counts.
        var unknown = team with { States = [] };
        await Assert.That(WorkItemRules.Progress(unknown, 10)).IsEqualTo(new StoryProgress(0, 3));
    }

    [Test]
    public async Task Filters_combine_and_match_ignoring_case()
    {
        var item = Item(4136, "Task", "Sprint 23", who: "Ivo Sample", title: "Export endpoint for one customer's orders");

        await Assert.That(SprintFilterRules.Matches(SprintFilter.None, SprintsScope.Everyone, item)).IsTrue();
        await Assert.That(SprintFilterRules.Matches(SprintFilter.None, SprintsScope.Mine, item)).IsFalse();
        await Assert.That(SprintFilterRules.Matches(new SprintFilter(Assignee: "ivo sample", Type: "TASK", State: "active"), SprintsScope.Everyone, item)).IsTrue();
        await Assert.That(SprintFilterRules.Matches(new SprintFilter(Assignee: SprintFilterRules.Unassigned), SprintsScope.Everyone, item)).IsFalse();
        await Assert.That(SprintFilterRules.Matches(new SprintFilter(Type: "Bug"), SprintsScope.Everyone, item)).IsFalse();
        await Assert.That(SprintFilterRules.Matches(new SprintFilter(Text: "export orders"), SprintsScope.Everyone, item)).IsTrue();
        await Assert.That(SprintFilterRules.Matches(new SprintFilter(Text: "export invoices"), SprintsScope.Everyone, item)).IsFalse();
        await Assert.That(SprintFilterRules.Matches(new SprintFilter(Text: "#4136"), SprintsScope.Everyone, item)).IsTrue();
        await Assert.That(SprintFilterRules.Matches(new SprintFilter(Text: "4136"), SprintsScope.Everyone, item)).IsTrue();
        await Assert.That(SprintFilterRules.ShowsSprint(new SprintFilter(Sprint: "sprint 23"), "Sprint 23")).IsTrue();
        await Assert.That(SprintFilterRules.ShowsSprint(new SprintFilter(Sprint: "Sprint 23"), "Sprint 24")).IsFalse();
        await Assert.That(SprintFilterRules.ShowsSprint(SprintFilter.None, "Sprint 24")).IsTrue();
    }

    [Test]
    public async Task A_filter_action_sets_and_clears_one_field_and_chips_name_them()
    {
        await Assert.That(SprintFilterRules.TryApply("assignee=Unassigned", SprintFilter.None, out var one)).IsTrue();
        await Assert.That(SprintFilterRules.TryApply("sprint=Sprint 24", one, out var two)).IsTrue();
        await Assert.That(SprintFilterRules.TryApply("text=key", two, out var three)).IsTrue();
        await Assert.That(three).IsEqualTo(new SprintFilter(Sprint: "Sprint 24", Assignee: "Unassigned", Text: "key"));
        await Assert.That(SprintFilterRules.Chips(three).Select(c => c.Label)).IsEquivalentTo(
            ["Text: key", "Sprint: Sprint 24", "Assignee: Unassigned"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(SprintFilterRules.TryApply("sprint=", three, out var cleared)).IsTrue();
        await Assert.That(cleared.Sprint).IsNull();
        await Assert.That(SprintFilterRules.Without(three, SprintFilterField.Text).Text).IsNull();
        await Assert.That(SprintFilterRules.TryApply("colour=blue", three, out _)).IsFalse();
        await Assert.That(SprintFilterRules.TryApply("assignee", three, out _)).IsFalse();
        await Assert.That(SprintFilter.None.IsEmpty).IsTrue();
        await Assert.That(new SprintFilter(Text: "  ").IsEmpty).IsTrue();
    }

    [Test]
    public async Task The_pickers_offer_unassigned_first_then_the_values_the_items_carry()
    {
        var choices = SprintFilterRules.Choices(Team(), _phases);

        await Assert.That(choices.Sprints).IsEquivalentTo(["Sprint 23", "Sprint 24"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(choices.Assignees).IsEquivalentTo(
            ["Unassigned", "Alex Example", "Ivo Sample", "Noor Sample"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(choices.Types).IsEquivalentTo(["Task", "User Story"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(choices.States).IsEquivalentTo(["Active", "Cut", "Done", "New"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(SprintFilterRules.Choices(null, []).Assignees).IsEmpty();
    }

    [Test]
    public async Task The_team_wiql_takes_the_iteration_paths_and_the_teams_area_paths()
    {
        var areas = new TeamFieldValues(
            new FieldReference("System.AreaPath", null),
            @"P\Web",
            [new(@"P\Web", true), new(@"P\Team's", false)]);

        await Assert.That(LoadWorkItems.TeamWiql([@"P\Sprint 23", @"P\Sprint 24"], areas)).IsEqualTo(
            """SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.IterationPath] IN ('P\Sprint 23', 'P\Sprint 24') AND ([System.AreaPath] UNDER 'P\Web' OR [System.AreaPath] = 'P\Team''s') ORDER BY [System.Id]""");

        // No area path, or a team field name that is not a plain reference name: the iteration paths alone.
        const string IterationsOnly = """SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.IterationPath] IN ('P\Sprint 23') ORDER BY [System.Id]""";
        await Assert.That(LoadWorkItems.TeamWiql([@"P\Sprint 23"], null)).IsEqualTo(IterationsOnly);
        await Assert.That(LoadWorkItems.TeamWiql([@"P\Sprint 23"], areas with { Values = [] })).IsEqualTo(IterationsOnly);
        await Assert.That(LoadWorkItems.TeamWiql([@"P\Sprint 23"], areas with { Field = new FieldReference("Custom] OR [x", null) })).IsEqualTo(IterationsOnly);
        await Assert.That(LoadWorkItems.TeamWiql([@"P\Sprint 23"], areas with { Field = new FieldReference("Custom.Team", null), Values = [new(@"P\Web", false)] }))
            .Contains("AND ([Custom.Team] = 'P\\Web')");
    }
}
