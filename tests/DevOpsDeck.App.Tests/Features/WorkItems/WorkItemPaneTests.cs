using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;
using Markdig.Syntax;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// The work item pane on the default fixtures: its formatted texts (Markdown, HTML, unmarked), its child items, its
/// discussion and writing a comment, its links, its tabs, and what each selection reads.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class WorkItemPaneTests
{
    private const string Details = "POST _apis/wit/workitemsbatch?api-version=7.2-preview.1";

    private static string Comments(int id) => $"GET Sample Project/_apis/wit/workItems/{id}/comments?$top=50&order=desc&$expand=reactions&api-version=7.2-preview.4";

    [Test]
    public async Task Selecting_a_work_item_reads_its_texts_and_comments_then_its_children_and_mentions_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var before = await ListLoadedAsync(fixtures, test, out var panel);
        using var _ = panel;

        // The list selects 4101 first: its texts and relations (1), its comments (1), then the one child no running list
        // holds (4130, Noor Sample's: 1 batch) and the work items its texts mention that nothing holds (1 batch).
        var detail = panel.Detail;
        await Assert.That(detail.Selected!.Id).IsEqualTo(4101);
        // The team's settings and backlog configuration, read once after the list for its order, are the list's, not the pane's.
        await Assert.That(fixtures.Requests.Skip(before).Where(r => !r.Contains("/work/teamsettings?", StringComparison.Ordinal)
                && !r.Contains("/work/backlogconfiguration?", StringComparison.Ordinal))).IsEquivalentTo(
            [Details, Comments(4101), "POST _apis/wit/workitemsbatch?api-version=7.1", "POST _apis/wit/workitemsbatch?api-version=7.1"],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);

        // Selecting another and coming back reads nothing again for 4101 (kept on its row until its revision changes).
        Select(panel, 4112);
        await detail.WhenIdleAsync();
        var back = fixtures.Requests.Count;
        Select(panel, 4101);
        await detail.WhenIdleAsync();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(back);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_Markdown_description_and_its_acceptance_criteria_render_as_marked()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        await ListLoadedAsync(fixtures, test, out var panel);
        using var _ = panel;
        var detail = panel.Detail;

        await Assert.That(detail.HasDetails).IsTrue();
        await Assert.That(detail.Description.Format).IsEqualTo(WorkItemTextFormat.Markdown);
        await Assert.That(detail.Description.IsGuessed).IsFalse();
        await Assert.That(detail.Description.FormatNote).IsNull();
        await Assert.That(MarkdownMentions.Find(detail.Description.Markdown)).Contains((MentionKind.WorkItem, 4102));
        var criteria = detail.TextSections.Single();
        await Assert.That(criteria.Title).IsEqualTo("Acceptance criteria");
        await Assert.That(criteria.Text.Format).IsEqualTo(WorkItemTextFormat.Markdown);

        // #4102 is in my list: a chip with no request of its own.
        await Assert.That(detail.Mentions.Find(MentionKind.WorkItem, 4102)).IsNotNull();
    }

    [Test]
    public async Task An_HTML_description_is_translated_never_kept_as_HTML()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new WorkItemItemTab(4110, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var detail = tab.Detail;

        await Assert.That(detail.Description.Format).IsEqualTo(WorkItemTextFormat.Html);
        await Assert.That(detail.Description.IsGuessed).IsFalse();
        var document = Markdig.Markdown.Parse(detail.Description.Markdown, MarkdownText.Pipeline);
        await Assert.That(document.Descendants<Markdig.Syntax.HtmlBlock>().Any()).IsFalse();
        await Assert.That(document.Descendants<Markdig.Syntax.Inlines.HtmlInline>().Any()).IsFalse();
        foreach (var link in document.Descendants<Markdig.Syntax.Inlines.LinkInline>())
        {
            await Assert.That(MarkdownLinks.ToWeb(link.Url)).IsNotNull();
        }

        // Its Azure DevOps mention of a person and of a work item become the view's mentions.
        await Assert.That(MarkdownMentions.FindPeople(detail.Description.Markdown)).IsNotEmpty();
        await Assert.That(detail.TextSections.Single().Text.Format).IsEqualTo(WorkItemTextFormat.Html);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task An_unmarked_field_is_read_by_the_stated_rule_and_says_so()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        await ListLoadedAsync(fixtures, test, out var panel);
        using var _ = panel;
        var detail = panel.Detail;

        Select(panel, 4103);
        await detail.WhenIdleAsync();
        await Assert.That(detail.TextSections.Select(s => s.Title)).IsEquivalentTo(["Repro steps", "System info"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        foreach (var section in detail.TextSections)
        {
            await Assert.That(section.Text.IsGuessed).IsTrue();
            await Assert.That(section.Text.Format).IsEqualTo(WorkItemTextFormat.Html);
            await Assert.That(section.Text.FormatNote).StartsWith("Azure DevOps did not say whether this is Markdown or HTML: read as HTML");
        }

        Select(panel, 4124);
        await detail.WhenIdleAsync();
        await Assert.That(detail.Description.IsGuessed).IsTrue();
        await Assert.That(detail.Description.Format).IsEqualTo(WorkItemTextFormat.Markdown);
        await Assert.That(detail.Description.FormatNote).StartsWith("Azure DevOps did not say whether this is Markdown or HTML: read as Markdown");
    }

    [Test]
    public async Task Children_are_links_in_Azure_DevOps_order_after_the_parent_and_open_beside()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var tab = new WorkItemItemTab(4110, fixtures.Connection, test.Services, opener);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var detail = tab.Detail;

        var children = detail.ChildLinks.Select(c => (WorkItemChild)c.Value).ToList();
        await Assert.That(children.Count).IsGreaterThan(0);
        await Assert.That(children.Select(c => c.RefIn(fixtures.Connection).Id)).Contains("4150");
        await Assert.That(detail.ChildrenCount).IsEqualTo("1 of 5 done");
        await Assert.That(detail.Top.ChildrenHeading).IsEqualTo("Task and Bug");
        await Assert.That(children.Single(c => c.RefIn(fixtures.Connection).Id == "4150").AssigneeText).IsEqualTo("Robin Sample");
        await Assert.That(detail.Links.Items.Count).IsEqualTo(detail.ParentLinks.Count + children.Count);

        var links = detail.Links;
        links.Move(detail.ParentLinks.Count + 1);
        links.OpenCurrent();
        await Assert.That(opener.Opened.Single()).IsEqualTo(children[0].RefIn(fixtures.Connection));
        links.OpenCurrentInBrowser();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).EndsWith("/_workitems/edit/" + children[0].RefIn(fixtures.Connection).Id);
    }

    [Test]
    public async Task The_discussion_shows_the_newest_fifty_and_says_how_many_more_the_browser_has()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        await ListLoadedAsync(fixtures, test, out var panel);
        using var _ = panel;
        var detail = panel.Detail;

        // 4101: five comments, one deleted (left out).
        await Assert.That(detail.Comments.Count).IsEqualTo(4);
        await Assert.That(detail.DiscussionCount).IsEqualTo("4");
        await Assert.That(detail.MoreComments).IsNull();
        var dates = detail.Comments.Select(c => c.Snapshot!.CreatedAt).ToList();
        await Assert.That(dates).IsOrderedByDescending(d => d);

        Select(panel, 4112);
        await detail.WhenIdleAsync();
        await Assert.That(detail.Comments.Count).IsEqualTo(LoadWorkItemDiscussion.MaxComments);
        await Assert.That(detail.MoreComments).IsEqualTo("8 older comments: open the work item in the browser to read them.");

        Select(panel, 4114);
        await detail.WhenIdleAsync();
        await Assert.That(detail.HasNoComments).IsTrue();
    }

    [Test]
    public async Task N_writes_a_comment_in_Markdown_on_the_discussion_tab_and_keeps_the_rows_it_had()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        await ListLoadedAsync(fixtures, test, out var panel);
        using var _ = panel;
        var detail = panel.Detail;
        var rows = detail.Comments.ToList();
        await Assert.That(detail.SelectedTab).IsEqualTo(WorkItemTab.Overview);

        await Assert.That(WorkItemKeyboard.ActionFor(Avalonia.Input.Key.N, Avalonia.Input.KeyModifiers.None)).IsEqualTo(WorkItemActions.NewComment.Name);
        await Assert.That(detail.StartAction(WorkItemActions.NewComment.Name)).IsTrue();
        var dialog = await test.Services.Actions.WhenConfirmingAsync();
        await Assert.That(detail.SelectedTab).IsEqualTo(WorkItemTab.Discussion);
        await Assert.That(dialog.Title).IsEqualTo("Comment on User Story 4101?");
        await Assert.That(dialog.Comment!.IsRequired).IsTrue();
        await Assert.That(test.Services.Actions.CanConfirm).IsFalse();

        var before = fixtures.Requests.Count;
        test.Services.Actions.Comment = "Checked on **staging**, see #4102.";
        test.Services.Actions.Confirm();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await detail.WhenIdleAsync();

        var post = fixtures.Bodies.Single(b => b.Method == "POST" && b.Uri.Contains("/comments", StringComparison.Ordinal));
        await Assert.That(post.Uri).EndsWith("/_apis/wit/workItems/4101/comments?format=markdown&api-version=7.2-preview.4");
        await Assert.That(post.Body).IsEqualTo("""{"text":"Checked on **staging**, see #4102."}""");
        await Assert.That(fixtures.Requests.Skip(before)).Contains(Comments(4101));

        // The fixture answers the same comments again: every row is the one it was.
        await Assert.That(detail.Comments.Count).IsEqualTo(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            await Assert.That(detail.Comments[i]).IsSameReferenceAs(rows[i]);
        }
    }

    [Test]
    [Arguments("tab:discussion", WorkItemTab.Discussion)]
    [Arguments("tab:2", WorkItemTab.Discussion)]
    [Arguments("tab:overview", WorkItemTab.Overview)]
    public async Task Tabs_switch_by_name_and_key(string action, WorkItemTab expected)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        await ListLoadedAsync(fixtures, test, out var panel);
        using var _ = panel;

        panel.Detail.SelectedTab = WorkItemTab.Discussion == expected ? WorkItemTab.Overview : WorkItemTab.Discussion;
        await Assert.That(panel.Detail.StartAction(action)).IsTrue();
        await Assert.That(panel.Detail.SelectedTab).IsEqualTo(expected);
        await Assert.That(panel.Detail.StartAction("tab:history")).IsFalse();
        await Assert.That(WorkItemKeyboard.ActionFor(Avalonia.Input.Key.D2, Avalonia.Input.KeyModifiers.None)).IsEqualTo("tab:discussion");
    }

    private static Task<int> ListLoadedAsync(DefaultFixtures fixtures, TestServices test, out WorkItemPanel panel)
    {
        panel = new WorkItemPanel(fixtures.Connection, test.Services);
        return LoadAsync(fixtures, panel);
    }

    private static async Task<int> LoadAsync(DefaultFixtures fixtures, WorkItemPanel panel)
    {
        await panel.WhenLoadedAsync();

        // The list's own requests come first; the pane's start with its texts (the first 7.2-preview read).
        var requests = fixtures.Requests.ToList();
        return requests.FindIndex(r => r == Details);
    }

    private static void Select(WorkItemPanel panel, int id) =>
        panel.Detail.Selection.SelectRow(panel.VisibleRows().Single(r => r.Id == id));

    private sealed class RecordingOpener : IItemOpener
    {
        public List<ItemRef> Opened { get; } = [];

        public IItemTab? OpenBeside(ItemRef item)
        {
            Opened.Add(item);
            return null;
        }
    }
}
