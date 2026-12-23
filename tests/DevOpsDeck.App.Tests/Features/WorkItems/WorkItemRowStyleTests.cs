using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// The row's two styles over the same team list: <see cref="WorkItemRowStyle.Team"/> (the Sprints page) shows the
/// a story's progress; <see cref="WorkItemRowStyle.Mine"/> (home, and a work item read alone for a tab) does not. Both
/// show the assignee (or Unassigned) on every row, mine too. The style has to reach the code that
/// fills the row (it was lost once, when that code moved into a private method shared with <c>UpdateAlone</c>).
/// </summary>
public class WorkItemRowStyleTests
{
    [Test]
    public async Task The_team_style_shows_assignees_and_progress_and_the_mine_style_does_not()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadWorkItems.RunTeamAsync(
            fixtures.Connection,
            new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time),
            fixtures.Time,
            CancellationToken.None);
        var sprints = SprintPhaseRules.Relevant(list.Sprints, SprintPhaseRules.Today(fixtures.Time), LoadSprints.ReleasingDays(fixtures.Connection));
        var section = WorkItemRules.Group(list, sprints).Single(s => s.Entries.Any(e => e.Item.Id == 4140));
        var story = section.Entries.Single(e => e.Item.Id == 4140);
        var child = section.Entries.Single(e => e.Item.Id == 4141);
        var now = fixtures.Time.GetUtcNow();

        var teamStory = Row(story, section, list, now, WorkItemRowStyle.Team);
        var teamChild = Row(child, section, list, now, WorkItemRowStyle.Team);
        await Assert.That(teamStory.HasProgress).IsTrue();
        await Assert.That(teamStory.Progress).IsEqualTo("0/3 done");
        await Assert.That(teamChild.Metadata).IsEqualTo(child.Item.AssignedTo ?? "Unassigned");
        await Assert.That(teamChild.HasProgress).IsFalse();

        var mineStory = Row(story, section, list, now, WorkItemRowStyle.Mine);
        var mineChild = Row(child, section, list, now, WorkItemRowStyle.Mine);
        await Assert.That(mineStory.HasProgress).IsFalse();
        await Assert.That(mineStory.Metadata).IsEqualTo(story.Item.AssignedTo);
        await Assert.That(mineChild.Metadata).IsEqualTo(teamChild.Metadata); // one row layout: the assignee on both pages
        await Assert.That(mineChild.ShowsAssignee).IsEqualTo(teamChild.ShowsAssignee);

        var alone = new WorkItemRowViewModel(story.Item.Id);
        alone.UpdateAlone(story.Item, null, now);
        await Assert.That(alone.HasProgress).IsFalse();
    }

    private static WorkItemRowViewModel Row(WorkItemEntry entry, WorkItemSection section, WorkItemList list, DateTimeOffset now, WorkItemRowStyle style)
    {
        var row = new WorkItemRowViewModel(entry.Item.Id);
        row.Update(entry, section.Sprint, list, now, style);
        return row;
    }
}
