using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Settings;

/// <summary>Settings › Folders and editor over the fixtures: orders-api and search-indexer linked (the second folder gone).</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class LocalFoldersTests
{
    private static string Source(string name) => Path.Combine(FixtureCheckouts.Root + Path.DirectorySeparatorChar, "src", name);

    private static int RepositoryReads(DefaultFixtures fixtures) =>
        fixtures.Requests.Count(r => r.Contains("/_apis/git/repositories?", StringComparison.Ordinal));

    private static async Task<SettingsViewModel> ShowAsync(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var settings = new SettingsViewModel(test.Services, new RecordingNavigator());
        await Assert.That(settings.StartAction("tab:localfolders")).IsTrue();
        await settings.LocalFolders.Loaded;
        return settings;
    }

    private static RepositoryFolderRow Row(SettingsViewModel settings, string name) =>
        settings.LocalFolders.Repositories.Single(r => r.Name == name);

    [Test]
    public async Task Each_repository_shows_its_folder_and_state()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var settings = await ShowAsync(test);

        var orders = Row(settings, "orders-api");
        await Assert.That(orders.FolderText).IsEqualTo(Source("orders-api"));
        await Assert.That(orders.State).IsEqualTo("On main, 3 worktrees");
        await Assert.That(orders.IsProblem).IsFalse();
        await Assert.That(orders.ButtonText).IsEqualTo("Change...");
        var indexer = Row(settings, "search-indexer");
        await Assert.That(indexer.State).IsEqualTo("The folder no longer exists");
        await Assert.That(indexer.IsProblem).IsTrue();
        var billing = Row(settings, "billing-web");
        await Assert.That(billing.Note).IsEqualTo("Not linked");
        await Assert.That(billing.ButtonText).IsEqualTo("Link...");
    }

    [Test]
    public async Task The_repositories_are_read_only_when_the_tab_is_shown_and_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());
        await Assert.That(RepositoryReads(fixtures)).IsEqualTo(0);

        settings.StartAction("tab:localfolders");
        await settings.LocalFolders.Loaded;
        settings.StartAction("tab:general");
        settings.StartAction("tab:localfolders");
        await settings.LocalFolders.Loaded;

        await Assert.That(RepositoryReads(fixtures)).IsEqualTo(1);
    }

    [Test]
    public async Task Find_clones_offers_the_unlinked_ones_and_links_only_the_ticked()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var settings = await ShowAsync(test);
        var folders = settings.LocalFolders;

        await Assert.That(folders.StartAction("local-find-clones")).IsTrue();
        await folders.Searched;

        var billing = folders.Clones.Single(c => c.Folder == Source("billing-web"));
        await Assert.That(billing.IsChecked).IsFalse();
        await Assert.That(folders.LinkSelectedCommand.CanExecute(null)).IsFalse();
        await Assert.That(Row(settings, "billing-web").IsLinked).IsFalse();

        billing.IsChecked = true;
        folders.LinkSelected();
        await folders.Loaded;

        await Assert.That(Row(settings, "billing-web").FolderText).IsEqualTo(Source("billing-web"));
        await Assert.That(folders.Clones).DoesNotContain(billing);
    }

    [Test]
    public async Task Remove_takes_the_link_away()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var settings = await ShowAsync(test);
        var orders = Row(settings, "orders-api");

        settings.LocalFolders.Remove(orders);
        await settings.LocalFolders.Loaded;

        await Assert.That(orders.IsLinked).IsFalse();
        await Assert.That(orders.State).IsNull();
    }

    [Test]
    public async Task Another_program_is_saved_with_its_arguments_and_a_script_is_said_to_be_refused()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var settings = await ShowAsync(test);
        var folders = settings.LocalFolders;
        var script = Path.Combine(Path.GetTempPath(), "tools", "open.cmd");
        test.Dialogs.Next = script;

        folders.UseProgram();
        await folders.ChooseProgramAsync();
        folders.Arguments = "-g\n{file}:{line}\n";
        await folders.ProgramChecked;

        var saved = test.Services.Settings.Current.LocalCheckoutOptions.Editor!;
        await Assert.That(saved.Kind).IsEqualTo(EditorKind.Program);
        await Assert.That(saved.Program).IsEqualTo(script);
        await Assert.That(string.Join('|', saved.Arguments!)).IsEqualTo("-g|{file}:{line}");
        await Assert.That(folders.ProgramProblem).IsEqualTo("Choose a program (.exe), not a script.");

        folders.UseVsCode();
        await folders.ProgramChecked;
        await Assert.That(folders.HasProgramProblem).IsFalse();
    }

    [Test]
    public async Task Shown_twice_while_reading_and_a_change_that_is_no_new_connection_ask_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());

        settings.StartAction("tab:localfolders");
        var again = settings.LocalFolders.ShowAsync();
        await Task.WhenAll(again, settings.LocalFolders.Loaded);

        await Assert.That(settings.LocalFolders.ConnectionChanged()).IsFalse();
        await Assert.That(RepositoryReads(fixtures)).IsEqualTo(1);
    }

    [Test]
    public async Task Another_program_is_not_the_choice_before_one_is_picked()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var settings = await ShowAsync(test);

        settings.LocalFolders.UseProgram();

        await Assert.That(settings.LocalFolders.UsesProgram).IsTrue();
        await Assert.That(test.Services.Checkouts.Service.Settings.Editor!.Kind).IsEqualTo(EditorKind.VsCode);
    }
}
