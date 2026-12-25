using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Links;

namespace DevOpsDeck.Phone.Tests.Links;

/// <summary>What an address or a shared text opens, worked out from the text alone.</summary>
public sealed class LinkScreensTests
{
    private const string Project = "https://dev.azure.com/fabrikam-sample/Sample%20Project";
    private const string Old = "https://fabrikam-sample.visualstudio.com";
    private const string Wrapped = "https://eur01.safelinks.protection.outlook.com/?url=https%3A%2F%2Fdev.azure.com%2Ffabrikam-sample%2FSample%2520Project%2F_workitems%2Fedit%2F4102&data=05%7C02&sdata=x%3D&reserved=0";

    private static readonly PhoneConnection _saved = new("https://dev.azure.com/fabrikam-sample/", "Sample Project", new("5f0c3f0e-1111-4222-8333-444455556666"), "Web", Guid.NewGuid());

    public static IEnumerable<Func<(string, Screen?)>> Addresses() =>
    [
        () => ($"{Project}/_workitems/edit/4102", new WorkItemScreen(4102)),
        () => ($"{Project}/_workitems/edit/4102/?src=WorkItemMention#comment-3", new WorkItemScreen(4102)),
        () => ("https://dev.azure.com/fabrikam-sample/_workitems/edit/4102", new WorkItemScreen(4102)),
        () => ("https://dev.azure.com/FABRIKAM-sample/sample%20project/_workitems/edit/4102", new WorkItemScreen(4102)),
        () => ($"https://dev.azure.com/fabrikam-sample/{_saved.ProjectId}/_workitems/edit/4102", new WorkItemScreen(4102)),
        () => ($"{Old}/Sample%20Project/_workitems/edit/4102", new WorkItemScreen(4102)),
        () => ($"{Old}/DefaultCollection/Sample%20Project/_git/web/pullrequest/4821", new PullRequestScreen(4821)),
        () => ($"{Project}/_git/web/pullrequest/4821", new PullRequestScreen(4821)),
        () => ($"{Project}/_git/web/pullrequest/4821?_a=files", new PullRequestScreen(4821, PullRequestTab.Files)),
        () => ($"{Project}/_git/web/pullrequest/4821?_a=files&path=%2Fsrc%2FRetry.cs", new FileScreen(4821, "/src/Retry.cs")),
        () => ($"{Project}/_git/web", new CodeLinkScreen("web", null, "/")),
        () => ($"{Project}/_git/web?path=%2Fsrc%2FRetry.cs&version=GBrelease%2F1&_a=contents", new CodeLinkScreen("web", "release/1", "/src/Retry.cs")),
        () => ($"{Project}/_git/web?path=/src/Retry.cs", new CodeLinkScreen("web", null, "/src/Retry.cs")),
        () => (Wrapped, new WorkItemScreen(4102)),
        () => ($"{Project}/_build/results?buildId=120345", new RunScreen(120345)),
        () => ($"{Project}/_build/results?buildId=120345&view=logs&j=11111111-1111-1111-1111-111111111111", new RunScreen(120345)),
        () => ($"{Old}/Sample%20Project/_build/results?view=results&buildId=120345", new RunScreen(120345)),
        () => ($"{Project}/_wiki/wikis/Guide/12/On-call", new WikiLinkScreen("Guide", null, 12, null, null)),
        () => ($"{Project}/_wiki/wikis/Guide/12", new WikiLinkScreen("Guide", null, 12, null, null)),
        () => ($"{Project}/_wiki/wikis/Guide?pagePath=%2FHow%20we%20work%2FOn%20call&wikiVersion=GBmain#who", new WikiLinkScreen("Guide", "/How we work/On call", null, "main", "who")),
        () => ($"{Old}/Sample%20Project/_wiki/wikis/Guide?pagePath=/On%20call", new WikiLinkScreen("Guide", "/On call", null, null, null)),
        () => ($"{Old}/DefaultCollection/Sample%20Project/_wiki/wikis/Guide/12/On-call", new WikiLinkScreen("Guide", null, 12, null, null)),
        () => ($"{Project}/_wiki/wikis/Guide", new WikiLinkScreen("Guide", null, null, null, null)),
        () => ($"{Project}/_wiki/wikis/Guide?pagePath=/", new WikiLinkScreen("Guide", null, null, null, null)),

        // For the browser: what has no screen, and what is not of this project.
        () => ($"{Project}/_git/web?path=%2Fa.cs&version=GTv1", null),
        () => ($"{Project}/_git/web?path=%2Fa.cs&version=GC1111111111111111111111111111111111111111", null),
        () => ($"{Project}/_git/web?path=%2Fa.cs&version=GB", null),
        () => ($"{Project}/_build/results", null),
        () => ($"{Project}/_build/results?buildId=", null),
        () => ($"{Project}/_build/results?buildId=0", null),
        () => ($"{Project}/_build/results?buildId=-3", null),
        () => ($"{Project}/_build/results?buildId=99999999999999999999", null),
        () => ($"{Project}/_build/results?buildId=12;drop", null),
        () => ($"{Project}/_build?definitionId=12", null),
        () => ("https://dev.azure.com/fabrikam-sample/Platform/_build/results?buildId=120345", null),
        () => ("https://dev.azure.com/fabrikam-sample/Platform/_workitems/edit/4102", null),
        () => ("https://dev.azure.com/fabrikam-sample/Platform/_git/web", null),
        () => ("https://dev.azure.com/fabrikam/Sample%20Project/_workitems/edit/4102", null),
        () => ("https://fabrikam.visualstudio.com/Sample%20Project/_workitems/edit/4102", null),
        () => ("https://dev.azure.com/fabrikam-sample/Platform/_wiki/wikis/Guide/12", null),
        () => ("https://dev.azure.com/fabrikam/Sample%20Project/_wiki/wikis/Guide/12", null),
        () => ($"{Project}/_wiki", null),
        () => ($"{Project}/_wiki/wikis", null),
        () => ($"{Project}/_wiki/wikis/Guide/12;drop", null),
        () => ($"{Project}/_wiki/wikis/Guide/12/On-call/more", null),
        () => ($"{Project}/_wiki/wikis/Guide?pagePath=/a&wikiVersion=GTv1", null),
        () => ($"{Project}/_wiki/wikis/Guide?pagePath=/a&wikiVersion=GC1111111111111111111111111111111111111111", null),

        // Look-alikes, and what is no number.
        () => ("https://dev.azure.com.evil.test/fabrikam-sample/Sample%20Project/_workitems/edit/4102", null),
        () => ("https://dev.azure.com.evil.test/fabrikam-sample/Sample%20Project/_wiki/wikis/Guide/12", null),
        () => ("https://dev.azure.com@evil.test/fabrikam-sample/Sample%20Project/_wiki/wikis/Guide/12", null),
        () => ("https://evil-dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4102", null),
        () => ("https://dev.azure.com@evil.test/fabrikam-sample/Sample%20Project/_workitems/edit/4102", null),
        () => ("https://someone@dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4102", null),
        () => ("https://a.fabrikam-sample.visualstudio.com/Sample%20Project/_workitems/edit/4102", null),
        () => ("http://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4102", null),
        () => ("https://dev.azure.com:8443/fabrikam-sample/Sample%20Project/_workitems/edit/4102", null),
        () => ("https://dev.azure.com/fabrikam-sample/../another/Sample%20Project/_workitems/edit/4102", null),
        () => ("https://dev.azure.com/fabrikam-sample/Sample%20Project%2F_workitems/edit/4102", null),
        () => ($"{Project}/_workitems/edit/99999999999999999999", null),
        () => ($"{Project}/_workitems/edit/-1", null),
        () => ($"{Project}/_workitems/edit/4102;drop", null),
        () => ("https://safelinks.protection.outlook.com.evil.test/?url=https%3A%2F%2Fdev.azure.com%2Ffabrikam-sample%2F_workitems%2Fedit%2F4102", null),
        () => ("https://eur01.safelinks.protection.outlook.com/?data=1", null),
        () => ("javascript:alert(1)", null),
        () => ("not an address", null),
        () => ("", null),
    ];

