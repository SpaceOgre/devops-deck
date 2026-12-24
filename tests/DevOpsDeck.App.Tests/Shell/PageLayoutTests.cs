using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>Settings › Pages: the order, on and off, the start page and home's blocks, with the app's own pages.</summary>
/// <remarks>On one thread, as the app's UI thread: the pages' lists then apply one at a time.</remarks>
[TestExecutor<DedicatedThreadExecutor>]
public class PageLayoutTests
{
    private static readonly string[] _keys = ["a", "b", "c", "d"];

    private const string PullRequestsRead = "/_apis/git/pullrequests";
    private const string RunsRead = "/_apis/build/builds";
    private const string ApprovalsRead = "/_apis/pipelines/approvals";
    private const string WorkItemsRead = "/_apis/wit/wiql";

    private static readonly string[] _defaultRail = ["home", "pullrequests", "mergequeue", "sprints", "releases", "pipelines", "deployments", "wiki"];

    [Test]
    public async Task The_saved_order_wins_and_a_page_it_does_not_name_stands_at_its_default_place()
    {
        await Assert.That(PageLayoutSettings.Arrange(_keys, null)).IsEquivalentTo(_keys, CollectionOrdering.Matching);
        await Assert.That(PageLayoutSettings.Arrange(_keys, ["d", "c", "b", "a"])).IsEquivalentTo(["d", "c", "b", "a"], CollectionOrdering.Matching);

        // "b" is new since the order was saved: after "a", the default before it. A new first one goes first.
        await Assert.That(PageLayoutSettings.Arrange(_keys, ["d", "a", "c"])).IsEquivalentTo(["d", "a", "b", "c"], CollectionOrdering.Matching);
        await Assert.That(PageLayoutSettings.Arrange(_keys, ["c", "b", "d"])).IsEquivalentTo(["a", "c", "b", "d"], CollectionOrdering.Matching);

        // Unknown and repeated keys are ignored.
        await Assert.That(PageLayoutSettings.Arrange(_keys, ["zz", "B", "b", null!, "a"])).IsEquivalentTo(["b", "c", "d", "a"], CollectionOrdering.Matching);
        await Assert.That(PageLayoutSettings.Move(_keys, "c", -1)).IsEquivalentTo(["a", "c", "b", "d"], CollectionOrdering.Matching);
        await Assert.That(PageLayoutSettings.Move(_keys, "a", -1)).IsEquivalentTo(_keys, CollectionOrdering.Matching);
    }

