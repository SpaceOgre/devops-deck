using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Links;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.Phone.Tests.Links;

/// <summary>A link from another app: where it opens, what it waits for, and where back goes.</summary>
public sealed class PhoneLinksTests
{
    private const string Project = "https://dev.azure.com/fabrikam-sample/Sample%20Project";
    private const string Item = $"{Project}/_workitems/edit/4102";
    private const string PullRequest = $"{Project}/_git/web/pullrequest/4821";
    private const string Pipeline = $"{Project}/_build?definitionId=12";

    private static readonly Screen _myWork = new PlaceScreen(Place.MyWork);

    /// <summary>
    /// The link started the app: each time there is a screen to show, it is the link's (<c>Shell.ShowTop</c> makes no other), and
    /// back leaves the app.
    /// </summary>
    [Test]
    public async Task A_link_that_starts_the_app_is_its_first_screen()
    {
        using var phone = new InventedApp(startsConnected: true);
        List<Screen> shown = [];
        void Look()
        {
            if (phone.App is { Session: not null, Front: PhoneFront.Screens, IsAway: false })
            {
                shown.Add(phone.App.Navigation.Top);
            }
        }

        phone.App.Changed += Look;
        phone.App.Navigation.Changed += Look;
        await Assert.That(phone.App.Links.Receive(PullRequest, isShared: false)).IsEqualTo(new LinkReceipt(OpensApp: true));
        phone.App.Links.Opened();
        await phone.App.StartAsync();
        await Assert.That(shown.Distinct()).IsEquivalentTo(new Screen[] { new PullRequestScreen(4821) });
        await Assert.That(phone.App.CanGoBack).IsFalse();
        await Assert.That(phone.App.Navigation.Back()).IsFalse();

        // Further in it back is back, and at the link's screen it leaves again.
        phone.App.Navigation.Push(new WorkItemScreen(4110));
        await Assert.That(phone.App.CanGoBack).IsTrue();
        phone.App.Back();
        await Assert.That(phone.App.CanGoBack).IsFalse();

        // The next one from the mail takes its place.
        phone.App.Links.Receive(Item, isShared: false);
        phone.App.Links.Opened();
        await Assert.That(phone.App.Navigation.Stack).IsEquivalentTo(new Screen[] { _myWork, new WorkItemScreen(4102) });
        await Assert.That(phone.App.CanGoBack).IsFalse();

        // Opened by hand: it stays in the app.
        phone.App.Links.Opened();
        await Assert.That(phone.App.CanGoBack).IsTrue();
        phone.App.Back();
        await Assert.That(phone.App.Navigation.Stack).IsEquivalentTo(new Screen[] { _myWork });
    }

    /// <summary>
    /// The filter lets every address of a run's page in, because the number is in the query, which it does not see. One without a
    /// usable number, and any run while the token does not read them, is the browser's, once: what it sends back goes nowhere.
    /// </summary>
    [Test]
    public async Task A_run_opens_here_or_once_in_the_browser()
    {
        using var phone = await OpenAsync();
        var links = phone.App.Links;
        const string Run = $"{Project}/_build/results?buildId=9117";
        await Assert.That(links.Receive(Run, isShared: false)).IsEqualTo(new LinkReceipt(OpensApp: true));
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new RunScreen(9117));
        phone.App.Navigation.Push(new LogScreen(9117, 12));

        foreach (var bad in new[] { $"{Project}/_build/results", $"{Project}/_build/results?buildId=x" })
        {
            await Assert.That(links.Receive(bad, isShared: false).Browser).IsEqualTo(new Uri(bad));
            await Assert.That(links.Receive(bad, isShared: false, isFromBrowser: true)).IsEqualTo(new LinkReceipt(OpensApp: false));
        }