    [Test]
    [MethodDataSource(nameof(Addresses))]
    public async Task A_tapped_address_has_its_screen_or_the_browser(string address, Screen? screen) =>
        await Assert.That(LinkText.Tapped(address).Select(a => LinkScreens.For(a, _saved)).FirstOrDefault()).IsEqualTo(screen);

    /// <summary>The old form of the organisation's address is as good when it is the one the phone is connected with.</summary>
    [Test]
    public async Task Both_forms_of_an_organisation_are_the_same_one() =>
        await Assert.That(LinkScreens.For(new Uri($"{Project}/_workitems/edit/4102"), _saved with { Organisation = Old + "/" })).IsEqualTo(new WorkItemScreen(4102));

    [Test]
    [Arguments("https://dev.azure.com/fabrikam-sample/Platform/_workitems/edit/4102", true)]
    [Arguments("https://fabrikam.visualstudio.com/", true)]
    [Arguments("https://dev.azure.com/", false)]
    [Arguments("https://visualstudio.com/a", false)]
    [Arguments("https://dev.azure.com.evil.test/a/b", false)]
    [Arguments("https://dev.azure.com@evil.test/a/b", false)]
    public async Task An_address_of_Azure_DevOps_is_told_from_a_look_alike(string address, bool isOne) =>
        await Assert.That(LinkScreens.IsAzureDevOps(new Uri(address))).IsEqualTo(isOne);

