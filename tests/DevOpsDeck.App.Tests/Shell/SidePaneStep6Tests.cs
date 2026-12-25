using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// The side pane in the window's view model: the palette lists the commands of both subjects (the list's selection and the
/// side pane's tab), each named by its subject and the focused pane's first; the side pane's and the view's own commands;
/// and hiding the list and the side pane, which only hides (nothing is read, closed or built again).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class SidePaneStep6Tests
{
    [Test]
    public async Task With_one_subject_the_slice_s_titles_stay_and_nothing_of_the_side_pane_is_listed()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, page) = Start(test);

        var titles = shell.BuildCommands().Select(c => c.Title).ToList();

        await Assert.That(titles).Contains("Fake: approve");
        await Assert.That(shell.BuildCommands().Single(c => c.Title == "Fake: approve").Shortcut).IsEqualTo("A");
        await Assert.That(titles.Any(t => t.StartsWith(ShellCommands.SidePaneCommandPrefix, StringComparison.Ordinal))).IsFalse();
        await Assert.That(titles).Contains("View: hide the list");
        await Assert.That(titles).DoesNotContain("View: hide the side pane");
        await Assert.That(titles).Contains("View: focus the detail pane");
        await Assert.That(titles).DoesNotContain("View: focus the list");

        // Nothing selected: no subject commands.
        page.Selected = false;
        await Assert.That(shell.BuildCommands().Any(c => c.Title.EndsWith(": approve", StringComparison.Ordinal))).IsFalse();
        await Assert.That(shell.BuildCommands().Select(c => c.Title)).DoesNotContain("View: focus the detail pane");
    }

    [Test]
    public async Task With_a_side_pane_tab_both_subjects_are_listed_by_name_the_focused_pane_s_first()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, page) = Start(test);
        var tab = shell.OpenBeside(new ItemRef("workitem", "4150"))!;
        await tab.Loaded;
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);

        // The side pane has the focus: its tab's commands first, with their keys; the selection's after, without.
        var commands = shell.BuildCommands();
        var task = commands.Where(c => c.Title.StartsWith("Task 4150: ", StringComparison.Ordinal)).ToList();
        var selection = commands.Single(c => c.Title == "!9999: approve");
        await Assert.That(task).IsNotEmpty();
        await Assert.That(commands.ToList().IndexOf(task[0])).IsLessThan(commands.ToList().IndexOf(selection));
        await Assert.That(task.All(c => c.Detail == "side pane")).IsTrue();
        await Assert.That(task.Any(c => c.Shortcut is not null)).IsTrue();
        await Assert.That(selection.Detail).IsEqualTo("selection");
        await Assert.That(selection.Shortcut).IsNull();
        await Assert.That(commands.Any(c => c.Title.StartsWith("Work item: ", StringComparison.Ordinal))).IsFalse();
        await Assert.That(task.Single(c => c.Title == "Task 4150: open in browser").Keywords).Contains("Work item: open in browser");

        // The list has the focus: the selection first, with its key.
        shell.Panes.Focus(Pane.List);
        commands = shell.BuildCommands();
        selection = commands.Single(c => c.Title == "!9999: approve");
        task = [.. commands.Where(c => c.Title.StartsWith("Task 4150: ", StringComparison.Ordinal))];
        await Assert.That(commands.ToList().IndexOf(selection)).IsLessThan(commands.ToList().IndexOf(task[0]));
        await Assert.That(selection.Shortcut).IsEqualTo("A");
        await Assert.That(task.All(c => c.Shortcut is null)).IsTrue();

        // Each command acts on the subject it names, whatever pane has the focus.
        selection.Run();
        await Assert.That(page.Approved).IsEqualTo(1);
        task.Single(c => c.Title == "Task 4150: open in browser").Run();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).EndsWith("/_workitems/edit/4150");
        await Assert.That(page.Approved).IsEqualTo(1);

        // open-palette shows the palette as it is now, for a screenshot.
        await Assert.That(shell.StartAction(ShellActions.OpenPaletteActionName)).IsTrue();
        await Assert.That(shell.Palette.IsOpen).IsTrue();
        await Assert.That(shell.Palette.OpenLevel("all")).IsTrue();
        await Assert.That(shell.Palette.Items.Select(c => c.Title)).Contains("!9999: approve");
    }

    [Test]
    public async Task The_side_pane_s_commands_move_close_and_hide_its_tabs()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Start(test);
        var first = shell.OpenBeside(new ItemRef("workitem", "4150"))!;
        var second = shell.OpenBeside(new ItemRef("pipelinerun", "9132"))!;
        await first.Loaded;
        await second.Loaded;
        PaletteCommand Command(string title) => shell.BuildCommands().Single(c => c.Title == title);

        await Assert.That(Command("Side pane: next tab").Shortcut).IsEqualTo("Ctrl+Tab");
        await Assert.That(Command("Side pane: close " + second.Name).Shortcut).IsEqualTo("Ctrl+W");
        Command("Side pane: previous tab").Run();
        await Assert.That(shell.SidePane.ActiveTab).IsSameReferenceAs(first);
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);

        Command("View: focus the list").Run();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.List);
        await Assert.That(Command("Side pane: close " + first.Name).Shortcut).IsNull();

        // Hidden, the side pane lists no tab commands and no subject; showing it lists them again.
        Command("View: hide the side pane").Run();
        await Assert.That(shell.ShowsSidePane).IsFalse();
        await Assert.That(shell.BuildCommands().Any(c => c.Title.StartsWith("Side pane: ", StringComparison.Ordinal) || c.Title.StartsWith("Task 4150: ", StringComparison.Ordinal))).IsFalse();
        await Assert.That(shell.BuildCommands().Select(c => c.Title)).Contains("Fake: approve");
        Command("View: show the side pane").Run();
        await Assert.That(shell.ShowsSidePane).IsTrue();

        Command("Side pane: close other tabs").Run();
        await Assert.That(shell.SidePane.Tabs.Select(t => t.Tab)).IsEquivalentTo([first]);
        Command("Side pane: close all tabs").Run();
        await Assert.That(shell.SidePane.HasTabs).IsFalse();
    }

    [Test]
    public async Task A_page_without_panes_lists_no_view_side_or_subject_commands()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Start(test);
        await (shell.OpenBeside(new ItemRef("workitem", "4150"))!).Loaded;

        shell.NavigateTo("settings");
        var titles = shell.BuildCommands().Select(c => c.Title).ToList();

        await Assert.That(titles.Any(t => t.StartsWith("View: ", StringComparison.Ordinal) || t.StartsWith("Side pane: ", StringComparison.Ordinal))).IsFalse();
        await Assert.That(titles.Any(t => t.StartsWith("Task 4150", StringComparison.Ordinal) || t.EndsWith(": approve", StringComparison.Ordinal))).IsFalse();
        await Assert.That(shell.StartAction(ShellActions.HideListActionName)).IsFalse();
        await Assert.That(shell.StartAction(ShellActions.HideSideActionName)).IsFalse();
    }

    [Test]
    public async Task Named_puts_the_subject_in_place_of_the_kind_and_keeps_the_old_title_findable()
    {
        var command = new PaletteCommand("Pull request: approve", () => { }) { Detail = "Key the retry budget", Shortcut = "A", Keywords = "vote" };

        var named = ShellCommands.Named(command, "!4821", place: "side pane", keysReach: false);

        await Assert.That(named.Title).IsEqualTo("!4821: approve");
        await Assert.That(named.Detail).IsEqualTo("side pane");
        await Assert.That(named.Shortcut).IsNull();
        await Assert.That(named.Keywords).IsEqualTo("Pull request: approve Key the retry budget vote");
        await Assert.That(ShellCommands.Named(command, "!4821", place: "selection", keysReach: true).Shortcut).IsEqualTo("A");
        await Assert.That(ShellCommands.Named(new PaletteCommand("Refresh", () => { }), "!4821", "selection", true).Title).IsEqualTo("!4821: Refresh");
    }

    [Test]
    public async Task Hiding_only_hides_the_same_page_tabs_and_contents_stay_and_nothing_is_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, page) = Start(test);
        var tab = shell.OpenBeside(new ItemRef("workitem", "4150"))!;
        await tab.Loaded;
        var content = tab.Content;
        var requests = fixtures.Requests.Count;

        // The side pane has the focus; hiding it goes back to where it came from (the list).
        await Assert.That(shell.StartAction(ShellActions.HideSideActionName)).IsTrue();
        await Assert.That(shell.Panes.IsSideHidden).IsTrue();
        await Assert.That(shell.ShowsSidePane).IsFalse();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.List);
        await Assert.That(shell.StartAction("focus:side")).IsFalse();

        // Hiding the focused list moves the focus to the detail pane.
        await Assert.That(shell.StartAction(ShellActions.HideListActionName)).IsTrue();
        await Assert.That(shell.Panes.IsListHidden).IsTrue();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Detail);
        await Assert.That(shell.StartAction("focus:list")).IsFalse();

        // Kept across pages, not saved.
        shell.NavigateTo("settings");
        shell.NavigateTo("home");
        await Assert.That(shell.Panes.IsListHidden).IsTrue();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Detail);

        await Assert.That(shell.StartAction(ShellActions.ToggleListActionName)).IsTrue();
        await Assert.That(shell.StartAction(ShellActions.ShowSideActionName)).IsTrue();
        await Assert.That(shell.Panes.IsListHidden).IsFalse();
        await Assert.That(shell.ShowsSidePane).IsTrue();

        // The same page, tab and content: nothing was closed, built again or read.
        await Assert.That(shell.CurrentPage).IsSameReferenceAs(page);
        await Assert.That(shell.SidePane.ActiveTab).IsSameReferenceAs(tab);
        await Assert.That(tab.Content).IsSameReferenceAs(content);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(requests);
    }

    // A tab following something live (a running job) stops while it is not seen: Ctrl+B or a page without the side pane
    // tell it, and showing it again tells it too.
    [Test]
    public async Task Hiding_the_side_pane_or_a_page_without_it_tells_the_tab_it_is_hidden()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Start(test);
        var tab = (DevOpsDeck.App.Features.WorkItems.WorkItemItemTab)shell.OpenBeside(new ItemRef("workitem", "4150"))!;
        await tab.Loaded;
        await Assert.That(tab.IsShown).IsTrue();

        await Assert.That(shell.StartAction(ShellActions.HideSideActionName)).IsTrue();
        await Assert.That(tab.IsShown).IsFalse();
        await Assert.That(shell.StartAction(ShellActions.ShowSideActionName)).IsTrue();
        await Assert.That(tab.IsShown).IsTrue();

        shell.NavigateTo("settings");
        await Assert.That(tab.IsShown).IsFalse();
        shell.NavigateTo("home");
        await Assert.That(tab.IsShown).IsTrue();
    }

    [Test]
    public async Task Opening_an_item_beside_shows_a_hidden_side_pane()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Start(test);
        await (shell.OpenBeside(new ItemRef("workitem", "4150"))!).Loaded;
        shell.StartAction(ShellActions.HideSideActionName);

        shell.OpenBeside(new ItemRef("pipelinerun", "9132"));

        await Assert.That(shell.Panes.IsSideHidden).IsFalse();
        await Assert.That(shell.ShowsSidePane).IsTrue();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);
    }

    private static (MainWindowViewModel Shell, FakePage Page) Start(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var page = new FakePage();
        var all = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(all);
        var registry = new FeatureRegistry();
        registry.AddPage(new PageDefinition("home", "Home", "Icon.Home", RailPlacement.Top, ctx => page.With(ctx.Panes)));
        registry.AddPage(new PageDefinition("settings", "Settings", "Icon.Settings", RailPlacement.Bottom, _ => new object()));
        foreach (var kind in all.Registry.ItemKinds)
        {
            registry.AddItemKind(kind);
        }

        foreach (var source in all.Registry.SubjectCommandSources)
        {
            registry.AddSubjectCommands(source);
        }

        registry.AddSubjectCommands((_, content) => content is FakePage fake
            ? new[] { new PaletteCommand("Fake: approve", () => fake.Approved++) { Shortcut = "A" } }
            : Array.Empty<PaletteCommand>());
        var shell = new MainWindowViewModel(registry, test.Services);
        shell.Start();
        return (shell, page);
    }

    private sealed class FakePage : IPanePage
    {
        private PaneFocus? _panes;

        public PaneFocus Panes => _panes ?? throw new InvalidOperationException("Not created by the shell.");

        public bool Selected { get; set; } = true;

        public int Approved { get; set; }

        public string? SubjectName => Selected ? "!9999" : null;

        public object? SubjectContent => Selected ? this : null;

        public IPaneLinks? Links => null;

        public FakePage With(PaneFocus panes)
        {
            _panes = panes;
            return this;
        }

        public object? MoveSelection(int delta) => null;

        public bool StartAction(string name) => false;
    }
}
