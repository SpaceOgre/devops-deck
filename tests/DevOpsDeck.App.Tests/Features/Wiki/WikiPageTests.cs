using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Wiki;

/// <summary>
/// The Wiki page over the default fixtures: the tree in the wiki's own order, a level read when it is opened, the page
/// read when it is selected, finding, links to other pages, another wiki, and what each step asks for.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public sealed class WikiPageTests
{
    private const string Alert = "/How we work/On call/When an alert comes";

    [Test]
    public async Task The_first_page_is_read_with_the_wikis_and_the_first_level()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);

        await Assert.That(Tree(page)).IsEqualTo("Welcome|>How we work|>Orders|>Search|>Billing|>Release notes|New here?|>Diagrams");
        await Assert.That(page.SubjectName).IsEqualTo("Welcome");
        await Assert.That(page.Board.Detail.Markdown).IsNotNull();
        await Assert.That(page.Board.EmptyText).IsNull();
        await Assert.That(page.Board.HasChoice).IsTrue();
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/_apis/wiki/", StringComparison.Ordinal))).IsEqualTo(3);
    }

    [Test]
    public async Task Right_opens_a_level_then_goes_in_and_Left_comes_back()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        page.MoveSelection(1);
        await page.WhenLoadedAsync();
        var before = fixtures.Requests.Count;

        await Assert.That(page.FoldSelection(1)).IsTrue();
        await page.WhenLoadedAsync();

        // The page brought the level below it, so opening it asks for nothing.
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
        await Assert.That(Tree(page)).IsEqualTo("Welcome|vHow we work|-Code review|->On call|->Releasing|>Orders|>Search|>Billing|>Release notes|New here?|>Diagrams");
        await Assert.That(page.FoldSelection(1)).IsTrue();
        await Assert.That(page.SubjectName).IsEqualTo("Code review");
        await Assert.That(page.FoldSelection(1)).IsFalse();
        await Assert.That(page.FoldSelection(-1)).IsTrue();
        await Assert.That(page.SubjectName).IsEqualTo("How we work");
        await Assert.That(page.FoldSelection(-1)).IsTrue();
        await Assert.That(Tree(page)).DoesNotContain("Code review");
        await Assert.That(page.FoldSelection(-1)).IsFalse();
    }

    [Test]
    public async Task Another_rows_chevron_reads_its_level_and_leaves_the_page_being_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        var before = fixtures.Requests.Count;

        page.Board.Rows.Single(r => r.Page.Title == "Billing").Toggle();
        await page.WhenLoadedAsync();

        await Assert.That(Tree(page)).EndsWith("vBilling|-Reminders|-How invoice numbers are made|>Release notes|New here?|>Diagrams");
        await Assert.That(page.SubjectName).IsEqualTo("Welcome");
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before + 1);
    }

    [Test]
    public async Task Closing_a_page_above_the_one_being_read_selects_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        page.StartAction(WikiViewModel.OpenPageAction + Alert);
        await page.WhenLoadedAsync();

        page.Board.Rows.Single(r => r.Page.Title == "How we work").Toggle();

        await Assert.That(page.SubjectName).IsEqualTo("How we work");
        await Assert.That(Tree(page)).IsEqualTo("Welcome|>How we work|>Orders|>Search|>Billing|>Release notes|New here?|>Diagrams");
    }

    [Test]
    public async Task A_page_shows_who_changed_it_its_headings_and_what_it_names()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);

        await Assert.That(page.StartAction(WikiViewModel.OpenPageAction + Alert)).IsTrue();
        await page.WhenLoadedAsync();

        var detail = page.Board.Detail;
        await Assert.That(detail.Title).IsEqualTo("When an alert comes");
        await Assert.That(detail.Where).IsEqualTo("How we work / On call");
        await Assert.That(detail.ChangedText).IsEqualTo("Noor Sample changed it 3d ago");
        await Assert.That(string.Join('|', detail.Headings.Select(h => h.Text))).IsEqualTo("First five minutes|How serious is it?|Restart one app");
        await Assert.That(((WorkItemMentions)detail.Mentions).WorkItem(4113)).IsNotNull();
        await Assert.That(detail.PageLoad.Error).IsNull();
    }

    [Test]
    public async Task A_page_read_a_moment_ago_is_not_read_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        page.MoveSelection(1);
        await page.WhenLoadedAsync();
        var before = Wiki(fixtures);

        page.MoveSelection(-1);
        await page.WhenLoadedAsync();
        await Assert.That(Wiki(fixtures)).IsEqualTo(before);

        test.Time.Advance(WikiPages.MaxAge);
        page.MoveSelection(1);
        await page.WhenLoadedAsync();
        await Assert.That(Wiki(fixtures)).IsEqualTo(before + 1);
    }

    [Test]
    public async Task Finding_keeps_the_page_being_read_and_shows_the_picked_one_in_the_tree()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);

        page.Board.FindText = "call";
        await page.WhenLoadedAsync();

        await Assert.That(string.Join('|', page.Board.Rows.Select(r => $"{r.Page.Title} ({r.Where})")))
            .IsEqualTo("On call (How we work)|Who to call (How we work / On call)|When an alert comes (How we work / On call)|After an incident (How we work / On call)");
        await Assert.That(page.SubjectName).IsEqualTo("Welcome");
        await Assert.That(page.Board.Detail.Title).IsEqualTo("Welcome");

        page.Board.Selection.SelectRow(page.Board.Rows[1]);
        page.Board.FindText = string.Empty;
        await page.WhenLoadedAsync();

        await Assert.That(page.SubjectName).IsEqualTo("Who to call");
        await Assert.That(Tree(page)).Contains("--Who to call");

        page.Board.FindText = "no such page";
        await page.WhenLoadedAsync();
        await Assert.That(page.Board.EmptyText).IsEqualTo("No page has \"no such page\" in its title or in one above it.");
    }

    [Test]
    public async Task A_link_to_a_page_opens_it_here_and_others_open_in_the_browser()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        var detail = page.Board.Detail;
        var went = new List<int>();
        detail.GoToHeading += (_, index) => went.Add(index);

        await detail.OpenLinkCommand.ExecuteAsync(WikiAddress.Page(fixtures.Connection, "Sample-Project.wiki", Alert, null, "how-serious-is-it"));
        await page.WhenLoadedAsync();
        await Assert.That(page.SubjectName).IsEqualTo("When an alert comes");
        await Assert.That(went).IsEquivalentTo([1]);

        // By its number.
        await detail.OpenLinkCommand.ExecuteAsync(new Uri($"{fixtures.Connection.ProjectUrl}_wiki/wikis/Sample-Project.wiki/41/Welcome"));
        await page.WhenLoadedAsync();
        await Assert.That(page.SubjectName).IsEqualTo("Welcome");
        await Assert.That(test.Launcher.Opened).IsEmpty();

        // The page itself (a box's link), and the web.
        var self = detail.Shown!.WebAddress(fixtures.Connection);
        await detail.OpenLinkCommand.ExecuteAsync(self);
        await detail.OpenLinkCommand.ExecuteAsync(new Uri("https://example.com/status"));
        await Assert.That(string.Join('|', test.Launcher.Opened.Select(u => u.AbsoluteUri))).IsEqualTo($"{self.AbsoluteUri}|https://example.com/status");
    }

    [Test]
    public async Task A_link_to_a_page_that_is_gone_says_so_and_changes_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);

        page.StartAction(WikiViewModel.OpenPageAction + "/How we work/Gone");
        await page.WhenLoadedAsync();

        await Assert.That(page.Panes.Notice).IsEqualTo("There is no page /How we work/Gone in Sample-Project.wiki.");
        await Assert.That(page.SubjectName).IsEqualTo("Welcome");
    }

    [Test]
    public async Task The_chosen_wiki_is_remembered_for_the_project()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using (var page = await OpenAsync(fixtures, test))
        {
            await Assert.That(test.Services.Settings.Current.Wiki).IsNull();
            await Assert.That(page.StartAction(WikiViewModel.WikiAction + "Orders handbook · main")).IsTrue();
            await page.WhenLoadedAsync();
            await Assert.That(page.Board.Rows.Count).IsGreaterThan(0);
        }

        using var again = await OpenAsync(fixtures, test);
        await Assert.That(again.Board.Place!.Name).IsEqualTo("Orders handbook · main");

        again.StartAction(WikiViewModel.WikiAction + "Team notes");
        await again.WhenLoadedAsync();
        await Assert.That(again.Board.EmptyText).IsEqualTo("This wiki has no pages.");
        await Assert.That(again.Board.Detail.HasPage).IsFalse();
        await Assert.That(again.SubjectContent).IsNull();
    }

    [Test]
    public async Task Refresh_reads_the_open_levels_and_the_page_again_and_keeps_the_place()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        page.StartAction(WikiViewModel.OpenPageAction + Alert);
        await page.WhenLoadedAsync();
        var tree = Tree(page);
        var before = Wiki(fixtures);

        // As the shell's F5 does: the page, then its pane.
        var pressed = SelectionLoad.Mark();
        page.Refresh();
        await Assert.That(page.Board.Detail.RefreshInPane(pressed)).IsFalse();
        await test.Services.Sync.WhenSettledAsync();
        await page.WhenLoadedAsync();

        // The wikis, the first level, two open levels, and the page.
        await Assert.That(Wiki(fixtures)).IsEqualTo(before + 5);
        await Assert.That(Tree(page)).IsEqualTo(tree);
        await Assert.That(page.SubjectName).IsEqualTo("When an alert comes");
    }

    [Test]
    public async Task Nothing_is_read_before_the_page_is_shown_or_after_it_is_hidden()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = new WikiViewModel(fixtures.Connection, test.Services);
        await Assert.That(fixtures.Requests).IsEmpty();

        page.OnShown();
        await page.WhenLoadedAsync();
        page.OnHidden();
        var before = fixtures.Requests.Count;
        test.Time.Advance(TimeSpan.FromDays(1));

        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task Copying_and_the_browser_name_the_page()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);

        await Assert.That(page.StartAction("copy-link")).IsTrue();
        await Assert.That(page.StartAction("open")).IsTrue();
        await Wait.UntilAsync(() => test.Launcher.Opened.Count == 1, "the browser to open");

        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).IsEqualTo($"{fixtures.Connection.ProjectUrl}_wiki/wikis/Sample-Project.wiki?pagePath=%2FWelcome");
        await Assert.That(page.Subject!.Ref.Kind).IsEqualTo("wikipage");
    }

    private static int Wiki(DefaultFixtures fixtures) => fixtures.Requests.Count(r => r.Contains("/_apis/wiki/", StringComparison.Ordinal));

    // The rows as drawn: - for each step in, > closed, v open.
    private static string Tree(WikiViewModel page) =>
        string.Join('|', page.Board.Rows.Select(r => new string('-', r.Depth) + (r.CanToggle ? r.IsOpen ? "v" : ">" : string.Empty) + r.Page.Title));

    [Test]
    public async Task The_width_and_On_this_page_are_one_choice_for_every_open_page_and_offered_only_with_the_room()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        using var other = await OpenAsync(fixtures, test);
        page.StartAction(WikiViewModel.OpenPageAction + Alert);
        await page.WhenLoadedAsync();
        var detail = page.Board.Detail;

        // No pane has said what room it has: nothing is offered, and W and T do nothing.
        await Assert.That(detail.LayoutActions.Count()).IsEqualTo(0);
        await Assert.That(detail.StartAction(WikiActions.WidthName)).IsFalse();
        await Assert.That(detail.StartAction(WikiActions.OutlineName)).IsFalse();

        detail.IsWiderThanReadable = true;
        detail.HasOutlineRoom = true;
        other.Board.Detail.HasOutlineRoom = true;
        await Assert.That(Words(detail)).IsEqualTo("Full width W|Hide “On this page” T");
        await Assert.That(page.StartAction(WikiActions.WidthName)).IsTrue();
        await Assert.That(page.StartAction(WikiActions.OutlineName)).IsTrue();

        await Assert.That(Words(detail)).IsEqualTo("Readable width W|Show “On this page” T");
        await Assert.That(detail.ShowsOutline).IsFalse();
        await Assert.That(other.Board.Detail.IsFullWidth).IsTrue();
        await Assert.That(other.Board.Detail.IsOutlineHidden).IsTrue();
        await Assert.That(test.Services.Settings.Current.WikiOptions is { FullWidth: true, HideOutline: true }).IsTrue();

        // Full width chosen stays offered in a narrow pane: the way back.
        detail.IsWiderThanReadable = false;
        detail.HasOutlineRoom = false;
        await Assert.That(Words(detail)).IsEqualTo("Readable width W");
        await Assert.That(detail.StartAction(WikiActions.WidthName)).IsTrue();
        await Assert.That(Words(detail)).IsEqualTo(string.Empty);
        await Assert.That(other.Board.Detail.IsFullWidth).IsFalse();
    }

    [Test]
    public async Task An_older_settings_file_reads_as_before_and_the_layout_outlives_a_project()
    {
        var older = System.Text.Json.JsonSerializer.Deserialize("{\"wiki\":{\"chosen\":[{\"project\":\"a|1\",\"wiki\":\"own\"}]}}", SettingsJsonContext.Default.AppSettings)!;
        await Assert.That(older.WikiOptions is { FullWidth: false, HideOutline: false }).IsTrue();

        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Settings.Update(s => s with { Wiki = older.WikiOptions with { FullWidth = true, HideOutline = true } });
        var read = new SettingsStore(test.Services.Paths.SettingsFile).Current.WikiOptions;
        await Assert.That(read is { FullWidth: true, HideOutline: true }).IsTrue();
        await Assert.That(read.Without("a") is { FullWidth: true, HideOutline: true, Chosen: null }).IsTrue();
    }

    private static string Words(WikiPageViewModel page) => string.Join('|', page.LayoutActions.Select(a => $"{a.Label} {a.Shortcut}"));

    private static async Task<WikiViewModel> OpenAsync(DefaultFixtures fixtures, TestServices test)
    {
        var page = new WikiViewModel(fixtures.Connection, test.Services, new PaneFocus());
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }
}