    [Test]
    [Arguments($"See {Project}/_workitems/edit/4102.", 1)]
    [Arguments($"Fix the export ({Project}/_workitems/edit/4102)", 1)]
    [Arguments($"Fix the export\n{Project}/_workitems/edit/4102\n\nSent from my phone", 1)]
    [Arguments($"<{Project}/_workitems/edit/4102>, please!", 1)]
    [Arguments($"https://example.com/a and {Project}/_workitems/edit/4102 and {Project}/_workitems/edit/4110", 3)]
    [Arguments($"Mail: {Wrapped}", 1)]
    public async Task A_shared_text_is_searched_for_addresses(string text, int count)
    {
        var found = LinkText.Shared(text);
        await Assert.That(found.Count).IsEqualTo(count);
        await Assert.That(found.Select(a => LinkScreens.For(a, _saved)).First(s => s is not null)).IsEqualTo(new WorkItemScreen(4102));
    }

    [Test]
    public async Task A_bracket_of_the_address_itself_stays() =>
        await Assert.That(LinkText.Shared($"({Project}/_git/web?path=/a(1).md)").Single().AbsoluteUri).EndsWith("/a(1).md");

    /// <summary>Only what the text around an address put at its end is taken away.</summary>
    [Test]
    [Arguments("see {0}", "/src/__tests__")]
    [Arguments("see {0}.", "/src/__tests__")]
    [Arguments("*{0}*", "/src/__tests__")]
    [Arguments("_{0}_", "/src/__tests__")]
    [Arguments("**{0}**, then", "/src/a*")]
    [Arguments("**_{0}_**!", "/src/a")]
    [Arguments("[{0}]", "/src/a[1]")]
    [Arguments("({0}).", "/src/a(1)")]
    [Arguments("[the file]({0})", "/src/a")]
    [Arguments("({{{0}}})", "/src/a")]
    public async Task What_an_address_ends_in_itself_stays(string text, string path)
    {
        var shared = LinkText.Shared(string.Format(System.Globalization.CultureInfo.InvariantCulture, text, $"{Project}/_git/web?path={path}")).Single();
        await Assert.That(LinkScreens.For(shared, _saved)).IsEqualTo(new CodeLinkScreen("web", null, path));
    }

