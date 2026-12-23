using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>A side tab in the main area in the real shell over the fixtures: what is read, "Show in …", the palette, leaving.</summary>
public class MainAreaTests
{
    private const string Approval = "5a3c1e00-0000-4000-8000-00000000a132";

    [Test]
    [Arguments("pullrequest:4760")]
    [Arguments("workitem:4150")]
    [Arguments("pipelinerun:9132")]
    [Arguments("approval:" + Approval)]
    [Arguments("help:")]
    public async Task Every_kind_moves_and_comes_back_with_the_same_content_and_no_request(string item)
    {
        await RunAsync(SprintsFeature.PageKey, async (shell, fixtures) =>
        {
            await OpenAsync(shell, item == "help:" ? new ItemRef(HelpFeature.ItemKind, HelpTopicId(shell)) : Ref(item));
            var tab = shell.SidePane.ActiveTab!;
            var content = tab.Content;
            var row = ((IPanePage)shell.CurrentPage!).Subject!.Ref;
            var reads = fixtures.Requests.Count;

            await Assert.That(shell.StartAction(ShellActions.OpenInMainActionName)).IsTrue();
            await shell.WhenIdleAsync();
            await Assert.That(shell.SidePane.Main.Tab).IsSameReferenceAs(tab);
            await Assert.That(shell.SidePane.Main.Content).IsSameReferenceAs(content);
            await Assert.That(shell.CurrentPageKey).IsEqualTo(SprintsFeature.PageKey);
            await Assert.That(shell.SidePane.Main.BackText).IsEqualTo("Sprints");

            await Assert.That(shell.StartAction(ShellActions.BackFromMainActionName)).IsTrue();
            await shell.WhenIdleAsync();
            await Assert.That(shell.SidePane.ActiveTab).IsSameReferenceAs(tab);
            await Assert.That(((IPanePage)shell.CurrentPage!).Subject!.Ref).IsEqualTo(row);
            await Assert.That(fixtures.Requests.Skip(reads)).IsEmpty();
        });
    }

    [Test]
    public async Task F5_reads_the_item_in_the_main_area_again_as_it_does_beside()
    {
        await RunAsync(SprintsFeature.PageKey, async (shell, fixtures) =>
        {
            await OpenAsync(shell, Ref("workitem:4150"));
            var before = fixtures.Requests.Count;
            shell.RefreshFocusedPane();
            await shell.WhenIdleAsync();
            var beside = fixtures.Requests.Skip(before).Order().ToList();

            shell.StartAction(ShellActions.OpenInMainActionName);
            await shell.WhenIdleAsync();
            before = fixtures.Requests.Count;
            shell.RefreshFocusedPane();
            await shell.WhenIdleAsync();

            await Assert.That(beside).IsNotEmpty();
            await Assert.That(fixtures.Requests.Skip(before).Order()).IsEquivalentTo(beside);
        });
    }

