using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// The work item pane's header, row of buttons, facts and "Where it runs": what each says, in this team's words and in
/// another's, what is left out when it is not known, and that the backlog settings are read once.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class WorkItemPaneTopTests
{
    [Test]
    public async Task The_facts_come_from_the_item_and_the_team_names_its_estimate()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 4101);
        var top = tab.Detail.Top;

        await Assert.That(top.Priority).IsEqualTo("1");
        await Assert.That((top.EstimateLabel, top.Estimate)).IsEqualTo(("Story Points", "3"));
        await Assert.That(top.Remaining).IsNull();
        await Assert.That(top.Area).IsEqualTo("Web team");
        await Assert.That(top.Created).IsEqualTo("Robin Sample, 16 Nov");
        await Assert.That(top.Changed).IsEqualTo("Ivo Sample, 2d ago");
        await Assert.That((top.Parent, top.NoParent)).IsEqualTo((null, "None"));
        await Assert.That(top.IsReadingFacts).IsFalse();
        await Assert.That(top.ChildrenHeading).IsEqualTo("Task and Bug");
        await Assert.That(tab.Detail.ChildrenCount).IsEqualTo("2 of 3 done");
    }

    [Test]
    public async Task What_an_item_does_not_have_is_left_out()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var task = await OpenAsync(fixtures, test, 4102);
        await Assert.That((task.Detail.Top.Estimate, task.Detail.Top.RemainingLabel, task.Detail.Top.Remaining)).IsEqualTo((null, "Remaining Work", "0"));
        await Assert.That(task.Detail.Top.Area).IsNull();
        await Assert.That(task.Detail.Top.ParentNote).IsEqualTo("User Story 4101");
        await Assert.That(task.Detail.Top.NoParent).IsNull();

        using var bug = await OpenAsync(fixtures, test, 4103);
        await Assert.That(bug.Detail.Top.Priority).IsNull();
        await Assert.That((bug.Detail.Top.Estimate, bug.Detail.Top.Remaining)).IsEqualTo((null, null));
    }

    [Test]
    public async Task Another_team_has_its_own_words()
    {
        using var fixtures = new DefaultFixtures(otherTeam: true);
        using var test = fixtures.Services();
        fixtures.Capture.MapBody = (uri, body) => Fields(uri, body, 6003, f => f["Microsoft.VSTS.Scheduling.Effort"] = 8);
        using var tab = await OpenAsync(fixtures, test, 6003);
        var top = tab.Detail.Top;

        await Assert.That((top.EstimateLabel, top.Estimate)).IsEqualTo(("Effort", "8"));
        await Assert.That(top.Priority).IsNull();
        await Assert.That(tab.Detail.Selected!.Type).IsEqualTo("Theme");
        await Assert.That(top.States.Count(s => s.IsCurrent)).IsEqualTo(1);
        await Assert.That(tab.Detail.Environments.IsShown).IsFalse();
    }

    [Test]
    public async Task The_backlog_settings_are_read_once_and_a_failure_only_leaves_the_estimate_out()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var first = await OpenAsync(fixtures, test, 4101);
        using var second = await OpenAsync(fixtures, test, 4110);
        await Assert.That(SettingsReads(fixtures)).IsEqualTo(1);

        using var refused = new DefaultFixtures();
        using var other = refused.Services();
        refused.Capture.Status = (_, uri) => uri.Contains("/work/backlogconfiguration", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        using var tab = await OpenAsync(refused, other, 4101);
        await Assert.That(tab.Detail.Top.Estimate).IsNull();
        await Assert.That(tab.Detail.Top.Priority).IsEqualTo("1");

        // The tab asks for its sprint's line and the pane for the estimate, each once.
        await Assert.That(SettingsReads(refused)).IsEqualTo(2);
        tab.Detail.ActionsChanged();
        await tab.WhenIdleAsync();
        await Assert.That(SettingsReads(refused)).IsEqualTo(2);
    }

    [Test]
    public async Task The_state_button_has_every_state_and_the_next_one_stands_beside_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 4101);
        var detail = tab.Detail;

        await Assert.That(detail.Top.States.Select(s => s.Text)).IsEquivalentTo(detail.Selected!.States.Select(s => s.Name), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(detail.Top.States.Single(s => s.IsCurrent).Text).IsEqualTo("Ready to verify");
        await Assert.That(detail.Top.States.Where(s => !s.IsCurrent).All(s => s.Command is not null)).IsTrue();
        await Assert.That(detail.Top.OffersNext).IsTrue();
        await Assert.That(detail.Top.NextText).IsEqualTo("Next: Closed");
        await Assert.That(detail.Top.ShowsStateInHeader).IsFalse();

        // Alex has it, so Assign to me is in More; nobody has 4133, so it is a button there.
        await Assert.That(detail.Top.OffersAssign).IsFalse();
        await Assert.That(detail.Top.More.Select(m => m.Text)).Contains("Assign to me");
        using var unassigned = await OpenAsync(fixtures, test, 4133);
        await Assert.That(unassigned.Detail.Top.OffersAssign).IsTrue();
        await Assert.That(unassigned.Detail.Top.More.Select(m => m.Text)).DoesNotContain("Assign to me");

        // A closed task has no next state, but every state to go back to.
        using var closed = await OpenAsync(fixtures, test, 4102);
        await Assert.That(closed.Detail.Top.OffersNext).IsFalse();
        await Assert.That(closed.Detail.Top.OffersState).IsTrue();

        // A task follows its story: Move to sprint is in More with its reason.
        await Assert.That((detail.Top.OffersMove, closed.Detail.Top.OffersMove)).IsEqualTo((true, false));
        await Assert.That(closed.Detail.Top.More.Single(m => m.Name == WorkItemActions.MoveToSprint.Name).Reason).IsNotNull();
    }

    [Test]
    public async Task Another_projects_item_says_its_state_and_takes_no_change()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        fixtures.Capture.MapBody = (uri, body) => Fields(uri, body, 4102, f => f["System.TeamProject"] = "Other Project");
        using var tab = await OpenAsync(fixtures, test, 4102);
        var top = tab.Detail.Top;

        await Assert.That((top.OffersState, top.OffersNext, top.OffersAssign, top.OffersChanges, top.ShowsStateInHeader)).IsEqualTo((false, false, false, false, true));
        await Assert.That(top.Reason).IsEqualTo(tab.Detail.OtherProjectNote);
        await Assert.That(top.More.Select(m => m.Text)).DoesNotContain("Assign to me");
        await Assert.That(top.Remaining).IsNull();
        await Assert.That(SettingsReads(fixtures)).IsEqualTo(0);
    }

    [Test]
    public async Task Where_it_runs_is_said_in_short_and_a_field_that_disagrees_needs_attention()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 4131);
        var detail = tab.Detail;

        await Assert.That(string.Join(", ", detail.Environments.Chips.Select(c => c.Text))).IsEqualTo("Test v2.7.1, Prod v2.7.1, Demo: not yet");
        await Assert.That(detail.Environments.Chips[^1].Tone).IsEqualTo(BadgeTone.Neutral);
        await Assert.That(detail.Environments.HasAnswer).IsTrue();
        await Assert.That(detail.Top.AreChangesOpen).IsFalse();
        await Assert.That(detail.Top.Attention!.Status).IsEqualTo(StatusKind.Waiting);
        await Assert.That(detail.Top.Attention.Title).IsEqualTo("The work item says it is on Demo since v2.7.1, but the live check finds it is not there.");
        await Assert.That(detail.Top.Attention.Detail).IsEqualTo("Field: Custom.OnDemo");
    }

    [Test]
    public async Task F5_reads_failed_settings_again_and_the_estimate_shows()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => uri.Contains("/work/backlogconfiguration", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        using var tab = await OpenAsync(fixtures, test, 4101);
        await Assert.That(tab.Detail.Top.Estimate).IsNull();

        fixtures.Capture.Status = null;
        await Assert.That(tab.Detail.RefreshInPane(SelectionLoad.Mark())).IsTrue();
        await tab.WhenIdleAsync();
        await Assert.That((tab.Detail.Top.EstimateLabel, tab.Detail.Top.Estimate)).IsEqualTo(("Story Points", "3"));
    }

    [Test]
    public async Task A_child_that_was_not_returned_is_never_counted_as_done()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.MapBody = (uri, body) => Without(uri, body, 4103);
        using var tab = await OpenAsync(fixtures, test, 4101);
        await Assert.That(tab.Detail.ChildrenCount).IsEqualTo("3, 1 could not be read");
        await Assert.That(tab.Detail.ChildLinks.Count).IsEqualTo(2);

        var children = tab.Detail.ChildLinks.Select(c => (WorkItemChild)c.Value).ToList();
        IReadOnlyList<int> two = [.. children.Select(c => c.Item.Snapshot.Id)];
        await Assert.That(WorkItemChild.CountText(two, children, isRead: true)).IsEqualTo("2 of 2 done");
        await Assert.That(WorkItemChild.CountText([9], [], isRead: true)).IsEqualTo("1 could not be read");
        await Assert.That(WorkItemChild.CountText([], [], isRead: true)).IsEmpty();

        // While they are read, only how many are linked, unless the same ones were known before.
        await Assert.That(WorkItemChild.CountText([.. two, 9], null, isRead: false)).IsEqualTo("3");
        await Assert.That(WorkItemChild.CountText([.. two, 9], children, isRead: false)).IsEqualTo("3");
        await Assert.That(WorkItemChild.CountText([two[0]], children, isRead: false)).IsEqualTo("1");
        await Assert.That(WorkItemChild.CountText(two, children, isRead: false)).IsEqualTo("2 of 2 done");
    }

    [Test]
    public async Task The_age_of_the_last_change_moves_on_with_a_poll_that_changes_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new WorkItemPanel(fixtures.Connection, test.Services);
        await panel.WhenLoadedAsync();
        await panel.Detail.WhenIdleAsync();
        var shown = panel.Detail.Top.Changed;
        panel.Detail.Top.PropertyChanged += (_, e) => shown = string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(WorkItemPaneTop.Changed) ? panel.Detail.Top.Changed : shown;

        test.Time.Advance(TimeSpan.FromDays(1));
        panel.Lists.RefreshNow();
        await Wait.UntilAsync(() => panel.Lists.LastRead.At == test.Time.GetUtcNow());
        await Wait.UntilAsync(() => shown == panel.Detail.Top.Changed);
        await Assert.That(shown).IsEqualTo("Ivo Sample, 3d ago");
    }

    [Test]
    public async Task A_failed_read_of_the_list_makes_the_time_stand_out()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new WorkItemPanel(fixtures.Connection, test.Services);
        await panel.WhenLoadedAsync();
        await Assert.That(panel.Detail.Top.IsReadOld).IsFalse();

        var told = false;
        panel.Detail.Top.PropertyChanged += (_, _) => told |= panel.Lists.LastRead.Failed;
        fixtures.Capture.NoAnswer = (_, _) => true;
        panel.Lists.RefreshNow();
        await Wait.UntilAsync(() => told);
        await Assert.That(panel.Detail.Top.IsReadOld).IsTrue();
    }

    [Test]
    [Arguments("2026-12-11", "Sprint 22")]
    [Arguments("2026-12-14", "Sprint 22, 3 days left")]
    [Arguments("2026-12-16", "Sprint 22, last day")]
    [Arguments("2026-12-17", "Sprint 22")]
    public async Task A_sprint_has_its_days_left_only_while_it_runs(string today, string expected)
    {
        var sprint = new Sprint(Guid.NewGuid(), "Sprint 22", @"Sample Project\Sprint 22", new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero), new(2026, 12, 16, 0, 0, 0, TimeSpan.Zero));
        await Assert.That(SprintPhaseRules.WithDaysLeft(sprint, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);
    }

    private static int SettingsReads(DefaultFixtures fixtures) => fixtures.Capture.Sent.Count(r => r.Uri.Contains("/work/backlogconfiguration", StringComparison.Ordinal));

    private static async Task<WorkItemItemTab> OpenAsync(DefaultFixtures fixtures, TestServices test, int id)
    {
        var tab = new WorkItemItemTab(id, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        return tab;
    }

    private static string Without(string uri, string body, int id)
    {
        if (!uri.Contains("workitemsbatch", StringComparison.Ordinal))
        {
            return body;
        }

        var json = JsonNode.Parse(body)!;
        var items = json["value"]!.AsArray();
        foreach (var item in items.Where(i => (int)i!["id"]! == id).ToList())
        {
            _ = items.Remove(item);
        }

        return json.ToJsonString();
    }

    private static string Fields(string uri, string body, int id, Action<JsonNode> change)
    {
        if (!uri.Contains("workitemsbatch", StringComparison.Ordinal))
        {
            return body;
        }

        var json = JsonNode.Parse(body)!;
        foreach (var item in json["value"]!.AsArray().Where(i => (int)i!["id"]! == id))
        {
            change(item!["fields"]!);
        }

        return json.ToJsonString();
    }
}
