using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Checkouts;

public class LinkFolderViewModelTests
{
    private sealed class Setup : IDisposable
    {
        public TestClones Clones { get; } = new();

        public NullFileDialogs Dialogs { get; } = new();

        public CheckoutService Service => field ??= new CheckoutService(new SettingsStore(Clones.Path("settings.json")), new DiskCheckoutFiles());

        public LinkFolderViewModel Dialog(bool thenOpens = true, LinkFolderMode mode = LinkFolderMode.Open) =>
            new(Service, Dialogs, TestClones.Orders, thenOpens, mode);

        public void Dispose() => Clones.Dispose();
    }

    [Test]
    public async Task It_starts_empty_and_names_the_repository()
    {
        using var setup = new Setup();
        using var dialog = setup.Dialog();

        await Assert.That(dialog.Title).IsEqualTo("Link a folder to orders-api");
        await Assert.That(dialog.PrimaryText).IsEqualTo("Link and open");
        await Assert.That(dialog.Folder).IsEmpty();
        await Assert.That(dialog.HasResult).IsFalse();
        await Assert.That(dialog.LinkCommand.CanExecute(null)).IsFalse();
    }

    [Test]
    public async Task A_chosen_clone_is_verified_and_linked_only_on_the_button()
    {
        using var setup = new Setup();
        var folder = setup.Clones.Clone("orders-api");
        setup.Clones.Worktree("orders-api", "retry", "feature/retry");
        setup.Dialogs.NextFolder = folder;
        using var dialog = setup.Dialog(thenOpens: false);

        await dialog.ChooseAsync();
        await dialog.WhenIdleAsync();

        await Assert.That(dialog.PrimaryText).IsEqualTo("Link");
        await Assert.That(dialog.GoodText).IsEqualTo("✓ This is orders-api.");
        await Assert.That(dialog.DetailText).IsEqualTo("On main, with 1 worktree");
        await Assert.That(dialog.HasWarning).IsFalse();
        await Assert.That(setup.Service.LinkOf(TestClones.Orders)).IsNull();

        dialog.Link();

        await Assert.That(await dialog.Completed).IsTrue();
        await Assert.That(setup.Service.LinkOf(TestClones.Orders)!.Folders[0]).IsEqualTo(folder);
    }

    [Test]
    public async Task Another_repositorys_folder_warns_and_links_only_anyway()
    {
        using var setup = new Setup();
        var other = setup.Clones.Clone("billing-web", remote: TestClones.Remote.Replace("orders-api", "billing-web", StringComparison.Ordinal));
        using var dialog = setup.Dialog();

        dialog.Folder = $"\"{other}\"";
        await dialog.WhenIdleAsync();

        await Assert.That(dialog.WarningText).IsEqualTo("This folder's remote is billing-web, not orders-api.");
        await Assert.That(dialog.CanLinkAnyway).IsTrue();
        await Assert.That(dialog.LinkCommand.CanExecute(null)).IsFalse();

        dialog.LinkAnyway();

        var link = setup.Service.LinkOf(TestClones.Orders)!;
        await Assert.That(link.ManualFolders).IsNotNull();
        await Assert.That(link.Folders[0]).IsEqualTo(other);
    }

    [Test]
    public async Task A_missing_or_plain_folder_cannot_be_linked()
    {
        using var setup = new Setup();
        setup.Clones.Write("plain/a.txt", "a");
        using var dialog = setup.Dialog();

        dialog.Folder = setup.Clones.Path("nowhere");
        await dialog.WhenIdleAsync();
        await Assert.That(dialog.WarningText).IsEqualTo("This folder does not exist.");

        dialog.Folder = setup.Clones.Path("plain");
        await dialog.WhenIdleAsync();
        await Assert.That(dialog.WarningText).StartsWith("This folder has no .git");
        await Assert.That(dialog.CanLinkAnyway).IsFalse();
        await Assert.That(dialog.LinkCommand.CanExecute(null)).IsFalse();
    }

    [Test]
    public async Task Find_clones_asks_for_a_folder_first_and_links_the_ticked_ones()
    {
        using var setup = new Setup();
        var folder = setup.Clones.Clone("work/orders-api");
        setup.Dialogs.NextFolder = setup.Clones.Path("work");
        using var dialog = setup.Dialog();

        await dialog.FindClonesAsync();

        var choice = dialog.Clones.Single();
        await Assert.That(choice.Folder).IsEqualTo(folder);
        await Assert.That(choice.IsChecked).IsFalse();
        await Assert.That(dialog.LinkCommand.CanExecute(null)).IsFalse();
        await Assert.That(setup.Service.Settings.SearchFolders!.Single()).IsEqualTo(setup.Clones.Path("work"));

        await Assert.That(dialog.Fill("link-tick:1")).IsTrue();
        await Assert.That(dialog.LinkCommand.CanExecute(null)).IsTrue();
        dialog.Link();

        await Assert.That(setup.Service.LinkOf(TestClones.Orders)!.Folders[0]).IsEqualTo(folder);
    }