    [Test]
    public async Task Any_number_of_brackets_after_it_are_the_text_s()
    {
        var link = $"{Project}/_workitems/edit/4102";
        await Assert.That(LinkText.Shared(link + new string(')', LinkText.MaxAddress - link.Length)).Single().AbsoluteUri).IsEqualTo(link);
    }

    /// <summary>.NET makes an address of such a host and throws when its IDN form is read: it is none, tapped, shared or wrapped.</summary>
    [Test]
    [Arguments("\u200C")]
    [Arguments("\u200D")]
    [Arguments("\uFFFD")]
    public async Task A_host_that_is_none_is_no_address(string odd)
    {
        foreach (var bad in new[] { $"https://a{odd}.test/x", $"https://dev.azure.com{odd}/fabrikam-sample/_workitems/edit/4102", $"https://fabrikam-sample{odd}.visualstudio.com/_workitems/edit/4102" })
        {
            var wrapped = $"https://eur01.safelinks.protection.outlook.com/?url={Uri.EscapeDataString(bad)}&data=1";
            foreach (var address in new[] { bad, wrapped })
            {
                await Assert.That(LinkText.Tapped(address)).IsEmpty();
                await Assert.That(LinkText.Shared($"See {address} and {Project}/_workitems/edit/4102").Single().AbsoluteUri).IsEqualTo($"{Project}/_workitems/edit/4102");
            }

            await Assert.That(LinkScreens.IsAzureDevOps(new Uri(bad))).IsFalse();
            await Assert.That(LinkScreens.For(new Uri(bad), _saved)).IsNull();
        }
    }

    /// <summary>What the look ends in could be cut to another number, so it is none.</summary>
    [Test]
    public async Task A_very_long_text_is_read_to_a_limit_and_never_through_a_number()
    {
        var link = $"{Project}/_workitems/edit/4102";
        var cut = new string(' ', LinkText.MaxText - link.Length + 2) + link;
        await Assert.That(LinkText.Shared(cut)).IsEmpty();
        await Assert.That(LinkText.Shared(new string(' ', LinkText.MaxText - link.Length) + link).Count).IsEqualTo(1);
        await Assert.That(LinkText.Shared(link + " " + new string('x', 1_000_000)).Count).IsEqualTo(1);
        await Assert.That(LinkText.Shared("https://" + new string(')', 1_000_000))).IsEmpty();
        await Assert.That(LinkText.Tapped(link + "?a=" + new string('x', LinkText.MaxAddress))).IsEmpty();
        await Assert.That(LinkText.Shared(null)).IsEmpty();
        await Assert.That(LinkText.Tapped(null)).IsEmpty();
    }

    [Test]
    public async Task Settings_says_what_Android_says_and_no_more()
    {
        const string New = "dev.azure.com";
        const string Any = "*.visualstudio.com";
        await Assert.That(LinkSetup.Under(null)).Contains("does not say");
        await Assert.That(LinkSetup.Button(null)).IsEqualTo("Open");
        var off = new LinkSetup(false, new Dictionary<string, bool> { [New] = true, [Any] = true });
        await Assert.That(off.IsOn).IsFalse();
        await Assert.That(LinkSetup.Button(off)).IsEqualTo("Turn on");
        var none = new LinkSetup(true, new Dictionary<string, bool> { [New] = false, [Any] = false });
        await Assert.That(LinkSetup.Under(none)).Contains("turn it on once");
        var half = new LinkSetup(true, new Dictionary<string, bool> { [New] = true, [Any] = false });
        await Assert.That(half.IsOn).IsFalse();
        await Assert.That(LinkSetup.Under(half)).IsEqualTo("On for dev.azure.com only. Tick the other address too.");
        var on = new LinkSetup(true, new Dictionary<string, bool> { [New] = true, [Any] = true });
        await Assert.That(on.IsOn).IsTrue();
        await Assert.That(LinkSetup.Under(on)).StartsWith("On. ");
        await Assert.That(LinkSetup.Button(on)).IsEqualTo("Change");
        await Assert.That(new LinkSetup(true, new Dictionary<string, bool>()).IsOn).IsFalse();
    }
}
