using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Wiki;

/// <summary>
/// What the Wiki page reads again and what it does with an answer that is late, old, refused or missing: levels grown old,
/// the Refresh button, letters typed while the titles are read, another wiki chosen meanwhile.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public sealed class WikiBoardReadsTests
{
    private const string Alert = "/How we work/On call/When an alert comes";
    private const string Handbook = "Orders handbook · main";

    [Test]
    public async Task A_page_made_since_the_tree_was_read_is_found()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var isMade = false;
        fixtures.Capture.MapBody = (uri, body) => isMade || !IsLevel(uri, "/") ? body : body.Replace("/Billing", "/Before", StringComparison.Ordinal);
        using var page = await OpenAsync(fixtures, test);
        isMade = true;

        page.StartAction(WikiViewModel.OpenPageAction + "/Billing");
        await page.WhenLoadedAsync();

        await Assert.That(page.Panes.Notice).IsNull();
        await Assert.That(page.SubjectName).IsEqualTo("Billing");
    }

    [Test]
    public async Task A_page_that_is_not_there_is_looked_for_once_more_and_then_said()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        var before = Wiki(fixtures);

        page.StartAction(WikiViewModel.OpenPageAction + "/Gone");
        await page.WhenLoadedAsync();

        await Assert.That(page.Panes.Notice).IsEqualTo("There is no page /Gone in Sample-Project.wiki.");
        await Assert.That(Wiki(fixtures)).IsEqualTo(before + 1);
    }

    [Test]
    public async Task An_old_level_is_read_again_when_it_is_opened()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        async Task<int> ToggledAsync()
        {
            var before = Wiki(fixtures);
            Row(page, "Billing").Toggle();
            await page.WhenLoadedAsync();
            return Wiki(fixtures) - before;
        }

        await Assert.That(await ToggledAsync()).IsEqualTo(1);
        await ToggledAsync();
        await Assert.That(await ToggledAsync()).IsEqualTo(0);
        await ToggledAsync();
        test.Time.Advance(WikiPages.MaxAge);
        await Assert.That(await ToggledAsync()).IsEqualTo(1);

        // F5 while it is closed: the next opening reads it.
        await ToggledAsync();
        page.Board.Refresh();
        await page.WhenLoadedAsync();
        await Assert.That(await ToggledAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task The_Refresh_button_reads_the_page_and_its_level_too()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        page.StartAction(WikiViewModel.OpenPageAction + "/How we work");
        await page.WhenLoadedAsync();
        page.Board.Toggle(Row(page, "How we work"));
        var before = Wiki(fixtures);
        fixtures.Capture.MapBody = (uri, body) => body.Replace("Code review", "Code reading", StringComparison.Ordinal);

        page.Board.RefreshCommand.Execute(null);
        await test.Services.Sync.WhenSettledAsync();
        await page.WhenLoadedAsync();

        // The wikis, the first level, and the page with the level below it.
        await Assert.That(Wiki(fixtures)).IsEqualTo(before + 3);
        await Assert.That(page.Board.Rows.Any(r => r.Page.Title == "Code reading")).IsTrue();
        await Assert.That(page.Board.Rows.Any(r => r.Page.Title == "Code review")).IsFalse();
    }

    [Test]
    public async Task Letters_typed_while_the_titles_are_read_wait_for_the_one_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixtures.Capture.Hold = uri => IsAll(uri) ? release.Task : Task.CompletedTask;

        foreach (var text in new[] { "c", "ca", "cal", "call" })
        {
            page.Board.FindText = text;
        }

        release.SetResult();
        await page.WhenLoadedAsync();

        await Assert.That(fixtures.Capture.Sent.Count(r => IsAll(r.Uri))).IsEqualTo(1);
        await Assert.That(string.Join('|', page.Board.Rows.Select(r => r.Page.Title))).IsEqualTo("On call|Who to call|When an alert comes|After an incident");
    }

    [Test]
    public async Task A_link_looked_for_in_the_wiki_before_does_not_come_back_to_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        await ShowAsync(page, Handbook);
        await ShowAsync(page, "Sample-Project.wiki");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixtures.Capture.Hold = uri => IsLevel(uri, "/How we work") ? release.Task : Task.CompletedTask;

        page.StartAction(WikiViewModel.OpenPageAction + Alert);
        page.StartAction(WikiViewModel.WikiAction + Handbook);
        release.SetResult();
        await page.WhenLoadedAsync();

        await Assert.That(page.Board.Place!.Name).IsEqualTo(Handbook);
        await Assert.That(page.Board.Rows.All(r => r.Place == page.Board.Place)).IsTrue();
        await Assert.That(page.SubjectName).IsNotEqualTo("When an alert comes");
    }

    [Test]
    public async Task An_error_of_the_wiki_before_is_not_shown_over_the_next()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        await ShowAsync(page, Handbook);
        await ShowAsync(page, "Sample-Project.wiki");
        fixtures.Capture.Status = (_, uri) => IsLevel(uri, "/How we work") ? System.Net.HttpStatusCode.InternalServerError : null;
        page.StartAction(WikiViewModel.OpenPageAction + Alert);
        await page.WhenLoadedAsync();
        await Assert.That(page.Board.Error).IsNotNull();

        await ShowAsync(page, Handbook);

        await Assert.That(page.Board.Error).IsNull();
    }

    [Test]
    public async Task An_open_page_that_is_gone_closes_and_the_other_levels_are_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        foreach (var title in new[] { "How we work", "Billing" })
        {
            Row(page, title).Toggle();
            await page.WhenLoadedAsync();
        }

        fixtures.Capture.Status = (_, uri) => IsLevel(uri, "/How we work") ? System.Net.HttpStatusCode.NotFound : null;
        fixtures.Capture.MapBody = (uri, body) => body.Replace("Reminders", "Reminding", StringComparison.Ordinal);
        page.Board.RefreshCommand.Execute(null);
        await page.WhenLoadedAsync();

        await Assert.That(page.Board.Error).IsNull();
        await Assert.That(Row(page, "How we work").IsOpen).IsFalse();
        await Assert.That(page.Board.Rows.Any(r => r.Page.Title == "Reminding")).IsTrue();
    }

    [Test]
    public async Task A_levels_error_goes_once_it_was_read_with_its_page()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        fixtures.Capture.Status = (_, uri) => IsLevel(uri, "/Billing") ? System.Net.HttpStatusCode.InternalServerError : null;
        Row(page, "Billing").Toggle();
        await page.WhenLoadedAsync();
        await Assert.That(page.Board.Error).IsNotNull();

        fixtures.Capture.Status = null;
        page.Board.Selection.SelectRow(Row(page, "Billing"));
        await page.WhenLoadedAsync();

        await Assert.That(page.Board.Error).IsNull();
        await Assert.That(page.Board.Rows.Any(r => r.Page.Title == "Reminders")).IsTrue();
    }

    [Test]
    public async Task Without_any_wiki_left_nothing_is_asked_of_the_one_that_is_gone()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        fixtures.Capture.EmptyList = uri => uri.Contains("/_apis/wiki/wikis?", StringComparison.Ordinal);
        page.Board.Refresh();
        await test.Services.Sync.WhenSettledAsync();
        await page.WhenLoadedAsync();

        await Assert.That(page.Board.Place).IsNull();
        await Assert.That(page.Board.Rows).IsEmpty();
        await Assert.That(page.Board.Detail.HasPage).IsFalse();
        await Assert.That(page.Board.EmptyText).StartsWith("This project has no wiki.");

        var before = Wiki(fixtures);
        page.Board.Refresh();
        await test.Services.Sync.WhenSettledAsync();
        await Assert.That(fixtures.Capture.Sent.Count(r => IsLevel(r.Uri, "/"))).IsLessThanOrEqualTo(2);
        await Assert.That(Wiki(fixtures)).IsEqualTo(before).Because("the empty list is the test's own answer, and nothing else was asked");
    }

    [Test]
    public async Task Offline_a_page_read_before_shows_its_text_and_when_that_was()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        var detail = page.Board.Detail;
        var readAt = detail.ReadAt;
        page.MoveSelection(1);
        await page.WhenLoadedAsync();
        test.Time.Advance(WikiPages.MaxAge);
        fixtures.Capture.NoAnswer = (_, _) => true;

        page.MoveSelection(-1);
        await page.WhenLoadedAsync();

        await Assert.That(detail.Title).IsEqualTo("Welcome");
        await Assert.That(detail.Markdown).IsNotNull();
        await Assert.That(detail.ReadAt).IsEqualTo(readAt);
        await Assert.That(detail.PageLoad.Error).IsNotNull();

        // One that is gone shows no text of before.
        fixtures.Capture.NoAnswer = null;
        fixtures.Capture.Status = (_, uri) => IsPage(uri) ? System.Net.HttpStatusCode.NotFound : null;
        page.MoveSelection(1);
        await page.WhenLoadedAsync();
        await Assert.That(detail.Markdown).IsNull();
        await Assert.That(detail.PageLoad.Error).IsNotNull();
    }

    [Test]
    public async Task The_same_page_on_another_branch_is_another_page()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        await ShowAsync(page, Handbook);
        page.StartAction(WikiViewModel.OpenPageAction + "/Start here");
        await page.WhenLoadedAsync();
        var detail = page.Board.Detail;

        await detail.OpenLinkCommand.ExecuteAsync(WikiAddress.Page(fixtures.Connection, "Orders handbook", "/Start here", "release/2.8", "anything"));
        await page.WhenLoadedAsync();

        await Assert.That(page.Board.Place!.Branch).IsEqualTo("release/2.8");
        await Assert.That(test.Launcher.Opened).IsEmpty();
    }

    [Test]
    public async Task A_pages_pictures_are_loaded_once_for_each_read_of_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(fixtures, test);
        page.StartAction(WikiViewModel.OpenPageAction + "/How we work/Releasing/What a page can hold");
        await page.WhenLoadedAsync();
        var detail = page.Board.Detail;
        var pictures = detail.Images;
        var again = 0;
        detail.PicturesAgain += (_, _) => again++;

        // Refused: the note stays with the page.
        fixtures.Capture.Status = (_, uri) => uri.Contains("/items?", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        var picture = new Uri(detail.Addresses!.Resolve("/.attachments/x.png", isImage: true)!);
        await Assert.That(async () => await pictures!.OpenAsync(picture, default)).Throws<Exception>();
        await Assert.That(detail.PicturesText).IsNotNull();

        page.MoveSelection(-1);
        await page.WhenLoadedAsync();
        await Assert.That(detail.PicturesText).IsNull();
        page.MoveSelection(1);
        await page.WhenLoadedAsync();
        await Assert.That(detail.Images).IsSameReferenceAs(pictures);
        await Assert.That(detail.PicturesText).IsNotNull();
        await Assert.That(again).IsEqualTo(0);

        // F5: they are asked for again, though the text is the same.
        page.Board.RefreshCommand.Execute(null);
        await page.WhenLoadedAsync();
        await Assert.That(detail.Images).IsNotSameReferenceAs(pictures);
        await Assert.That(again).IsEqualTo(1);
    }

    private static WikiRowViewModel Row(WikiViewModel page, string title) => page.Board.Rows.Single(r => r.Page.Title == title);

    private static async Task ShowAsync(WikiViewModel page, string wiki)
    {
        page.StartAction(WikiViewModel.WikiAction + wiki);
        await page.WhenLoadedAsync();
    }

    private static int Wiki(DefaultFixtures fixtures) => fixtures.Requests.Count(r => r.Contains("/_apis/wiki/", StringComparison.Ordinal));

    private static bool IsAll(string uri) => uri.Contains("recursionLevel=full", StringComparison.Ordinal);

    private static bool IsPage(string uri) => uri.Contains("/_apis/wiki/", StringComparison.Ordinal) && uri.Contains("includeContent=true", StringComparison.Ordinal);

    // The read of the pages directly below a path, without a text.
    private static bool IsLevel(string uri, string path) =>
        uri.Contains("/_apis/wiki/", StringComparison.Ordinal) && !IsPage(uri) && !IsAll(uri)
        && Uri.UnescapeDataString(uri).Split('?', '&').Contains("path=" + path);

    private static async Task<WikiViewModel> OpenAsync(DefaultFixtures fixtures, TestServices test)
    {
        var page = new WikiViewModel(fixtures.Connection, test.Services, new PaneFocus());
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }
}
