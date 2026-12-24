using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// The team's backlog as the app reads it, over two invented process shapes (an Agile-like one ordered by StackRank with
/// User Story, and a Scrum-like one ordered by BacklogPriority with Product Backlog Item) and both bug settings: which types
/// are on the requirement level, the order field, the backlog iteration, "in no sprint", the stories WIQL, and the open and
/// closed split of a story's children with a state of unknown category. Plain functions, no fixtures.
/// </summary>
public class TeamBacklogTests
{
    private static readonly Sprint _sprint23 = new(Guid.NewGuid(), "Sprint 23", @"Orchard\Sprint 23", new(2026, 11, 30, 0, 0, 0, TimeSpan.Zero), new(2026, 12, 18, 0, 0, 0, TimeSpan.Zero));
    private static readonly Sprint _sprint24 = new(Guid.NewGuid(), "Sprint 24", @"Orchard\Sprint 24", new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero), new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private static readonly Sprint _sprint25 = new(Guid.NewGuid(), "Sprint 25", @"Orchard\Sprint 25", new(2026, 12, 28, 0, 0, 0, TimeSpan.Zero), new(2027, 1, 15, 0, 0, 0, TimeSpan.Zero));
    private static readonly Sprint _sprint21 = new(Guid.NewGuid(), "Sprint 21", @"Orchard\Sprint 21", new(2026, 11, 9, 0, 0, 0, TimeSpan.Zero), new(2026, 11, 27, 0, 0, 0, TimeSpan.Zero));
    private static readonly Sprint _ideas = new(Guid.NewGuid(), "Ideas", @"Orchard\Ideas", null, null);
    private static readonly Sprint[] _sprints = [_sprint21, _sprint23, _sprint24, _sprint25, _ideas];
    private static readonly DateOnly _today = new(2026, 12, 14);

    private static BacklogLevelConfiguration Level(string name, params string[] types) =>
        new(name, name, [.. types.Select(t => new WorkItemTypeReference(t))]);

    private static WorkItemTypeStateInfo States(string type, params (string State, string Category)[] states) =>
        new(type, states.ToDictionary(s => s.State, s => s.Category));

    // Agile-like: stories, tasks and bugs; bugs as tasks (or as requirements); StackRank.
    private static TeamBacklog Agile(string bugs = "asTasks", string backlogIteration = "")
    {
        var requirement = bugs == "asRequirements" ? Level("Stories", "User Story", "Bug") : Level("Stories", "User Story");
        var task = bugs == "asTasks" ? Level("Tasks", "Task", "Bug") : Level("Tasks", "Task");
        var config = new BacklogConfiguration(
            new BacklogFields(new Dictionary<string, string> { ["Order"] = "Microsoft.VSTS.Common.StackRank", ["Effort"] = "Microsoft.VSTS.Scheduling.StoryPoints" }),
            bugs,
            requirement,
            task,
            [Level("Features", "Feature")],
            [
                States("User Story", ("New", "Proposed"), ("Active", "InProgress"), ("Resolved", "Resolved"), ("Closed", "Completed"), ("Removed", "Removed")),
                States("Task", ("New", "Proposed"), ("Active", "InProgress"), ("Closed", "Completed"), ("Removed", "Removed")),
                States("Bug", ("New", "Proposed"), ("Active", "InProgress"), ("Resolved", "Resolved"), ("Closed", "Completed")),
            ]);
        var settings = new TeamSetting(new TeamSettingsIteration(Guid.NewGuid(), "Orchard", backlogIteration, null, null), null, "@currentIteration", bugs);
        return TeamBacklog.Of("Orchard", settings, config);
    }

