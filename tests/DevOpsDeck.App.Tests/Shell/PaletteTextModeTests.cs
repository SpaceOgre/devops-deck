using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// The palette's text mode (<see cref="PaletteItems"/>, <see cref="PaletteViewModel"/>) on the default fixtures: what a
/// pasted link or a typed id shows above the commands, that items are read once typing pauses (one read per item, never
/// per keystroke, each item once while the palette is open), what Enter and Shift+Enter do, and that another
/// organisation's link is never read.
/// </summary>
public class PaletteTextModeTests
{
    private const string Base = "https://dev.azure.com/fabrikam-sample/Sample%20Project/";

    [Test]
    public async Task A_bare_number_is_a_work_item_then_a_pull_request_read_after_the_pause()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        shell.Palette.Filter = "4150";

        var results = shell.Palette.Results.ToList();
        await Assert.That(results.Select(r => r.Label)).IsEquivalentTo(["#4150", "!4150"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(results.Select(r => r.Ref!.Value.ToString())).IsEquivalentTo(["workitem:4150", "pullrequest:4150"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(shell.Palette.Rows[0]).IsSameReferenceAs(results[0]);
        await Assert.That(shell.Palette.SelectedResult).IsSameReferenceAs(results[0]);
        await Assert.That(results.All(r => r.IsLoading)).IsTrue();

        test.Time.Advance(PaletteItems.Debounce - TimeSpan.FromMilliseconds(1));
        await Assert.That(fixtures.Requests).IsEmpty();

        test.Time.Advance(TimeSpan.FromMilliseconds(1));
        await shell.Palette.ResultsLoaded;

        await Assert.That(results[0].Label).IsEqualTo("Task 4150");
        await Assert.That(results[0].Title).IsEqualTo("Write the rollback steps for the receipts service");
        await Assert.That(results[0].State).IsNotNull();
        await Assert.That(results[0].IsLoading).IsFalse();
        await Assert.That(results[1].Note).IsEqualTo("Not found");
        await Assert.That(results[1].IsUnavailable).IsTrue();

        // The work item: one batch, and its type's states and type the first time; the pull request: one read by id.
        await Assert.That(fixtures.Requests.Count(r => r.Contains("workitemsbatch", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("git/pullrequests/4150", StringComparison.Ordinal))).IsEqualTo(1);
        // (and the signed-in user's id, which a work item read asks once per connection when the connection does not know it)
        await Assert.That(Reads(fixtures).Count).IsEqualTo(4);
    }

    [Test]
    public async Task Typing_reads_once_after_the_last_keystroke_and_an_id_read_before_is_not_read_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        foreach (var text in (string[])["!", "!4", "!47", "!476", "!4760"])
        {
            shell.Palette.Filter = text;
            test.Time.Advance(TimeSpan.FromMilliseconds(100));
        }

        await Assert.That(fixtures.Requests).IsEmpty();
        test.Time.Advance(PaletteItems.Debounce);
        await shell.Palette.ResultsLoaded;
        await Assert.That(Reads(fixtures)).IsEquivalentTo(["GET Sample Project/_apis/git/pullrequests/4760"]);

        // Away and back: the answer shows at once, with no request.
        shell.Palette.Filter = "!476";
        shell.Palette.Filter = "!4760";
        await Assert.That(shell.Palette.Results.Single().Title).IsEqualTo(Title4760);
        test.Time.Advance(PaletteItems.Debounce * 2);
        await shell.Palette.ResultsLoaded;
        await Assert.That(Reads(fixtures).Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_pasted_pull_request_link_shows_it_and_Enter_opens_it_beside()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        shell.Palette.Filter = Base + "_git/docs-site/pullrequest/4760?_a=overview#top";
        var result = shell.Palette.Results.Single();
        test.Time.Advance(PaletteItems.Debounce);
        await shell.Palette.ResultsLoaded;

        await Assert.That(result.Label).IsEqualTo("!4760");
        await Assert.That(result.State).IsEqualTo("Completed");
        await Assert.That(result.Title).IsEqualTo(Title4760);
        await Assert.That(shell.Palette.Items).IsEmpty();

        shell.Palette.RunSelected();

        await Assert.That(shell.Palette.IsOpen).IsFalse();
        await Assert.That(shell.SidePane.ActiveTab!.Ref.ToString()).IsEqualTo("pullrequest:4760");
        await Assert.That(test.Launcher.Opened).IsEmpty();
    }

    [Test]
    public async Task A_link_to_a_pull_requests_files_opens_its_files_tab()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        shell.Palette.Filter = Base + "_git/docs-site/pullrequest/4760?_a=files";
        shell.Palette.RunSelected();
        var tab = shell.SidePane.ActiveTab!;
        await tab.WhenIdleAsync();

        // The palette shows the part once the tab's read is done, on a continuation of its own (PaletteItems.ShowPartAsync):
        // under load that runs after one yield, so wait for the tab itself.
        var content = (PullRequestDetailViewModel)tab.Content;
        await Wait.UntilAsync(() => content.IsFilesTab);

        await Assert.That(content.IsFilesTab).IsTrue();
    }

    [Test]
    public async Task Shift_Enter_opens_the_pasted_link_in_the_browser()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        var link = Base + "_workitems/edit/4150";

        shell.Palette.Filter = link;
        shell.Palette.RunSelected(inBrowser: true);

        await Assert.That(test.Launcher.Opened.Select(u => u.AbsoluteUri)).IsEquivalentTo([link]);
        await Assert.That(shell.SidePane.HasTabs).IsFalse();
        await Assert.That(shell.Palette.IsOpen).IsFalse();
    }

    [Test]
    public async Task A_typed_id_opens_in_the_browser_once_read_and_not_before()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        shell.Palette.Filter = "#4150";
        shell.Palette.RunSelected(inBrowser: true);
        await Assert.That(test.Launcher.Opened).IsEmpty();
        await Assert.That(shell.Palette.IsOpen).IsTrue();

        test.Time.Advance(PaletteItems.Debounce);
        await shell.Palette.ResultsLoaded;
        shell.Palette.RunSelected(inBrowser: true);

        await Assert.That(test.Launcher.Opened.Select(u => u.AbsoluteUri)).IsEquivalentTo([Base + "_workitems/edit/4150"]);
    }

    [Test]
    public async Task Another_organisations_link_is_never_read_and_opens_in_the_browser()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        var link = "https://dev.azure.com.evil.test/fabrikam-sample/Sample%20Project/_workitems/edit/4150";

        shell.Palette.Filter = link;
        test.Time.Advance(PaletteItems.Debounce * 4);
        await shell.Palette.ResultsLoaded;

        var result = shell.Palette.Results.Single();
        await Assert.That(result.IsItem).IsFalse();
        await Assert.That(result.Note).IsEqualTo("Not this connection's organisation: Enter opens it in the browser");
        await Assert.That(fixtures.Requests).IsEmpty();

        shell.Palette.RunSelected();
        await Assert.That(test.Launcher.Opened.Select(u => u.AbsoluteUri)).IsEquivalentTo([link]);
        await Assert.That(shell.SidePane.HasTabs).IsFalse();
    }

