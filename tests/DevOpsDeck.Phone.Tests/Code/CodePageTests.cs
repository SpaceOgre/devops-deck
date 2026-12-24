using System.Net;
using System.Text;
using DevOpsDeck.Phone.Code;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Code;

/// <summary>The Code place and a folder: what they show, what they ask for, and what the phone keeps of them.</summary>
public sealed class CodePageTests
{
    private const string Git = "GET /fabrikam-sample/Sample Project/_apis/git/repositories";
    private static readonly Guid _orders = Repository(1);
    private static readonly Guid _docs = Repository(4);
    private static readonly Guid _scratch = Repository(5);

    private readonly WatchedPhone _watched = new();

    [Test]
    public async Task The_repositories_are_one_request_by_name_and_without_the_disabled_ones()
    {
        using var phone = _watched.Open(around: inner => new RenamingNetwork(inner, "\"name\": \"docs-site\"", "\"isDisabled\": true, \"name\": \"docs-site\""));
        var code = phone.Session.Code;
        await code.OpenAsync();
        await Assert.That(code.Shown.Select(r => r.Name)).IsEquivalentTo(
            ["billing-web", "orders-api", "scratch", "search-indexer"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(code.Shown.Select(r => r.DefaultBranch)).IsEquivalentTo(["main", "main", "", "develop"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(code.Line).IsEqualTo(new PlaceLine("4 repositories", "Updated 09:00"));
        await Assert.That(_watched.Asked).IsEquivalentTo([Git]);

        code.Show(" WEB ");
        await Assert.That(code.Shown.Select(r => r.Name)).IsEquivalentTo(["billing-web"]);
        await code.OpenAsync();
        await Assert.That(_watched.Asked.Count).IsEqualTo(1);

        _watched.Time.Advance(TimeSpan.FromMinutes(3));
        await code.OpenAsync();
        await Assert.That(_watched.Asked.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_folder_is_one_level_and_its_readme()
    {
        using var phone = _watched.Open();
        await phone.Session.Code.OpenAsync();
        _watched.Clear();
        var root = await OpenAsync(phone, _orders, "/");
        await Assert.That(root.Content.Value!.Entries.Select(e => e.Name)).IsEquivalentTo(
            ["data", "docs", "external", "src", ".editorconfig", "CONTRIBUTING.md", "orders-api.slnx", "README.md"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(_watched.Asked.Count).IsEqualTo(2);
        await Assert.That(_watched.Asked[0]).IsEqualTo($"{Git}/{_orders}/items");
        await Assert.That(root.Readme.Value!.Markdown).StartsWith("# orders-api");
        await Assert.That(root.Address!.AbsoluteUri).IsEqualTo("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api?path=%2F&version=GBmain");

        // Read again: what is in it, and not the same README once more.
        _watched.Clear();
        await root.RefreshAsync();
        await Assert.That(_watched.Asked.Count).IsEqualTo(1);

        _watched.Clear();
        var src = await OpenAsync(phone, _orders, "/src");
        await Assert.That(src.Content.Value!.Entries.Count).IsEqualTo(1);
        await Assert.That(src.Readme.Value).IsNull();
        await Assert.That(_watched.Asked.Count).IsEqualTo(1);
        await Assert.That(phone.Unanswered).IsEmpty();
    }

    [Test]
    [Arguments("/docs/C# och 100 %", "Täckning.md")]
    [Arguments("/docs", "Så här gör vi.md")]
    [Arguments("/src/Orders.Api/Contracts/V2/Internal/Serialization/Converters/Json/Numbers", "DecimalConverter.cs")]
    public async Task Any_name_and_any_depth_can_be_read(string path, string name)
    {
        using var phone = _watched.Open();
        var folder = await OpenAsync(phone, _orders, path);
        var file = folder.Content.Value!.Entries.Single(e => e.Name == name);
        var page = phone.Session.CodeFile(new(_orders, "main", file.Path));
        await page.OpenAsync();
        await phone.Session.Code.Saving;
        await Assert.That(page.Rows).IsNotEmpty();
        await Assert.That(page.Trouble).IsNull();
        await Assert.That(phone.Session.ScreenFor(folder.Address!)).IsEqualTo(new CodeFolderScreen(_orders, "main", path));
        await Assert.That(phone.Unanswered).IsEmpty();
    }

    [Test]
    public async Task A_submodule_is_told_apart()
    {
        using var phone = _watched.Open();
        var folder = await OpenAsync(phone, _orders, "/external");
        await Assert.That(folder.Content.Value!.Entries.Single().Kind).IsEqualTo(FolderEntryKind.Submodule);
    }

    [Test]
    public async Task An_empty_repository_is_said_and_asked_nothing()
    {
        using var phone = _watched.Open();
        await phone.Session.Code.OpenAsync();
        _watched.Clear();
        var folder = await OpenAsync(phone, _scratch, "/", branch: string.Empty);
        await Assert.That(folder.IsEmpty).IsTrue();
        await Assert.That(folder.Trouble).IsNull();
        await Assert.That(_watched.Asked).IsEmpty();
    }

    [Test]
    public async Task What_is_not_on_the_branch_is_said_in_words()
    {
        using var phone = _watched.Open();
        await Assert.That((await OpenAsync(phone, _orders, "/data", "release/2.8")).Trouble!.Text).IsEqualTo("This folder is not on this branch, or the branch is gone.");
        await Assert.That((await OpenAsync(phone, _orders, "/", "gone")).Trouble!.Text).Contains("the branch is gone, or you may not read the repository");
        var file = phone.Session.CodeFile(new(_orders, "release/2.8", "/data/empty.txt"));
        await file.OpenAsync();
        await phone.Session.Code.Saving;
        await Assert.That(file.Trouble!.Text).IsEqualTo("This file is not on this branch, or the branch is gone.");
        await Assert.That(phone.Session.Code.Recent).IsEmpty();
    }

    [Test]
    public async Task A_repository_one_may_not_read_says_so_and_the_others_still_open()
    {
        using var phone = _watched.Open(path => path.Contains(_orders.ToString(), StringComparison.Ordinal) ? new(HttpStatusCode.Forbidden) : null);
        await phone.Session.Code.OpenAsync();
        var refused = await OpenAsync(phone, _orders, "/");
        await Assert.That(refused.Trouble!.Kind).IsEqualTo(TroubleKind.MissingScope);
        await Assert.That(refused.Trouble.Text).Contains("you may not have access");
        await Assert.That((await OpenAsync(phone, _docs, "/")).Content.Value).IsNotNull();
    }

    [Test]
    public async Task Being_told_to_wait_holds_for_every_folder()
    {
        var mustWait = false;
        using var phone = _watched.Open(_ => mustWait ? WatchedPhone.Wait() : null);
        await phone.Session.Code.OpenAsync();
        mustWait = true;
        await OpenAsync(phone, _orders, "/");
        mustWait = false;
        _watched.Clear();
        var other = await OpenAsync(phone, _docs, "/");
        await Assert.That(_watched.Asked).IsEmpty();
        await Assert.That(other.Trouble!.Kind).IsEqualTo(TroubleKind.AskedToWait);
        _watched.Time.Advance(TimeSpan.FromMinutes(11));
        await other.OpenAsync();
        await phone.Session.Code.Saving;
        await Assert.That(other.Trouble).IsNull();
        await Assert.That(other.Content.Value).IsNotNull();
    }

    [Test]
    public async Task The_branches_are_asked_for_when_they_are_to_be_chosen()
    {
        using var phone = _watched.Open();
        await phone.Session.Code.OpenAsync();
        await OpenAsync(phone, _orders, "/");
        await Assert.That(_watched.Asked.Any(a => a.EndsWith("/refs", StringComparison.Ordinal))).IsFalse();
        var branches = phone.Session.Branches(_orders);
        await branches.OpenAsync();
        await branches.OpenAsync();
        await Assert.That(_watched.Asked.Count(a => a.EndsWith("/refs", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(branches.Shown.Count).IsEqualTo(200);
        await Assert.That(branches.Shown[0]).IsEqualTo("main");
        branches.Show("RELEASE");
        await Assert.That(branches.Shown).IsEquivalentTo(["release/2.7", "release/2.8"]);
        branches.Show("nothing like it");
        await Assert.That(branches.Words).IsEqualTo("No branch matches the filter.");
        await Assert.That(phone.Unanswered).IsEmpty();
    }

    [Test]
    public async Task The_last_five_opened_come_first_with_their_branch()
    {
        using var phone = _watched.Open();
        var code = phone.Session.Code;
        await code.OpenAsync();
        await OpenAsync(phone, _orders, "/");
        await OpenAsync(phone, _docs, "/");
        await OpenAsync(phone, _orders, "/", "release/2.8");
        await Assert.That(code.ShownRecent).IsEquivalentTo(
            [new RecentRepository(_orders, "orders-api", "release/2.8"), new RecentRepository(_docs, "docs-site", "main")], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        for (var n = 10; n < 20; n++)
        {
            code.Found(Repository(n), $"found-{n}");
            code.Opened(Repository(n), "main");
        }

        await Assert.That(code.Recent.Count).IsEqualTo(RepositoriesPage.MaxRecent);
        await code.Saving;
        code.Show("o");
        await Assert.That(code.ShownRecent).IsEmpty();
    }

    /// <summary>Names, ids and the last branch: nothing else of any code is on the phone, and no text of a search.</summary>
    [Test]
    public async Task Only_the_recent_repositories_are_kept_and_disconnect_removes_them()
    {
        using var phone = _watched.Open();
        await phone.Session.Code.OpenAsync();
        await OpenAsync(phone, _orders, "/");
        await OpenAsync(phone, _orders, "/src/Orders.Api/Validation");
        var file = phone.Session.CodeFile(new(_orders, "main", "/src/Orders.Api/Validation/OrderValidator.cs"));
        await file.OpenAsync();
        await phone.Session.Code.Saving;
        var search = phone.Session.Search();
        search.Show(DevOpsDeck.Phone.Search.SearchTab.Code);
        search.Type("IsValid");
        await search.AskAsync();
        await phone.Session.Code.Saving;

        var kept = WatchedPhone.TextIn(phone.Folder);
        await Assert.That(kept).Contains("orders-api");
        foreach (var secret in (string[])["billing-web", "OrderValidator", "IsValid", "CONTRIBUTING", "Takes orders", "Validation"])
        {
            await Assert.That(kept).DoesNotContain(secret);
        }

        // Another start of the app: they are there before anything is read.
        using var again = DevOpsDeck.Phone.Connection.PhoneSession.Open(phone.Session.Saved, "t", new StubNetwork(_ => new(HttpStatusCode.NotFound)), phone.Store, _watched.Time);
        await again.Code.ShowStoredAsync();
        await Assert.That(again.Code.Recent).IsEquivalentTo([new RecentRepository(_orders, "orders-api", "main")]);

        phone.Store.DeleteAll();
        await Assert.That(WatchedPhone.TextIn(phone.Folder)).DoesNotContain("orders-api");
    }

    [Test]
    public async Task A_repository_that_is_gone_leaves_the_recent_ones()
    {
        using var phone = _watched.Open();
        var code = phone.Session.Code;
        code.Found(Repository(9), "removed-one");
        code.Opened(Repository(9), "main");
        await code.OpenAsync();
        await Assert.That(code.Recent).IsEmpty();
    }

    [Test]
    public async Task The_readmes_links_to_files_and_folders_open_in_the_app_and_nothing_else_changes()
    {
        using var phone = _watched.Open();
        await phone.Session.Code.OpenAsync();
        var root = await OpenAsync(phone, _orders, "/");
        var text = root.ReadmeText!;
        const string Page = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api?path=";
        await Assert.That(text).Contains($"[src/Orders.Api]({Page}%2Fsrc%2FOrders.Api&version=GBmain)");
        await Assert.That(text).Contains($"[the guide](<{Page}%2Fdocs%2FS%C3%A5%20h%C3%A4r%20g%C3%B6r%20vi.md&version=GBmain>)");
        await Assert.That(text).Contains("](https://ledger.example.com/format)");
        await Assert.That(text).Contains("![The flow of an order](docs/flow.png)");
        await Assert.That(phone.Session.ScreenFor(new Uri($"{Page}%2Fdocs%2FC%23%20och%20100%20%25%2FT%C3%A4ckning.md&version=GBmain")))
            .IsEqualTo(new CodeFolderScreen(_orders, "main", "/docs/C# och 100 %/Täckning.md"));

        // A path that is a file's: the folder's page finds out, and the screen is then the file's.
        var file = await OpenAsync(phone, _orders, "/src/Orders.Api/Validation/OrderValidator.cs");
        await Assert.That(file.Content.Value!.File).IsEqualTo("/src/Orders.Api/Validation/OrderValidator.cs");
    }

    [Test]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/docs-site", "main")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/docs-site?version=GBrelease%2F1", "release/1")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/docs-site?version=GC1111111111111111111111111111111111111111", null)]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/docs-site?version=GTv1", null)]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/unknown", null)]
    [Arguments("https://dev.azure.com/fabrikam-sample/Platform/_git/docs-site", null)]
    [Arguments("https://dev.azure.com/another/Sample%20Project/_git/docs-site", null)]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/docs-site/branches", null)]
    public async Task A_link_opens_here_only_for_a_branch_of_a_repository_that_is_known(string link, string? branch)
    {
        using var phone = _watched.Open();
        await phone.Session.Code.OpenAsync();
        await Assert.That(phone.Session.ScreenFor(new Uri(link))).IsEqualTo(branch is null ? null : new CodeFolderScreen(_docs, branch, "/"));
    }

    [Test]
    [Arguments("docs/a.md", "/", "/docs/a.md")]
    [Arguments("./a.md#part", "/docs", "/docs/a.md")]
    [Arguments("../a.md?x=1", "/docs/deep", "/docs/a.md")]
    [Arguments("/a%20b.md", "/docs", "/a b.md")]
    [Arguments("..", "/docs", "/")]
    [Arguments("../a.md", "/", null)]
    [Arguments("#part", "/docs", null)]
    [Arguments("https://example.com/a.md", "/", null)]
    [Arguments("mailto:a@example.com", "/", null)]
    [Arguments("javascript:alert(1)", "/", null)]
    [Arguments("//example.com/a", "/", null)]
    [Arguments("..\\a.md", "/docs", null)]
    public async Task A_links_target_is_worked_out_and_never_guessed(string link, string folder, string? target) =>
        await Assert.That(CodePaths.Target(link, folder)).IsEqualTo(target);

    [Test]
    public async Task Links_in_code_and_pictures_stay_as_they_are()
    {
        const string Text = "`[a](b.md)` and ![p](p.png) and [r][1] and [a](a.md \"Title\")\n\n    [c](c.md)\n\n[1]: d.md\n";
        var written = CodePaths.WithLinks(Text, "/", path => new Uri("https://example.com" + path));
        await Assert.That(written).IsEqualTo(
            "`[a](b.md)` and ![p](p.png) and [r][1] and [a](https://example.com/a.md \"Title\")\n\n    [c](c.md)\n\n[1]: https://example.com/d.md\n");
    }

    [Test]
    public async Task A_definition_that_only_a_picture_uses_stays()
    {
        const string Text = "![p][1] and [r][2]\n\n[1]: p.png\n[2]: d.md\n[3]: e.md\n";
        await Assert.That(CodePaths.WithLinks(Text, "/", path => new Uri("https://example.com" + path)))
            .IsEqualTo("![p][1] and [r][2]\n\n[1]: p.png\n[2]: https://example.com/d.md\n[3]: e.md\n");
    }

    /// <summary>The view gets it as it was written, and falls back to plain text for itself.</summary>
    [Test]
    public async Task A_readme_that_cannot_be_parsed_stays_as_it_was_written()
    {
        var text = "[a](b.md)\n\n" + new string('>', 5000) + " deep\n";
        await Assert.That(() => Markdig.Markdown.Parse(text)).Throws<ArgumentException>();
        await Assert.That(CodePaths.WithLinks(text, "/", path => new Uri("https://example.com" + path))).IsEqualTo(text);
    }

    [Test]
    public async Task A_read_that_ends_after_the_folder_closed_changes_nothing()
    {
        var until = new TaskCompletionSource();
        using var phone = _watched.OpenWaiting(until.Task);
        var screen = new CodeFolderScreen(_orders, "main", "/");
        var page = phone.Session.Folder(screen);
        var reading = page.OpenAsync();
        phone.Session.Keep([new PlaceScreen(Place.Code)]);
        var changed = 0;
        page.Changed += () => changed++;
        until.SetResult();
        await reading;
        await Assert.That(changed).IsEqualTo(0);
        await Assert.That(page.Content.Value).IsNull();
        await Assert.That(phone.Session.Folder(screen)).IsNotSameReferenceAs(page);
    }

    internal static Guid Repository(int n) => Guid.Parse($"5a3c1e00-0000-4000-8000-0000000005{n:00}");

    internal static async Task<FolderPage> OpenAsync(InventedPhone phone, Guid repository, string path, string branch = "main")
    {
        var page = phone.Session.Folder(new(repository, branch, path));
        await page.OpenAsync();
        await phone.Session.Code.Saving;
        return page;
    }
}
