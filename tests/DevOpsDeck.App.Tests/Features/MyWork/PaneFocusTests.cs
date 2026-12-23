using Avalonia.Input;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.MyWork;

/// <summary>The pane focus and the key router on home and the Pull requests page, with the default fixtures.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PaneFocusTests
{
    private static async Task<(DefaultFixtures Fixtures, TestServices Test, MyWorkViewModel Home)> OpenHomeAsync()
    {
        var fixtures = new DefaultFixtures(withApprovals: true);
        var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        _ = test.Services.Connection.VerifyAsync();
        var home = new MyWorkViewModel(test.Services);
        home.OnShown();
        await home.WhenLoadedAsync();
        return (fixtures, test, home);
    }

    public static IEnumerable<Func<(string Select, string Kind, string Subject)>> HomeSelections() =>
    [
        () => (ApprovalPanel.SelectAction, "deploy approval", "Deploy to Test of orders-api Deploy 20261214.3"),
        () => ("first-pull-request", "pull request", "!4830"),
        () => (PipelineRunPanel.SelectFailedAction, "pipeline run", "search-indexer CI 20261214.1"),
        () => (WorkItemPanel.SelectAction, "work item", "User Story 4101"),
    ];

    private static readonly Pane[] _pagePanes = [Pane.List, Pane.Detail];

    [Test]
    [MethodDataSource(nameof(HomeSelections))]
    public async Task Each_kind_of_selection_on_home_gets_its_own_keys_in_both_panes_and_refuses_the_others(string select, string kind, string subject)
    {
        var (fixtures, test, home) = await OpenHomeAsync();
        using var disposeFixtures = fixtures;
        using var disposeTest = test;
        using var disposeHome = home;
        if (select == "first-pull-request")
        {
            home.PullRequests!.Detail.Selected = home.PullRequests.NeedsMyReview[0];
        }
        else
        {
            await Assert.That(home.StartAction(select)).IsTrue();
        }

        var map = MyWorkKeyboard.MapFor(home);
        await Assert.That(map.Kind!.Name).IsEqualTo(kind);
        await Assert.That(home.SubjectName).IsEqualTo(subject);
        await Assert.That(map.Subject).IsEqualTo(subject);

        // The page's own panes (the side pane has its own subject: PaneKeysTests).
        foreach (var pane in _pagePanes)
        {
            foreach (var other in MyWorkKeyboard.Kinds.Where(k => !ReferenceEquals(k, map.Kind)))
            {
                foreach (var key in Enum.GetValues<Key>().Distinct())
                {
                    if (other.ActionFor(key, KeyModifiers.None) is not null && map.Kind.ActionFor(key, KeyModifiers.None) is null)
                    {
                        var route = PaneKeys.Route(pane, key, KeyModifiers.None, map);
                        await Assert.That(route.Kind).IsEqualTo(KeyRouteKind.Refused);
                    }
                }
            }

            // O opens the selection itself in the browser from either pane.
            var open = PaneKeys.Route(pane, Key.O, KeyModifiers.None, map);
            await Assert.That(open.Kind).IsEqualTo(KeyRouteKind.Action);
            await Assert.That(open.Name).IsEqualTo("open");
        }

        // A refused key starts nothing and says why.
        var refusedKey = Enum.GetValues<Key>().First(k => map.Kind.ActionFor(k, KeyModifiers.None) is null
            && MyWorkKeyboard.Kinds.Any(other => other.ActionFor(k, KeyModifiers.None) is not null));
        home.Panes.Focus(Pane.Detail);
        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, refusedKey, KeyModifiers.None, map), home, out _);
        await Assert.That(home.Panes.Notice).StartsWith($"{PaneKeys.KeyText(refusedKey, KeyModifiers.None)} does nothing on {subject}");
        await Assert.That(test.Services.Actions.IsConfirming).IsFalse();
        await Assert.That(home.Panes.IsDetailFocused).IsTrue();
    }

    [Test]
    public async Task Enter_focuses_the_detail_pane_esc_goes_back_and_a_cleared_selection_returns_the_keys_to_the_list()
    {
        var (fixtures, test, home) = await OpenHomeAsync();
        using var disposeFixtures = fixtures;
        using var disposeTest = test;
        using var disposeHome = home;
        var moved = new List<Pane>();
        home.Panes.FocusMoved += (_, pane) => moved.Add(pane);

        PaneKeys.Apply(PaneKeys.Route(home.Panes.Focused, Key.Enter, KeyModifiers.None, MyWorkKeyboard.MapFor(home)), home, out _);
        await Assert.That(home.Panes.IsDetailFocused).IsTrue();
        PaneKeys.Apply(PaneKeys.Route(home.Panes.Focused, Key.Escape, KeyModifiers.None, MyWorkKeyboard.MapFor(home)), home, out _);
        await Assert.That(home.Panes.IsListFocused).IsTrue();

        // j/k in the list move the selection; the detail pane keeps the focus while something is selected.
        var before = home.Selected;
        PaneKeys.Apply(PaneKeys.Route(home.Panes.Focused, Key.J, KeyModifiers.None, MyWorkKeyboard.MapFor(home)), home, out var row);
        await Assert.That(row).IsNotNull();
        await Assert.That(home.Selected).IsNotSameReferenceAs(before);

        home.Panes.Focus(Pane.Detail);
        home.MoveSelection(1);
        await Assert.That(home.Panes.IsDetailFocused).IsTrue();
        foreach (var selection in new DevOpsDeck.App.Shared.Lists.IRowSelection[] { home.Approvals!.Detail.Selection, home.PullRequests!.Detail.Selection, home.PipelineRuns!.Detail.Selection, home.WorkItems!.Detail.Selection })
        {
            selection.Clear();
        }

        await Assert.That(home.SubjectName).IsNull();
        await Assert.That(home.Panes.IsListFocused).IsTrue();
        await Assert.That(moved).IsEquivalentTo([Pane.Detail, Pane.List, Pane.Detail, Pane.List], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_pull_request_pane_walks_its_linked_work_items_on_overview_only()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = new PullRequestsViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction("select-pull-request:4821")).IsTrue();
        await page.Panel.Detail.AllLoaded;
        await Assert.That(page.SubjectName).IsEqualTo("!4821");
        var map = PullRequestKeyboard.MapFor(page);
        page.Panes.Focus(Pane.Detail);

        // The Overview's links: the two checks that link (orders-api CI's run, the quality gate's page), then the three
        // linked work items.
        await Assert.That(page.Links!.Count).IsEqualTo(5);
        for (var i = 0; i < 4; i++)
        {
            PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.J, KeyModifiers.None, map), page, out _);
        }

        var cursor = page.Panel.Detail.OverviewCursor;
        await Assert.That(((LinkedWorkItem)cursor.Current!.Value).Id).IsEqualTo(4102);

        // Enter opens it in the browser, as a click does (nothing is sent); the focus stays.
        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Enter, KeyModifiers.None, map), page, out _);
        await test.Services.Actions.LastRun;
        await Assert.That(test.Services.Actions.LastResult?.Succeeded ?? true).IsTrue();
        await Assert.That(page.Panes.IsDetailFocused).IsTrue();

        // On Comments the links are the threads (j/k select them, Enter shows one in its diff); on Commits the commits.
        await Assert.That(page.StartAction("tab:comments")).IsTrue();
        await Assert.That(page.Links!.Count).IsEqualTo(page.Panel.Detail.Comments.UnresolvedThreads.Count);
        await Assert.That(page.StartAction("tab:commits")).IsTrue();
        await page.Panel.Detail.AllLoaded;
        await Assert.That(page.Links).IsSameReferenceAs(page.Panel.Detail.CommitCursor);
        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.J, KeyModifiers.None, map), page, out _);
        await Assert.That(page.Panel.Detail.CommitCursor.Current).IsNotNull();
        await Assert.That(page.StartAction("tab:overview")).IsTrue();
        await Assert.That(((LinkedWorkItem)cursor.Current!.Value).Id).IsEqualTo(4102);

        // Another pull request: the cursor starts on none.
        page.MoveSelection(1);
        await page.Panel.Detail.AllLoaded;
        await Assert.That(page.Panel.Detail.OverviewCursor.Current).IsNull();
    }

    [Test]
    public async Task The_window_puts_the_focus_back_on_the_list_on_another_page_and_focus_actions_set_it()
    {
        using var services = new TestServices();
        var registry = new FeatureRegistry();
        var created = new List<FakePanePage>();
        registry.AddPage(new PageDefinition("home", "Home", "Icon.Home", RailPlacement.Top, ctx =>
        {
            var page = new FakePanePage(ctx.Panes);
            created.Add(page);
            return page;
        }));
        registry.AddPage(new PageDefinition("settings", "Settings", "Icon.Settings", RailPlacement.Bottom, _ => new object()));
        var window = new MainWindowViewModel(registry, services.Services);
        window.Start();

        await Assert.That(created[0].Panes).IsSameReferenceAs(window.Panes);
        await Assert.That(window.StartAction("focus:detail")).IsTrue();
        await Assert.That(window.Panes.IsDetailFocused).IsTrue();
        await Assert.That(window.StartAction("focus:list")).IsTrue();
        await Assert.That(window.Panes.IsListFocused).IsTrue();
        await Assert.That(window.StartAction("focus:side")).IsFalse();
        await Assert.That(window.StartAction("next-link")).IsFalse();

        window.Panes.Focus(Pane.Detail);
        window.NavigateTo("settings");
        await Assert.That(window.Panes.IsListFocused).IsTrue();
        await Assert.That(window.StartAction("focus:detail")).IsFalse();

        window.NavigateTo("home");
        created[0].Subject = null;
        await Assert.That(window.StartAction("focus:detail")).IsFalse();
    }

    private sealed class FakePanePage(PaneFocus panes) : IPanePage
    {
        public PaneFocus Panes { get; } = panes;

        public string? SubjectName => Subject;

        public string? Subject { get; set; } = "!1";

        public IPaneLinks? Links => null;

        public object? MoveSelection(int delta) => null;

        public bool StartAction(string name) => false;
    }
}