        phone.Invented.Pretends = Pretend.NoPipelineScope;
        await phone.App.Session!.Pipelines.RefreshAsync();
        await Assert.That(links.Receive(Run, isShared: false)).IsEqualTo(new LinkReceipt(OpensApp: false, new Uri(Run)));
        await Assert.That(links.Receive(Run, isShared: false, isFromBrowser: true)).IsEqualTo(new LinkReceipt(OpensApp: false));
        await Assert.That(links.Receive(Item, isShared: false).OpensApp).IsTrue();
    }

    [Test]
    public async Task Back_goes_to_what_was_open()
    {
        using var phone = await OpenAsync();
        phone.App.Navigation.Go(Place.Sprints);
        phone.App.Navigation.Push(new WorkItemScreen(4110));
        phone.App.Left();
        phone.App.Links.Receive(PullRequest, isShared: false);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4110));
        phone.App.Returned();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new PullRequestScreen(4821));
        phone.App.Back();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4110));
    }

    /// <summary>A stack that Android gave back is what was open, also in a new process.</summary>
    [Test]
    public async Task A_restored_app_is_gone_back_to()
    {
        using var phone = new InventedApp(startsConnected: true);
        phone.App.Links.Receive(PullRequest, isShared: false);
        var before = new Navigation();
        before.Push(new WorkItemScreen(4110));
        phone.App.Navigation.Restore(before.Save());
        await phone.App.StartAsync();
        await Assert.That(phone.App.Navigation.Stack).IsEquivalentTo(new Screen[] { _myWork, new WorkItemScreen(4110), new PullRequestScreen(4821) });
        await Assert.That(phone.App.CanGoBack).IsTrue();
    }

    [Test]
    public async Task Many_taps_give_one_screen_and_a_choice_that_is_open_closes()
    {
        using var phone = await OpenAsync();
        phone.App.Navigation.Go(Place.Sprints);
        phone.App.Navigation.Push(new SprintSheet());
        for (var i = 0; i < 5; i++)
        {
            phone.App.Links.Receive(Item, isShared: false);
        }

        await Assert.That(phone.App.Navigation.Stack).IsEquivalentTo(new Screen[] { new PlaceScreen(Place.Sprints), new WorkItemScreen(4102) });
        phone.App.Navigation.Replace(new WorkItemScreen(4102, WorkItemTab.Discussion));
        phone.App.Links.Receive(Item, isShared: false);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4102, WorkItemTab.Discussion));

        phone.App.Links.Receive(PullRequest, isShared: false);
        phone.App.Links.Receive(PullRequest + "?_a=files", isShared: false);
        await Assert.That(phone.App.Navigation.Stack.Count).IsEqualTo(3);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new PullRequestScreen(4821, PullRequestTab.Files));
    }

    /// <summary>With the fingerprint on, neither a start nor a return shows or reads anything of it before the answer.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task It_waits_behind_the_lock(bool isNewStart)
    {
        using var phone = await OpenAsync();
        phone.App.Set(s => s with { AskFingerprint = true });
        if (isNewStart)
        {
            phone.Again();
        }
        else
        {
            phone.App.Left();
            phone.Wait(61);
        }

        var (app, asked, read) = (phone.App, phone.Invented.Requests.Count, phone.Keys.Decrypted);
        app.Links.Receive(PullRequest, isShared: false);
        app.Links.Opened();
        app.Returned();
        await app.StartAsync();
        await Assert.That(app.Front).IsEqualTo(PhoneFront.Lock);
        await Assert.That(app.Navigation.Stack).IsEquivalentTo(new Screen[] { _myWork });
        await Assert.That(app.Links.TakeWords()).IsNull();

        // The wrong finger changes nothing.
        await app.UnlockAsync(() => Task.FromResult(false));
        await Assert.That(app.Navigation.Stack).IsEquivalentTo(new Screen[] { _myWork });
        await Assert.That(phone.Invented.Requests.Count).IsEqualTo(asked);
        await Assert.That(phone.Keys.Decrypted).IsEqualTo(read);

        await app.UnlockAsync();
        await Assert.That(app.Navigation.Top).IsEqualTo(new PullRequestScreen(4821));
        await Assert.That(app.CanGoBack).IsEqualTo(!isNewStart);
    }

    /// <summary>Left, and not decided yet whether it asks: also within the minute nothing opens before that.</summary>
    [Test]
    public async Task It_waits_until_the_lock_is_decided()
    {
        using var phone = await OpenAsync();
        phone.App.Set(s => s with { AskFingerprint = true });
        phone.App.Left();
        phone.Wait(5);
        phone.App.Links.Receive(Item, isShared: false);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(_myWork);
        phone.App.Returned();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4102));
    }

    [Test]
    public async Task Without_a_connection_it_says_so_and_connecting_goes_on()
    {
        using var phone = new InventedApp();
        await phone.App.StartAsync();
        var connecting = phone.App.Connecting!;
        connecting.UseAddress(InventedApp.Address);
        await Assert.That(phone.App.Links.Receive(Item, isShared: false).OpensApp).IsTrue();
        await Assert.That(ReferenceEquals(phone.App.Connecting, connecting)).IsTrue();
        await Assert.That(connecting.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(phone.App.Links.TakeWords()).IsEqualTo(LinkWords.NotConnected);
        await Assert.That(phone.App.Links.TakeWords()).IsNull();

        // What the app would not show anyway needs no connection.
        await Assert.That(phone.App.Links.Receive(Pipeline, isShared: false).Browser).IsEqualTo(new Uri(Pipeline));
        await connecting.CheckAsync(InventedAzureDevOps.Token);
        await connecting.FinishAsync();
        await Assert.That(phone.App.Navigation.Stack).IsEquivalentTo(new Screen[] { _myWork });
    }

    [Test]
    public async Task While_a_token_is_asked_for_it_waits_and_says_so()
    {
        using var phone = await OpenAsync();
        phone.App.PasteNewToken();
        var connecting = phone.App.Connecting!;
        phone.App.Links.Receive(Item, isShared: false);
        await Assert.That(ReferenceEquals(phone.App.Connecting, connecting)).IsTrue();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(_myWork);
        await Assert.That(phone.App.Links.TakeWords()).IsEqualTo(LinkWords.Waits);
        await Assert.That(phone.App.Links.TakeWords()).IsNull();
        await connecting.CheckAsync(InventedAzureDevOps.Token);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(_myWork);
        await connecting.FinishAsync();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4102));
    }

    [Test]
    public async Task Another_organisation_chosen_meanwhile_does_not_get_it()
    {
        using var phone = await OpenAsync();
        phone.App.PasteNewToken();
        phone.App.Links.Receive($"{Project}/_git/web", isShared: false);
        await phone.App.SaveAsync(phone.Invented.Connection with { Organisation = "https://dev.azure.com/adatum-sample/", Project = "Platform", ProjectId = Guid.NewGuid() }, InventedAzureDevOps.Token);
        await Assert.That(phone.App.Navigation.Stack).IsEquivalentTo(new Screen[] { _myWork });
        await Assert.That(phone.App.Links.TakeWords()).IsEqualTo(LinkWords.OtherProject);
    }

    [Test]
    public async Task Disconnecting_forgets_what_waits()
    {
        using var phone = await OpenAsync();
        phone.App.PasteNewToken();
        phone.App.Links.Receive(Item, isShared: false);
        phone.App.Disconnect();
        await Assert.That(phone.App.Links.TakeWords()).IsNull();
        await phone.App.SaveAsync(phone.Invented.Connection, InventedAzureDevOps.Token);
        await Assert.That(phone.App.Navigation.Stack).IsEquivalentTo(new Screen[] { _myWork });
    }

    /// <summary>Settings that could not be read may hold a connection: it does not say that there is none.</summary>
    [Test]
    public async Task With_settings_it_could_not_read_it_asks_for_the_link_again()
    {
        using var phone = await OpenAsync();
        await File.WriteAllTextAsync(Path.Combine(phone.Folder, "settings.json"), "{");
        var app = phone.Again();
        app.Links.Receive(Item, isShared: false);
        await Assert.That(app.Links.TakeWords()).IsNull();
        await app.UnlockAsync();
        await Assert.That(app.Links.TakeWords()).IsEqualTo(LinkWords.NotKnown);
    }

    [Test]
    public async Task What_it_cannot_show_goes_to_the_browser_and_never_round()
    {
        var time = new FakeTimeProvider();
        using var phone = new InventedApp(startsConnected: true);
        using var app = new PhoneApp(phone.App.Environment with { Time = time });
        await Assert.That(app.Links.Receive(Pipeline, isShared: false)).IsEqualTo(new LinkReceipt(OpensApp: false, new Uri(Pipeline)));

        // The browser sends it straight back.
        await Assert.That(app.Links.Receive(Pipeline, isShared: false, isFromBrowser: true)).IsEqualTo(new LinkReceipt(OpensApp: false));

        // Another tap in the mail, another address, and the same one later are no round.
        await Assert.That(app.Links.Receive(Pipeline, isShared: false).Browser).IsNotNull();
        await Assert.That(app.Links.Receive(Pipeline + "1", isShared: false, isFromBrowser: true).Browser).IsNotNull();
        time.Advance(TimeSpan.FromSeconds(6));
        await Assert.That(app.Links.Receive(Pipeline + "1", isShared: false, isFromBrowser: true).Browser).IsNotNull();
    }

    [Test]
    public async Task Of_a_shared_text_the_first_link_it_shows_counts()
    {
        using var phone = await OpenAsync();
        phone.App.Links.Receive($"Broken by {Pipeline}, see https://example.com and {Item}, then {PullRequest}.", isShared: true);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4102));
        await Assert.That(phone.App.Links.Receive($"Look at {Pipeline}.", isShared: true).Browser).IsEqualTo(new Uri(Pipeline));

        // Nothing but Azure DevOps goes on to the browser.
        foreach (var text in new[] { "https://example.com/a", "lunch?", "", null })
        {
            await Assert.That(phone.App.Links.Receive(text, isShared: true)).IsEqualTo(new LinkReceipt(OpensApp: true));
            await Assert.That(phone.App.Links.TakeWords()).IsEqualTo(LinkWords.NoLink);
        }
    }

    /// <summary>A repository is known by its name only: the repositories are read, and nothing else for the link.</summary>
    [Test]
    [Arguments("docs-site", "main")]
    [Arguments("docs-site?version=GBrelease%2F1", "release/1")]
    public async Task Code_opens_once_its_repository_is_known(string link, string branch)
    {
        using var phone = new InventedApp(startsConnected: true);
        phone.App.Links.Receive($"{Project}/_git/{link}", isShared: false);
        await phone.App.StartAsync();
        var screen = (CodeLinkScreen)phone.App.Navigation.Top;
        await Assert.That(phone.App.Navigation.Save()).DoesNotContain("docs-site");
        var page = phone.App.Session!.CodeLink(screen);
        await Assert.That(page.IsNotHere).IsFalse();
        await page.OpenAsync();
        await Assert.That(phone.Invented.Requests.Count).IsEqualTo(1);
        await Assert.That(page.Found!.Branch).IsEqualTo(branch);
        phone.App.Navigation.Found(page.Found);
        await Assert.That(phone.App.CanGoBack).IsFalse();

        // Known now: the next one opens at once.
        phone.App.Links.Receive($"{Project}/_git/orders-api?path=%2Fsrc", isShared: false);
        await Assert.That(phone.App.Navigation.Top).IsTypeOf<CodeFolderScreen>();
        page.Close();
    }

    /// <summary>The folder's screen gave way to the file: the same link again adds nothing, also when its repository has to be read first.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_file_that_is_open_is_not_opened_again(bool isRepositoryKnown)
    {
        using var phone = await OpenAsync();
        var (navigation, link) = (phone.App.Navigation, $"{Project}/_git/docs-site?path=%2Fguide.md");
        phone.App.Links.Receive(link, isShared: false);
        var page = phone.App.Session!.CodeLink((CodeLinkScreen)navigation.Top);
        await page.OpenAsync();
        var found = page.Found!;
        navigation.Found(found);
        navigation.Replace(new CodeFileScreen(found.Repository, found.Branch, found.Path));
        var open = navigation.Stack.ToList();
        if (isRepositoryKnown)
        {
            phone.App.Links.Receive(link, isShared: false);
        }
        else
        {
            navigation.Push(new CodeLinkScreen("docs-site", null, "/guide.md"));
            navigation.Found(found);
        }

        await Assert.That(navigation.Stack).IsEquivalentTo(open);
        phone.App.Back();
        await Assert.That(navigation.Stack).IsEquivalentTo(new Screen[] { _myWork });

        // Another file of it is another screen.
        navigation.Push(open[^1]);
        phone.App.Links.Receive($"{Project}/_git/docs-site?path=%2Fother.md", isShared: false);
        await Assert.That(navigation.Stack.Count).IsEqualTo(3);
        page.Close();
    }

    /// <summary>Android's filter lets these in by host and path. They may be made to mislead: said, and not given to the browser.</summary>
    [Test]
    [Arguments("https://dev.azure.com:8443/fabrikam-sample/_workitems/edit/4102")]
    [Arguments("https://someone@dev.azure.com/fabrikam-sample/_workitems/edit/4102")]
    [Arguments("https://x.vsrm.visualstudio.com/_workitems/edit/4102")]
    [Arguments("https://dev.azure.com\u200D/fabrikam-sample/_workitems/edit/4102")]
    [Arguments(null)]
    public async Task A_tapped_address_it_refuses_is_said_and_goes_nowhere(string? address)
    {
        using var phone = await OpenAsync();
        foreach (var text in new[] { address, $"{Item}?a={new string('x', LinkText.MaxAddress)}" })
        {
            await Assert.That(phone.App.Links.Receive(text, isShared: false)).IsEqualTo(new LinkReceipt(OpensApp: true));
            await Assert.That(phone.App.Links.TakeWords()).IsEqualTo(LinkWords.NotOpened);
        }

        await Assert.That(phone.App.Navigation.Stack).IsEquivalentTo(new Screen[] { _myWork });
    }

    [Test]
    public async Task A_repository_that_is_not_here_is_said()
    {
        using var phone = new InventedApp(startsConnected: true);
        phone.App.Links.Receive($"{Project}/_git/unknown?path=%2Fa.md", isShared: false);
        await phone.App.StartAsync();
        var page = phone.App.Session!.CodeLink((CodeLinkScreen)phone.App.Navigation.Top);
        await page.OpenAsync();
        await Assert.That(page.IsNotHere).IsTrue();
        await Assert.That(page.Address!.AbsoluteUri).IsEqualTo($"{Project}/_git/unknown?path=%2Fa.md");
        page.Close();
    }

    /// <summary>Nothing of a link is in the app's files, whatever became of it.</summary>
    [Test]
    public async Task Nothing_of_a_link_is_stored()
    {
        using var phone = await OpenAsync();
        phone.App.Links.Receive($"{Project}/_git/secret-name?path=%2Fsecret-path", isShared: false);
        phone.App.Links.Receive($"{Pipeline}&secret-name", isShared: false);
        phone.App.Set(s => s with { Theme = ThemeChoice.Dark });
        await Assert.That(WatchedPhone.TextIn(phone.Folder)).DoesNotContain("secret");
        await Assert.That(phone.App.Navigation.Save()).DoesNotContain("secret");
    }

    private static async Task<InventedApp> OpenAsync()
    {
        var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        return phone;
    }
}
