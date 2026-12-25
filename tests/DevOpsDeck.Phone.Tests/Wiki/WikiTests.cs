using System.Net;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.Phone.Code;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Wiki;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.Phone.Tests.Wiki;

/// <summary>The wiki on the phone: what its tab, a page, a link and the search show, what they ask for, and what is kept.</summary>
public sealed class WikiTests
{
    private const string Wikis = "GET /fabrikam-sample/Sample Project/_apis/wiki/wikis";
    private const string Alert = "/How we work/On call/When an alert comes";
    private const string Everything = "/How we work/Releasing/What a page can hold";
    private const string Web = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/";
    private static readonly Guid _own = new("5a3c1e00-0000-4000-8000-000000000701");
    private static readonly Guid _handbook = new("5a3c1e00-0000-4000-8000-000000000702");
    private static readonly Guid _notes = new("5a3c1e00-0000-4000-8000-000000000703");

    private readonly WatchedPhone _watched = new();

    private static string PagesOf(Guid wiki) => $"{Wikis}/{wiki}/pages";

    [Test]
    public async Task The_tab_is_one_request_for_the_wikis_and_one_for_each_level_that_is_opened()
    {
        using var phone = _watched.Open();
        var wiki = phone.Session.Wiki;
        await wiki.OpenAsync();
        await Assert.That(_watched.Asked).IsEquivalentTo([Wikis, PagesOf(_own)]);
        await Assert.That(wiki.Place!.Name).IsEqualTo("Sample-Project.wiki");
        await Assert.That(wiki.Line).IsEqualTo(new PlaceLine(null, "Updated 09:00"));
        await Assert.That(wiki.Rows.Select(r => r.Page.Title).Take(3)).IsEquivalentTo(["Welcome", "How we work", "Orders"], CollectionOrdering.Matching);

        _watched.Clear();
        await wiki.ToggleAsync(wiki.Rows[1].Page);
        await Assert.That(_watched.Asked).IsEquivalentTo([PagesOf(_own)]);
        await Assert.That(wiki.Rows.Take(5).Select(r => (r.Page.Title, r.Depth))).IsEquivalentTo(
            [("Welcome", 0), ("How we work", 0), ("Code review", 1), ("On call", 1), ("Releasing", 1)], CollectionOrdering.Matching);

        // Closed and opened, and the tab come back to: nothing is read again.
        await wiki.ToggleAsync(wiki.Rows[1].Page);
        await wiki.ToggleAsync(wiki.Rows[1].Page);
        await wiki.OpenAsync();
        await Assert.That(_watched.Asked.Count).IsEqualTo(1);

        // Pulled down: the wikis, and each level in sight.
        _watched.Clear();
        await wiki.RefreshAsync();
        await Assert.That(_watched.Asked).IsEquivalentTo([Wikis, PagesOf(_own), PagesOf(_own)]);
        await Assert.That(phone.Unanswered).IsEmpty();
    }

    [Test]
    public async Task A_level_that_cannot_be_read_says_so_under_its_page()
    {
        var fails = false;
        using var phone = _watched.Open(_ => fails ? new(HttpStatusCode.InternalServerError) : null);
        var wiki = phone.Session.Wiki;
        await wiki.OpenAsync();
        fails = true;
        await wiki.ToggleAsync(wiki.Rows[1].Page);
        await Assert.That(wiki.Rows[1].Below!.Trouble!.Text).Contains("the wiki's pages could not be read");
        await Assert.That(wiki.Trouble).IsNull();
        await Assert.That(wiki.Rows[0].Below).IsNull();
    }

    [Test]
    public async Task The_place_is_called_by_what_is_in_it()
    {
        using var phone = _watched.Open();
        var place = phone.Session.CodePlace;
        await Assert.That(place.Name).IsEqualTo("Code, wiki");
        await place.OpenAsync();
        await Assert.That(place.Tabs).IsEquivalentTo([CodeTab.Code, CodeTab.Wiki], CollectionOrdering.Matching);
        await Assert.That(phone.Session.NameOf(Place.Code)).IsEqualTo("Code, wiki");
        await Assert.That(phone.Session.NameOf(Place.Sprints)).IsEqualTo("Sprints");
        await Assert.That(_watched.Asked.Count).IsEqualTo(2);

        // Come back to: neither is read again.
        await place.OpenAsync();
        await Assert.That(_watched.Asked.Count).IsEqualTo(2);
    }

