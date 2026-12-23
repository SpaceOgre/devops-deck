using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shared.Tags;

/// <summary>
/// Tags in a side tab, which reads its item by id after an action: the chips after an add and after its Undo are what
/// that read says, and an open tag list, with its ticks, survives such a read.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class SideTabTagsTests
{
    [Test]
    public async Task A_pull_request_tab_shows_what_its_read_says_after_an_add_and_an_undo()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var editor = tab.Detail.TagEditing;

        // What Azure DevOps answers from the write on: a second tag only the read knows.
        var says = "Added";
        fixtures.Capture.MapBody = (uri, body) => fixtures.Bodies.Count > 0 && uri.Contains("/_apis/git/pullrequests/4821?", StringComparison.Ordinal)
            ? Regex.Replace(body, "\"Backend\"", $"\"{says}\"")
            : body;

        await Assert.That(editor.Add("Export")).IsTrue();
        await editor.Sending;
        await tab.WhenIdleAsync();
        await Assert.That(Names(editor)).Contains("Added");

        says = "Undone";
        test.Services.Actions.RunFollowUp();
        await test.Services.Actions.LastRun;
        await tab.WhenIdleAsync();
        await Assert.That(Names(editor)).Contains("Undone");
    }

    [Test]
    public async Task A_work_item_tab_shows_what_its_read_says_after_an_add_and_an_undo()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new WorkItemItemTab(4101, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var editor = tab.Detail.TagEditing;
        await Assert.That(Names(editor)).IsEquivalentTo(["Billing", "Export"]);

        // A write gives the item a new revision in Azure DevOps, which is what makes the pane read its details again.
        var (says, rev) = ("Added", 100);
        fixtures.Capture.MapBody = (_, body) => fixtures.Capture.Sent.Any(s => s.Method == "PATCH")
            ? NewRevision(body.Replace("Billing; Export", $"Billing; Export; {says}", StringComparison.Ordinal), rev)
            : body;

        await Assert.That(editor.Add("Backend")).IsTrue();
        await editor.Sending;
        await tab.WhenIdleAsync();
        await Assert.That(Names(editor)).Contains("Added");

        (says, rev) = ("Undone", 101);
        test.Services.Actions.RunFollowUp();
        await test.Services.Actions.LastRun;
        await tab.WhenIdleAsync();
        await Assert.That(Names(editor)).Contains("Undone");
    }

    [Test]
    [Arguments("pullrequest")]
    [Arguments("workitem")]
    public async Task An_open_tag_list_and_its_ticks_survive_the_tab_s_read(string kind)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using IItemTab tab = kind == "workitem"
            ? new WorkItemItemTab(4101, fixtures.Connection, test.Services)
            : new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var editor = tab.Content is WorkItemDetailViewModel work ? work.TagEditing : ((PullRequestDetailViewModel)tab.Content).TagEditing;
        await Assert.That(editor.Open("Experiment")).IsTrue();
        await editor.Loading;
        editor.Activate();

        // Someone else wrote to it meanwhile: the read brings a new revision.
        fixtures.Capture.MapBody = (_, body) => NewRevision(body, 100);
        tab.ReloadItem();
        await tab.WhenIdleAsync();

        await Assert.That(editor.IsPickerOpen).IsTrue();
        await Assert.That(editor.TickedText).IsEqualTo("Adds on closing: Experiment");
    }

    private static string NewRevision(string body, int rev) => Regex.Replace(body, "\"rev\": *[0-9]+", $"\"rev\": {rev}");

    private static List<string> Names(TagEditor editor) => [.. editor.Chips.Select(c => c.Name)];
}