    [Test]
    public async Task An_older_file_means_everything_on_and_unknown_keys_are_ignored()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "settings.json");

        await File.WriteAllTextAsync(path, """{ "theme": "dark", "mergeQueue": { "showPage": false } }""");
        var old = new SettingsStore(path).Current;
        await Assert.That(old.Pages).IsNull();
        await Assert.That(old.PageOptions.IsOff("home")).IsFalse();
        await Assert.That(old.PageOptions.IsBlockOff("runs")).IsFalse();
        await Assert.That(old.PageOptions.Start).IsNull();

        await File.WriteAllTextAsync(path, """
            { "pages": { "order": ["gone", "sprints"], "off": ["gone", "releases", null], "blocksOff": ["gone"], "start": "gone", "later": 1 } }
            """);
        var store = new SettingsStore(path);
        var read = store.Current;
        await Assert.That(store.LoadError).IsNull();
        await Assert.That(read.PageOptions.IsOff("releases")).IsTrue();
        await Assert.That(HomeBlocks.Shown(read).Count).IsEqualTo(HomeBlocks.All.Count);

        store.Update(s => s with { Pages = s.PageOptions.WithPage("releases", on: true).WithBlock("runs", on: false) });
        var again = new SettingsStore(path).Current;
        await Assert.That(again.PageOptions.IsOff("releases")).IsFalse();
        await Assert.That(again.PageOptions.IsBlockOff("runs")).IsTrue();
    }

    [Test]
    public async Task The_order_is_the_rails_and_the_palettes_and_a_page_that_is_off_leaves_both()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var (shell, registry) = Shell(test);
        shell.Start();
        await Assert.That(Rail(shell)).IsEquivalentTo(_defaultRail, CollectionOrdering.Matching);

        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(Order: ["sprints", .. _defaultRail.Where(k => k != "sprints")], Off: ["pipelines", "releases", "settings"]) });

        await Assert.That(Rail(shell)).IsEquivalentTo(["sprints", "home", "pullrequests", "mergequeue", "deployments", "wiki"], CollectionOrdering.Matching);
        await Assert.That(shell.RailBottom.Select(r => r.Key)).Contains("settings");
        var goTo = shell.BuildCommands().Select(c => c.Title).Where(t => t.StartsWith("Go to ", StringComparison.Ordinal)).ToList();
        await Assert.That(goTo.Take(3)).IsEquivalentTo(["Go to Sprints", "Go to My work", "Go to Pull requests"], CollectionOrdering.Matching);
        await Assert.That(goTo).DoesNotContain("Go to Pipelines");
        await Assert.That(goTo).Contains("Go to Settings");
        await Assert.That(registry.ViewProblem("pipelines", test.Services.Connection.Primary))
            .StartsWith("--view: pipelines is turned off in Settings › Pages; expected sprints, home,");
        shell.NavigateTo("pipelines");
        await Assert.That(shell.CurrentPageKey).IsEqualTo("home");
        await Assert.That(shell.IsPageCreated("pipelines")).IsFalse();
    }

    [Test]
    public async Task The_start_page_is_the_chosen_one_else_the_first_that_is_on_else_settings()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var (shell, registry) = Shell(test);
        var connection = test.Services.Connection.Primary;
        string? Start(PageLayoutSettings pages)
        {
            test.Services.Settings.Update(s => s with { Pages = pages });
            return registry.StartPage(connection);
        }

        await Assert.That(Start(new PageLayoutSettings())).IsEqualTo("home");
        await Assert.That(Start(new PageLayoutSettings(Order: ["sprints"]))).IsEqualTo("home");
        await Assert.That(Start(new PageLayoutSettings(Start: "pipelines"))).IsEqualTo("pipelines");
        await Assert.That(Start(new PageLayoutSettings(Order: ["sprints", "home"], Off: ["pipelines"], Start: "pipelines"))).IsEqualTo("sprints");
        await Assert.That(Start(new PageLayoutSettings(Off: ["home"]))).IsEqualTo("pullrequests");
        await Assert.That(Start(new PageLayoutSettings(Start: "settings"))).IsEqualTo("home");
        test.Services.Settings.Update(s => s with { MergeQueue = s.MergeQueueOptions with { ShowPage = false } });
        await Assert.That(Start(new PageLayoutSettings(Off: _defaultRail, Start: "home"))).IsEqualTo("settings");

        // Missing for the connection: no connection has no profile section.
        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(Off: ["home"], Start: "deployments") });
        await Assert.That(registry.StartPage(null)).IsEqualTo("pullrequests");

        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(Start: "sprints") });
        shell.Start();
        await Assert.That(shell.CurrentPageKey).IsEqualTo("sprints");
    }

    [Test]
    public async Task Turning_off_the_page_settings_was_opened_from_stays_in_settings_and_back_goes_to_a_page_that_is_on()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var (shell, _) = Shell(test);
        shell.Start("pipelines");
        shell.NavigateTo("settings");
        await Assert.That(shell.StartAction("page:pipelines:off")).IsTrue();

        await Assert.That(shell.CurrentPageKey).IsEqualTo("settings");
        await Assert.That(shell.IsPageCreated("pipelines")).IsFalse();
        await Assert.That(shell.CanBack).IsTrue();
        shell.Back();
        await Assert.That(shell.CurrentPageKey).IsEqualTo("home");
    }

    [Test]
    public async Task The_settings_actions_switch_move_and_reset_and_the_merge_queue_keeps_its_own_setting()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var (shell, _) = Shell(test);
        shell.Start("settings");
        var pages = ((SettingsViewModel)shell.CurrentPage!).Pages!;

        await Assert.That(shell.StartAction("page:mergequeue:off")).IsTrue();
        await Assert.That(test.Services.Settings.Current.MergeQueueOptions.ShowPage).IsFalse();
        await Assert.That(test.Services.Settings.Current.PageOptions.IsOff("mergequeue")).IsFalse();
        await Assert.That(shell.StartAction("page:sprints:up")).IsTrue();
        await Assert.That(shell.StartAction("block:workitems:up")).IsTrue();
        await Assert.That(shell.StartAction("block:runs:off")).IsTrue();
        await Assert.That(shell.StartAction("start:sprints")).IsTrue();
        await Assert.That(shell.StartAction("start:mergequeue")).IsFalse();
        await Assert.That(shell.StartAction("page:home:up")).IsFalse();
        await Assert.That(shell.StartAction("page:nowhere:off")).IsFalse();

        await Assert.That(pages.Pages.Select(r => r.Key)).IsEquivalentTo(
            ["home", "pullrequests", "sprints", "mergequeue", "releases", "pipelines", "deployments", "wiki"], CollectionOrdering.Matching);
        await Assert.That(pages.Blocks.Select(r => r.Key)).IsEquivalentTo(["approvals", "pullrequests", "workitems", "runs"], CollectionOrdering.Matching);
        await Assert.That(pages.SelectedStart!.Key).IsEqualTo("sprints");
        await Assert.That(Rail(shell)).IsEquivalentTo(["home", "pullrequests", "sprints", "releases", "pipelines", "deployments", "wiki"], CollectionOrdering.Matching);

        await Assert.That(shell.StartAction("reset-pages")).IsTrue();
        await Assert.That(Rail(shell)).IsEquivalentTo(_defaultRail, CollectionOrdering.Matching);
        await Assert.That(pages.Blocks.All(b => b.IsOn)).IsTrue();
        await Assert.That(pages.SelectedStart!.Key).IsEqualTo("home");
    }

    [Test]
    public async Task A_page_the_connection_lacks_is_listed_greyed_with_what_it_needs_and_follows_a_connection_change()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        var (shell, _) = Shell(test);
        shell.Start("settings");
        var pages = ((SettingsViewModel)shell.CurrentPage!).Pages!;
        var releases = pages.Pages.Single(r => r.Key == "releases");

        await Assert.That(releases.IsAvailable).IsFalse();
        await Assert.That(releases.Note).IsEqualTo("Needs a profile with a versioning section.");
        await Assert.That(pages.StartChoices.Select(c => c.Key)).DoesNotContain("releases");
        await Assert.That(shell.StartAction("page:releases:off")).IsFalse();

        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(Off: ["sprints"]) });
        await test.Services.Connection.DisconnectAsync();

        await Assert.That(pages.Pages.Single(r => r.Key == "sprints").IsOn).IsFalse();
        await Assert.That(Rail(shell)).DoesNotContain("sprints");
    }

    [Test]
    public async Task Home_reads_nothing_for_a_block_that_is_off()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(BlocksOff: ["approvals", "pullrequests", "runs"]) });
        var (shell, _) = Shell(test);

        shell.Start();
        await Settle(shell, test);

        var home = (MyWorkViewModel)shell.CurrentPage!;
        await Assert.That(home.PullRequests).IsNull();
        await Assert.That(home.PipelineRuns).IsNull();
        await Assert.That(home.Approvals).IsNull();
        await Assert.That(home.ShowsWorkItem).IsTrue();
        await Assert.That(Count(fixtures, WorkItemsRead)).IsGreaterThan(0);
        await Assert.That(Count(fixtures, PullRequestsRead)).IsEqualTo(0);
        await Assert.That(Count(fixtures, RunsRead)).IsEqualTo(0);
        await Assert.That(Count(fixtures, ApprovalsRead)).IsEqualTo(0);
    }

    [Test]
    public async Task With_every_page_off_nothing_of_theirs_is_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        test.Services.Settings.Update(s => s with
        {
            Pages = new PageLayoutSettings(Off: _defaultRail),
            MergeQueue = s.MergeQueueOptions with { ShowPage = false },
        });
        var (shell, _) = Shell(test);

        shell.Start();
        await Settle(shell, test);

        await Assert.That(shell.CurrentPageKey).IsEqualTo("settings");
        await Assert.That(fixtures.Requests).IsEmpty();
    }

    [Test]
    public async Task Changing_the_blocks_builds_home_again_and_stops_the_reads_of_the_block_turned_off()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var (shell, _) = Shell(test);
        shell.Start();
        await Settle(shell, test);
        var first = shell.CurrentPage;
        shell.NavigateTo("settings");

        await Assert.That(shell.StartAction("block:runs:off")).IsTrue();
        await Assert.That(shell.IsPageCreated("home")).IsFalse();
        await Assert.That(shell.CurrentPageKey).IsEqualTo("settings");
        shell.Back();
        await Settle(shell, test);

        var home = (MyWorkViewModel)shell.CurrentPage!;
        await Assert.That(home).IsNotSameReferenceAs(first);
        await Assert.That(home.Blocks).IsEquivalentTo(["approvals", "pullrequests", "workitems"], CollectionOrdering.Matching);
        await Assert.That(DevOpsDeck.App.Features.Pipelines.PipelineRunLists.Peek(test.Services.Connection.Primary!)).IsNull();
    }

    [Test]
    public async Task Notifications_keep_working_with_their_page_off()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        test.Services.Settings.Update(s => s with
        {
            Pages = new PageLayoutSettings(Off: _defaultRail),
            MergeQueue = s.MergeQueueOptions with { ShowPage = false },
            Notifications = new NotificationSettings(true),
        });
        var (shell, _) = Shell(test);

        shell.Start();
        await Settle(shell, test);

        await Assert.That(shell.Notifications.Subscribed).IsEquivalentTo(NotificationKinds.All);
        await Assert.That(Count(fixtures, PullRequestsRead)).IsGreaterThan(0);
        await Assert.That(Count(fixtures, RunsRead)).IsGreaterThan(0);
        await Assert.That(Count(fixtures, ApprovalsRead)).IsGreaterThan(0);
        await Assert.That(Count(fixtures, WorkItemsRead)).IsGreaterThan(0);
        var review = await test.Snapshots.GetNotificationsAsync(
            test.Services.Connection.Primary!.CacheKey, NotificationKinds.Name(NotificationKind.ReviewRequested));
        await Assert.That(review.HasBaseline).IsTrue();
    }

    [Test]
    public async Task Every_kind_of_item_still_opens_beside_with_every_page_off()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(Off: _defaultRail) });
        var (shell, _) = Shell(test);
        shell.Start();

        foreach (var item in new[] { "pullrequest:4760", "workitem:4150", "pipelinerun:9132", "help:team-profile" })
        {
            await Assert.That(shell.StartAction($"open-beside:{item}")).IsTrue();
        }

        await Settle(shell, test);
        await Assert.That(shell.ShowsSidePane).IsTrue();
        await Assert.That(shell.SidePane.ActiveTab!.ErrorText).IsNull();
    }

    [Test]
    public async Task The_palettes_Go_to_All_pages_and_All_commands_follow_the_order_and_leave_out_pages_that_are_off()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var (shell, _) = Shell(test);
        shell.Start();
        shell.NavigateTo("pipelines");
        shell.NavigateTo("sprints");
        await Settle(shell, test);
        test.Services.Settings.Update(s => s with
        {
            Pages = new PageLayoutSettings(Order: ["deployments", "releases", "sprints", "home", "pullrequests", "mergequeue", "pipelines"], Off: ["pipelines", "releases"]),
        });
        shell.NavigateTo("settings");

        List<string> GoTo() => [.. shell.Palette.Rows.OfType<PaletteEntry>()
            .Where(e => e.Command.Group?.Kind == PaletteGroupKind.GoTo && e.Command.Opens is null)
            .Select(e => e.Label)];

        // Just opened: the last visited first (Pipelines is off), the rest in the user's order.
        shell.OpenPalette();
        await Assert.That(GoTo()).IsEquivalentTo(["Sprints", "My work", "Deployments"], CollectionOrdering.Matching);

        string[] inOrder = ["Deployments", "Wiki", "Sprints", "My work", "Pull requests", "Merge queue"];
        foreach (var level in new[] { "pages", "all" })
        {
            shell.OpenPalette();
            await Assert.That(shell.Palette.OpenLevel(level)).IsTrue();
            var listed = GoTo();
            await Assert.That(listed.Take(inOrder.Length)).IsEquivalentTo(inOrder, CollectionOrdering.Matching);
            await Assert.That(listed).DoesNotContain("Pipelines");
            await Assert.That(listed).DoesNotContain("Releases");
            await Assert.That(listed).Contains("Settings");
        }
    }

    [Test]
    public async Task The_palettes_actions_on_home_are_those_of_a_block_that_is_on()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(BlocksOff: ["approvals", "pullrequests", "runs"]) });
        var (shell, _) = Shell(test);
        shell.Start();
        await Settle(shell, test);

        var subjects = shell.BuildCommands().Where(c => c.Group?.Kind == PaletteGroupKind.Subject).ToList();

        await Assert.That(subjects).IsNotEmpty();
        await Assert.That(subjects.Select(c => c.Group!.Subject!).Distinct().Single())
            .Matches("^(User Story|Task|Bug) ");

        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(BlocksOff: [.. HomeBlocks.All.Select(b => b.Key)]) });
        await Settle(shell, test);
        await Assert.That(shell.BuildCommands().Where(c => c.Group?.Kind == PaletteGroupKind.Subject)).IsEmpty();
    }

    private static (MainWindowViewModel Shell, FeatureRegistry Registry) Shell(TestServices test)
    {
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        return (new MainWindowViewModel(builder.Registry, test.Services), builder.Registry);
    }

    private static async Task Settle(MainWindowViewModel shell, TestServices test)
    {
        await shell.WhenIdleAsync();
        await test.Sync.WhenSettledAsync();
        await shell.Notifications.WhenIdleAsync();
    }

    private static List<string> Rail(MainWindowViewModel shell) => [.. shell.RailTop.Select(r => r.Key)];

    private static int Count(DefaultFixtures fixtures, string part) =>
        fixtures.Requests.Count(r => r.Contains(part, StringComparison.OrdinalIgnoreCase));
}
