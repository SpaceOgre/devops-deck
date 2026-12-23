using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

public class WorkItemRulesTests
{
    private static readonly Sprint _test = new(Guid.NewGuid(), "Sprint 23", @"P\Sprint 23", null, null);
    private static readonly Sprint _dev = new(Guid.NewGuid(), "Sprint 24", @"P\Sprint 24", null, null);

    private static readonly IReadOnlyList<SprintInPhase> _phases =
    [
        new(_test, SprintPhase.Test, default, default, default, 5),
        new(_dev, SprintPhase.Development, default, default, default, 13),
    ];

    private static WorkItemSnapshot Item(int id, string type, string sprint, int? parent = null, bool mine = true, string state = "Active") =>
        new(id, 1, type, $"Item {id}", state, null, mine ? "Alex Example" : "Robin Sample", $@"P\{sprint}", parent, null, string.Empty, mine);

    private static string Describe(WorkItemSection section) =>
        string.Join(" ", section.Entries.Select(e => $"{e.Kind.ToString()[0]}{e.Item.Id}"));

    [Test]
    public async Task Items_group_by_sprint_then_under_their_story_with_standalone_items_last()
    {
        var list = new WorkItemList(
            [_test, _dev],
            [
                Item(12, "Task", "Sprint 23", parent: 10),
                Item(10, "User Story", "Sprint 23"),
                Item(11, "Bug", "Sprint 23", parent: 10),
                Item(30, "Task", "Sprint 23"),
                Item(21, "Task", "Sprint 24", parent: 20),
            ],
            [Item(20, "Product Backlog Item", "Sprint 24", mine: false)],
            []);

        var sections = WorkItemRules.Group(list, _phases);

        await Assert.That(sections).Count().IsEqualTo(2);
        await Assert.That(Describe(sections[0])).IsEqualTo("S10 C11 C12 S30");
        await Assert.That(sections[0].Entries[3].Kind).IsEqualTo(WorkItemRowKind.Standalone);
        await Assert.That(Describe(sections[1])).IsEqualTo("S20 C21");
        await Assert.That(sections[1].Entries[0].Item.IsMine).IsFalse();
    }

    [Test]
    public async Task An_item_whose_parent_is_not_a_story_or_is_unknown_stands_alone()
    {
        var list = new WorkItemList(
            [_dev],
            [Item(21, "Bug", "Sprint 24", parent: 90), Item(22, "Task", "Sprint 24", parent: 404)],
            [Item(90, "Feature", "Sprint 24", mine: false)],
            []);

        var section = WorkItemRules.Group(list, [_phases[1]])[0];

        await Assert.That(section.Entries.Select(e => e.Kind)).IsEquivalentTo([WorkItemRowKind.Standalone, WorkItemRowKind.Standalone]);
    }

    [Test]
    public async Task A_story_with_children_in_two_sprints_heads_its_group_in_both()
    {
        var list = new WorkItemList(
            [_test, _dev],
            [Item(10, "User Story", "Sprint 23"), Item(11, "Task", "Sprint 23", parent: 10), Item(12, "Task", "Sprint 24", parent: 10)],
            [],
            []);

        var sections = WorkItemRules.Group(list, _phases);

        await Assert.That(Describe(sections[0])).IsEqualTo("S10 C11");
        await Assert.That(Describe(sections[1])).IsEqualTo("S10 C12");
    }

    [Test]
    [Arguments(@"P\Sprint 23", "Sprint 23")] // a sprint shown
    [Arguments(@"P\Sprint 22", "Sprint 22")] // one of the team's sprints that is not shown (it is over)
    [Arguments(@"p\sprint 22", "Sprint 22")] // the same, in other letters, by the team's name for it
    [Arguments("P", "the backlog")] // the project's root: in no sprint
    [Arguments(@"P\Archive\Old work", "the backlog")] // a path that is none of the team's sprints
    [Arguments(null, "the backlog")] // a review finding: no path gave no note at all
    [Arguments("", "the backlog")]
    public async Task A_story_shown_outside_its_sprint_names_its_own_sprint_or_the_backlog(string? storyPath, string expected)
    {
        var done = new Sprint(Guid.NewGuid(), "Sprint 22", @"P\Sprint 22", null, null);
        var list = new WorkItemList(
            [done, _test, _dev],
            [Item(12, "Task", "Sprint 24", parent: 10)],
            [Item(10, "User Story", "Sprint 23") with { IterationPath = storyPath }],
            []);

        var sections = WorkItemRules.Group(list, _phases);
        var story = sections[1].Entries.Single(e => e.Item.Id == 10);

        await Assert.That(story.StorySprint).IsEqualTo(expected);
    }

