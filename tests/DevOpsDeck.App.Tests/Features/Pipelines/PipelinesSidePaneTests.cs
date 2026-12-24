using Avalonia.Input;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// The side pane beside the Pipelines page: the page is an <see cref="IPanePage"/>, so a tab opens beside its detail pane,
/// takes the focus, and the keys act on whichever pane has it, never falling through to the other subject.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PipelinesSidePaneTests
{
    private static readonly KeyModifiers[] _modifiers =
        [KeyModifiers.None, KeyModifiers.Shift, KeyModifiers.Control, KeyModifiers.Control | KeyModifiers.Shift, KeyModifiers.Alt];

    [Test]
    public async Task A_pull_request_opens_beside_the_pipelines_page_and_its_keys_never_reach_the_selected_run()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(PipelinesFeature.PageKey);
        await shell.WhenIdleAsync();
        var page = (PipelinesViewModel)shell.CurrentPage!;
        var selected = page.SubjectName;
        await Assert.That(selected).IsNotNull();

        await Assert.That(shell.StartAction("open-beside:pullrequest:4760")).IsTrue();
        await shell.WhenIdleAsync();

        await Assert.That(shell.ShowsSidePane).IsTrue();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);
        await Assert.That(shell.Panes.SideReturn).IsEqualTo(Pane.List);
        await Assert.That(shell.SidePane.ActiveTab!.Content).IsTypeOf<PullRequestDetailViewModel>();
        await Assert.That(shell.Panes.SideSubject).IsEqualTo("!4760");

        // The page's map with the side pane's, as the page's view builds it.
        var map = PipelineKeyboard.MapFor(page) with { Side = shell.SidePane.Keys };
        foreach (var pane in Enum.GetValues<Pane>())
        {
            var own = pane == Pane.Side ? PullRequestKeyboard.Kind : PipelineKeyboard.Kind;
            var other = pane == Pane.Side ? PipelineKeyboard.Kind : PullRequestKeyboard.Kind;
            foreach (var key in Enum.GetValues<Key>().Distinct())
            {
                foreach (var modifiers in _modifiers)
                {
                    var route = PaneKeys.Route(pane, key, modifiers, map);
                    if (route.Kind == KeyRouteKind.Action)
                    {
                        await Assert.That(route.Name).IsEqualTo(own.ActionFor(key, modifiers));
                    }
                    else if (pane == Pane.Side && own.ActionFor(key, modifiers) is null && other.ActionFor(key, modifiers) is not null)
                    {
                        // A run key while the pull request beside has the focus: refused, never the page's run.
                        await Assert.That(route.Kind).IsEqualTo(KeyRouteKind.Refused);
                        await Assert.That(route.Notice).Contains("does nothing on !4760");
                    }
                    else
                    {
                        await Assert.That(own.ActionFor(key, modifiers) is null || route.Kind != KeyRouteKind.None).IsTrue();
                    }
                }
            }
        }

        // Shift+X in the side pane is refused; in the list it cancels the page's run. R is the pull request's reply beside.
        await Assert.That(PaneKeys.Route(Pane.Side, Key.X, KeyModifiers.Shift, map).Kind).IsEqualTo(KeyRouteKind.Refused);
        await Assert.That(PaneKeys.Route(Pane.List, Key.X, KeyModifiers.Shift, map).Name).IsEqualTo(PipelineActions.Cancel.Name);
        await Assert.That(PaneKeys.Route(Pane.Side, Key.R, KeyModifiers.None, map).Name).IsEqualTo(PullRequestKeyboard.Kind.ActionFor(Key.R, KeyModifiers.None));

        // Esc goes back to the list it came from; the subject is the page's selection again.
        await Assert.That(PaneKeys.Apply(PaneKeys.Route(Pane.Side, Key.Escape, KeyModifiers.None, map), shell.SidePane, out _)).IsTrue();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.List);
        await Assert.That(page.SubjectName).IsEqualTo(selected);

        // The tab stays when another page is shown and comes back with the Pipelines page.
        shell.NavigateTo(MainWindowViewModel.HomePage);
        shell.NavigateTo(PipelinesFeature.PageKey);
        await Assert.That(shell.ShowsSidePane).IsTrue();
        await Assert.That(shell.SidePane.Count).IsEqualTo(1);
    }

    [Test]
    public async Task An_action_on_a_run_beside_reads_the_pages_list_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;
        using var page = new PipelinesViewModel(connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        using var tab = new PipelineRunItemTab(9132, connection, test.Services);
        var source = ProjectPipelineRunLists.Peek(connection)!.Source;
        var parked = await source.ParkedAsync(0);
        var refreshed = source.ParkedAsync(parked.Number);

        tab.RefreshNow();

        await refreshed.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static FeatureRegistry Registry()
    {
        var shell = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(shell);
        return shell.Registry;
    }
}
