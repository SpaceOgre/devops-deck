using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Shared.Checkouts;

public class CheckoutServiceTests
{
    private sealed class Setup : IDisposable
    {
        public TestClones Clones { get; } = new();

        public MemoryLog Log { get; } = new();

        public FakeTimeProvider Time { get; } = new();

        public SettingsStore Settings => field ??= new SettingsStore(Clones.Path("settings.json"));

        public CheckoutService Service => field ??= new CheckoutService(Settings, new DiskCheckoutFiles(), Time, Log);

        public void Dispose() => Clones.Dispose();
    }

    [Test]
    public async Task Without_a_link_there_is_no_folder()
    {
        using var setup = new Setup();

        var checkout = await setup.Service.ResolveAsync(TestClones.Orders, "main");

        await Assert.That(checkout.State).IsEqualTo(CheckoutState.NotLinked);
    }

    [Test]
    public async Task A_worktree_on_the_source_branch_is_chosen_else_the_first_linked_folder()
    {
        using var setup = new Setup();
        var main = setup.Clones.Clone("orders-api");
        var worktree = setup.Clones.Worktree("orders-api", "retry", "feature/retry");
        setup.Service.Link(TestClones.Orders, [main]);

        var onBranch = await setup.Service.ResolveAsync(TestClones.Orders, "feature/retry");
        var elsewhere = await setup.Service.ResolveAsync(TestClones.Orders, "feature/other");

        await Assert.That(onBranch.Folder).IsEqualTo(worktree);
        await Assert.That(onBranch.OnBranch).IsTrue();
        await Assert.That(elsewhere.Folder).IsEqualTo(main);
        await Assert.That(elsewhere.OnBranch).IsFalse();
        await Assert.That(elsewhere.Branch).IsEqualTo("main");
    }

    [Test]
    public async Task A_folder_is_checked_against_the_repository()
    {
        using var setup = new Setup();
        var mine = setup.Clones.Clone("orders-api");
        setup.Clones.Worktree("orders-api", "retry", "feature/retry");
        var other = setup.Clones.Clone("billing-web", remote: TestClones.Remote.Replace("orders-api", "billing-web", StringComparison.Ordinal));
        setup.Clones.Write("plain/a.txt", "a");

        var ok = await setup.Service.CheckFolderAsync(TestClones.Orders, mine);
        var wrong = await setup.Service.CheckFolderAsync(TestClones.Orders, other);
        var manual = await setup.Service.CheckFolderAsync(TestClones.Orders, other, manual: true);
        var plain = await setup.Service.CheckFolderAsync(TestClones.Orders, setup.Clones.Path("plain"));
        var missing = await setup.Service.CheckFolderAsync(TestClones.Orders, setup.Clones.Path("nowhere"));

        await Assert.That(ok.State).IsEqualTo(FolderCheckState.Ok);
        await Assert.That(ok.Worktrees).IsEqualTo(1);
        await Assert.That(CheckoutText.Branch(ok, ", with ")).IsEqualTo("On main, with 1 worktree");
        await Assert.That(wrong.State).IsEqualTo(FolderCheckState.OtherRepository);
        await Assert.That(wrong.RemoteName).IsEqualTo("billing-web");
        await Assert.That(wrong.CanLinkAnyway).IsTrue();
        await Assert.That(manual.State).IsEqualTo(FolderCheckState.Ok);
        await Assert.That(plain.State).IsEqualTo(FolderCheckState.NotGit);
        await Assert.That(plain.CanLinkAnyway).IsFalse();
        await Assert.That(missing.State).IsEqualTo(FolderCheckState.Missing);
    }

    [Test]
    public async Task A_linked_folder_that_went_away_is_broken_not_unlinked()
    {
        using var setup = new Setup();
        setup.Service.Link(TestClones.Orders, [setup.Clones.Path("gone")]);

        var checkout = await setup.Service.ResolveAsync(TestClones.Orders, "main");
        var line = CheckoutText.Line(checkout, null, "main", 3);

        await Assert.That(checkout.State).IsEqualTo(CheckoutState.Broken);
        await Assert.That(line!.IsWarning).IsTrue();
        await Assert.That(line.Text).EndsWith("no longer exists.");
    }