    [Test]
    public async Task The_levels_are_the_configurations_own_highest_first_and_a_hidden_one_is_no_choice()
    {
        static BacklogLevelConfiguration At(string name, int rank, bool hidden = false) =>
            new(name + "Category", name, [new WorkItemTypeReference("A " + name)], rank, new WorkItemTypeReference("A " + name), hidden);
        var config = new BacklogConfiguration(
            null, null, At("Orders", 1), At("Steps", 0), [At("Bets", 2), At("Dreams", 5), At("Quarters", 4, hidden: true), At("Aims", 3), new("Empty", "Empty", [], 6)],
            [States("A Aims", ("Open", "Proposed"), ("Met", "Completed"), ("Given up", "Removed"))], ["aimsCategory"]);

        var backlog = TeamBacklog.Of("Orchard", new TeamSetting(null, null, null, null), config);

        await Assert.That(backlog.Levels!.Select(l => l.Name)).IsEquivalentTo(["Dreams", "Quarters", "Aims", "Bets", "Orders"], CollectionOrdering.Matching);
        await Assert.That(backlog.Levels!.Where(l => l.IsHidden).Select(l => l.Name)).IsEquivalentTo(["Quarters", "Aims"]);
        await Assert.That(backlog.Levels!.Single(l => l.IsRequirement).Name).IsEqualTo("Orders");
        await Assert.That(backlog.At("QuartersCategory")).IsNull();
        await Assert.That(backlog.At("OrdersCategory")).IsNull();
        await Assert.That(backlog.At("Gone")).IsNull();

        // Seen from a level: its own types, and the level right above for the parents, hidden or not.
        var bets = backlog.At("BetsCategory")!;
        await Assert.That(bets.RequirementTypes).IsEquivalentTo(["A Bets"]);
        await Assert.That(bets.DefaultRequirementType).IsEqualTo("A Bets");
        await Assert.That(bets.ParentTypes!).IsEquivalentTo(["A Aims"]);
        await Assert.That(backlog.At("DreamsCategory")!.ParentTypes!).IsEmpty();
    }

    // Scrum-like: product backlog items, tasks and bugs; BacklogPriority; a "Done" category name the app does not know.
    private static TeamBacklog Scrum(string bugs = "asRequirements")
    {
        var requirement = bugs == "asRequirements" ? Level("Backlog items", "Product Backlog Item", "Bug") : Level("Backlog items", "Product Backlog Item");
        var task = bugs == "asTasks" ? Level("Tasks", "Task", "Bug") : Level("Tasks", "Task");
        var config = new BacklogConfiguration(
            new BacklogFields(new Dictionary<string, string> { ["Order"] = "Microsoft.VSTS.Common.BacklogPriority" }),
            bugs,
            requirement,
            task,
            [Level("Features", "Feature"), Level("Epics", "Epic")],
            [
                States("Product Backlog Item", ("New", "Proposed"), ("Approved", "Proposed"), ("Committed", "InProgress"), ("Done", "Completed"), ("Removed", "Removed")),
                States("Task", ("To Do", "Proposed"), ("In Progress", "InProgress"), ("Done", "Completed"), ("Removed", "Removed")),
                States("Bug", ("New", "Proposed"), ("Committed", "InProgress"), ("Done", "Completed"), ("Removed", "Removed"), ("Parked", "SomethingNew")),
            ]);
        var settings = new TeamSetting(new TeamSettingsIteration(Guid.NewGuid(), "Orchard", @"\Orchard\Iteration\Releases", null, null), null, null, bugs);
        return TeamBacklog.Of("Orchard", settings, config);
    }

    private static MoveTarget Target(string path) => new(path[(path.LastIndexOf('\\') + 1)..], path, false, string.Empty);

    private static WorkItemSnapshot Item(int id, string type, string path, string state = "New", int? parent = null) =>
        new(id, 3, type, $"Item {id}", state, null, null, path, parent, null, string.Empty, false);

