using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Search;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Search;

/// <summary>The search opened from a repository: its code alone, until the person widens it.</summary>
public sealed class RepositorySearchTests
{
    private const string Code = "POST /fabrikam-sample/Sample Project/_apis/search/codesearchresults";
    private const string Repositories = "GET /fabrikam-sample/Sample Project/_apis/git/repositories";
    private static readonly Guid _orders = Guid.Parse("5a3c1e00-0000-4000-8000-000000000501");
    private static readonly Guid _billing = Guid.Parse("5a3c1e00-0000-4000-8000-000000000502");
    private readonly WatchedPhone _watched = new();
    private readonly List<string> _bodies = [];

    [Test]
    public async Task Only_that_repository_s_code_is_asked_for_one_request_each_time()
    {
        using var phone = Open();
        await phone.Session.Code.OpenAsync();
        _watched.Clear();
        var page = phone.Session.Search(new SearchScreen(_orders, "main"));
        await page.OpenAsync();
        page.Type("IsValid");
        await Assert.That(_watched.Asked).IsEmpty();
        await Assert.That(page.Enter()).IsNull();
        await page.AskAsync();

        await Assert.That(_watched.Asked).IsEquivalentTo([Code]);
        await Assert.That(_bodies.Single()).Contains("\"filters\":{\"Project\":[\"Sample Project\"],\"Repository\":[\"orders-api\"]}");
        await Assert.That(page.FoundCode.Value!.Files.All(f => f.Where.StartsWith("orders-api, ", StringComparison.Ordinal))).IsTrue();
        await Assert.That(page.FoundCode.Value.Total).IsEqualTo(2);
        await Assert.That(page.RepositoryName).IsEqualTo("orders-api");
        await Assert.That(page.DefaultBranch).IsEqualTo("main");
    }

    [Test]
    public async Task It_has_only_code()
    {
        using var phone = Open();
        await phone.Session.Lists.RefreshAsync(Place.MyWork, pulled: false);
        await phone.Session.Code.OpenAsync();
        var page = phone.Session.Search(new SearchScreen(_orders, "main"));
        await Assert.That(page.Tab).IsEqualTo(SearchTab.Code);
        page.Show(SearchTab.WorkItems);
        await Assert.That(page.Tab).IsEqualTo(SearchTab.Code);
        foreach (var text in new[] { "4120", "invoice", "https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4120" })
        {
            page.Type(text);
            await Assert.That(page.OnThisPhone).IsEmpty();
            await Assert.That(page.Straight).IsEmpty();
            await Assert.That(page.Enter()).IsNull();

            // An address may stand in the code, so it is searched for like any text.
            await Assert.That(page.CanAsk).IsTrue();
        }
    }

    [Test]
    public async Task Widening_keeps_the_text_and_asks_nothing()
    {
        using var phone = Open();
        await phone.Session.Code.OpenAsync();
        var screen = new SearchScreen(_billing, "main");
        var page = phone.Session.Search(screen);
        page.Type("IsValid");
        await page.AskAsync();
        await Assert.That(page.FoundCode.Value!.Total).IsEqualTo(1);
        _watched.Clear();

        page.Widen();
        await Assert.That(_watched.Asked).IsEmpty();
        await Assert.That(page.Text).IsEqualTo("IsValid");
        await Assert.That(page.Repository).IsNull();
        await Assert.That(page.Tab).IsEqualTo(SearchTab.Code);
        await Assert.That(page.FoundCode.Value).IsNull();

        // The screen that says so is the same search, with its text.
        phone.Session.Keep([new PlaceScreen(Place.Code), screen with { Everywhere = true }]);
        await Assert.That(phone.Session.Search(screen with { Everywhere = true })).IsSameReferenceAs(page);
        _bodies.Clear();
        await page.AskAsync();
        await Assert.That(_bodies.Single()).DoesNotContain("Repository");
        await Assert.That(page.FoundCode.Value!.Total).IsEqualTo(3);
    }