    [Test]
    public async Task A_file_is_compared_with_the_pull_requests_blob()
    {
        using var setup = new Setup();
        var folder = setup.Clones.Clone("orders-api");
        setup.Clones.Write("orders-api/src/a.cs", "one\r\ntwo\r\n");
        var lf = BlobId.Of("one\ntwo\n"u8.ToArray());

        var same = await setup.Service.FileAsync(folder, "/src/a.cs", lf);
        var differs = await setup.Service.FileAsync(folder, "/src/a.cs", new string('1', 40));
        var unknown = await setup.Service.FileAsync(folder, "/src/a.cs", null);
        var missing = await setup.Service.FileAsync(folder, "/src/b.cs", lf);
        var refused = await setup.Service.FileAsync(folder, "/../a.cs", lf);

        await Assert.That(same.State).IsEqualTo(LocalFileState.Same);
        await Assert.That(differs.State).IsEqualTo(LocalFileState.Differs);
        await Assert.That(unknown.State).IsEqualTo(LocalFileState.Unknown);
        await Assert.That(missing.State).IsEqualTo(LocalFileState.Missing);
        await Assert.That(refused.State).IsEqualTo(LocalFileState.Refused);
        await Assert.That(refused.FullPath).IsNull();
    }

    [Test]
    public async Task The_line_says_whether_it_is_the_same_version_or_another_branch()
    {
        var on = new Checkout(CheckoutState.Found, "D:\\src\\retry", "feature/x", OnBranch: true);
        var off = new Checkout(CheckoutState.Found, "D:\\src\\orders-api", "main");

        var same = CheckoutText.Line(on, new LocalFile(LocalFileState.Same), "feature/x", 42)!;
        var warning = CheckoutText.Line(off, new LocalFile(LocalFileState.Differs), "feature/x", 42)!;

        await Assert.That(same.Text).IsEqualTo("D:\\src\\retry, on feature/x. ");
        await Assert.That(same.Good).IsEqualTo(CheckoutText.SameVersion);
        await Assert.That(same.IsWarning).IsFalse();
        await Assert.That(warning.Text).IsEqualTo("D:\\src\\orders-api is on main, not feature/x. Line 42 may not match.");
        await Assert.That(warning.IsWarning).IsTrue();
        await Assert.That(CheckoutText.Line(Checkout.NotLinked, null, "main", null)).IsNull();
    }

    [Test]
    public async Task A_read_is_kept_for_a_minute_unless_asked_again()
    {
        using var setup = new Setup();
        var folder = setup.Clones.Clone("orders-api");
        setup.Service.Link(TestClones.Orders, [folder]);
        await setup.Service.ResolveAsync(TestClones.Orders, "main");
        setup.Clones.Write("orders-api/.git/HEAD", "ref: refs/heads/next\n");

        var kept = await setup.Service.ResolveAsync(TestClones.Orders, "main");
        var fresh = await setup.Service.ResolveAsync(TestClones.Orders, "main", fresh: true);
        setup.Clones.Write("orders-api/.git/HEAD", "ref: refs/heads/third\n");
        setup.Time.Advance(TimeSpan.FromMinutes(2));
        var later = await setup.Service.ResolveAsync(TestClones.Orders, "main");

        await Assert.That(kept.Branch).IsEqualTo("main");
        await Assert.That(fresh.Branch).IsEqualTo("next");
        await Assert.That(later.Branch).IsEqualTo("third");
    }