    [Test]
    public async Task Show_in_its_page_is_offered_only_while_that_page_s_list_has_the_item_and_selects_it()
    {
        await RunAsync(PullRequestsFeature.PageKey, async (shell, fixtures) =>
        {
            shell.NavigateTo(SprintsFeature.PageKey);
            await shell.WhenIdleAsync();
            await OpenAsync(shell, Ref("pullrequest:4760"));
            await OpenAsync(shell, Ref("pullrequest:4821"));
            var reads = fixtures.Requests.Count;

            // !4821 is a row of the page, !4760 is in none of its lists.
            shell.SidePane.Main.Move(shell.SidePane.Tabs[0]);
            await Assert.That(shell.SidePane.Main.ShowInText).IsNull();
            shell.SidePane.Main.Back();
            shell.SidePane.Main.Move(shell.SidePane.Tabs[1]);
            await Assert.That(shell.SidePane.Main.ShowInText).IsEqualTo("Show in Pull requests");
            await Assert.That(fixtures.Requests.Count).IsEqualTo(reads);

            await Assert.That(shell.StartAction(ShellActions.ShowInListActionName)).IsTrue();
            await shell.WhenIdleAsync();
            await Assert.That(shell.CurrentPageKey).IsEqualTo(PullRequestsFeature.PageKey);
            await Assert.That(((IPanePage)shell.CurrentPage!).Subject!.Ref).IsEqualTo(Ref("pullrequest:4821"));
            await Assert.That(shell.SidePane.Main.IsShown).IsFalse();
            await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.List);
        });
    }

    [Test]
    public async Task A_page_not_opened_yet_is_not_offered_and_nothing_is_read_to_find_out()
    {
        await RunAsync(SprintsFeature.PageKey, async (shell, fixtures) =>
        {
            await OpenAsync(shell, Ref("pullrequest:4821"));
            var reads = fixtures.Requests.Count;
            shell.StartAction(ShellActions.OpenInMainActionName);
            await Assert.That(shell.SidePane.Main.ShowInText).IsNull();
            await Assert.That(shell.StartAction(ShellActions.ShowInListActionName)).IsFalse();
            await Assert.That(fixtures.Requests.Count).IsEqualTo(reads);
        });
    }

    [Test]
    public async Task Another_page_and_the_same_page_again_leave_the_main_area()
    {
        await RunAsync(SprintsFeature.PageKey, async (shell, _) =>
        {
            await OpenAsync(shell, Ref("workitem:4150"));
            foreach (var page in new[] { PullRequestsFeature.PageKey, SprintsFeature.PageKey, SprintsFeature.PageKey })
            {
                shell.StartAction(ShellActions.OpenInMainActionName);
                await Assert.That(shell.SidePane.Main.IsShown).IsTrue();
                shell.NavigateTo(page);
                await shell.WhenIdleAsync();
                await Assert.That(shell.SidePane.Main.IsShown).IsFalse();
                await Assert.That(shell.SidePane.ActiveTab!.Ref).IsEqualTo(Ref("workitem:4150"));
            }
        });
    }

    [Test]
    public async Task A_connection_change_closes_the_item_in_the_main_area_and_keeps_a_help_topic_as_a_tab()
    {
        await RunAsync(SprintsFeature.PageKey, async (shell, _) =>
        {
            await OpenAsync(shell, new ItemRef(HelpFeature.ItemKind, HelpTopicId(shell)));
            await OpenAsync(shell, Ref("workitem:4150"));
            shell.StartAction(ShellActions.OpenInMainActionName);

            shell.ResetConnectionPages();

            await Assert.That(shell.SidePane.Main.IsShown).IsFalse();
            await Assert.That(shell.SidePane.Tabs.Select(t => t.Tab.Ref.Kind)).IsEquivalentTo([HelpFeature.ItemKind]);
        });
    }

    [Test]
    public async Task The_palette_moves_the_shown_tab_there_and_back_and_names_each_subject()
    {
        await RunAsync(SprintsFeature.PageKey, async (shell, _) =>
        {
            await OpenAsync(shell, Ref("workitem:4150"));
            Command(shell, "open Task 4150 in the main area").Run();
            await Assert.That(shell.SidePane.Main.Tab!.Ref).IsEqualTo(Ref("workitem:4150"));

            // The page's list waits behind the item: no command goes to it or hides it.
            var titles = Titles(shell);
            await Assert.That(titles.Any(t => t.Contains("the list", StringComparison.OrdinalIgnoreCase) && t.StartsWith("View", StringComparison.Ordinal))).IsFalse();
            await Assert.That(titles.Any(t => t.StartsWith("Task 4150: ", StringComparison.Ordinal))).IsTrue();

            Command(shell, "back to Sprints").Run();
            await Assert.That(shell.SidePane.Main.IsShown).IsFalse();
        });
    }

    [Test]
    public async Task Hiding_the_list_does_nothing_while_an_item_has_the_main_area_and_a_hidden_list_stays_hidden()
    {
        await RunAsync(SprintsFeature.PageKey, async (shell, _) =>
        {
            await OpenAsync(shell, Ref("workitem:4150"));
            shell.SetListHidden(true);
            shell.StartAction(ShellActions.OpenInMainActionName);
            await Assert.That(shell.SetListHidden(false)).IsFalse();
            shell.SidePane.Main.Back();
            await Assert.That(shell.Panes.IsListHidden).IsTrue();
        });
    }

    private static PaletteCommand Command(MainWindowViewModel shell, string ending) =>
        shell.BuildCommands().Single(c => c.Title.EndsWith(ending, StringComparison.Ordinal));

    private static List<string> Titles(MainWindowViewModel shell) => [.. shell.BuildCommands().Select(c => c.Title)];

    private static ItemRef Ref(string item) => new(item[..item.IndexOf(':', StringComparison.Ordinal)], item[(item.IndexOf(':', StringComparison.Ordinal) + 1)..]);

    private static string HelpTopicId(MainWindowViewModel shell) => HelpTopics.All[0].Id;

    private static async Task OpenAsync(MainWindowViewModel shell, ItemRef item)
    {
        await Assert.That(shell.OpenBeside(item)).IsNotNull();
        await shell.WhenIdleAsync();
    }

    // On one thread, as the app: the bar asks the page's rows when a tab was read.
    private static Task RunAsync(string page, Func<MainWindowViewModel, DefaultFixtures, Task> body) => OneThread.RunAsync(async () =>
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start(page);
        await shell.WhenIdleAsync();
        await body(shell, fixtures);
    });
}
