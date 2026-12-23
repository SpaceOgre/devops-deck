using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// The palette with every slice registered: a page's own commands (views, scope, filters) are listed only while that
/// page is shown, and the entries come in order: the subjects' commands (the focused pane's subject first), the items
/// opened lately, the page's, "Go to", the panes', the general ones, and Exit last.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PaletteCommandsTests
{
    private static readonly string[] _pageCommandPrefixes = ["Pull requests: ", "Sprints: ", "Pipelines: ", "Deployments: "];

    [Test]
    public async Task The_sprints_scope_and_filter_commands_show_on_the_sprints_page_only()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        var shell = await Shell(test, SprintsFeature.PageKey);

        var titles = Titles(shell);
        await Assert.That(titles).Contains("Sprints: show everyone");
        await Assert.That(titles).Contains("Sprints: show mine");
        await Assert.That(titles).Contains("Sprints: filter by title or id");
        await Assert.That(OtherPagesCommands(titles, "Sprints: ")).IsEmpty();

        // The command acts on the page shown: the scope changes, no navigation.
        shell.BuildCommands().Single(c => c.Title == "Sprints: show mine").Run();
        await Assert.That(((SprintsViewModel)shell.CurrentPage!).Board.Scope).IsEqualTo(SprintsScope.Mine);

        foreach (var other in new[] { MainWindowViewModel.HomePage, PullRequestsFeature.PageKey, PipelinesFeature.PageKey })
        {
            shell.NavigateTo(other);
            await shell.WhenIdleAsync();
            await Assert.That(Titles(shell).Where(t => t.StartsWith("Sprints: ", StringComparison.Ordinal))).IsEmpty();
        }
    }

    [Test]
    public async Task A_direct_action_s_undo_is_the_palette_s_first_entry_until_another_result()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test, PullRequestsFeature.PageKey);
        await Assert.That(Titles(shell).Where(t => t.StartsWith("Undo: ", StringComparison.Ordinal))).IsEmpty();
        var (sent, undone) = (0, 0);
        var uri = new Uri("https://dev.azure.com/contoso-test/x");
        DevOpsDeck.App.Shared.Actions.ActionRequest Undo() => DevOpsDeck.App.Shared.Actions.ActionRequest.ForDirectWrite(
            "remove-like", "Removed your like.", new("DELETE", uri, string.Empty), "s", _ => { undone++; return Task.CompletedTask; }, Like);
        DevOpsDeck.App.Shared.Actions.ActionRequest Like() => DevOpsDeck.App.Shared.Actions.ActionRequest.ForDirectWrite(
            "like-comment", "Liked it.", new("POST", uri, string.Empty), "s", _ => { sent++; return Task.CompletedTask; }, Undo);

        await test.Services.Actions.RunAsync(Like());

        var first = shell.BuildCommands()[0];
        await Assert.That(first.Title).IsEqualTo("Undo: Liked it.");
        first.Run();
        await test.Services.Actions.LastRun;
        await Assert.That((sent, undone)).IsEqualTo((1, 1));
        test.Services.Actions.DismissResult();
        await Assert.That(Titles(shell).Where(t => t.StartsWith("Undo: ", StringComparison.Ordinal))).IsEmpty();
    }

    [Test]
    public async Task The_pull_request_view_and_filter_commands_show_on_the_pull_requests_page_only()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test, PullRequestsFeature.PageKey);

        var titles = Titles(shell);
        await Assert.That(titles).Contains("Pull requests: view " + PullRequestViews.MineName);
        await Assert.That(titles).Contains("Pull requests: view " + PullRequestViews.AllActiveName);
        await Assert.That(titles).Contains("Pull requests: filter by title or id");
        await Assert.That(OtherPagesCommands(titles, "Pull requests: ")).IsEmpty();

        // The command acts on the page shown.
        shell.BuildCommands().Single(c => c.Title == "Pull requests: view " + PullRequestViews.AllActiveName).Run();
        await shell.WhenIdleAsync();
        await Assert.That(((PullRequestsViewModel)shell.CurrentPage!).Views.Selected!.Name).IsEqualTo(PullRequestViews.AllActiveName);

        foreach (var other in new[] { MainWindowViewModel.HomePage, SprintsFeature.PageKey, PipelinesFeature.PageKey })
        {
            shell.NavigateTo(other);
            await shell.WhenIdleAsync();
            await Assert.That(Titles(shell).Where(t => t.StartsWith("Pull requests: ", StringComparison.Ordinal))).IsEmpty();
        }
    }

    [Test]
    public async Task The_deployments_filter_commands_show_on_the_deployments_page_only()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test, DeploymentsFeature.PageKey);

        var titles = Titles(shell);
        await Assert.That(shell.CurrentPageKey).IsEqualTo(DeploymentsFeature.PageKey);
        await Assert.That(titles).Contains("Deployments: filter by app, environment or version");
        await Assert.That(titles).Contains("Go to Deployments");
        await Assert.That(OtherPagesCommands(titles, "Deployments: ")).IsEmpty();

        foreach (var other in new[] { MainWindowViewModel.HomePage, PullRequestsFeature.PageKey, SprintsFeature.PageKey, PipelinesFeature.PageKey })
        {
            shell.NavigateTo(other);
            await shell.WhenIdleAsync();
            await Assert.That(Titles(shell).Where(t => t.StartsWith("Deployments: ", StringComparison.Ordinal))).IsEmpty();
        }
    }

    [Test]
    public async Task The_pipelines_scope_and_filter_commands_show_on_the_pipelines_page_only()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test, PipelinesFeature.PageKey);

        var titles = Titles(shell);
        await Assert.That(titles).Contains("Pipelines: show my runs");
        await Assert.That(titles).Contains("Pipelines: filter by pipeline, run or id");
        await Assert.That(OtherPagesCommands(titles, "Pipelines: ")).IsEmpty();
        await Assert.That(titles).Contains("Pipelines: show the last 30 days");
        await Assert.That(titles).Contains("Pipelines: show the last 90 days");
        await Assert.That(titles).DoesNotContain("Pipelines: show the last 7 days");
        await Assert.That(titles).Contains("Pipelines: choose which pipelines show");
        await Assert.That(titles).DoesNotContain("Pipelines: show all pipelines");

        // Hide the selected run's pipeline (billing-web CI, 42): then the chip's way back is a command too.
        shell.BuildCommands().Single(c => c.Title == "Pipelines: hide billing-web CI").Run();
        await shell.WhenIdleAsync();
        var page = (PipelinesViewModel)shell.CurrentPage!;
        await Assert.That(page.Panel.Hidden).IsEquivalentTo([42]);
        await Assert.That(Titles(shell)).Contains("Pipelines: show all pipelines");
        shell.BuildCommands().Single(c => c.Title == "Pipelines: show all pipelines").Run();
        await Assert.That(page.Panel.Hidden).IsEmpty();
        shell.BuildCommands().Single(c => c.Title == "Pipelines: show the last 30 days").Run();
        await Assert.That(page.Panel.WindowDays).IsEqualTo(30);

        foreach (var other in new[] { MainWindowViewModel.HomePage, PullRequestsFeature.PageKey, SprintsFeature.PageKey })
        {
            shell.NavigateTo(other);
            await shell.WhenIdleAsync();
            await Assert.That(Titles(shell).Where(t => t.StartsWith("Pipelines: ", StringComparison.Ordinal))).IsEmpty();
        }
    }

    [Test]
    public async Task The_subjects_come_first_then_the_page_the_pages_the_panes_the_general_ones_and_exit_last()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = await Shell(test, PullRequestsFeature.PageKey, new NoExit());
        await Assert.That(shell.StartAction("select-pull-request:4821")).IsTrue();
        await shell.WhenIdleAsync();
        await Assert.That(shell.StartAction("open-beside:workitem:4150")).IsTrue();
        await shell.WhenIdleAsync();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);

        var titles = Titles(shell);
        int First(Func<string, bool> match) => titles.FindIndex(t => match(t));
        int Last(Func<string, bool> match) => titles.FindLastIndex(t => match(t));
        bool Tab(string t) => t.StartsWith("Task 4150: ", StringComparison.Ordinal);
        bool Selection(string t) => t.StartsWith("!4821: ", StringComparison.Ordinal);
        bool Page(string t) => t == "Refresh" || t.StartsWith("Pull requests: ", StringComparison.Ordinal);
        bool Panes(string t) => t.StartsWith(ShellCommands.SidePaneCommandPrefix, StringComparison.Ordinal) || t.StartsWith(ShellCommands.ViewCommandPrefix, StringComparison.Ordinal);
        bool GoTo(string t) => t.StartsWith("Go to ", StringComparison.Ordinal);
        bool General(string t) => t.StartsWith("Theme: ", StringComparison.Ordinal) || t.StartsWith("Settings: ", StringComparison.Ordinal);

        // The side pane has the focus: its tab's commands first, then the selection's.
        await Assert.That(First(Tab)).IsEqualTo(0);
        await Assert.That(Last(Tab)).IsLessThan(First(Selection));
        await Assert.That(Last(Selection)).IsLessThan(First(Page));
        await Assert.That(Last(Page)).IsLessThan(First(GoTo));
        await Assert.That(Last(GoTo)).IsLessThan(First(Panes));
        await Assert.That(Last(Panes)).IsLessThan(First(General));
        await Assert.That(titles[^1]).IsEqualTo(ShellCommands.ExitCommandTitle);

        // The list has the focus: the selection first. Typing still filters across all of them.
        shell.Panes.Focus(Pane.List);
        titles = Titles(shell);
        await Assert.That(First(Selection)).IsEqualTo(0);
        await Assert.That(Last(Selection)).IsLessThan(First(Tab));
        await Assert.That(Last(Tab)).IsLessThan(First(Page));
        shell.OpenPalette();
        shell.Palette.Filter = "go to sprints";
        await Assert.That(shell.Palette.Items.Select(c => c.Title)).Contains("Go to Sprints");
    }

    private static async Task<MainWindowViewModel> Shell(TestServices test, string pageKey, IAppExit? exit = null)
    {
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services, exit);
        shell.Start(pageKey);
        await shell.WhenIdleAsync();
        return shell;
    }

    private static List<string> Titles(MainWindowViewModel shell) => [.. shell.BuildCommands().Select(c => c.Title)];

    private static List<string> OtherPagesCommands(List<string> titles, string own) =>
        [.. titles.Where(t => _pageCommandPrefixes.Any(p => p != own && t.StartsWith(p, StringComparison.Ordinal)))];

    private sealed class NoExit : IAppExit
    {
        public void Close()
        {
        }
    }
}