    [Test]
    [Arguments(Pretend.NoWiki)]
    [Arguments(Pretend.NoWikiAccess)]
    public async Task Without_a_wiki_there_is_no_tab_also_after_a_restart(Pretend pretend)
    {
        using var phone = _watched.Open();
        phone.Pretends = pretend;
        var place = phone.Session.CodePlace;
        place.Show(CodeTab.Wiki);
        await place.OpenAsync();
        await Assert.That(place.Tabs).IsEquivalentTo([CodeTab.Code]);
        await Assert.That(place.Tab).IsEqualTo(CodeTab.Code);
        await Assert.That(place.Name).IsEqualTo("Code");
        await phone.Session.Wiki.Saving;

        // A link to a page goes to the browser: it would only say that.
        await Assert.That(phone.Session.ScreenFor(new Uri(Web + "Sample-Project.wiki?pagePath=/Welcome"))).IsNull();

        using var again = phone.Restarted();
        await again.Session.Wiki.ShowStoredAsync();
        await Assert.That(again.Session.CodePlace.Name).IsEqualTo("Code");

        // One was made: it is found when the place is opened.
        await again.Session.CodePlace.OpenAsync();
        await Assert.That(again.Session.CodePlace.Name).IsEqualTo("Code, wiki");
    }

    [Test]
    public async Task Without_the_permission_only_the_tab_is_lost_and_it_is_named()
    {
        using var phone = _watched.Open();
        phone.Pretends = Pretend.NoWikiScope;
        var place = phone.Session.CodePlace;
        place.Show(CodeTab.Wiki);
        await place.OpenAsync();
        await Assert.That(place.Tab).IsEqualTo(CodeTab.Wiki);
        await Assert.That(phone.Session.Wiki.Trouble!.Kind).IsEqualTo(TroubleKind.MissingScope);
        await Assert.That(phone.Session.Wiki.Trouble!.Text).Contains("Wiki: Read");
        place.Show(CodeTab.Code);
        await place.OpenAsync();
        await Assert.That(phone.Session.Code.Trouble).IsNull();
        await Assert.That(phone.Session.Code.Shown).IsNotEmpty();
        await Assert.That(phone.Session.ScreenFor(new Uri(Web + "Sample-Project.wiki?pagePath=/Welcome"))).IsNull();

        // Asked once, not at every visit.
        await Assert.That(_watched.Asked.Count(a => a == Wikis)).IsEqualTo(1);
    }

    [Test]
    public async Task Another_wiki_is_chosen_and_kept_and_nothing_of_a_page_is()
    {
        using var phone = _watched.Open();
        var wiki = phone.Session.Wiki;
        await wiki.OpenAsync();
        await Assert.That(wiki.Places.Select(p => p.Name)).IsEquivalentTo(
            ["Sample-Project.wiki", "Orders handbook · main", "Orders handbook · release/2.8", "Team notes"], CollectionOrdering.Matching);
        await wiki.ChooseAsync(wiki.Places[2]);
        await Assert.That(wiki.Rows.Select(r => r.Page.Title)).IsEquivalentTo(["Start here"]);
        await OpenAsync(phone, new(_handbook, "release/2.8", "/Start here"));
        await wiki.Saving;
        await phone.Store.InUse;
        var kept = WatchedPhone.TextIn(phone.Folder);
        await Assert.That(kept).DoesNotContain("Start here");
        await Assert.That(kept).DoesNotContain("handbook as it was");

        using var again = phone.Restarted();
        await again.Session.Wiki.ShowStoredAsync();
        await again.Session.Wiki.OpenAsync();
        await Assert.That(again.Session.Wiki.Place!.Name).IsEqualTo("Orders handbook · release/2.8");
    }

