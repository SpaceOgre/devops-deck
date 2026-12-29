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
        settings.LocalFolders.Projects.SelectMany(p => p.Repositories).Single(r => r.Name == name);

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

        await Assert.That(settings.LocalFolders.Follow()).IsFalse();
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

    private const string RepositoriesCall = "/_apis/git/repositories?";

    private static int Reads(CapturingHandler capture) =>
        capture.Sent.Count(r => r.Uri.Contains(RepositoriesCall, StringComparison.Ordinal));

    private static ProjectFolders Block(SettingsViewModel settings, string project) =>
        settings.LocalFolders.Projects.Single(p => p.Name == project);

    private static RepositoryFolderRow Row(SettingsViewModel settings, string project, string name) =>
        Block(settings, project).Repositories.Single(r => r.Name == name);

    private static async Task<SettingsViewModel> ShowBothAsync(TestServices test)
    {
        var settings = new SettingsViewModel(test.Services, new RecordingNavigator());
        settings.StartAction("tab:localfolders");
        await settings.LocalFolders.Loaded;
        return settings;
    }

    [Test]
    public async Task With_one_project_no_block_has_a_heading_and_no_row_names_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var settings = await ShowAsync(test);

        var block = settings.LocalFolders.Projects.Single();
        await Assert.That(block.HasHeading).IsFalse();
        await Assert.That(block.HasStatus).IsFalse();
        await Assert.That(Row(settings, "billing-web").ChangeName).IsEqualTo("Link the folder of billing-web");
    }

    [Test]
    public async Task Every_project_has_its_repositories_under_a_heading_and_is_read_once()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        using var settings = await ShowBothAsync(test);
        var blocks = settings.LocalFolders.Projects;

        await Assert.That(string.Join('|', blocks.Select(p => p.Name))).IsEqualTo("Sample Project|Billing Engine");
        await Assert.That(blocks.All(p => p.HasHeading)).IsTrue();
        await Assert.That(string.Join('|', blocks[1].Repositories.Select(r => r.Name))).IsEqualTo("ledger-service|orders-api");
        await Assert.That(Row(settings, "Billing Engine", "orders-api").ChangeName).IsEqualTo("Link the folder of orders-api in Billing Engine");

        settings.StartAction("tab:general");
        settings.StartAction("tab:localfolders");
        await settings.LocalFolders.Loaded;

        await Assert.That(Reads(two.Fixtures.Capture)).IsEqualTo(1);
        await Assert.That(Reads(two.SecondCapture)).IsEqualTo(1);
    }

    [Test]
    public async Task Two_repositories_of_one_name_have_links_of_their_own_and_an_earlier_link_is_found()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        // As settings written before this kept it: by the organisation's address and the repository's id.
        var organisation = two.First.CacheKey;
        var sample = new Guid("5a3c1e00-0000-4000-8000-000000000501");
        test.Services.Settings.Update(s => s with
        {
            LocalCheckouts = new LocalCheckoutSettings([new RepositoryLink(organisation, sample, [Source("orders-api")])]),
        });
        using var settings = await ShowBothAsync(test);
        var checkouts = test.Services.Checkouts.Service;

        await Assert.That(Row(settings, "Sample Project", "orders-api").FolderText).IsEqualTo(Source("orders-api"));
        var other = Row(settings, "Billing Engine", "orders-api");
        await Assert.That(other.IsLinked).IsFalse();

        checkouts.Link(other.Repository, [Source("billing-orders")]);
        await settings.LocalFolders.Loaded;
        settings.LocalFolders.Remove(other);
        await settings.LocalFolders.Loaded;

        await Assert.That(checkouts.LinkOf(Row(settings, "Sample Project", "orders-api").Repository)!.Folders.Single()).IsEqualTo(Source("orders-api"));
    }

    [Test]
    public async Task A_refused_project_says_so_and_only_it_is_asked_again()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        two.SecondCapture.Status = (_, uri) => uri.Contains(RepositoriesCall, StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        using var settings = await ShowBothAsync(test);

        await Assert.That(Block(settings, "Billing Engine").Status).StartsWith("Could not load the repositories: ");
        await Assert.That(Block(settings, "Billing Engine").Repositories).IsEmpty();
        await Assert.That(Block(settings, "Sample Project").HasStatus).IsFalse();
        await Assert.That(Block(settings, "Sample Project").Repositories).IsNotEmpty();

        two.SecondCapture.Status = null;
        settings.StartAction("tab:general");
        settings.StartAction("tab:localfolders");
        await settings.LocalFolders.Loaded;

        await Assert.That(Block(settings, "Billing Engine").HasStatus).IsFalse();
        await Assert.That(Block(settings, "Billing Engine").Repositories).IsNotEmpty();
        await Assert.That(Reads(two.Fixtures.Capture)).IsEqualTo(1);
        await Assert.That(Reads(two.SecondCapture)).IsEqualTo(2);
    }

    [Test]
    public async Task A_late_answer_of_a_removed_project_is_dropped_and_an_added_one_is_read()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var release = new TaskCompletionSource();
        two.SecondCapture.Hold = uri => uri.Contains(RepositoriesCall, StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());
        settings.StartAction("tab:localfolders");
        var first = settings.LocalFolders.Loaded;
        var removed = Block(settings, "Billing Engine");

        await test.Services.Connection.RemoveProjectAsync(test.Services.Connection.Projects[1].Key);
        release.SetResult();
        await first;
        await settings.LocalFolders.Loaded;

        await Assert.That(removed.Repositories).IsEmpty();
        await Assert.That(settings.LocalFolders.Projects.Single().Name).IsEqualTo("Sample Project");
        await Assert.That(settings.LocalFolders.Projects.Single().HasHeading).IsFalse();

        two.SecondCapture.Hold = null;
        await Assert.That(test.Services.Connection.AddProject(TwoProjects.Saved(two.Second))).IsNotNull();
        await settings.LocalFolders.Loaded;

        await Assert.That(Block(settings, "Billing Engine").Repositories.Count).IsEqualTo(2);
        await Assert.That(Row(settings, "Sample Project", "orders-api").Project).IsEqualTo("Sample Project");
    }

    [Test]
    public async Task Search_your_folders_finds_and_links_the_clones_of_every_project()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        foreach (var (folder, remote) in new[]
        {
            ("orders-api", "https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api"),
            ("billing-orders", "https://dev.azure.com/fabrikam-sample/Billing%20Engine/_git/orders-api"),
        })
        {
            test.Files.AddFile(Path.Combine(Source(folder), ".git", "config"), $"[remote \"origin\"]\n\turl = {remote}\n");
            test.Files.AddFile(Path.Combine(Source(folder), ".git", "HEAD"), "ref: refs/heads/main\n");
        }

        test.Services.Checkouts.Service.SaveSearchFolders([Path.Combine(FixtureCheckouts.Root + Path.DirectorySeparatorChar, "src")]);
        using var settings = await ShowBothAsync(test);
        var folders = settings.LocalFolders;

        await folders.FindClonesAsync();
        await Assert.That(string.Join('|', folders.Clones.Select(c => c.Repository).Order(StringComparer.Ordinal)))
            .IsEqualTo("orders-api in Billing Engine|orders-api in Sample Project");

        foreach (var choice in folders.Clones)
        {
            choice.IsChecked = true;
        }

        folders.LinkSelected();
        await folders.Loaded;

        await Assert.That(Row(settings, "Sample Project", "orders-api").FolderText).IsEqualTo(Source("orders-api"));
        await Assert.That(Row(settings, "Billing Engine", "orders-api").FolderText).IsEqualTo(Source("billing-orders"));
    }
}