    /// <summary>After a restart only the id is in the saved state: the name is read first, once.</summary>
    [Test]
    public async Task A_name_that_is_not_known_is_read_before_the_search()
    {
        using var phone = Open();
        var page = phone.Session.Search(new SearchScreen(_orders, "release/2.8"));
        page.Type("IsValid");
        await page.AskAsync();
        await Assert.That(_watched.Asked).IsEquivalentTo([Repositories, Code], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(page.FoundCode.Value!.Total).IsEqualTo(2);
    }

    [Test]
    public async Task A_repository_that_is_gone_is_said_and_not_searched()
    {
        using var phone = Open();
        var page = phone.Session.Search(new SearchScreen(Guid.NewGuid(), "main"));
        page.Type("IsValid");
        await page.AskAsync();
        await Assert.That(page.IsGone).IsTrue();
        await Assert.That(_watched.Asked).IsEquivalentTo([Repositories]);
    }

    [Test]
    public async Task The_saved_state_has_the_id_and_branch_and_neither_name_nor_text()
    {
        using var phone = Open();
        await phone.Session.Code.OpenAsync();
        var navigation = new Navigation();
        navigation.Push(new CodeFolderScreen(_orders, "release/2.8", "/"));
        navigation.Push(new SearchScreen(_orders, "release/2.8"));
        phone.Session.Search((SearchScreen)navigation.Top).Type("a-word-nobody-else-writes");
        var saved = navigation.Save();
        await Assert.That(saved).DoesNotContain("orders-api");
        await Assert.That(saved).DoesNotContain("a-word-nobody-else-writes");
        var restored = new Navigation();
        restored.Restore(saved);
        await Assert.That(restored.Top).IsEqualTo(new SearchScreen(_orders, "release/2.8"));
        restored.Back();
        await Assert.That(restored.Top).IsEqualTo(new CodeFolderScreen(_orders, "release/2.8", "/"));
    }

    /// <summary>
    /// After a restart the phone still has the name it kept, which may be old: the repositories are read all the same, and
    /// their name is the one that is shown and sent.
    /// </summary>
    [Test]
    [Arguments("orders-api")]
    [Arguments("orders-before-it-was-renamed")]
    public async Task A_stored_name_is_read_again_before_it_is_searched(string stored)
    {
        using var phone = Open();
        using var invented = InventedAzureDevOps.Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "default"));
        using var again = await RestartedAsync(phone, invented, _orders, stored);
        var page = again.Search(new SearchScreen(_orders, "main"));
        await Assert.That(page.RepositoryName).IsEqualTo(stored);
        await Assert.That(page.DefaultBranch).IsNull();