    [Test]
    public async Task A_wiki_without_pages_is_told_from_one_that_was_not_read()
    {
        using var phone = _watched.Open();
        var wiki = phone.Session.Wiki;
        await wiki.OpenAsync();
        await wiki.ChooseAsync(wiki.Places[^1]);
        await Assert.That(wiki.Root!.Value).IsEmpty();
        await Assert.That(wiki.Trouble).IsNull();
        await Assert.That(phone.Session.Wiki.Place!.Wiki.Id).IsEqualTo(_notes);
    }

    [Test]
    public async Task A_page_is_found_by_its_title_with_one_request_for_all_letters()
    {
        using var phone = _watched.Open();
        var wiki = phone.Session.Wiki;
        await wiki.OpenAsync();
        _watched.Clear();
        foreach (var typed in new[] { "o", "on", "on call", "on call when" })
        {
            await wiki.ShowAsync(typed);
        }

        await Assert.That(_watched.Asked).IsEquivalentTo([PagesOf(_own)]);
        await Assert.That(wiki.Found.Select(p => p.Path)).IsEquivalentTo([Alert]);
        await wiki.ShowAsync(string.Empty);
        await Assert.That(wiki.Found).IsEmpty();
        await Assert.That(wiki.IsFinding).IsFalse();
    }

    [Test]
    [Arguments(HttpStatusCode.InternalServerError)]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    [Arguments(null)]
    public async Task A_title_that_cannot_be_looked_for_says_so_and_is_tried_again_when_the_person_asks(HttpStatusCode? answer)
    {
        var fails = false;
        using var phone = _watched.Open(_ => !fails ? null : answer is { } status ? new(status) : throw new HttpRequestException("none"));
        var wiki = phone.Session.Wiki;
        await wiki.OpenAsync();
        await Assert.That(wiki.CanFindAgain).IsFalse();
        fails = true;
        _watched.Clear();
        foreach (var typed in new[] { "o", "on", "on call when" })
        {
            await wiki.ShowAsync(typed);
        }

        await Assert.That(_watched.Asked).IsEquivalentTo([PagesOf(_own)]);
        await Assert.That(wiki.Trouble!.Kind).IsEqualTo(answer is null ? TroubleKind.NoNetwork : TroubleKind.Other);
        await Assert.That(wiki.CanFindAgain).IsTrue();

        // It is about the finding: the tree is as it was.
        await wiki.ShowAsync(string.Empty);
        await Assert.That(wiki.Trouble).IsNull();
        await Assert.That(wiki.CanFindAgain).IsFalse();

        await wiki.ShowAsync("on call when");
        fails = false;
        _watched.Clear();
        await wiki.FindAgainAsync();
        await Assert.That(_watched.Asked).IsEquivalentTo([PagesOf(_own)]);
        await Assert.That(wiki.Trouble).IsNull();
        await Assert.That(wiki.Found.Select(p => p.Path)).IsEquivalentTo([Alert]);
    }

    [Test]
    public async Task Asked_to_wait_a_title_is_looked_for_after_the_wait()
    {
        var waits = false;
        using var phone = _watched.Open(_ => waits ? WatchedPhone.Wait() : null);
        var wiki = phone.Session.Wiki;
        await wiki.OpenAsync();
        waits = true;
        await wiki.ShowAsync("o");
        await Assert.That(wiki.Trouble!.Kind).IsEqualTo(TroubleKind.AskedToWait);
        await Assert.That(wiki.CanFindAgain).IsFalse();
        waits = false;
        _watched.Clear();
        await wiki.ShowAsync("on");
        await wiki.FindAgainAsync();
        await Assert.That(_watched.Asked).IsEmpty();

        _watched.Time.Advance(TimeSpan.FromHours(1));
        await wiki.ShowAsync("on call when");
        await Assert.That(_watched.Asked).IsEquivalentTo([PagesOf(_own)]);
        await Assert.That(wiki.Found.Select(p => p.Path)).IsEquivalentTo([Alert]);
    }

