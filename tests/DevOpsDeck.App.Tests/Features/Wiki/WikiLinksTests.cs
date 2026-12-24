using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Wiki;

/// <summary>What an address in a page, and a page's own web address, mean.</summary>
public sealed class WikiLinksTests
{
    private const string Host = "https://dev.azure.com/fabrikam-sample/Sample%20Project/";

    private static readonly WikiSource _own = new(Guid.Parse("5a3c1e00-0000-4000-8000-000000000701"), "Sample-Project.wiki", false, Guid.Parse("5a3c1e00-0000-4000-8000-000000000701"), "/", ["wikiMain"]);
    private static readonly WikiSource _code = new(Guid.Parse("5a3c1e00-0000-4000-8000-000000000702"), "Handbook", true, Guid.Parse("5a3c1e00-0000-4000-8000-000000000501"), "/docs", ["main", "release/2.8"]);

    [Test]
    [Arguments("/Orders/Order-states", "/Orders/Order states", null)]
    [Arguments("/Orders/Order%20states.md", "/Orders/Order states", null)]
    [Arguments("/Orders/Order-states#who-moves-it%3F", "/Orders/Order states", "who-moves-it?")]
    [Arguments("Who-to-call", "/How we work/On call/Who to call", null)]
    [Arguments("./Who-to-call.md", "/How we work/On call/Who to call", null)]
    [Arguments("../Releasing", "/How we work/Releasing", null)]
    [Arguments("/A%2Db/New-here%3F", "/A-b/New here?", null)]
    [Arguments("/Notes/v2.8", "/Notes/v2.8", null)]
    [Arguments("/Tools/Node.js", "/Tools/Node.js", null)]
    [Arguments("/Tools/Vue.js.md", "/Tools/Vue.js", null)]
    [Arguments("/Orders/Order-states?anchor=who-moves-it", "/Orders/Order states", "who-moves-it")]
    [Arguments("/Orders/Order-states?anchor=not-this#this", "/Orders/Order states", "this")]
    public async Task A_link_names_a_page(string url, string path, string? anchor)
    {
        using var fixtures = new DefaultFixtures();
        var links = new WikiLinks(fixtures.Connection, new WikiPlace(_own, "wikiMain"), new WikiPageRef("/How we work/On call/When an alert comes", "/How-we-work/On-call/When-an-alert-comes.md", false));

        var read = WikiAddress.Read(fixtures.Connection, new Uri(links.Resolve(url, isImage: false)!));

        await Assert.That(read).IsEqualTo(new WikiLink("Sample-Project.wiki", path, null, "wikiMain", anchor));
    }

    // An ending names a file only as far as the pages that were read allow it.
    [Test]
    [Arguments("/Tools/Node.js", null, true)]
    [Arguments("/Tools/Node.js", true, true)]
    [Arguments("/Tools/build.js", false, false)]
    [Arguments("/Tools/plan.pdf", null, false)]
    [Arguments("/Tools/How-we-write-a.pdf", true, true)]
    [Arguments("/Tools/v2.8", false, true)]
    [Arguments("/.attachments/Node.js", true, false)]
    public async Task A_title_may_end_as_a_file_does(string url, bool? known, bool isPage)
    {
        using var fixtures = new DefaultFixtures();
        var links = new WikiLinks(fixtures.Connection, new WikiPlace(_own, "wikiMain"), new WikiPageRef("/A", "/A.md", false), _ => known);

        await Assert.That(links.Resolve(url, isImage: false)!.Contains("/_wiki/", StringComparison.Ordinal)).IsEqualTo(isPage);
    }

    [Test]
    [Arguments("../../../../x")]
    [Arguments("//elsewhere.test/x")]
    [Arguments("\\\\elsewhere\\x")]
    [Arguments("?x=1")]
    public async Task A_link_out_of_the_wiki_is_no_link(string url)
    {
        using var fixtures = new DefaultFixtures();
        var links = new WikiLinks(fixtures.Connection, new WikiPlace(_own, "wikiMain"), new WikiPageRef("/A/B", "/A/B.md", false));

        await Assert.That(links.Resolve(url, isImage: false)).IsNull();
        await Assert.That(links.Resolve(url, isImage: true)).IsNull();
    }