        await page.OpenAsync();
        await Assert.That(page.RepositoryName).IsEqualTo("orders-api");
        await Assert.That(page.DefaultBranch).IsEqualTo("main");
        page.Type("IsValid");
        await page.AskAsync();
        await Assert.That(_bodies.Single()).Contains("\"Repository\":[\"orders-api\"]");
        await Assert.That(page.FoundCode.Value!.Total).IsEqualTo(2);
    }

    [Test]
    public async Task A_stored_repository_that_is_gone_is_said_and_not_searched()
    {
        var removed = Guid.Parse("5a3c1e00-0000-4000-8000-000000000599");
        using var phone = Open();
        using var invented = InventedAzureDevOps.Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "default"));
        using var again = await RestartedAsync(phone, invented, removed, "removed-one");
        var page = again.Search(new SearchScreen(removed, "main"));
        page.Type("IsValid");
        await page.AskAsync();
        await Assert.That(page.IsGone).IsTrue();
        await Assert.That(page.RepositoryName).IsNull();
        await Assert.That(_bodies).IsEmpty();
    }

    [Test]
    public async Task Asking_while_the_repositories_are_read_says_that_it_is_searching()
    {
        var answer = new TaskCompletionSource();
        using var phone = _watched.OpenWaiting(answer.Task);
        var page = phone.Session.Search(new SearchScreen(_orders, "main"));
        var opening = page.OpenAsync();
        page.Type("IsValid");
        var asking = page.AskAsync();
        await Assert.That(page.IsNaming).IsTrue();

        answer.SetResult();
        await opening;
        await asking;
        await Assert.That(page.IsNaming).IsFalse();
        await Assert.That(page.FoundCode.Value!.Total).IsEqualTo(2);
        await Assert.That(_watched.Asked).IsEquivalentTo([Repositories, Code]);
    }

    [Test]
    public async Task A_widened_search_comes_back_from_a_restart_on_the_code()
    {
        using var phone = Open();
        var page = phone.Session.Search(new SearchScreen(_orders, "main", Everywhere: true));
        await Assert.That(page.Tab).IsEqualTo(SearchTab.Code);
        await Assert.That(page.Repository).IsNull();
    }

    [Test]
    public async Task A_new_search_from_a_repository_is_narrow_and_empty_above_one_that_was_widened()
    {
        using var phone = Open();
        var navigation = new Navigation();
        var first = SearchScreen.Above(navigation.Stack, _orders, "main");
        navigation.Push(first);
        var widened = phone.Session.Search(first);
        widened.Type("IsValid");
        widened.Widen();
        navigation.Replace(first with { Everywhere = true });
        navigation.Push(new CodeFolderScreen(_orders, "main", "/"));

        var second = SearchScreen.Above(navigation.Stack, _orders, "main");
        navigation.Push(second);
        phone.Session.Keep(navigation.Stack);
        var page = phone.Session.Search(second);

        await Assert.That(page).IsNotSameReferenceAs(widened);
        await Assert.That(page.Repository).IsEqualTo(_orders);
        await Assert.That(page.Text).IsEmpty();
        await Assert.That(widened.Text).IsEqualTo("IsValid");
    }

    /// <summary>A search of everything below a repository's keeps its own text.</summary>
    [Test]
    public async Task Each_search_on_the_stack_has_its_own_text()
    {
        using var phone = Open();
        var narrow = new SearchScreen(_orders, "main");
        phone.Session.Search().Type("invoice");
        phone.Session.Search(narrow).Type("IsValid");
        phone.Session.Keep([new PlaceScreen(Place.MyWork), new SearchScreen(), narrow]);
        await Assert.That(phone.Session.Search().Text).IsEqualTo("invoice");
        await Assert.That(phone.Session.Search(narrow).Text).IsEqualTo("IsValid");
        phone.Session.Keep([new PlaceScreen(Place.MyWork), new SearchScreen()]);
        await Assert.That(phone.Session.Search(narrow).Text).IsEmpty();
        await Assert.That(phone.Session.Search().Text).IsEqualTo("invoice");
    }

    // The app started again on a phone that kept a repository as opened recently: nothing of the code is read yet.
    private async Task<PhoneSession> RestartedAsync(InventedPhone phone, InventedAzureDevOps invented, Guid id, string name)
    {
        phone.Session.Code.Found(id, name);
        phone.Session.Code.Opened(id, "main");
        await phone.Session.Code.Saving;
        var again = PhoneSession.Open(invented.Connection, InventedAzureDevOps.Token, new Bodies(invented.Network, _bodies), phone.Store, invented.Time);
        await again.Code.ShowStoredAsync();
        return again;
    }

    private InventedPhone Open() => _watched.Open(around: inner => new Bodies(inner, _bodies));

    private sealed class Bodies(HttpMessageHandler inner, List<string> bodies) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is { } content)
            {
                await content.LoadIntoBufferAsync(cancellationToken);
                bodies.Add(await content.ReadAsStringAsync(cancellationToken));
            }

            return await base.SendAsync(request, cancellationToken);
        }
    }
}
