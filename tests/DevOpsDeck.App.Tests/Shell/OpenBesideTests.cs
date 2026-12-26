using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// <see cref="INavigator.OpenBeside"/>: it finds the kind the slices registered, builds the tab and opens it in
/// <see cref="MainWindowViewModel.SidePane"/>; anything it cannot open is refused with a notice.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class OpenBesideTests
{
    [Test]
    public async Task Every_slice_registers_its_kind_once()
    {
        var registry = Registry();

        await Assert.That(registry.ItemKinds.Select(k => k.Kind)).IsEquivalentTo(
            [PullRequestsFeature.ItemKind, WorkItemsFeature.ItemKind, PipelinesFeature.RunItemKind, PipelinesFeature.ApprovalItemKind, HelpFeature.ItemKind, WikiLink.ItemKind, LicencesTab.ItemKind]);
        await Assert.That(() => registry.AddItemKind(new ItemKindDefinition("WorkItem", "again", (_, _) => null))).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task An_unknown_kind_is_refused_with_a_notice()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);

        var tab = shell.OpenBeside(new ItemRef("board", "12"));

        await Assert.That(tab).IsNull();
        await Assert.That(shell.SidePane.HasTabs).IsFalse();
        await Assert.That(shell.Panes.Notice).IsEqualTo("Cannot open board:12: no page knows that kind of item.");
        await Assert.That(fixtures.Requests).IsEmpty();
    }

    [Test]
    public async Task An_id_the_kind_does_not_read_is_refused_with_a_notice()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);

        await Assert.That(shell.OpenBeside(new ItemRef("workitem", "abc"))).IsNull();
        await Assert.That(shell.Panes.Notice).IsEqualTo("Cannot open workitem:abc: 'abc' is not a work item id.");
        await Assert.That(shell.OpenBeside(new ItemRef("approval", "9132"))).IsNull();
        await Assert.That(shell.OpenBeside(new ItemRef("pullrequest", "-4"))).IsNull();
        await Assert.That(shell.SidePane.HasTabs).IsFalse();
    }

    [Test]
    public async Task Nothing_opens_without_a_connection()
    {
        using var test = new TestServices();
        var shell = new MainWindowViewModel(Registry(), test.Services);

        await Assert.That(shell.OpenBeside(new ItemRef("workitem", "4150"))).IsNull();
        await Assert.That(shell.Panes.Notice).IsEqualTo("Cannot open workitem:4150: not connected to Azure DevOps.");
    }

    [Test]
    public async Task Opening_builds_the_tab_reads_it_and_one_item_keeps_one_tab()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);

        var tab = shell.OpenBeside(new ItemRef("WorkItem", "#4150"));
        await Assert.That(tab).IsTypeOf<WorkItemItemTab>();
        await tab!.Loaded;
        await Assert.That(tab.Ref).IsEqualTo(new ItemRef("workitem", "4150"));
        await Assert.That(tab.Title).IsEqualTo("Write the rollback steps for the receipts service");
        await Assert.That(shell.SidePane.ActiveTab).IsSameReferenceAs(tab);

        // The same item again shows the same tab, read once.
        var reads = fixtures.Requests.Count;
        await Assert.That(shell.OpenBeside(new ItemRef("workitem", "4150"))).IsSameReferenceAs(tab);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(reads);

        // Another item opens a second tab beside it and shows it; closing the first disposes it.
        var run = shell.OpenBeside(new ItemRef("pipelinerun", "9132"));
        await Assert.That(run).IsTypeOf<PipelineRunItemTab>();
        await Assert.That(shell.SidePane.ActiveTab).IsSameReferenceAs(run);
        await Assert.That(shell.SidePane.Count).IsEqualTo(2);
        await run!.Loaded;
        await Assert.That(run.Title).IsEqualTo("web Deploy");
        shell.SidePane.Close(shell.SidePane.Tabs[0]);
        tab.Refresh();
        await Assert.That(tab.IsLoading).IsFalse(); // disposed
    }

    [Test]
    public async Task A_connection_change_closes_every_tab_of_azure_devops()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        var tab = (PullRequestItemTab)shell.OpenBeside(new ItemRef("pullrequest", "!4760"))!;
        await tab.Loaded;
        shell.OpenBeside(new ItemRef("workitem", "4150"));

        shell.ResetConnectionPages();

        await Assert.That(shell.SidePane.HasTabs).IsFalse();
        tab.Refresh();
        await Assert.That(tab.IsLoading).IsFalse(); // disposed: it reads nothing any more
    }

    [Test]
    public async Task The_open_beside_action_opens_items_focuses_the_side_pane_and_the_tabs_stay_across_pages()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var page = new PanePage();
        var registry = new FeatureRegistry();
        registry.AddPage(new PageDefinition("home", "Home", "Icon.Home", RailPlacement.Top, ctx => page.With(ctx.Panes)));
        registry.AddPage(new PageDefinition("settings", "Settings", "Icon.Settings", RailPlacement.Bottom, _ => new object()));
        foreach (var kind in Registry().ItemKinds)
        {
            registry.AddItemKind(kind);
        }

        var shell = new MainWindowViewModel(registry, test.Services);
        shell.Start();

        await Assert.That(shell.StartAction("open-beside:workitem:4150")).IsTrue();
        await Assert.That(shell.StartAction("open-beside:pullrequest:4760")).IsTrue();
        await Assert.That(shell.StartAction("open-beside:board")).IsFalse();
        await Assert.That(shell.SidePane.Count).IsEqualTo(2);
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);
        await Assert.That(shell.ShowsSidePane).IsTrue();
        await shell.WhenIdleAsync();

        // A page without a list and a detail pane shows no side pane, but its tabs stay for the next one that does.
        shell.NavigateTo("settings");
        await Assert.That(shell.ShowsSidePane).IsFalse();
        await Assert.That(shell.SidePane.Count).IsEqualTo(2);
        shell.NavigateTo("home");
        await Assert.That(shell.ShowsSidePane).IsTrue();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.List);
        await Assert.That(shell.SidePane.ActiveTab!.Ref).IsEqualTo(new ItemRef("pullrequest", "4760"));

        // focus:side goes there while it has a tab, as l and F6 do.
        await Assert.That(shell.StartAction("focus:side")).IsTrue();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);
        shell.SidePane.CloseAll();
        await Assert.That(shell.StartAction("focus:side")).IsFalse();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.List);
    }

    private sealed class PanePage : IPanePage
    {
        private PaneFocus? _panes;

        public PaneFocus Panes => _panes ?? throw new InvalidOperationException("Not created by the shell.");

        public string? SubjectName => null;

        public IPaneLinks? Links => null;

        public PanePage With(PaneFocus panes)
        {
            _panes = panes;
            return this;
        }

        public object? MoveSelection(int delta) => null;

        public bool StartAction(string name) => false;
    }

    private static FeatureRegistry Registry()
    {
        var shell = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(shell);
        return shell.Registry;
    }
}