    [Test]
    public async Task The_agile_shape_with_bugs_as_tasks_has_stories_on_the_requirement_level_ordered_by_stack_rank()
    {
        var backlog = Agile();

        await Assert.That(backlog.RequirementTypes).IsEquivalentTo(["User Story"], CollectionOrdering.Matching);
        await Assert.That(backlog.TaskTypes).IsEquivalentTo(["Task", "Bug"], CollectionOrdering.Matching);
        await Assert.That(backlog.OrderField).IsEqualTo("Microsoft.VSTS.Common.StackRank");
        await Assert.That(backlog.BacklogIterationPath).IsEqualTo("Orchard");
        await Assert.That(backlog.IsRequirement("user story")).IsTrue();
        await Assert.That(backlog.IsRequirement("Bug")).IsFalse();
        await Assert.That(backlog.ClosedStates(backlog.RequirementTypes)).IsEquivalentTo(["Closed", "Removed"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Bugs_as_requirements_put_bugs_on_the_requirement_level_in_both_shapes()
    {
        var agile = Agile("asRequirements");
        var scrum = Scrum("asRequirements");

        await Assert.That(agile.RequirementTypes).IsEquivalentTo(["User Story", "Bug"], CollectionOrdering.Matching);
        await Assert.That(agile.IsRequirement("Bug")).IsTrue();
        await Assert.That(agile.RequirementWords).IsEqualTo("User Story or Bug");
        await Assert.That(scrum.RequirementTypes).IsEquivalentTo(["Product Backlog Item", "Bug"], CollectionOrdering.Matching);
        await Assert.That(scrum.OrderField).IsEqualTo("Microsoft.VSTS.Common.BacklogPriority");
        await Assert.That(Scrum("asTasks").IsRequirement("Bug")).IsFalse();
        await Assert.That(Scrum("off").TaskTypes).IsEquivalentTo(["Task"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_backlog_iteration_is_read_relative_absolute_or_in_its_classification_form()
    {
        await Assert.That(TeamBacklog.IterationPathOf("Orchard", new TeamSettingsIteration(Guid.Empty, "Orchard", "", null, null))).IsEqualTo("Orchard");
        await Assert.That(TeamBacklog.IterationPathOf("Orchard", null)).IsEqualTo("Orchard");
        await Assert.That(TeamBacklog.IterationPathOf("Orchard", new TeamSettingsIteration(Guid.Empty, "Releases", @"\Releases", null, null))).IsEqualTo(@"Orchard\Releases");
        await Assert.That(TeamBacklog.IterationPathOf("Orchard", new TeamSettingsIteration(Guid.Empty, "Releases", @"Orchard\Releases", null, null))).IsEqualTo(@"Orchard\Releases");
        await Assert.That(Scrum().BacklogIterationPath).IsEqualTo(@"Orchard\Releases");
    }

    [Test]
    public async Task In_no_sprint_means_at_or_under_the_backlog_iteration_and_none_of_the_teams_iterations()
    {
        var root = Agile();
        await Assert.That(root.InBacklog("Orchard", _sprints)).IsTrue();
        await Assert.That(root.InBacklog(@"Orchard\Parked", _sprints)).IsTrue();
        await Assert.That(root.InBacklog(@"Orchard\Sprint 24", _sprints)).IsFalse();
        await Assert.That(root.InBacklog(@"Orchard\Ideas", _sprints)).IsFalse();
        await Assert.That(root.InBacklog(@"Pear\Sprint 1", _sprints)).IsFalse();
        await Assert.That(root.InBacklog(null, _sprints)).IsFalse();

        var releases = Scrum();
        await Assert.That(releases.InBacklog(@"Orchard\Releases", _sprints)).IsTrue();
        await Assert.That(releases.InBacklog("Orchard", _sprints)).IsFalse();
        await Assert.That(releases.InBacklog(@"Orchard\ReleasesOld", _sprints)).IsFalse();
    }

    [Test]
    public async Task A_story_in_another_teams_sprint_under_the_backlog_iteration_counts_as_backlog_and_its_row_says_where()
    {
        // Another team's sprint, and a sprint this team no longer selects (Sprint 19 is not in _sprints): under the backlog
        // iteration and none of the team's iterations, so backlog by the rule, with a note so it is not taken for unplanned.
        var root = Agile();
        await Assert.That(root.InBacklog(@"Orchard\Mobile team\Sprint 7", _sprints)).IsTrue();
        await Assert.That(root.InBacklog(@"Orchard\Sprint 19", _sprints)).IsTrue();
        await Assert.That(BacklogRules.IterationNote(Item(1, "User Story", @"Orchard\Mobile team\Sprint 7"), root)).IsEqualTo(@"In Mobile team\Sprint 7");
        await Assert.That(BacklogRules.IterationNote(Item(2, "User Story", @"Orchard\Sprint 19"), root)).IsEqualTo("In Sprint 19");
        await Assert.That(BacklogRules.IterationNote(Item(3, "User Story", "orchard"), root)).IsNull();

        var releases = Scrum();
        await Assert.That(BacklogRules.IterationNote(Item(4, "Product Backlog Item", @"Orchard\Releases\Hotfixes"), releases)).IsEqualTo("In Hotfixes");
        await Assert.That(BacklogRules.IterationNote(Item(5, "Product Backlog Item", @"Orchard\Releases"), releases)).IsNull();
    }

    [Test]
    public async Task The_stories_query_follows_the_teams_types_order_and_closed_states_and_leaves_past_sprints_out()
    {
        var agile = LoadBacklog.StoriesWiql(Agile(), [@"Orchard\Sprint 21"], " AND [System.AreaPath] UNDER 'Orchard\\Web'");
        await Assert.That(agile).IsEqualTo(
            "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.WorkItemType] IN ('User Story')"
            + " AND [System.IterationPath] UNDER 'Orchard' AND [System.IterationPath] NOT IN ('Orchard\\Sprint 21')"
            + " AND [System.State] NOT IN ('Closed', 'Removed') AND [System.AreaPath] UNDER 'Orchard\\Web'"
            + " ORDER BY [Microsoft.VSTS.Common.StackRank] ASC, [System.Id] ASC");

        var scrum = LoadBacklog.StoriesWiql(Scrum(), [], string.Empty);
        await Assert.That(scrum).IsEqualTo(
            "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.WorkItemType] IN ('Product Backlog Item', 'Bug')"
            + " AND [System.IterationPath] UNDER 'Orchard\\Releases'"
            + " AND [System.State] NOT IN ('Done', 'Removed')"
            + " ORDER BY [Microsoft.VSTS.Common.BacklogPriority] ASC, [System.Id] ASC");
    }

    [Test]
    public async Task A_configuration_without_an_order_field_orders_by_id()
    {
        var backlog = Agile() with { OrderField = null };
        await Assert.That(LoadBacklog.StoriesWiql(backlog, [], string.Empty)).EndsWith(" ORDER BY [System.Id] ASC");
        await Assert.That(LoadBacklog.StoriesWiql(Agile() with { OrderField = "Bad] OR [x" }, [], string.Empty)).EndsWith(" ORDER BY [System.Id] ASC");
    }

    [Test]
    public async Task Open_children_follow_closed_ones_stay_and_a_state_of_unknown_category_counts_as_open()
    {
        var backlog = Scrum("asTasks");
        var children = new StoryChildren(
        [
            Item(13, "Bug", @"Orchard\Releases", "Parked", 10),
            Item(11, "Task", @"Orchard\Releases", "In Progress", 10),
            Item(12, "Task", @"Orchard\Releases", "Done", 10),
            Item(14, "Task", @"Orchard\Releases", "Waiting", 10),
            Item(15, "Bug", @"Orchard\Releases", "Removed", 10),
        ]);

        await Assert.That(backlog.CategoryOf("Bug", "Parked")).IsEqualTo(WorkItemStateCategory.Unknown);
        await Assert.That(backlog.CategoryOf("Task", "Waiting")).IsEqualTo(WorkItemStateCategory.Unknown);
        var split = MoveWorkItemToSprint.Split(children, backlog, Target(@"Orchard\Sprint 24"));
        await Assert.That(split.Follow.Select(c => c.Id)).IsEquivalentTo([11, 13, 14], CollectionOrdering.Matching);
        await Assert.That(split.Stay.Select(c => c.Id)).IsEquivalentTo([12, 15], CollectionOrdering.Matching);
        await Assert.That(split.Unknown.Select(c => c.Id)).IsEquivalentTo([13, 14], CollectionOrdering.Matching);
        await Assert.That(split.AlreadyThereItems).IsEmpty();
        await Assert.That(split.OwnItemsList).IsEmpty();
    }

    [Test]
    public async Task A_child_already_in_the_target_gets_nothing_sent_and_a_child_story_moves_on_its_own()
    {
        var backlog = Agile();
        var children = new StoryChildren(
        [
            Item(21, "Task", @"Orchard\Sprint 24", "Active", 20),
            Item(22, "Task", @"Orchard\Sprint 23", "New", 20),
            Item(23, "User Story", "Orchard", "New", 20),
            Item(24, "Bug", @"Orchard\Sprint 24", "Closed", 20),
        ]);

        var split = MoveWorkItemToSprint.Split(children, backlog, Target(@"Orchard\Sprint 24"));
        await Assert.That(split.Follow.Select(c => c.Id)).IsEquivalentTo([22], CollectionOrdering.Matching);
        await Assert.That(split.AlreadyThereItems.Select(c => c.Id)).IsEquivalentTo([21], CollectionOrdering.Matching);
        await Assert.That(split.OwnItemsList.Select(c => c.Id)).IsEquivalentTo([23], CollectionOrdering.Matching);
        await Assert.That(split.Stay.Select(c => c.Id)).IsEquivalentTo([24], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_type_the_configuration_does_not_map_takes_its_categories_from_its_own_states()
    {
        // "Issue" has no mapped state at all; Task's "Waiting" is not mapped either. The type's own states (the states
        // cache) say what is closed, for the move and for the stories WIQL.
        var backlog = Agile();
        IReadOnlyList<WorkItemTypeStates> types =
        [
            new("Issue", [new("Open", WorkItemStateCategory.InProgress), new("Fixed", WorkItemStateCategory.Completed)]),
            new("Task", [new("Waiting", WorkItemStateCategory.InProgress)]),
        ];
        await Assert.That(backlog.CategoryOf("Issue", "Fixed")).IsEqualTo(WorkItemStateCategory.Unknown);
        await Assert.That(backlog.CategoryOf("Issue", "Fixed", types)).IsEqualTo(WorkItemStateCategory.Completed);
        await Assert.That(backlog.CategoryOf("Task", "Waiting", types)).IsEqualTo(WorkItemStateCategory.InProgress);
        await Assert.That(backlog.CategoryOf("Task", "Closed", types)).IsEqualTo(WorkItemStateCategory.Completed);

        var split = MoveWorkItemToSprint.Split(
            new StoryChildren([Item(31, "Issue", "Orchard", "Fixed", 30), Item(32, "Issue", "Orchard", "Open", 30), Item(33, "Task", "Orchard", "Waiting", 30)], types),
            backlog,
            Target(@"Orchard\Sprint 24"));
        await Assert.That(split.Stay.Select(c => c.Id)).IsEquivalentTo([31], CollectionOrdering.Matching);
        await Assert.That(split.Follow.Select(c => c.Id)).IsEquivalentTo([32, 33], CollectionOrdering.Matching);
        await Assert.That(split.Unknown).IsEmpty();

        // A requirement type with no mapped state: its closed states come from the type, so completed stories stay out.
        var unmapped = backlog with { States = [.. backlog.States.Where(s => s.Type != "User Story")] };
        await Assert.That(unmapped.ClosedStates(["User Story"])).IsEmpty();
        IReadOnlyList<WorkItemTypeStates> story = [new("User Story", [new("New", WorkItemStateCategory.Proposed), new("Closed", WorkItemStateCategory.Completed), new("Removed", WorkItemStateCategory.Removed)])];
        await Assert.That(LoadBacklog.StoriesWiql(unmapped, [], string.Empty, story)).Contains(" AND [System.State] NOT IN ('Closed', 'Removed')");
    }

    [Test]
    public async Task A_removed_state_the_configuration_leaves_out_is_finished_by_the_types_own_states()
    {
        // As Microsoft's own sample: the type is mapped, its Removed state is not. What is mapped keeps its mapping.
        var backlog = Agile();
        backlog = backlog with { States = [.. backlog.States.Where(s => s.State != "Removed")] };
        IReadOnlyList<WorkItemTypeStates> own =
        [
            new("User Story", [new("Active", WorkItemStateCategory.Completed), new("Closed", WorkItemStateCategory.Completed), new("Removed", WorkItemStateCategory.Removed)]),
            new("Feature", [new("Dropped", WorkItemStateCategory.Removed)]),
        ];

        await Assert.That(backlog.ClosedStates(["User Story"])).IsEquivalentTo(["Closed"], CollectionOrdering.Matching);
        await Assert.That(backlog.ClosedStates(["User Story"], own)).IsEquivalentTo(["Closed", "Removed"], CollectionOrdering.Matching);
        await Assert.That(LoadBacklog.StoriesWiql(backlog, [], string.Empty, own)).Contains(" AND [System.State] NOT IN ('Closed', 'Removed')");
        await Assert.That(LoadBacklog.FinishedWiql(backlog, string.Empty, own)).Contains(" AND [System.State] IN ('Closed', 'Removed')");
    }

    [Test]
    public async Task A_story_in_a_selected_sprint_with_no_dates_gets_a_group_after_the_dated_ones()
    {
        // "Ideas" is one of the team's iterations with no dates: not the backlog, not a current or coming sprint. Its
        // stories must show somewhere: a group after the dated ones, closed until opened, counted on its own.
        var list = new BacklogList(
            _sprints,
            Agile(),
            [Item(1, "User Story", "Orchard"), Item(2, "User Story", @"Orchard\Ideas"), Item(3, "User Story", @"Orchard\Sprint 24")],
            [],
            []);
        var sections = BacklogRules.Group(list, _today, SprintRhythm.WithPhases(3), null);

        await Assert.That(sections.Select(s => s.Title)).IsEquivalentTo(
            ["Backlog", "Sprint 23 · test · 5 days left · 30 Nov – 18 Dec", "Sprint 24 · development · 14 days left · 14 Dec – 1 Jan", "Sprint 25 · coming · 28 Dec – 15 Jan", "Ideas · no dates"],
            CollectionOrdering.Matching);
        await Assert.That(sections[^1].IsUndated).IsTrue();
        await Assert.That(sections[^1].IsCurrent).IsFalse();
        await Assert.That(sections[^1].Entries.Select(e => e.Item.Id)).IsEquivalentTo([2], CollectionOrdering.Matching);
        await Assert.That(BacklogRules.CountText(sections)).IsEqualTo(
            "3 items: 1 on the backlog, 1 in current and coming sprints, 1 in sprints with no dates. Completed and removed ones are not listed.");

        // With no story in it, it is not listed.
        var none = BacklogRules.Group(list with { Stories = [.. list.Stories.Where(s => s.Id != 2)] }, _today, SprintRhythm.WithPhases(3), null);
        await Assert.That(none.Any(s => s.IsUndated)).IsFalse();
    }

    [Test]
    public async Task Two_sprints_with_one_name_are_titled_with_their_parent_and_the_argument_refuses_the_bare_name()
    {
        var mobile = new Sprint(Guid.NewGuid(), "Sprint 24", @"Orchard\Mobile\Sprint 24", new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero), new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var targets = MoveWorkItemToSprint.Targets(Agile(), [.. _sprints, mobile], _today, SprintRhythm.WithPhases(3), Item(1, "User Story", "Orchard"));

        await Assert.That(targets.Select(t => t.Display)).IsEquivalentTo(
            ["Sprint 23", "Sprint 24 (Mobile)", "Sprint 24 (Orchard)", "Sprint 25"], CollectionOrdering.Any);
        var (none, refusal) = MoveWorkItemToSprint.Find(targets, "sprint 24");
        await Assert.That(none).IsNull();
        await Assert.That(refusal).IsEqualTo("Two of the team's sprints are named 'sprint 24': name one with its parent, as 'Sprint 24 (Orchard)' or 'Sprint 24 (Mobile)'.");
        await Assert.That(MoveWorkItemToSprint.Find(targets, "Sprint 24 (Mobile)").Target?.Path).IsEqualTo(@"Orchard\Mobile\Sprint 24");
        await Assert.That(MoveWorkItemToSprint.Find(targets, "Sprint 25").Target?.Path).IsEqualTo(@"Orchard\Sprint 25");
        await Assert.That(MoveWorkItemToSprint.Find(targets, "Sprint 99").Refusal).IsEqualTo("'Sprint 99' is not a current or coming sprint of the team it can move to.");
        await Assert.That(MoveWorkItemToSprint.Find(targets, "backlog").Refusal).IsEqualTo("It is already on the backlog.");
    }

    [Test]
    public async Task The_targets_are_the_current_and_coming_sprints_then_the_backlog_without_the_items_own_place()
    {
        var backlog = Agile();
        var onBacklog = Item(1, "User Story", "Orchard");
        var inSprint23 = Item(2, "User Story", @"Orchard\Sprint 23");

        var fromBacklog = MoveWorkItemToSprint.Targets(backlog, _sprints, _today, SprintRhythm.WithPhases(3), onBacklog);
        await Assert.That(fromBacklog.Select(t => t.Name)).IsEquivalentTo(["Sprint 23", "Sprint 24", "Sprint 25"], CollectionOrdering.Matching);
        await Assert.That(fromBacklog.Select(t => t.Detail)).IsEquivalentTo(
            ["test · 5 days left", "development · 14 days left", "starts Mon 28 Dec"], CollectionOrdering.Matching);

        var fromSprint = MoveWorkItemToSprint.Targets(backlog, _sprints, _today, SprintRhythm.WithPhases(3), inSprint23);
        await Assert.That(fromSprint.Select(t => t.Name)).IsEquivalentTo(["Sprint 24", "Sprint 25", "Backlog"], CollectionOrdering.Matching);
        await Assert.That(fromSprint[^1].Path).IsEqualTo("Orchard");
        await Assert.That(fromSprint[^1].Words).IsEqualTo("the backlog");

        // The next sprint: after the item's own; from the backlog, the first not in test.
        await Assert.That(MoveWorkItemToSprint.NextSprint(fromSprint, inSprint23, _sprints, _today, SprintRhythm.WithPhases(3))?.Name).IsEqualTo("Sprint 24");
        await Assert.That(MoveWorkItemToSprint.NextSprint(fromBacklog, onBacklog, _sprints, _today, SprintRhythm.WithPhases(3))?.Name).IsEqualTo("Sprint 24");
        var inSprint25 = Item(3, "User Story", @"Orchard\Sprint 25");
        await Assert.That(MoveWorkItemToSprint.NextSprint(MoveWorkItemToSprint.Targets(backlog, _sprints, _today, SprintRhythm.WithPhases(3), inSprint25), inSprint25, _sprints, _today, SprintRhythm.WithPhases(3))).IsNull();

        // A story in another team's sprint under the backlog iteration counts as backlog, but it is not in the backlog
        // iteration itself: Backlog is offered, and the place is said as it is.
        var elsewhere = Item(4, "User Story", @"Orchard\Mobile team\Sprint 7");
        var fromElsewhere = MoveWorkItemToSprint.Targets(backlog, _sprints, _today, SprintRhythm.WithPhases(3), elsewhere);
        await Assert.That(fromElsewhere.Select(t => t.Name)).IsEquivalentTo(["Sprint 23", "Sprint 24", "Sprint 25", "Backlog"], CollectionOrdering.Matching);
        await Assert.That(MoveWorkItemToSprint.PlaceOf(elsewhere.IterationPath, backlog, _sprints)).IsEqualTo(@"Mobile team\Sprint 7");

        // Without phases: the days left.
        var noPhases = MoveWorkItemToSprint.Targets(backlog, _sprints, _today, SprintRhythm.None, onBacklog);
        await Assert.That(noPhases.Select(t => t.Detail)).IsEquivalentTo(["5 days left", "19 days left", "starts Mon 28 Dec"], CollectionOrdering.Matching);

        // Past and undated iterations are never targets; no backlog read, no targets.
        await Assert.That(fromBacklog.Any(t => t.Name is "Sprint 21" or "Ideas")).IsFalse();
        await Assert.That(MoveWorkItemToSprint.Targets(null, _sprints, _today, SprintRhythm.WithPhases(3), onBacklog)).IsEmpty();
    }

    [Test]
    [Arguments("Orchard", "2026-12-14", "Sprint 24")]
    [Arguments("Orchard", "2026-12-18", "Sprint 24")]
    [Arguments("Orchard", "2026-12-13", "Sprint 23")]
    [Arguments("Orchard", "2026-11-01", "Sprint 21")]
    [Arguments(@"Orchard\Mobile team\Sprint 7", "2026-12-18", "Sprint 24")]
    [Arguments(@"Orchard\Sprint 23", "2026-12-18", "Sprint 24")]
    [Arguments(@"Orchard\Sprint 24", "2026-12-18", "Sprint 25")]
    public async Task Without_phases_the_next_sprint_is_the_running_one_that_started_last_or_the_first_coming_one(string iteration, string day, string expected)
    {
        var today = DateOnly.ParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var item = Item(1, "User Story", iteration);
        var targets = MoveWorkItemToSprint.Targets(Agile(), _sprints, today, SprintRhythm.None, item);
        await Assert.That(MoveWorkItemToSprint.NextSprint(targets, item, _sprints, today, SprintRhythm.None)?.Name).IsEqualTo(expected);
    }

    [Test]
    public async Task Move_applies_only_to_requirement_level_items_and_says_why_not()
    {
        var backlog = Agile();
        var targets = MoveWorkItemToSprint.Targets(backlog, _sprints, _today, SprintRhythm.WithPhases(3), null);

        await Assert.That(MoveWorkItemToSprint.Check(Item(1, "User Story", "Orchard"), backlog, targets).CanRun).IsTrue();
        await Assert.That(MoveWorkItemToSprint.Check(Item(2, "Bug", "Orchard"), backlog, targets).Reason).IsEqualTo(
            "Move to sprint moves User Story items; a Bug moves with its parent when the parent moves.");
        await Assert.That(MoveWorkItemToSprint.Check(Item(3, "Feature", "Orchard"), backlog, targets).Reason).IsEqualTo(
            "Move to sprint moves User Story items; Feature is not on the team's requirement backlog.");
        await Assert.That(MoveWorkItemToSprint.Check(Item(4, "Bug", "Orchard"), Agile("asRequirements"), targets).CanRun).IsTrue();
        await Assert.That(MoveWorkItemToSprint.Check(Item(5, "User Story", "Orchard"), null, targets).Reason).IsEqualTo(
            "The team's backlog settings are not read yet: they are read when the Sprints page is shown.");
        await Assert.That(MoveWorkItemToSprint.Check(Item(6, "User Story", "Orchard"), backlog, []).Reason).IsEqualTo(
            "The team has no current or coming sprint to move it to.");
    }

    [Test]
    public async Task Where_an_item_is_in_words()
    {
        var backlog = Agile();
        await Assert.That(MoveWorkItemToSprint.PlaceOf(@"Orchard\Sprint 24", backlog, _sprints)).IsEqualTo("Sprint 24");
        await Assert.That(MoveWorkItemToSprint.PlaceOf("Orchard", backlog, _sprints)).IsEqualTo("the backlog");
        await Assert.That(MoveWorkItemToSprint.PlaceOf(@"Pear\Later", backlog, _sprints)).IsEqualTo("Later");
        await Assert.That(MoveWorkItemToSprint.PlaceOf(@"Orchard\Parked", backlog, _sprints)).IsEqualTo("Parked");
        await Assert.That(WorkItemRules.SprintLine(@"Orchard\Mobile team\Sprint 7", [], _sprints)).IsEqualTo(@"Mobile team\Sprint 7");
    }
}
