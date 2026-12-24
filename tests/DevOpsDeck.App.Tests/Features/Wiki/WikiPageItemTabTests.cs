using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Wiki;

/// <summary>
/// A wiki page beside the selection and in the main area over the default fixtures: what it reads, where its links go, and
/// the ways to it: a link in a text, a pasted address, the Wiki page's own row.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public sealed class WikiPageItemTabTests
{
    private const string Own = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/Sample-Project.wiki";
    private const string Host = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/";
    private const string AlertLink = Own + "?pagePath=/How%20we%20work/On%20call/When%20an%20alert%20comes";

    [Test]
    public async Task A_page_by_its_path_takes_2_wiki_requests_then_none_and_2_on_refresh()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        var tab = await OpenAsync(shell, AlertLink);

        await Assert.That(tab.ErrorText).IsNull();
        await Assert.That(tab.Title).IsEqualTo("When an alert comes");
        await Assert.That(((WikiPageViewModel)tab.Content!).Markdown).IsNotNull();
        await Assert.That(Wiki(fixtures)).IsEqualTo(2);

        // Shown again within five minutes: as it is.
        shell.SidePane.Close(shell.SidePane.Tabs.Single());
        var again = await OpenAsync(shell, AlertLink);
        await Assert.That(again).IsNotSameReferenceAs(tab);
        await Assert.That(again.Title).IsEqualTo("When an alert comes");
        await Assert.That(Wiki(fixtures)).IsEqualTo(2);

        shell.NavigateTo("sprints");
        shell.Refresh();
        await SettledAsync(shell, test);
        await Assert.That(Wiki(fixtures)).IsEqualTo(4).Because("the list of wikis is read again too");
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_page_by_its_number_is_asked_for_its_path_first()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        var tab = await OpenAsync(shell, Own + "/41/Any-name");

        await Assert.That(tab.ErrorText).IsNull();
        await Assert.That(tab.Title).IsEqualTo("Welcome");
        await Assert.That(tab.Name).IsEqualTo("Welcome");
        await Assert.That(Wiki(fixtures)).IsEqualTo(3);
    }

    [Test]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/Nowhere?pagePath=/Home", "no wiki Nowhere")]
    [Arguments(Own + "?pagePath=/Gone", "")]
    public async Task A_page_or_wiki_that_is_not_there_is_said(string address, string words)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        var tab = await OpenAsync(shell, address);

        await Assert.That(tab.ErrorText).IsNotNull();
        await Assert.That(tab.ErrorText!).Contains(words);
    }

    [Test]
    public async Task A_wiki_made_since_the_list_was_read_is_looked_for_once_more()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        var isMade = false;
        fixtures.Capture.MapBody = (uri, body) => isMade || !uri.Contains("/_apis/wiki/wikis?", StringComparison.Ordinal) ? body : body.Replace("Orders handbook", "Another", StringComparison.Ordinal);
        await OpenAsync(shell, AlertLink);
        isMade = true;
        var before = Wiki(fixtures);

        var tab = await OpenAsync(shell, Host + "Orders%20handbook?pagePath=/Start%20here");

        await Assert.That(tab.ErrorText).IsNull();
        await Assert.That(tab.Title).IsEqualTo("Start here");
        await Assert.That(Wiki(fixtures)).IsEqualTo(before + 2);
    }

    [Test]
    public async Task One_page_is_one_item_however_its_link_is_written()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        // Nothing is known yet: two links, two tabs, until they are read.
        var one = shell.OpenBeside(WorkItemTextLinks.ItemOf(fixtures.Connection, new Uri(AlertLink))!.Value)!;
        var two = shell.OpenBeside(WorkItemTextLinks.ItemOf(fixtures.Connection, new Uri(Own + "/45/Any-name"))!.Value)!;
        await Assert.That(shell.SidePane.Tabs.Count).IsEqualTo(2);
        await Task.WhenAll(one.Loaded, two.Loaded);

        await Assert.That(shell.SidePane.Tabs.Single().Tab).IsSameReferenceAs(two).Because("the one shown stays");
        foreach (var link in new[] { AlertLink, Own + "/45/Other-name", Own + "?wikiVersion=GBwikiMain&pagePath=/how%20we%20work/on%20call/when%20an%20alert%20comes" })
        {
            await Assert.That(await OpenAsync(shell, link)).IsSameReferenceAs(two).Because(link);
        }

        // And it is the Wiki page's own row.
        using var page = new WikiViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        page.StartAction(WikiViewModel.OpenPageAction + "How we work/On call/When an alert comes");
        await page.WhenLoadedAsync();
        await Assert.That(page.Lists(two.Ref)).IsTrue();
    }

    [Test]
    public async Task In_the_main_area_the_page_learns_that_the_wiki_page_lists_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        shell.NavigateTo("wiki");
        await SettledAsync(shell, test);
        var tab = shell.OpenBeside(fixtures.Connection.Item(WikiLink.ItemKind, "Sample-Project.wiki//%2FBilling"))!;
        shell.SidePane.Main.Move(shell.SidePane.Tabs.Single());
        await tab.Loaded;

        await Assert.That(shell.SidePane.Main.ShowInText).IsEqualTo("Show in Wiki");
    }

    [Test]
    public async Task A_page_read_some_minutes_ago_shows_its_text_when_nothing_answers()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        await OpenAsync(shell, AlertLink);
        shell.SidePane.Close(shell.SidePane.Tabs.Single());
        test.Time.Advance(WikiPages.MaxAge);
        fixtures.Capture.NoAnswer = (_, _) => true;

        var tab = await OpenAsync(shell, AlertLink);

        var page = (WikiPageViewModel)tab.Content!;
        await Assert.That(tab.ErrorText).IsNull();
        await Assert.That(page.Markdown).IsNotNull();
        await Assert.That(page.PageLoad.Error).IsNotNull();
    }

    [Test]
    public async Task A_link_to_a_heading_scrolls_there_once_the_page_is_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        var opened = shell.OpenBeside(fixtures.Connection.Item(WorkItemsFeature.ItemKind, "4101"));
        await opened!.Loaded;
        var link = new Uri(AlertLink + "#restart-one-app");

        await WorkItemTextLinks.OpenAsync(fixtures.Connection, shell, link, () => Task.CompletedTask);

        var tab = (WikiPageItemTab)shell.SidePane.ActiveTab!;
        await tab.Loaded;
        await tab.Detail.WhenReadAsync();
        await Assert.That(tab.Detail.Headings.Count).IsGreaterThan(1);
        await Assert.That(tab.Detail.TakeWaitingHeading()).IsEqualTo(2);
        await Assert.That(tab.Detail.TakeWaitingHeading()).IsNull();
        int? scrolled = null;
        tab.Detail.GoToHeading += (_, index) => scrolled = index;
        tab.StartAction("go-to:restart-one-app");
        await Assert.That(scrolled).IsEqualTo(2);
        await Assert.That(test.Launcher.Opened).IsEmpty();
    }

    [Test]
    public async Task Of_a_pull_requests_text_a_wiki_page_opens_beside_and_the_rest_in_the_browser()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = Shell(test);
        var beside = (PullRequestItemTab)shell.OpenBeside(fixtures.Connection.Item(PullRequestsFeature.ItemKind, "4760"))!;
        await beside.Loaded;

        await beside.Detail.OpenLinkAsync(new Uri("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4101"));
        await Assert.That(shell.SidePane.Tabs.Count).IsEqualTo(1);
        await Assert.That(test.Launcher.Opened.Count).IsEqualTo(1);

        await beside.Detail.OpenLinkAsync(new Uri(AlertLink));
        await Assert.That(shell.SidePane.ActiveTab).IsTypeOf<WikiPageItemTab>();
        await Assert.That(test.Launcher.Opened.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_page_links_to_another_beside()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        var tab = (WikiPageItemTab)await OpenAsync(shell, AlertLink);

        await tab.Detail.OpenLinkCommand.ExecuteAsync(new Uri(Own + "?pagePath=/Welcome"));
        await shell.SidePane.ActiveTab!.Loaded;

        await Assert.That(shell.SidePane.Tabs.Count).IsEqualTo(2);
        await Assert.That(shell.SidePane.ActiveTab!.Title).IsEqualTo("Welcome");
    }

    [Test]
    public async Task The_wiki_page_offers_itself_for_a_page_in_its_tree()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = new WikiViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        var last = page.Board.Rows[^1];

        await Assert.That(page.Lists(last.Ref)).IsTrue();
        await Assert.That(page.SelectItem(last.Ref)).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.SubjectName).IsEqualTo(last.Page.Title);
        await Assert.That(page.SelectItem(fixtures.Connection.Item(WikiLink.ItemKind, "x//%2FGone"))).IsFalse();
    }

    [Test]
    [Arguments("Handbook", "/A/B c", null, "release/2.8")]
    [Arguments("Name, with @ and /", "/50%/a@b,c", null, null)]
    [Arguments("Handbook", null, 41, null)]
    public async Task An_items_id_is_read_back(string wiki, string? path, int? number, string? branch)
    {
        var link = new WikiLink(wiki, path, number, branch, null);

        await Assert.That(WikiLink.OfItemId(link.ItemId)).IsEqualTo(link);
        await Assert.That(link.ItemId).DoesNotContain("@");
        await Assert.That(link.ItemId).DoesNotContain(",");
    }

    [Test]
    [Arguments("")]
    [Arguments("12")]
    [Arguments("a/b")]
    [Arguments("a//")]
    [Arguments("a//name")]
    [Arguments("a//b/c")]
    public async Task Any_other_text_is_no_page(string id) => await Assert.That(WikiLink.OfItemId(id)).IsNull();

    // Both projects have a page 42: the link's own project decides, and nothing of it is asked of the first.
    [Test]
    public async Task A_page_of_a_second_project_is_read_there()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var shell = Shell(test);
        var link = new Uri("https://dev.azure.com/fabrikam-sample/Billing%20Engine/_wiki/wikis/Billing-Engine.wiki/42/Rounding");

        await Assert.That(WorkItemTextLinks.ItemOf(test.Services.Connection.Primary!, link)!.Value.Project).IsEqualTo(two.Second.ProjectId);
        var tab = await OpenAsync(shell, link.AbsoluteUri);

        await Assert.That(tab.ErrorText).IsNull();
        await Assert.That(tab.Title).IsEqualTo("Rounding");
        await Assert.That(tab.Connection!.ProjectId).IsEqualTo(two.Second.ProjectId);
        await Assert.That(tab.Ref.Project).IsEqualTo(two.Second.ProjectId);
        await Assert.That(Wiki(two.Fixtures)).IsEqualTo(0);
    }

    private static MainWindowViewModel Shell(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        return new MainWindowViewModel(builder.Registry, test.Services);
    }

    private static async Task<IItemTab> OpenAsync(MainWindowViewModel shell, string address)
    {
        var tab = shell.OpenBeside(WorkItemTextLinks.ItemOf(shell.Services.Connection.Primary!, new Uri(address))!.Value)!;
        await tab.Loaded;
        if (tab.Content is WikiPageViewModel page)
        {
            await page.WhenReadAsync();
        }

        return tab;
    }

    private static async Task SettledAsync(MainWindowViewModel shell, TestServices test)
    {
        await test.Services.Sync.WhenSettledAsync();
        await shell.WhenIdleAsync();
    }

    private static int Wiki(DefaultFixtures fixtures) => fixtures.Requests.Count(r => r.Contains("/_apis/wiki/", StringComparison.Ordinal));
}
