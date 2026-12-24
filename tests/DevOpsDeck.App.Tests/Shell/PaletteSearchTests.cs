using DevOpsDeck.App.Features.Search;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// The palette's search of Azure DevOps (<see cref="PaletteSearch"/>) on the default fixtures: the one row it adds, that
/// typing sends nothing and Enter sends exactly three searches, the groups and their lines, what Enter and Shift+Enter
/// open, and that leaving or searching again drops the reads before.
/// </summary>
// One thread, as the app's UI thread: the three searches answer in turn, never at once.
[TestExecutor<DedicatedThreadExecutor>]
public class PaletteSearchTests
{
    private const string Web = "https://dev.azure.com/fabrikam-sample/Sample%20Project/";

    [Test]
    public async Task Plain_text_has_one_search_row_last_and_typing_sends_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var palette = Shell(test).Palette;

        foreach (var text in (string[])["s", "se", "set", "sett"])
        {
            palette.Filter = text;
            test.Time.Advance(PaletteItems.Debounce * 2);
        }

        var entries = palette.Rows.OfType<PaletteEntry>().ToList();
        await Assert.That(entries.Count(e => e.Command.SearchFor is not null)).IsEqualTo(1);
        await Assert.That(entries[^1].Label).IsEqualTo("Search Azure DevOps for \"sett\"");
        await Assert.That(entries[^1].IconKey).IsEqualTo("Icon.Search");
        await Assert.That(palette.Current).IsNotSameReferenceAs(entries[^1]);
        await Assert.That(fixtures.Requests).IsEmpty();
    }

    [Test]
    public async Task With_nothing_else_matching_the_search_row_is_first_and_selected()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var palette = Shell(test).Palette;

        palette.Filter = "invoice";

        await Assert.That(palette.Selected!.SearchFor).IsEqualTo("invoice");
        await Assert.That(palette.Rows.Count).IsEqualTo(2);
    }

    [Test]
    [Arguments("")]
    [Arguments("#4150")]
    [Arguments("4150")]
    [Arguments("run 9132")]
    [Arguments("https://example.com/page")]
    [Arguments("dev.azure.com/other-org/x")]
    public async Task No_search_row_for_nothing_an_id_or_a_link(string text)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var palette = Shell(test).Palette;

        palette.Filter = text;

        await Assert.That(palette.Rows.OfType<PaletteEntry>().Any(e => e.Command.SearchFor is not null)).IsFalse();
    }

    [Test]
    public async Task Without_a_connection_there_is_no_search_row()
    {
        using var test = new TestServices();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.OpenPalette();

        shell.Palette.Filter = "invoice";

        await Assert.That(shell.Palette.Rows.OfType<PaletteEntry>().Any(e => e.Command.SearchFor is not null)).IsFalse();
        await Assert.That(shell.Palette.EnterSearch("invoice")).IsFalse();
    }

    [Test]
    public async Task Enter_sends_three_searches_and_lists_three_groups()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var palette = Shell(test).Palette;
        palette.Filter = "invoice";

        palette.RunSelected();
        await palette.ResultsLoaded;

        await Assert.That(palette.Level!.IsSearch).IsTrue();
        await Assert.That(palette.Filter).IsEqualTo("invoice");
        await Assert.That(fixtures.Requests.Where(r => !r.Contains("connectionData", StringComparison.Ordinal))).IsEquivalentTo(
        [
            "POST almsearch.dev.azure.com/Sample Project/_apis/search/workitemsearchresults?api-version=7.1",
            "POST almsearch.dev.azure.com/Sample Project/_apis/search/codesearchresults?api-version=7.1",
            "POST almsearch.dev.azure.com/Sample Project/_apis/search/wikisearchresults?api-version=7.1",
        ]);
        await Assert.That(palette.Rows.OfType<PaletteHeading>().Select(h => h.Text)).IsEquivalentTo(
            ["Work items", "Code", "Wiki pages"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        var items = Entries(palette, "Work items");
        await Assert.That(items[0].Label).IsEqualTo("#4101 Export invoices as CSV");
        await Assert.That(items[0].Detail).IsEqualTo("Ready to verify");
        await Assert.That(items[0].IconKey).IsNotEqualTo("Icon.WorkItem");
        // 14 matches, 5 shown.
        await Assert.That(items[^1].Label).IsEqualTo("All work items in the browser");
        await Assert.That(Entries(palette, "Code")[0].Label).IsEqualTo("InvoiceExporter.cs");
        // A code hit is a file: it shows its kind's icon (FileType), as the file tree does.
        await Assert.That(Entries(palette, "Code")[0].Command.FileKind).IsEqualTo(FileKind.CSharp);
        await Assert.That(Entries(palette, "Wiki pages")[0].Command.FileKind).IsNull();
        await Assert.That(Entries(palette, "Code")[0].Detail).IsEqualTo("orders-api · /src/Orders.Api/Export/InvoiceExporter.cs");
        await Assert.That(Entries(palette, "Code").Count).IsEqualTo(3);
        await Assert.That(Entries(palette, "Wiki pages")[1].Label).IsEqualTo("Invoice export - first release");
        await Assert.That(Entries(palette, "Wiki pages")[1].Detail).IsEqualTo("Sample-Project.wiki");
        await Assert.That(palette.Selected!.Title).IsEqualTo(items[0].Command.Title);
    }

    [Test]
    public async Task A_work_item_opens_beside_leaving_a_full_page_diff_and_the_browser_with_shift()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        shell.Start("pullrequests");
        var ended = false;
        shell.Panes.SetExpanded(() => ended = true);

        await Search(shell, "invoice");
        shell.Palette.RunSelected(inBrowser: true);
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).IsEqualTo(Web + "_workitems/edit/4101");
        await Assert.That(shell.SidePane.Tabs).IsEmpty();
        await Assert.That(shell.Palette.IsOpen).IsFalse();

        shell.OpenPalette();
        await Search(shell, "invoice");
        shell.Palette.RunSelected();
        await Assert.That(shell.SidePane.ActiveTab!.Ref.ToString()).IsEqualTo("workitem:4101");
        await Assert.That(ended).IsTrue();
        await Assert.That(test.Launcher.Opened.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Code_and_all_results_open_in_the_browser_on_the_organisations_host()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        foreach (var (group, row) in new[] { ("Code", 0), ("Work items", 5) })
        {
            shell.OpenPalette();
            await Search(shell, "invoice");
            shell.Palette.Run(Entries(shell.Palette, group)[row].Command);
        }

        await Assert.That(test.Launcher.Opened.Select(u => u.AbsoluteUri)).IsEquivalentTo(
        [
            Web + "_git/orders-api?path=%2Fsrc%2FOrders.Api%2FExport%2FInvoiceExporter.cs&version=GBmain",
            Web + "_search?text=invoice&type=workitem",
        ], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(shell.SidePane.Tabs).IsEmpty();
    }

    [Test]
    public async Task A_wiki_page_opens_beside_and_with_Shift_in_the_browser()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        shell.OpenPalette();
        await Search(shell, "invoice");
        var hit = Entries(shell.Palette, "Wiki pages")[0].Command;

        shell.Palette.Run(hit);
        await shell.SidePane.ActiveTab!.Loaded;

        await Assert.That(shell.SidePane.ActiveTab!.Title).IsEqualTo("How invoice numbers are made");
        await Assert.That(shell.SidePane.ActiveTab!.ErrorText).IsNull();
        await Assert.That(test.Launcher.Opened).IsEmpty();

        hit.RunInBrowser!();
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri)
            .IsEqualTo(Web + "_wiki/wikis/Sample-Project.wiki?pagePath=%2FBilling%2FHow%20invoice%20numbers%20are%20made&wikiVersion=GBwikiMain");
    }

    [Test]
    public async Task A_refused_group_says_the_scope_it_needs_and_the_others_answer()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        await Search(shell, "retry");

        await Assert.That(shell.Palette.Rows.OfType<PaletteNote>().Select(n => n.Text))
            .IsEquivalentTo(["No access: the token needs the Code (Read) scope, or it has expired."]);
        await Assert.That(Entries(shell.Palette, "Code")).IsEmpty();
        await Assert.That(Entries(shell.Palette, "Work items")).IsNotEmpty();
        await Assert.That(Entries(shell.Palette, "Wiki pages")).IsNotEmpty();
    }

    [Test]
    public async Task Nothing_found_says_so_in_each_group_and_selects_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        await Search(shell, "zebra");

        await Assert.That(shell.Palette.Rows.OfType<PaletteNote>().Select(n => n.Text)).IsEquivalentTo(["No results", "No results", "No results"]);
        await Assert.That(shell.Palette.Current).IsNull();
        shell.Palette.MoveSelection(1);
        shell.Palette.RunSelected();
        await Assert.That(shell.Palette.IsOpen).IsTrue();
    }

    [Test]
    [Arguments(404, "Code search is not available in this organisation: it may need the Code Search extension.")]
    [Arguments(401, "No access: the token needs the Code (Read) scope, or it has expired.")]
    public async Task Code_search_refusals_are_said_plainly(int status, string expected)
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Status = (_, uri) => uri.Contains("codesearchresults", StringComparison.Ordinal) ? (System.Net.HttpStatusCode)status : null;
        using var test = fixtures.Services();
        var shell = Shell(test);

        await Search(shell, "invoice");

        await Assert.That(shell.Palette.Rows.OfType<PaletteNote>().Select(n => n.Text)).IsEquivalentTo([expected]);
    }

    [Test]
    public async Task Changing_the_text_sends_nothing_and_offers_the_new_search()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        await Search(shell, "invoice");
        var sent = fixtures.Requests.Count;

        shell.Palette.Filter = "retry";
        test.Time.Advance(PaletteItems.Debounce * 2);
        shell.Palette.Filter = "4150";
        test.Time.Advance(PaletteItems.Debounce * 2);

        await Assert.That(fixtures.Requests.Count).IsEqualTo(sent);
        await Assert.That(shell.Palette.Results).IsEmpty();
        await Assert.That(shell.Palette.Selected!.SearchFor).IsEqualTo("4150");
        await Assert.That(shell.Palette.Rows.OfType<PaletteEntry>().Count()).IsEqualTo(1);

        // Back to the text searched: its results again, with no request.
        shell.Palette.Filter = "invoice";
        await Assert.That(Entries(shell.Palette, "Code").Count).IsEqualTo(3);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(sent);
    }

    [Test]
    public async Task Escape_goes_back_with_the_text_and_stops_the_reads()
    {
        using var fixtures = new DefaultFixtures();
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/_apis/search/", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        using var test = fixtures.Services();
        var shell = Shell(test);
        shell.Palette.Filter = "invoice";
        shell.Palette.RunSelected();
        var loaded = shell.Palette.ResultsLoaded;
        await Assert.That(shell.Palette.Rows.OfType<PaletteNote>().Select(n => n.Text)).IsEquivalentTo(["Searching…", "Searching…", "Searching…"]);

        shell.Palette.Back();
        release.SetResult();
        await loaded;

        await Assert.That(shell.Palette.IsOpen).IsTrue();
        await Assert.That(shell.Palette.Level).IsNull();
        await Assert.That(shell.Palette.Filter).IsEqualTo("invoice");
        await Assert.That(shell.Palette.Selected!.SearchFor).IsEqualTo("invoice");
        await Assert.That(shell.Palette.Rows.OfType<PaletteNote>()).IsEmpty();
        shell.Palette.Back();
        await Assert.That(shell.Palette.IsOpen).IsFalse();
    }

    [Test]
    public async Task A_new_search_drops_the_answers_of_the_one_before()
    {
        using var fixtures = new DefaultFixtures();
        var first = new TaskCompletionSource();
        var hold = true;
        fixtures.Capture.Hold = uri => hold && uri.Contains("/_apis/search/", StringComparison.Ordinal) ? first.Task : Task.CompletedTask;
        using var test = fixtures.Services();
        var shell = Shell(test);
        shell.Palette.EnterSearch("invoice");
        var stale = shell.Palette.ResultsLoaded;

        hold = false;
        shell.Palette.Filter = "zebra";
        shell.Palette.RunSelected();
        await shell.Palette.ResultsLoaded;
        first.SetResult();
        await stale;

        await Assert.That(shell.Palette.Rows.OfType<PaletteNote>().Select(n => n.Text)).IsEquivalentTo(["No results", "No results", "No results"]);
        await Assert.That(shell.Palette.Rows.OfType<PaletteEntry>()).IsEmpty();
    }

    [Test]
    public async Task A_row_chosen_stays_chosen_while_the_other_groups_answer()
    {
        using var fixtures = new DefaultFixtures();
        var workItems = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("workitemsearchresults", StringComparison.Ordinal) ? workItems.Task : Task.CompletedTask;
        using var test = fixtures.Services();
        var shell = Shell(test);
        shell.Palette.EnterSearch("invoice");
        await Wait.UntilAsync(() => shell.Palette.Rows.OfType<PaletteNote>().Count() <= 1);

        shell.Palette.MoveSelection(1);
        var chosen = shell.Palette.Selected;
        workItems.SetResult();
        await shell.Palette.ResultsLoaded;

        await Assert.That(shell.Palette.Selected).IsSameReferenceAs(chosen);
    }

    [Test]
    public async Task A_very_long_text_is_searched_in_part_as_one_line_and_the_row_says_so()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        var pasted = "invoice " + new string('<', 70_000);

        shell.Palette.Filter = pasted;
        var row = shell.Palette.Selected!;
        await Assert.That(row.Detail).IsEqualTo("only its first 300 characters");
        await Assert.That(row.Title.Length).IsLessThan(120);
        shell.Palette.RunSelected();
        await shell.Palette.ResultsLoaded;

        await Assert.That(shell.Palette.Level!.IsSearch).IsTrue();
        await Assert.That(shell.Palette.Rows.OfType<PaletteNote>().First().Text).IsEqualTo("Only the first 300 characters were searched.");
        await Assert.That(fixtures.Capture.Bodies.Count(b => b.Body.Contains("searchText", StringComparison.Ordinal) && b.Body.Length < 3_000)).IsEqualTo(3);
        await Assert.That(PaletteSearch.Searched("one\r\ntwo\nthree ")).IsEqualTo("one two three");
        await Assert.That(PaletteSearch.Searched(new string('a', 299) + "\U0001F600\U0001F600").Length).IsEqualTo(299);
    }

    [Test]
    public async Task A_row_chosen_stays_current_when_a_group_answers_above_it_just_before_enter()
    {
        using var fixtures = new DefaultFixtures();
        var workItems = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("workitemsearchresults", StringComparison.Ordinal) ? workItems.Task : Task.CompletedTask;
        using var test = fixtures.Services();
        var shell = Shell(test);
        shell.Palette.EnterSearch("invoice");
        await Wait.UntilAsync(() => shell.Palette.Rows.OfType<PaletteEntry>().Count() == 5);
        // Nothing is current while the group above reads, and Enter does nothing.
        await Assert.That(shell.Palette.Current).IsNull();
        shell.Palette.RunSelected();
        await Assert.That(shell.Palette.IsOpen).IsTrue();
        shell.Palette.MoveSelection(1);
        var shown = shell.Palette.Selected;
        var row = shell.Palette.Current;

        workItems.SetResult();
        await shell.Palette.ResultsLoaded;

        await Assert.That(Entries(shell.Palette, "Work items")).IsNotEmpty();
        await Assert.That(shell.Palette.Selected).IsSameReferenceAs(shown);
        await Assert.That(shell.Palette.Current).IsSameReferenceAs(row);
        shell.Palette.RunSelected();
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).Contains("InvoiceExporter.cs");
        await Assert.That(shell.SidePane.Tabs).IsEmpty();
    }

    [Test]
    public async Task A_connection_change_closes_the_palette_and_stops_its_search()
    {
        using var fixtures = new DefaultFixtures();
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("codesearchresults", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        using var test = fixtures.Services();
        var shell = Shell(test);
        shell.Palette.EnterSearch("invoice");
        var loaded = shell.Palette.ResultsLoaded;
        await Wait.UntilAsync(() => shell.Palette.Selected is not null);

        shell.ResetConnectionPages();
        release.SetResult();
        await loaded;

        await Assert.That(shell.Palette.IsOpen).IsFalse();
        shell.OpenPalette();
        await Assert.That(shell.Palette.Level).IsNull();
        await Assert.That(shell.Palette.Rows.OfType<PaletteNote>()).IsEmpty();
        await Assert.That(shell.Palette.Rows.OfType<PaletteHeading>().Any(h => h.Text is "Code" or "Recent")).IsFalse();
    }

    [Test]
    [Arguments(5, 5, 3, false, null)]
    [Arguments(14, 5, 5, true, null)]
    [Arguments(5, 5, 0, true, "Found 5, but none can be shown here.")]
    [Arguments(7, 0, 0, true, "Found 7, but none can be shown here.")]
    [Arguments(0, 0, 0, false, "No results")]
    public async Task All_in_the_browser_and_no_results_go_by_what_was_received(int total, int received, int shown, bool all, string? note)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var web = new Uri("https://dev.azure.com/fabrikam-sample/");
        var hits = Enumerable.Range(1, shown).Select(i => new SearchHit($"hit {i}", "", "Icon.File", null, null, web)).ToList();
        var builder = new ShellBuilder();
        builder.AddSearchSource(new PaletteSearchSource("Things", "Icon.File", "Code", "All things in the browser",
            (_, _, _) => Task.FromResult(new SearchAnswer(hits, total, received, null)), (_, _) => web));

        using var run = new PaletteSearch(builder.Registry, new FeatureContext(test.Services, new RecordingNavigator())).Start("x", () => { });
        await run.Loaded;

        var group = run.Groups.Single();
        await Assert.That(group.Commands.Count(c => c.Title == "All things in the browser")).IsEqualTo(all ? 1 : 0);
        await Assert.That(group.Commands.Count).IsEqualTo(shown + (all ? 1 : 0));
        await Assert.That(group.Note).IsEqualTo(note);
    }

    [Test]
    [Arguments("sprints", null)]
    [Arguments(null, "workitems")]
    [Arguments("home", null)]
    public async Task A_work_item_opens_beside_with_a_page_or_a_block_turned_off(string? page, string? block)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Settings.Update(s => s with
        {
            Pages = new PageLayoutSettings(Off: page is null ? null : [page], BlocksOff: block is null ? null : [block]),
        });
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(null);
        shell.OpenPalette();

        await Search(shell, "invoice");
        shell.Palette.RunSelected();

        await Assert.That(shell.SidePane.ActiveTab!.Ref.ToString()).IsEqualTo("workitem:4101");
        await Assert.That(shell.Palette.IsOpen).IsFalse();
    }

    [Test]
    public async Task The_search_row_stays_last_after_the_go_to_pages()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(Order: ["releases", "pullrequests"], Off: ["sprints"]) });
        var palette = Shell(test).Palette;

        palette.Filter = "re";

        var headings = palette.Rows.OfType<PaletteHeading>().Select(h => h.Text).ToList();
        await Assert.That(headings[^1]).IsEqualTo("Azure DevOps");
        await Assert.That(headings.IndexOf("Go to")).IsGreaterThanOrEqualTo(0);
        await Assert.That(palette.Rows.OfType<PaletteEntry>().Last().Command.SearchFor).IsEqualTo("re");
        var pages = Entries(palette, "Go to").Select(e => e.Label).ToList();
        await Assert.That(pages.IndexOf("Releases")).IsLessThan(pages.IndexOf("Pull requests"));
        await Assert.That(pages).DoesNotContain("Sprints");
    }

    [Test]
    public async Task The_action_opens_the_search_level()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);

        await Assert.That(shell.StartAction("palette-search:invoice")).IsTrue();
        await shell.WhenIdleAsync();

        await Assert.That(shell.Palette.Level!.IsSearch).IsTrue();
        await Assert.That(Entries(shell.Palette, "Code")).IsNotEmpty();
    }

    [Test]
    [Arguments("/Billing/How-it-works.md", "/", "/Billing/How it works")]
    [Arguments("/docs/Set-up.md", "/docs", "/Set up")]
    [Arguments("/A%2DB%3A-why%3F.md", null, "/A-B: why?")]
    [Arguments("Home.md", "/", "/Home")]
    public async Task A_wiki_file_names_its_page(string file, string? mapped, string expected) =>
        await Assert.That(WikiAddress.PagePath(file, mapped)).IsEqualTo(expected);

    [Test]
    public async Task A_file_address_is_built_from_names_alone()
    {
        using var fixtures = new DefaultFixtures();

        var file = SearchAddresses.File(fixtures.Connection, "a/b?c", "git", "/x y&z.cs", "refs/heads/feature/a");
        var tfvc = SearchAddresses.File(fixtures.Connection, "repo", "tfvc", "$/x", null);
        var dots = SearchAddresses.File(fixtures.Connection, "..", "git", "/x", null);

        await Assert.That(file!.AbsoluteUri).IsEqualTo(Web + "_git/a%2Fb%3Fc?path=%2Fx%20y%26z.cs&version=GBfeature%2Fa");
        await Assert.That(fixtures.Connection.Organization.Owns(file)).IsTrue();
        await Assert.That(tfvc).IsNull();
        await Assert.That(dots).IsNull();
    }

    private static async Task Search(MainWindowViewModel shell, string text)
    {
        shell.Palette.EnterSearch(text);
        await shell.Palette.ResultsLoaded;
    }

    // The rows under a group's heading.
    private static List<PaletteEntry> Entries(PaletteViewModel palette, string heading) =>
        [.. palette.Rows
            .SkipWhile(r => r is not PaletteHeading h || h.Text != heading)
            .Skip(1)
            .TakeWhile(r => r is not PaletteHeading)
            .OfType<PaletteEntry>()];

    private static MainWindowViewModel Shell(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.OpenPalette();
        return shell;
    }

    private static FeatureRegistry Registry()
    {
        var shell = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(shell);
        return shell.Registry;
    }
}