    [Test]
    [Arguments("#here", "#here")]
    [Arguments("https://example.test/a", "https://example.test/a")]
    [Arguments("mailto:someone@example.test", "mailto:someone@example.test")]
    [Arguments("javascript:alert(1)", "javascript:alert(1)")]
    public async Task Other_addresses_are_left_to_the_rule_of_every_text(string url, string expected)
    {
        using var fixtures = new DefaultFixtures();

        await Assert.That(new WikiLinks(fixtures.Connection, new WikiPlace(_own, "wikiMain"), new WikiPageRef("/A", null, false)).Resolve(url, false)).IsEqualTo(expected);
    }

    [Test]
    public async Task A_picture_is_a_file_of_the_wikis_repository_and_a_document_opens_on_the_web()
    {
        using var fixtures = new DefaultFixtures();
        var own = new WikiLinks(fixtures.Connection, new WikiPlace(_own, "wikiMain"), new WikiPageRef("/A/B", "/A/B.md", false));
        var code = new WikiLinks(fixtures.Connection, new WikiPlace(_code, "release/2.8"), new WikiPageRef("/guides/Run", "/docs/guides/Run.md", false));

        await Assert.That(own.Resolve("/.attachments/a%20b.png", true)).IsEqualTo(
            Host + "_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000701/items?versionDescriptor.versionType=branch&versionDescriptor.version=wikiMain&path=%2F.attachments%2Fa%20b.png");
        await Assert.That(code.Resolve("../pictures/x.png", true)).EndsWith("version=release%2F2.8&path=%2Fdocs%2Fpictures%2Fx.png");
        await Assert.That(code.Resolve("/.attachments/x.png", true)).EndsWith("&path=%2Fdocs%2F.attachments%2Fx.png");
        await Assert.That(own.Resolve("/.attachments/list.pdf", false)).IsEqualTo(
            Host + "_git/5a3c1e00-0000-4000-8000-000000000701?path=%2F.attachments%2Flist.pdf&version=GBwikiMain");
    }

    [Test]
    [Arguments("_wiki/wikis/Handbook?pagePath=%2FGuides%2FSet%20up", "/Guides/Set up", null, null)]
    [Arguments("_wiki/wikis/Handbook/12/Set-up", null, 12, null)]
    [Arguments("_wiki/wikis/Handbook/12", null, 12, null)]
    [Arguments("_wiki/wikis/5a3c1e00-0000-4000-8000-000000000702?wikiVersion=GBmain&pagePath=/A", "/A", null, "main")]
    [Arguments("_wiki/wikis/Handbook", null, null, null)]
    public async Task A_web_address_is_read(string address, string? path, int? id, string? branch)
    {
        using var fixtures = new DefaultFixtures();

        var link = WikiAddress.Read(fixtures.Connection, new Uri(Host + address))!;

        await Assert.That((link.Path, link.PageId, link.Branch)).IsEqualTo((path, id, branch));
        await Assert.That(link.PlaceIn(new WikiList([_own, _code]))).IsEqualTo(new WikiPlace(_code, "main"));
    }

    [Test]
    [Arguments("https://dev.azure.com/fabrikam-sample/Elsewhere/_wiki/wikis/Handbook/12")]
    [Arguments("https://dev.azure.com/another/Sample%20Project/_wiki/wikis/Handbook/12")]
    [Arguments("https://example.test/fabrikam-sample/Sample%20Project/_wiki/wikis/Handbook/12")]
    [Arguments(Host + "_wiki/wikis/Handbook/Set-up")]
    [Arguments(Host + "_wiki/wikis/Handbook/12/Set-up/more")]
    [Arguments(Host + "_wiki/wikis/Hand%2Fbook/12")]
    [Arguments(Host + "_wiki/wikis/Handbook?wikiVersion=GTv1&pagePath=/A")]
    [Arguments(Host + "_git/orders-api")]
    public async Task An_address_that_is_not_understood_is_none(string address)
    {
        using var fixtures = new DefaultFixtures();

        await Assert.That(WikiAddress.Read(fixtures.Connection, new Uri(address))).IsNull();
    }
}