    [Test]
    public async Task The_links_and_the_editor_come_back_from_the_settings_file()
    {
        using var setup = new Setup();
        setup.Service.Link(TestClones.Orders, ["D:\\src\\a", "D:\\src\\a", "D:\\src\\b"], manual: ["D:\\src\\a"]);
        setup.Service.SaveSearchFolders(["D:\\src"]);
        setup.Service.SaveEditor(new EditorChoice(EditorKind.Program, "C:\\tools\\e.exe", ["-g", "{file}"]));

        var reread = new SettingsStore(setup.Clones.Path("settings.json")).Current.LocalCheckoutOptions;

        var link = reread.LinkOf("https://DEV.azure.com/fabrikam-sample/", TestClones.Orders.Id)!;
        await Assert.That(string.Join('|', link.Folders)).IsEqualTo("D:\\src\\a|D:\\src\\b");
        await Assert.That(link.ManualFolders).IsNotNull();
        await Assert.That(reread.LinkOf("https://dev.azure.com/other/", TestClones.Orders.Id)).IsNull();
        await Assert.That(string.Join('|', reread.SearchFolders!)).IsEqualTo("D:\\src");
        await Assert.That(reread.Editor!.Kind).IsEqualTo(EditorKind.Program);
        await Assert.That(string.Join('|', reread.Editor.Arguments!)).IsEqualTo("-g|{file}");

        setup.Service.Unlink(TestClones.Orders);
        await Assert.That(setup.Service.LinkOf(TestClones.Orders)).IsNull();
    }

    [Test]
    public async Task The_log_holds_no_folder_path_branch_or_repository()
    {
        using var setup = new Setup();
        var folder = setup.Clones.Clone("secret-repository", "secret-branch");
        setup.Clones.Write("secret-repository/secret-file.cs", "x");
        setup.Clones.Write("broken-secret/.git", "nothing");
        setup.Service.Link(TestClones.Orders, [folder], manual: [folder]);
        await setup.Service.ResolveAsync(TestClones.Orders, "secret-source");
        await setup.Service.FileAsync(folder, "/secret-file.cs", new string('1', 40));
        await setup.Service.CheckFolderAsync(TestClones.Orders, setup.Clones.Path("broken-secret"));
        await setup.Service.FindClonesAsync([TestClones.Orders], [setup.Clones.Root], CancellationToken.None);
        setup.Service.Unlink(TestClones.Orders);

        var log = setup.Log.ToString();
        await Assert.That(log).Contains("checkouts: ");
        foreach (var secret in new[] { "secret", "orders-api", "fabrikam", setup.Clones.Root })
        {
            await Assert.That(log).DoesNotContain(secret);
        }
    }

    [Test]
    public async Task A_folder_says_so_and_a_later_rename_is_followed()
    {
        using var clones = new TestClones();
        var folder = clones.Clone("orders-api");
        clones.Write("orders-api/src/sub/New.cs", "x");
        var service = new CheckoutService(new SettingsStore(clones.Path("settings.json")), new DiskCheckoutFiles());

        var directory = await service.FileAsync(folder, "/src/sub", null);
        var (file, renamed) = await service.FileOrRenamedAsync(folder, "/src/sub/Old.cs", "/src/sub/New.cs", null);

        await Assert.That(directory.State).IsEqualTo(LocalFileState.Folder);
        await Assert.That(renamed).IsTrue();
        await Assert.That(file.State).IsNotEqualTo(LocalFileState.Missing);
    }

    [Test]
    public async Task A_commits_diff_and_a_fork_are_named()
    {
        var other = new Checkout(CheckoutState.Found, "F", "feature/x", OnBranch: false);
        var here = other with { OnBranch = true };

        var commit = CheckoutText.Line(here, new LocalFile(LocalFileState.Differs), "feature/x", 3, ofCommit: true)!;
        var fork = CheckoutText.Line(other, null, "feature/x", 3, fromFork: true)!;

        await Assert.That(commit.Text).Contains("differs from this commit's version");
        await Assert.That(fork.Text).Contains("branch is in a fork");
        await Assert.That(fork.Text).DoesNotContain("not feature/x");
    }

    [Test]
    public async Task Deferred_files_and_links_are_made_only_when_asked_for()
    {
        using var clones = new TestClones();
        var (made, seeded) = (0, 0);
        var files = new DeferredCheckoutFiles(() =>
        {
            made++;
            return new MemoryCheckoutFiles();
        });
        var service = new CheckoutService(new SettingsStore(clones.Path("settings.json")), files)
        {
            Seed = () =>
            {
                seeded++;
                return LocalCheckoutSettings.Default;
            },
        };
        await Assert.That((made, seeded)).IsEqualTo((0, 0));

        service.LinkOf(TestClones.Orders);
        service.LinkOf(TestClones.Orders);
        files.FileExists(clones.Path("x"));

        await Assert.That((made, seeded)).IsEqualTo((1, 1));
    }
}