    [Test]
    public async Task Cancel_links_nothing()
    {
        using var setup = new Setup();
        using var dialog = setup.Dialog();
        dialog.Folder = setup.Clones.Clone("orders-api");
        await dialog.WhenIdleAsync();

        dialog.Cancel();

        await Assert.That(await dialog.Completed).IsFalse();
        await Assert.That(setup.Service.LinkOf(TestClones.Orders)).IsNull();
    }

    [Test]
    public async Task One_dialog_at_a_time_and_closing_it_answers_no()
    {
        using var setup = new Setup();
        var local = new LocalCheckouts(setup.Service, new ConsoleEditorLauncher(), setup.Dialogs);

        var first = local.AskForFolderAsync(TestClones.Orders, thenOpens: true);
        var second = await local.AskForFolderAsync(TestClones.Orders, thenOpens: true);
        await Assert.That(local.Prompt.IsOpen).IsTrue();
        local.Prompt.Close();

        await Assert.That(second).IsFalse();
        await Assert.That(await first).IsFalse();
        await Assert.That(local.Prompt.IsOpen).IsFalse();
    }

    [Test]
    public async Task Linking_again_keeps_the_other_folders()
    {
        using var setup = new Setup();
        var (first, second, third) = (setup.Clones.Clone("a"), setup.Clones.Clone("b"), setup.Clones.Clone("c"));
        setup.Service.Link(TestClones.Orders, [first, second]);

        using var same = setup.Dialog();
        same.Folder = first + Path.DirectorySeparatorChar;
        await same.WhenIdleAsync();
        same.Link();
        await Assert.That(setup.Service.LinkOf(TestClones.Orders)!.Folders).IsEquivalentTo([first, second]);

        using var changed = setup.Dialog(mode: LinkFolderMode.Change);
        changed.Folder = third;
        await changed.WhenIdleAsync();
        changed.Link();
        await Assert.That(setup.Service.LinkOf(TestClones.Orders)!.Folders).IsEquivalentTo([third, second]);
    }

    [Test]
    public async Task Link_anyway_marks_only_that_folder()
    {
        using var setup = new Setup();
        var first = setup.Clones.Clone("a");
        var other = setup.Clones.Clone("billing-web", remote: TestClones.Remote.Replace("orders-api", "billing-web", StringComparison.Ordinal));
        setup.Service.Link(TestClones.Orders, [first]);
        using var dialog = setup.Dialog();

        dialog.Folder = other;
        await dialog.WhenIdleAsync();
        dialog.LinkAnyway();

        var link = setup.Service.LinkOf(TestClones.Orders)!;
        await Assert.That(link.IsManual(other)).IsTrue();
        await Assert.That(link.IsManual(first)).IsFalse();
    }

    [Test]
    public async Task Link_a_folder_adds_and_keeps_the_ticked_ones_also_anyway()
    {
        using var setup = new Setup();
        var (first, second) = (setup.Clones.Clone("a"), setup.Clones.Clone("b"));
        setup.Service.Link(TestClones.Orders, [first]);
        using var add = setup.Dialog(thenOpens: false, mode: LinkFolderMode.Add);
        await Assert.That(add.Folder).IsEmpty();
        add.Folder = second;
        await add.WhenIdleAsync();
        add.Link();
        await Assert.That(setup.Service.LinkOf(TestClones.Orders)!.Folders).IsEquivalentTo([second, first]);

        var other = setup.Clones.Clone("billing-web", remote: TestClones.Remote.Replace("orders-api", "billing-web", StringComparison.Ordinal));
        var found = setup.Clones.Clone("src/c");
        setup.Service.SaveSearchFolders([setup.Clones.Path("src")]);
        using var anyway = setup.Dialog(mode: LinkFolderMode.Add);
        anyway.Folder = other;
        await anyway.FindClonesAsync();
        await anyway.WhenIdleAsync();
        anyway.Clones.Single().IsChecked = true;
        anyway.LinkAnyway();

        await Assert.That(setup.Service.LinkOf(TestClones.Orders)!.Folders).Contains(found);
    }
}