    [Test]
    public async Task Without_repositories_the_place_is_the_wiki_and_says_so_when_that_is_read()
    {
        using var phone = _watched.Open();
        phone.Pretends = Pretend.NoRepositories;
        var place = phone.Session.CodePlace;
        var drawn = place.Tabs;
        var names = new List<string>();
        place.Changed += () => names.Add(place.Name);
        await Assert.That(drawn).IsEquivalentTo([CodeTab.Code, CodeTab.Wiki], CollectionOrdering.Matching);
        await place.OpenAsync();
        await Assert.That(place.Tabs).IsEquivalentTo([CodeTab.Wiki]);
        await Assert.That(names[^1]).IsEqualTo("Wiki");

        // A tap on a tab that was drawn before that.
        place.Show(drawn[0]);
        await Assert.That(place.Tab).IsEqualTo(CodeTab.Wiki);
    }

    [Test]
    public async Task A_page_is_its_text_who_changed_it_and_what_it_mentions()
    {
        using var phone = _watched.Open();
        await phone.Session.Wiki.OpenAsync();
        _watched.Clear();
        var page = await OpenAsync(phone, new(_own, "wikiMain", Alert));
        await Assert.That(page.Title).IsEqualTo("When an alert comes");
        await Assert.That(page.Above).IsEqualTo("On call");
        await Assert.That(page.Outline.Select(h => h.Text)).IsEquivalentTo(["First five minutes", "How serious is it?", "Restart one app"], CollectionOrdering.Matching);
        await Assert.That(page.ChangedBy).Contains(", ");
        await Assert.That(page.Mentions.Find(App.Shared.Design.Markdown.MentionKind.WorkItem, 4113)).IsNotNull();
        await Assert.That(page.Address!.AbsoluteUri).IsEqualTo(Web + "Sample-Project.wiki?pagePath=%2FHow%20we%20work%2FOn%20call%2FWhen%20an%20alert%20comes");
        await Assert.That(_watched.Asked[0]).IsEqualTo(PagesOf(_own));
        await Assert.That(_watched.Asked.Count(a => a.EndsWith("/commits", StringComparison.Ordinal))).IsEqualTo(1);

        // Closed and opened again within five minutes: its text is not read again, nor who changed it.
        phone.Session.Keep([]);
        _watched.Clear();
        await OpenAsync(phone, new(_own, "wikiMain", Alert));
        await Assert.That(_watched.Asked.Where(a => a.Contains("/wiki/", StringComparison.Ordinal) || a.EndsWith("/commits", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(phone.Unanswered).IsEmpty();
    }

    [Test]
    public async Task The_pages_below_come_once()
    {
        using var phone = _watched.Open();
        var billing = await OpenAsync(phone, new(_own, "wikiMain", "/Billing"));
        await Assert.That(billing.Below.Select(b => b.Title)).IsEquivalentTo(["Reminders", "How invoice numbers are made"], CollectionOrdering.Matching);
        await Assert.That(billing.ScreenOf(billing.Below[0])).IsEqualTo(new WikiPageScreen(_own, "wikiMain", "/Billing/Reminders"));

        // Its text lists them.
        await Assert.That((await OpenAsync(phone, new(_own, "wikiMain", "/How we work"))).Below).IsEmpty();
    }

    [Test]
    public async Task Without_network_a_page_read_before_stays_and_says_from_when_it_is()
    {
        var fails = false;
        using var phone = _watched.Open(_ => fails ? throw new HttpRequestException("none") : null);
        await OpenAsync(phone, new(_own, "wikiMain", Alert));
        phone.Session.Keep([]);
        fails = true;
        _watched.Time.Advance(TimeSpan.FromMinutes(6));
        var page = await OpenAsync(phone, new(_own, "wikiMain", Alert));
        await Assert.That(page.Content.Value).IsNotNull();
        await Assert.That(page.Trouble!.Kind).IsEqualTo(TroubleKind.NoNetwork);
        await Assert.That(page.OldSince).IsEqualTo("As it was read at 09:00.");

        var other = await OpenAsync(phone, new(_own, "wikiMain", "/Welcome"));
        await Assert.That(other.Content.Value).IsNull();
        await Assert.That(other.OldSince).IsNull();
    }

    [Test]
    public async Task A_page_that_is_gone_and_a_wiki_that_is_gone_are_said()
    {
        using var phone = _watched.Open(path => path.EndsWith("/pages", StringComparison.Ordinal) ? new(HttpStatusCode.NotFound) : null);
        await Assert.That((await OpenAsync(phone, new(_own, "wikiMain", "/Not/Here"))).Trouble!.Text).StartsWith("This page is not in the wiki");
        var elsewhere = await OpenAsync(phone, new(Guid.NewGuid(), null, "/Welcome"));
        await Assert.That(elsewhere.IsNotHere).IsTrue();
        await Assert.That(elsewhere.Address).IsNull();
    }

    [Test]
    public async Task Pictures_that_the_token_may_not_read_are_said_once()
    {
        using var phone = _watched.Open(path => path.EndsWith("/items", StringComparison.Ordinal) ? new(HttpStatusCode.Forbidden) : null);
        var page = await OpenAsync(phone, new(_own, "wikiMain", Everything));
        var picture = page.Addresses!.Resolve("/.attachments/order-search.png", isImage: true);
        await Assert.That(page.PicturesTrouble).IsNull();
        await Assert.That(async () => await page.Pictures!.OpenAsync(new Uri(picture!), CancellationToken.None)).Throws<AzureDevOps.AdoApiException>();
        await Assert.That(page.PicturesTrouble).Contains("Code (Read)");
        await Assert.That(page.Trouble).IsNull();

        // One of another host is never asked for.
        _watched.Clear();
        await Assert.That(async () => await page.Pictures!.OpenAsync(new Uri("https://example.test/a.png"), CancellationToken.None)).Throws<NotSupportedException>();
        await Assert.That(_watched.Asked).IsEmpty();
    }

    [Test]
    public async Task A_link_to_a_heading_of_the_page_itself_goes_there()
    {
        using var phone = _watched.Open();
        var page = await OpenAsync(phone, new(_own, "wikiMain", Everything));
        var headings = page.Content.Value!.Document.Headings;
        foreach (var (link, heading) in new[] { ("People and work items", "People and work items"), ("further down", "Formulas") })
        {
            await Assert.That(page.Follow(Drawn(page, link))).IsTypeOf<WikiStep.Within>()
                .And.Satisfies(w => headings[w!.Heading!.Value].Text == heading);
        }

        await Assert.That(page.Follow(new(page.Address!.AbsoluteUri + "#not-here"))).IsEqualTo(new WikiStep.Within(null));
    }

    [Test]
    public async Task A_link_in_a_page_leads_to_a_heading_another_page_or_the_browser()
    {
        using var phone = _watched.Open();
        var page = await OpenAsync(phone, new(_own, "wikiMain", Alert));
        await Assert.That(page.Follow(Link(page, "/How-we-work/Releasing"))).IsEqualTo(new WikiStep.ToPage(new WikiPageScreen(_own, "wikiMain", "/How we work/Releasing")));
        await Assert.That(page.Follow(Link(page, "./Who-to-call.md"))).IsEqualTo(new WikiStep.ToPage(new WikiPageScreen(_own, "wikiMain", "/How we work/On call/Who to call")));

        // A page's own address stands under what the app does not draw: never the same page once more.
        await Assert.That(page.Follow(page.Address!)).IsEqualTo(new WikiStep.InBrowser());
        await Assert.That(page.Follow(new Uri(Web + "Gone.wiki?pagePath=/a"))).IsEqualTo(new WikiStep.InBrowser());
        await Assert.That(page.Follow(new Uri("https://status.example.test/orders"))).IsEqualTo(new WikiStep.Elsewhere());
        await Assert.That(page.Follow(new Uri("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4102"))).IsEqualTo(new WikiStep.Elsewhere());
    }

    [Test]
    public async Task A_link_by_name_opens_at_once_when_the_wikis_are_known()
    {
        using var phone = _watched.Open();
        var link = new Uri(Web + "Orders%20handbook?pagePath=/guides/Running%20it&wikiVersion=GBmain");
        var waiting = phone.Session.ScreenFor(link);
        await Assert.That(waiting).IsEqualTo(new WikiLinkScreen("Orders handbook", "/guides/Running it", null, "main", null));

        var page = phone.Session.WikiLink((WikiLinkScreen)waiting!);
        await page.OpenAsync();
        var found = new WikiPageScreen(_handbook, "main", "/guides/Running it");
        await Assert.That(page.Found).IsEqualTo(found);
        await Assert.That(_watched.Asked).IsEquivalentTo([Wikis]);
        await Assert.That(phone.Session.ScreenFor(link)).IsEqualTo(found);

        // Another branch, and a wiki that is not there: only the browser has them.
        await Assert.That(phone.Session.ScreenFor(new Uri(Web + "Orders%20handbook?pagePath=/a&wikiVersion=GBgone"))).IsNull();
        await Assert.That(phone.Session.ScreenFor(new Uri(Web + "Gone.wiki?pagePath=/a"))).IsNull();
    }

    [Test]
    public async Task A_link_that_names_no_wiki_of_the_project_says_it_is_not_here()
    {
        using var phone = _watched.Open();
        var page = phone.Session.WikiLink(new("Gone.wiki", "/a", null, null, null));
        await Assert.That(page.IsNotHere).IsFalse();
        await page.OpenAsync();
        await Assert.That(page.IsNotHere).IsTrue();
        await Assert.That(page.Address!.AbsoluteUri).IsEqualTo(Web + "Gone.wiki?pagePath=%2Fa");
    }

    [Test]
    public async Task A_wiki_that_was_not_there_is_looked_for_again_when_the_person_pulls_down()
    {
        var isShared = false;
        using var phone = _watched.Open(path => !isShared && path.EndsWith("/_apis/wiki/wikis", StringComparison.Ordinal)
            ? new(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"count":1,"value":[{"id":"{{_notes}}","name":"Team notes","type":"projectWiki","mappedPath":"/","versions":[{"version":"wikiMain"}]}]}""", System.Text.Encoding.UTF8, "application/json"),
            }
            : null);
        var page = phone.Session.WikiLink(new("Sample-Project.wiki", Alert, null, null, null));
        await page.OpenAsync();
        await Assert.That(page.IsNotHere).IsTrue();

        // Shown again: not asked. Pulled down: the list of wikis, and nothing of them.
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();
        await page.RefreshAsync();
        await Assert.That(_watched.Asked).IsEquivalentTo([Wikis]);
        await Assert.That(page.IsNotHere).IsTrue();
        isShared = true;
        await page.RefreshAsync();
        await Assert.That(page.Found).IsEqualTo(new WikiPageScreen(_own, "wikiMain", Alert));
    }

    [Test]
    public async Task A_link_with_a_number_is_one_request_more()
    {
        using var phone = _watched.Open(path => path.EndsWith("/pages/43", StringComparison.Ordinal)
            ? new(HttpStatusCode.OK) { Content = new StringContent($$"""{"id":43,"path":"{{Alert}}"}""", System.Text.Encoding.UTF8, "application/json") }
            : path.EndsWith("/pages/99", StringComparison.Ordinal) ? new(HttpStatusCode.NotFound) : null);
        var page = phone.Session.WikiLink(new("Sample-Project.wiki", null, 43, null, "restart-one-app"));
        await page.OpenAsync();
        await Assert.That(page.Found).IsEqualTo(new WikiPageScreen(_own, "wikiMain", Alert, "restart-one-app"));
        await Assert.That(_watched.Asked).IsEquivalentTo([Wikis, PagesOf(_own) + "/43"]);

        var gone = phone.Session.WikiLink(new("Sample-Project.wiki", null, 99, null, null));
        await gone.OpenAsync();
        await Assert.That(gone.Found).IsNull();
        await Assert.That(gone.Trouble!.Text).StartsWith("This page is not in the wiki");
        await Assert.That(gone.Address!.AbsoluteUri).IsEqualTo(Web + "Sample-Project.wiki/99");
    }

    [Test]
    public async Task A_link_to_a_wiki_alone_is_its_first_page()
    {
        using var phone = _watched.Open();
        var page = phone.Session.WikiLink(new("sample-project.WIKI", null, null, null, null));
        await page.OpenAsync();
        await Assert.That(page.Found).IsEqualTo(new WikiPageScreen(_own, "wikiMain", "/Welcome"));
        var empty = phone.Session.WikiLink(new("Team notes", null, null, null, null));
        await empty.OpenAsync();
        await Assert.That(empty.Found).IsNull();
        await Assert.That(empty.Trouble).IsNotNull();
    }

    [Test]
    public async Task The_search_asks_when_the_person_does_and_shows_where_the_words_are()
    {
        using var phone = _watched.Open();
        await phone.Session.Wiki.OpenAsync();
        _watched.Clear();
        var search = phone.Session.WikiSearch();
        search.Type("invoice");
        await Assert.That(_watched.Asked).IsEmpty();
        await search.AskAsync();
        await Assert.That(_watched.Asked.Single()).EndsWith("/_apis/search/wikisearchresults");
        var hit = search.Found.Value!.Pages[0];
        await Assert.That(hit.Text).IsNotNull();
        await Assert.That(hit.Text!.Substring(hit.Words[0].Start, hit.Words[0].Length)).IsEqualTo("invoice").IgnoringCase();
        await Assert.That(hit.Opens).IsTypeOf<WikiPageScreen>();

        search.Type("invoices");
        await Assert.That(search.Found.Value).IsNull();
        search.Type("nothing at all");
        await search.AskAsync();
        await Assert.That(search.Found.Value!.Pages).IsEmpty();
        await Assert.That(search.Found.Value!.Note).IsNotNull();

        // Closed with its screen, and its text with it.
        phone.Session.Keep([]);
        await Assert.That(search.Text).IsEmpty();
        await Assert.That(phone.Session.WikiSearch()).IsNotEqualTo(search);
    }

    [Test]
    public async Task A_search_the_token_may_not_do_names_the_permission()
    {
        using var phone = _watched.Open();
        phone.Pretends = Pretend.NoWikiScope;
        var search = phone.Session.WikiSearch();
        search.Type("invoice");
        await search.AskAsync();
        await Assert.That(search.Found.Trouble!.Text).Contains("Wiki: Read");
    }

    [Test]
    public async Task Being_asked_to_wait_stops_every_read_of_the_wiki()
    {
        var waits = false;
        using var phone = _watched.Open(_ => waits ? WatchedPhone.Wait() : null);
        var wiki = phone.Session.Wiki;
        await wiki.OpenAsync();
        waits = true;
        await wiki.ToggleAsync(wiki.Rows[1].Page);
        _watched.Clear();
        await wiki.ToggleAsync(wiki.Rows[2].Page);
        var page = await OpenAsync(phone, new(_own, "wikiMain", Alert));
        await Assert.That(_watched.Asked).IsEmpty();
        await Assert.That(page.Trouble!.Kind).IsEqualTo(TroubleKind.AskedToWait);
    }

    /// <summary>The link of that name as the text shown has it: what a tap on it carries.</summary>
    private static Uri Drawn(WikiReadPage page, string name) =>
        Link(page, Regex.Match(page.Content.Value!.Document.Markdown, $@"\[{Regex.Escape(name)}\]\((?<to>[^)]+)\)").Groups["to"].Value);

    private static Uri Link(WikiReadPage page, string written) =>
        new(page.Addresses!.Resolve(written, isImage: false)!);

    private static async Task<WikiReadPage> OpenAsync(InventedPhone phone, WikiPageScreen screen)
    {
        var page = phone.Session.WikiPage(screen);
        await page.OpenAsync();
        return page;
    }
}
