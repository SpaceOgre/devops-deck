using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Features.Wiki;

/// <summary>Which wikis and pages are read, with how many requests, and the tree they make.</summary>
public sealed class WikiPagesTests
{
    private static async Task<(WikiPages Pages, WikiPlace Place)> OpenAsync(DefaultFixtures fixtures)
    {
        var place = WikiPlace.All(await LoadWikis.RunAsync(fixtures.Connection, default))[0];
        return (WikiPages.For(fixtures.Connection, fixtures.Time), place);
    }

    [Test]
    public async Task The_projects_own_wiki_comes_first_and_one_switched_off_is_left_out()
    {
        using var fixtures = new DefaultFixtures();

        var places = WikiPlace.All(await LoadWikis.RunAsync(fixtures.Connection, default));

        await Assert.That(string.Join('|', places.Select(p => p.Name))).IsEqualTo("Sample-Project.wiki|Orders handbook · main|Orders handbook · release/2.8|Team notes");
        await Assert.That(fixtures.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_level_is_one_request_in_the_wikis_order()
    {
        using var fixtures = new DefaultFixtures();
        var (pages, place) = await OpenAsync(fixtures);

        var level = await pages.ReadLevelAsync(place, "/", default);

        await Assert.That(string.Join('|', level.Select(p => p.Title))).IsEqualTo("Welcome|How we work|Orders|Search|Billing|Release notes|New here?|Diagrams");
        await Assert.That(string.Join('|', level.Where(p => p.HasSubPages).Select(p => p.Title))).IsEqualTo("How we work|Orders|Search|Billing|Release notes|Diagrams");
        await Assert.That(fixtures.Requests.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_page_comes_with_the_level_below_it()
    {
        using var fixtures = new DefaultFixtures();
        var (pages, place) = await OpenAsync(fixtures);

        var page = await pages.ReadPageAsync(place, "/How we work/On call", default);

        await Assert.That(page.Content).StartsWith("One of us is on call");
        await Assert.That(string.Join('|', pages.Level(place, "/How we work/On call")!.Select(p => p.Title))).IsEqualTo("When an alert comes|Who to call|After an incident");
        await Assert.That(fixtures.Requests.Count).IsEqualTo(2);
        await Assert.That(pages.FreshPage(place, "/How we work/On call")).IsSameReferenceAs(page);
        await Assert.That(pages.FreshLevel(place, "/How we work/On call")).IsNotNull();
        fixtures.Time.Advance(WikiPages.MaxAge);
        await Assert.That(pages.FreshPage(place, "/How we work/On call")).IsNull();
        await Assert.That(pages.FreshLevel(place, "/How we work/On call")).IsNull();

        // Old, and still there to show.
        await Assert.That(pages.Page(place, "/How we work/On call")).IsSameReferenceAs(page);
        await Assert.That(pages.Level(place, "/How we work/On call")).IsNotNull();
    }

    [Test]
    public async Task Finding_a_page_reads_every_title_once()
    {
        using var fixtures = new DefaultFixtures();
        var (pages, place) = await OpenAsync(fixtures);

        var all = await pages.AllAsync(place, default);
        await pages.AllAsync(place, default);

        await Assert.That(string.Join('|', WikiTree.Find(all, "call").Select(p => p.Title))).IsEqualTo("On call|Who to call|When an alert comes|After an incident");
        await Assert.That(WikiTree.Find(all, "  ")).IsEmpty();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(2);
    }

    [Test]
    public async Task All_who_look_for_a_title_wait_for_one_read_and_one_that_failed_is_tried_again()
    {
        using var fixtures = new DefaultFixtures();
        var (pages, place) = await OpenAsync(fixtures);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixtures.Capture.Hold = _ => release.Task;
        using var stop = new CancellationTokenSource();

        var first = pages.AllAsync(place, stop.Token);
        var second = pages.AllAsync(place, default);
        await stop.CancelAsync();
        await Assert.That(async () => await first).Throws<OperationCanceledException>();

        // F5 meanwhile: what was asked before it is not kept as new.
        pages.Outdate(place);
        var third = pages.AllAsync(place, default);
        release.SetResult();
        await Assert.That((await second).Count).IsEqualTo((await third).Count);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(3);
        await Assert.That(await pages.AllAsync(place, default)).IsSameReferenceAs(await third);

        pages.Outdate(place);
        fixtures.Capture.NoAnswer = (_, _) => true;
        await Assert.That(async () => await pages.AllAsync(place, default)).Throws<AdoApiException>();
        fixtures.Capture.NoAnswer = null;
        await Assert.That((await pages.AllAsync(place, default)).Count).IsGreaterThan(0);
    }

    [Test]
    public async Task Whether_a_page_is_there_is_said_only_from_what_was_read()
    {
        using var fixtures = new DefaultFixtures();
        var (pages, place) = await OpenAsync(fixtures);

        await Assert.That(pages.HasPage(place, "/Billing")).IsNull();
        await pages.ReadLevelAsync(place, "/", default);
        await Assert.That(pages.HasPage(place, "/billing")).IsTrue();
        await Assert.That(pages.Written(place, "/billing")).IsEqualTo("/Billing");
        await Assert.That(pages.HasPage(place, "/Node.js")).IsFalse();
        await Assert.That(pages.HasPage(place, "/Billing/Reminders")).IsNull();

        // An old level still knows its pages, but not that there is no other.
        fixtures.Time.Advance(WikiPages.MaxAge);
        await Assert.That(pages.HasPage(place, "/Billing")).IsTrue();
        await Assert.That(pages.HasPage(place, "/Node.js")).IsNull();
    }

    [Test]
    public async Task Who_changed_a_page_is_its_files_newest_commit()
    {
        using var fixtures = new DefaultFixtures();
        var (pages, place) = await OpenAsync(fixtures);
        var page = await pages.ReadPageAsync(place, "/How we work/On call/When an alert comes", default);

        var change = await pages.LastChangeAsync(place, page.Page, default);
        await pages.LastChangeAsync(place, page.Page, default);

        await Assert.That(change!.Author).IsEqualTo("Noor Sample");
        await Assert.That(fixtures.Requests.Count).IsEqualTo(3);
        await Assert.That(fixtures.Requests[^1]).Contains("searchCriteria.itemPath=%2FHow-we-work%2FOn-call%2FWhen-an-alert-comes.md");
    }

    [Test]
    public async Task A_page_whose_number_an_address_names_is_found()
    {
        using var fixtures = new DefaultFixtures();
        var (pages, place) = await OpenAsync(fixtures);
        var page = await pages.ReadPageAsync(place, "/New here?", default);

        await Assert.That(await pages.ReadPathAsync(place.Wiki, page.Id!.Value, default)).IsEqualTo("/New here?");
    }

    [Test]
    public async Task The_tree_shows_an_open_pages_level_below_it()
    {
        using var fixtures = new DefaultFixtures();
        var (pages, place) = await OpenAsync(fixtures);
        await pages.ReadLevelAsync(place, "/", default);
        await pages.ReadLevelAsync(place, "/How we work", default);

        var rows = WikiTree.Rows(p => pages.Level(place, p), new HashSet<string> { "/How we work", "/Orders" });

        await Assert.That(string.Join('|', rows.Take(5).Select(r => $"{r.Depth} {r.Page.Title}{(r.IsOpen ? " open" : "")}")))
            .IsEqualTo("0 Welcome|0 How we work open|1 Code review|1 On call|1 Releasing");
        await Assert.That(rows.Single(r => r.Page.Title == "Orders").IsOpen).IsTrue().Because("its level is on its way");
        await Assert.That(WikiTree.Above("/A/B/C")).IsEquivalentTo(["/A", "/A/B"]);
        await Assert.That(WikiTree.Above("/A")).IsEmpty();
    }
}
