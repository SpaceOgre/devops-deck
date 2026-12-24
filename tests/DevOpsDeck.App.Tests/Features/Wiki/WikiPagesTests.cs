using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Tests.Support;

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

        await Assert.That(string.Join('|', level.Select(p => p.Title))).IsEqualTo("Welcome|How we work|Orders|Search|Billing|Release notes|New here?");
        await Assert.That(string.Join('|', level.Where(p => p.HasSubPages).Select(p => p.Title))).IsEqualTo("How we work|Orders|Search|Billing|Release notes");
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
        await Assert.That(pages.IsFresh(page)).IsTrue();
        fixtures.Time.Advance(WikiPages.MaxAge);
        await Assert.That(pages.IsFresh(page)).IsFalse();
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