    [Test]
    [Arguments(@"P\Sprint 23", true, "Sprint 23 · test · 5 days left")] // a relevant sprint, with its phase
    [Arguments(@"P\Sprint 22", true, "Sprint 22")] // one of the team's sprints that is over: its plain name
    [Arguments("P", true, "Backlog (no sprint)")] // the project's root
    [Arguments("P", false, "Backlog (no sprint)")] // the root, also when the team's sprints are not known
    [Arguments(@"P\Archive\Old work", true, @"Archive\Old work")] // none of the team's sprints, not the root: its path below the project
    [Arguments(@"P\Team B\Sprint 9", true, @"Team B\Sprint 9")] // review findings: another team's sprint said "Backlog (no sprint)", then only "Sprint 9"
    [Arguments(@"P\Archive\Old work", false, @"Archive\Old work")] // the team's sprints not known: the path below the project
    [Arguments(null, true, "Backlog (no sprint)")]
    public async Task The_panes_sprint_line_is_the_items_own_iteration(string? path, bool teamKnown, string expected)
    {
        var done = new Sprint(Guid.NewGuid(), "Sprint 22", @"P\Sprint 22", null, null);
        IReadOnlyList<Sprint> team = teamKnown ? [done, _test, _dev] : [];

        await Assert.That(WorkItemRules.SprintLine(path, _phases, team)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(@"P\Web team", @"P\Web team", "Backlog (no sprint)")] // the team's backlog iteration below the project
    [Arguments(@"p\web TEAM", @"P\Web team", "Backlog (no sprint)")] // a different case still equals it
    [Arguments(@"P\Web team\Sprint 3", @"P\Web team", @"Web team\Sprint 3")] // below the backlog: its path, another team's sprint may be there
    [Arguments(@"P\Mobile team", @"P\Web team", @"Mobile team")] // another team's root path: its path below the project, not the backlog
    [Arguments(@"P\Web team", null, "Web team")] // the backlog iteration not known yet: the line stays as before
    public async Task An_iteration_equal_to_the_team_backlog_shows_the_backlog_line(string path, string? backlog, string expected)
    {
        await Assert.That(WorkItemRules.SprintLine(path, _phases, [], backlog)).IsEqualTo(expected);
    }

    [Test]
    public async Task A_team_sprint_on_the_backlog_iteration_path_shows_the_sprint_before_the_backlog_line()
    {
        var sprint = new Sprint(Guid.NewGuid(), "Web sprint 1", @"P\Web team", null, null);

        await Assert.That(WorkItemRules.SprintLine(@"P\Web team", _phases, [sprint], @"P\Web team")).IsEqualTo("Web sprint 1");
    }

    [Test]
    public async Task A_story_listed_outside_its_sprint_shows_its_own_in_the_pane_and_says_why_it_is_listed()
    {
        var list = new WorkItemList(
            [_test, _dev],
            [Item(12, "Task", "Sprint 24", parent: 10)],
            [Item(10, "User Story", "Sprint 23") with { IterationPath = "P" }],
            []);
        var section = WorkItemRules.Group(list, _phases)[1];
        var story = new WorkItemRowViewModel(10);
        var task = new WorkItemRowViewModel(12);

        story.Update(section.Entries[0], section.Sprint, list, default);
        task.Update(section.Entries[1], section.Sprint, list, default);

        await Assert.That(story.Sprint).IsEqualTo("Backlog (no sprint)");
        await Assert.That(story.SprintNote).IsEqualTo("Story in the backlog");
        await Assert.That(story.ToolTip).EndsWith("The story is in the backlog; it heads its tasks and bugs in this sprint too.");
        await Assert.That(story.SprintListedNote).IsEqualTo("Listed here for its tasks and bugs in Sprint 24.");
        await Assert.That(task.Sprint).IsEqualTo("Sprint 24 · development · 13 days left");
        await Assert.That(task.HasSprintListedNote).IsFalse();
    }

    [Test]
    public async Task A_sprint_with_nothing_of_mine_has_no_rows()
    {
        var sections = WorkItemRules.Group(new WorkItemList([_test, _dev], [Item(1, "Task", "Sprint 24")], [], []), _phases);

        await Assert.That(sections[0].Entries).IsEmpty();
        await Assert.That(sections[1].Entries).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments("User Story", true)]
    [Arguments("Product Backlog Item", true)]
    [Arguments("requirement", true)]
    [Arguments("Task", false)]
    [Arguments("Bug", false)]
    [Arguments("Feature", false)]
    public async Task Stories_are_the_requirement_level_of_each_process(string type, bool expected)
    {
        await Assert.That(WorkItemRules.IsStory(type)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(WorkItemStateCategory.Proposed, StatusKind.Neutral)]
    [Arguments(WorkItemStateCategory.InProgress, StatusKind.Running)]
    [Arguments(WorkItemStateCategory.Resolved, StatusKind.Waiting)]
    [Arguments(WorkItemStateCategory.Completed, StatusKind.Succeeded)]
    [Arguments(WorkItemStateCategory.Removed, StatusKind.Neutral)]
    [Arguments(WorkItemStateCategory.Unknown, StatusKind.Neutral)]
    public async Task Without_a_colour_a_state_falls_back_to_its_categorys_status(WorkItemStateCategory category, StatusKind status)
    {
        await Assert.That(WorkItemRules.Status(category)).IsEqualTo(status);
    }

    [Test]
    public async Task A_state_has_its_own_colour_and_none_when_missing_unreadable_or_not_listed()
    {
        WorkItemState[] states =
        [
            new("Active", WorkItemStateCategory.InProgress, "007acc"),
            new("In review", WorkItemStateCategory.InProgress, "#773B93"),
            new("Resolved", WorkItemStateCategory.Resolved, "orange"),
            new("Closed", WorkItemStateCategory.Completed),
        ];

        await Assert.That(WorkItemRules.ColourOf(states, "active")).IsEqualTo(new HexColour(0x00, 0x7a, 0xcc));
        await Assert.That(WorkItemRules.ColourOf(states, "In review")).IsEqualTo(new HexColour(0x77, 0x3b, 0x93));
        await Assert.That(WorkItemRules.ColourOf(states, "Resolved")).IsNull();
        await Assert.That(WorkItemRules.ColourOf(states, "Closed")).IsNull();
        await Assert.That(WorkItemRules.ColourOf(states, "Doing")).IsNull();
        await Assert.That(WorkItemRules.ColourOf([], "Active")).IsNull();
    }

    [Test]
    public async Task The_next_state_follows_the_workflow_order_and_skips_removed()
    {
        WorkItemState[] states =
        [
            new("New", WorkItemStateCategory.Proposed),
            new("Active", WorkItemStateCategory.InProgress),
            new("Removed", WorkItemStateCategory.Removed),
            new("Closed", WorkItemStateCategory.Completed),
        ];

        await Assert.That(WorkItemRules.NextState(states, "New")!.Name).IsEqualTo("Active");
        await Assert.That(WorkItemRules.NextState(states, "active")!.Name).IsEqualTo("Closed");
        await Assert.That(WorkItemRules.NextState(states, "Closed")).IsNull();
        await Assert.That(WorkItemRules.NextState(states, "Unheard of")).IsNull();
        await Assert.That(WorkItemRules.NextState([], "New")).IsNull();
    }

    [Test]
    [Arguments("Agent Note", "Icon.AgentNote")]
    [Arguments("Bug", "Icon.Bug")]
    [Arguments("Epic", "Icon.Epic")]
    [Arguments("feature", "Icon.Feature")]
    [Arguments("Idea", "Icon.Idea")]
    [Arguments("Issue", "Icon.Issue")]
    [Arguments("Objective", "Icon.Objective")]
    [Arguments("Task", "Icon.Task")]
    [Arguments("Test Case", "Icon.TestCase")]
    [Arguments("Test Plan", "Icon.TestPlan")]
    [Arguments("Test Suite", "Icon.TestSuite")]
    [Arguments("User Story", "Icon.Story")]
    [Arguments("Product Backlog Item", "Icon.Story")]
    [Arguments("Requirement", "Icon.Story")]
    [Arguments("Custom work item", "Icon.WorkItem")]
    public async Task Each_type_has_its_icon(string type, string iconKey)
    {
        await Assert.That(WorkItemRules.IconKey(type)).IsEqualTo(iconKey);
    }
}
