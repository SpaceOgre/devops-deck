using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// The Sprint line of an item whose iteration is the team's backlog iteration below the project, where the page that shows
/// it did not have the team's backlog settings when it worked the line out.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class BacklogIterationLineTests
{
    [Test]
    public async Task A_side_pane_tab_says_backlog_when_no_page_has_read_the_team_settings()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        MoveToTheBacklog(fixtures, 4150);

        using var tab = new WorkItemItemTab(4150, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        await Assert.That(tab.Detail.Selected!.Sprint).IsEqualTo(WorkItemRules.BacklogLine);
    }

    [Test]
    public async Task Homes_story_says_backlog_once_the_team_settings_arrive_after_its_first_list()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        MoveToTheBacklog(fixtures, 4110);

        using var panel = new WorkItemPanel(fixtures.Connection, test.Services) { AutoSelect = false };
        await panel.WhenLoadedAsync();

        // The settings are read after the list: no refresh is needed for the line to follow.
        await Assert.That(panel.VisibleRows().First(r => r.Id == 4110).Sprint).IsEqualTo(WorkItemRules.BacklogLine);
    }

    // The team's backlog iteration is Sample Project\Web team, and work item <id> is in it.
    private static void MoveToTheBacklog(DefaultFixtures fixtures, int id) =>
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (uri.Contains("/work/teamsettings?", StringComparison.Ordinal))
            {
                var settings = JsonNode.Parse(body)!;
                settings["backlogIteration"]!["path"] = "Web team";
                return settings.ToJsonString();
            }

            if (uri.Contains("/_apis/wit/workitemsbatch", StringComparison.Ordinal))
            {
                var batch = JsonNode.Parse(body)!;
                foreach (var item in batch["value"]!.AsArray().Where(i => (int)i!["id"]! == id))
                {
                    item!["fields"]!["System.IterationPath"] = @"Sample Project\Web team";
                }

                return batch.ToJsonString();
            }

            return body;
        };
}