    [Test]
    [Arguments("https://dev.azure.com/other-org/Sample%20Project/_workitems/edit/4150", "Not this connection's organisation: Enter opens it in the browser")]
    [Arguments("http://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150", "Not this connection's organisation: Enter opens it in the browser")]
    [Arguments("https://user@dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150", "Not this connection's organisation: Enter opens it in the browser")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Other%20Project/_git/orders-api/pullrequest/4821", "In project Other Project, not Sample Project: Enter opens it in the browser")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/commit/3a7b1d22e5f6a7b8c9d0e1f2a3b4c5d6e7f81092", "A commit has no place in the app: Enter opens it in the browser")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/Sample.wiki/12/Home", "Not an item the app opens: Enter opens it in the browser")]
    public async Task An_address_the_app_does_not_open_says_why_and_reads_nothing(string link, string note)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        shell.Palette.Filter = link;
        test.Time.Advance(PaletteItems.Debounce * 2);
        await shell.Palette.ResultsLoaded;

        await Assert.That(shell.Palette.Results.Single().Note).IsEqualTo(note);
        await Assert.That(fixtures.Requests).IsEmpty();
    }

    [Test]
    [Arguments("!4999", "Not found")]
    [Arguments("!4998", "No access")]
    [Arguments("run 9999", "Not found")]
    public async Task An_item_that_cannot_be_read_says_so_quietly_and_Enter_does_nothing(string text, string note)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        shell.Palette.Filter = text;
        test.Time.Advance(PaletteItems.Debounce);
        await shell.Palette.ResultsLoaded;
        shell.Palette.RunSelected();

        await Assert.That(shell.Palette.Results.Single().Note).IsEqualTo(note);
        await Assert.That(shell.Palette.IsOpen).IsTrue();
        await Assert.That(shell.SidePane.HasTabs).IsFalse();
    }

    [Test]
    [Arguments("run 9132")]
    [Arguments("RUN #9132")]
    [Arguments("run:9132")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9132&view=logs&j=5a3c1e00-0000-4000-8000-0000000000a1")]
    public async Task A_run_by_build_id_reads_its_pipeline_and_opens_beside(string text)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        shell.Palette.Filter = text;
        test.Time.Advance(PaletteItems.Debounce);
        await shell.Palette.ResultsLoaded;
        var result = shell.Palette.Results.Single();

        await Assert.That(result.Label).IsEqualTo("Run 9132");
        await Assert.That(result.Title).StartsWith("web Deploy");
        await Assert.That(fixtures.Requests.Select(r => r.Split("&api-version")[0])).IsEquivalentTo(["GET Sample Project/_apis/build/builds?buildIds=9132"]);
        shell.Palette.RunSelected();
        await Assert.That(shell.SidePane.ActiveTab!.Ref.ToString()).IsEqualTo("pipelinerun:9132");
    }

    [Test]
    [Arguments("theme")]
    [Arguments("#")]
    [Arguments("!0")]
    [Arguments("1234567890")]
    [Arguments("run")]
    [Arguments("4150 4151")]
    public async Task Other_text_only_filters_the_commands(string text)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        shell.Palette.Filter = text;
        test.Time.Advance(PaletteItems.Debounce);

        await Assert.That(shell.Palette.Results).IsEmpty();
        await Assert.That(shell.Palette.Rows.All(r => r is not PaletteItemResult)).IsTrue();
        await Assert.That(fixtures.Requests).IsEmpty();
    }

    [Test]
    public async Task The_commands_that_match_stay_below_the_results()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        shell.Palette.Open([new PaletteCommand("Open 4150 notes", () => { })]);

        shell.Palette.Filter = "4150";

        await Assert.That(shell.Palette.Rows.Select(r => r is PaletteEntry e ? e.Command.Title : ((PaletteItemResult)r).Label))
            .IsEquivalentTo(["#4150", "!4150", "Open 4150 notes"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        shell.Palette.MoveSelection(-1);
        await Assert.That(shell.Palette.Selected!.Title).IsEqualTo("Open 4150 notes");
    }

    [Test]
    public async Task Closing_the_palette_stops_the_reads_that_wait_for_the_pause()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);

        shell.Palette.Filter = "4150";
        shell.Palette.Close();
        test.Time.Advance(PaletteItems.Debounce * 2);
        await shell.Palette.ResultsLoaded;

        await Assert.That(fixtures.Requests).IsEmpty();
    }

    [Test]
    public async Task Without_a_connection_an_id_names_nothing_and_a_link_offers_the_browser()
    {
        using var test = new TestServices();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.OpenPalette();

        shell.Palette.Filter = "4150";
        await Assert.That(shell.Palette.Results).IsEmpty();

        shell.Palette.Filter = "dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150";
        await Assert.That(shell.Palette.Results.Single().IsItem).IsFalse();
        shell.Palette.RunSelected();
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).IsEqualTo(Base + "_workitems/edit/4150");
    }

    [Test]
    public async Task The_action_types_into_the_palette_and_presses_Enter()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);

        await Assert.That(shell.StartAction("palette:!4760")).IsTrue();
        await Assert.That(shell.Palette.IsOpen).IsTrue();
        await Assert.That(shell.Palette.Filter).IsEqualTo("!4760");
        test.Time.Advance(PaletteItems.Debounce);
        await shell.WhenIdleAsync();
        await Assert.That(shell.Palette.Results.Single().Title).IsEqualTo(Title4760);

        await Assert.That(shell.StartAction("palette-enter")).IsTrue();
        await Assert.That(shell.SidePane.ActiveTab!.Ref.ToString()).IsEqualTo("pullrequest:4760");
        await Assert.That(shell.StartAction("palette-enter")).IsFalse();
    }

    [Test]
    public async Task The_pasted_text_never_reaches_the_log()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test);
        const string Marker = "pasted-text-that-must-not-be-logged";

        foreach (var link in (string[])[
            Base + "_git/docs-site/pullrequest/4760?_a=files&path=/" + Marker,
            Base + "_git/docs-site/pullrequest/4999?q=" + Marker,
            "https://dev.azure.com/other-org/" + Marker + "/_workitems/edit/1",
            "!4998"])
        {
            shell.Palette.Filter = link;
            test.Time.Advance(PaletteItems.Debounce);
            await shell.Palette.ResultsLoaded;
        }

        shell.Palette.Filter = Base + "_git/docs-site/pullrequest/4760?_a=files&path=/" + Marker;
        shell.Palette.RunSelected();
        await shell.SidePane.ActiveTab!.WhenIdleAsync();

        await Assert.That(test.ReadLog()).DoesNotContain(Marker);
        await Assert.That(fixtures.Requests.Any(r => r.Contains(Marker, StringComparison.Ordinal))).IsFalse();
    }

    private static MainWindowViewModel Shell(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.OpenPalette();
        return shell;
    }

    // Every request but the signed-in user's id, without its query.
    private static List<string> Reads(DefaultFixtures fixtures) =>
        [.. fixtures.Requests.Where(r => !r.Contains("connectionData", StringComparison.Ordinal)).Select(r => r.Split('?')[0])];

    private const string Title4760 = "Move the deployment guide under docs/operations";

    private static FeatureRegistry Registry()
    {
        var shell = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(shell);
        return shell.Registry;
    }
}
