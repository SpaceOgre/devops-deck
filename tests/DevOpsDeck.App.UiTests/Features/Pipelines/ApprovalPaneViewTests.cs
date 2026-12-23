using System.Globalization;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// The panes of a deploy approval and of a deploy target from a side pane's narrowest to a wide one, with usual and large
/// text: one row of buttons with nothing lost, nothing past the edge, and an approval's box above its buttons.
/// </summary>
public class ApprovalPaneViewTests
{
    private static readonly bool[] _textSizes = [false, true];

    private static readonly int[] _widths = [400, 480, 560, 640, 760, 900, 1100];

    [Test]
    public async Task The_panes_keep_every_action_and_the_warning_above_them_at_every_width()
    {
        var (wrong, looked) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new DeploymentsViewModel(test.Services.Connection.Current!, test.Services, null);
            page.OnShown();
            await page.WhenLoadedAsync();
            var approval = new ApprovalDetailView { DataContext = page.Approvals!.Detail };
            var target = new DeploymentTargetDetailView { DataContext = page.Targets.Detail };
            var window = new Window { Width = 900, Height = 900 };
            window.Show();
            var found = new List<string>();
            var count = 0;
            (Control View, string Action)[] stops =
            [
                (approval, "select-approval"), (approval, "select-superseded-approval"), (approval, "select-other-approval:1"),
                (approval, "select-other-approval:2"), (approval, "select-other-approval:3"),
                (target, "select-target:web/Prod"), (target, "select-target:orders-api/Demo"), (target, "select-target:search-indexer/Prod"),
            ];
            foreach (var (view, action) in stops)
            {
                if (!page.StartAction(action))
                {
                    found.Add($"{action} did not start");
                    continue;
                }

                await page.WhenLoadedAsync();
                await page.Approvals.Detail.WhenReadAsync();
                page.Approvals.Detail.News.IsOpen = true;
                window.Content = view;
                foreach (var large in _textSizes)
                {
                    view.Classes.Set("large-text", large);
                    foreach (var width in _widths)
                    {
                        Layouts.ToWidth(window, width);
                        var where = string.Create(CultureInfo.InvariantCulture, $"{action} {width}{(large ? " large" : string.Empty)}");
                        var buttons = view.GetVisualDescendants().OfType<ActionRow>().Single();
                        var box = view.GetVisualDescendants().OfType<AttentionBox>().Single();
                        count++;
                        found.AddRange(ActionRows.WrongIn(buttons).Select(w => $"{where}: {w}"));
                        found.AddRange(ActionRows.PastTheEdge(view, width).Select(w => $"{where}: {w}"));
                        if (box.IsEffectivelyVisible && Boxes.Of(box, view).Bottom > Boxes.Of(buttons, view).Y)
                        {
                            found.Add($"{where}: the box is not above the buttons");
                        }

                        if (action == "select-superseded-approval" && !box.IsEffectivelyVisible)
                        {
                            found.Add($"{where}: the newer run is not said");
                        }
                    }
                }
            }

            window.Close();
            return (found, count);
        });

        await Assert.That(wrong).IsEmpty();
        await Assert.That(looked).IsEqualTo(112);
    }

    [Test]
    public async Task Each_link_shows_once_where_it_belongs()
    {
        var (closed, open) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new DeploymentsViewModel(test.Services.Connection.Current!, test.Services, null);
            page.OnShown();
            await page.WhenLoadedAsync();
            _ = page.StartAction("select-approval");
            var pane = page.Approvals!.Detail;
            await pane.WhenReadAsync();
            var view = new ApprovalDetailView { DataContext = pane };
            var window = new Window { Width = 900, Height = 1200, Content = view };
            window.Show();
            var before = Links();
            pane.News.ToggleCommand.Execute(null);
            var after = Links();
            window.Close();
            return (before, after);

            string Links()
            {
                Layouts.Settle(window);
                var shown = view.GetVisualDescendants().OfType<TitleFirstRowPanel>().Count(r => r.IsEffectivelyVisible);
                return string.Create(CultureInfo.InvariantCulture, $"{shown} of {pane.Links.Count}");
            }
        });

        await Assert.That(closed).IsEqualTo("1 of 1");
        await Assert.That(open).IsEqualTo("8 of 8");
    }

    [Test]
    public async Task A_checks_state_ends_at_the_same_edge_with_and_without_its_button()
    {
        var edges = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
            await panel.WhenLoadedAsync();
            panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4809);
            await panel.Detail.AllLoaded;
            var view = new PullRequestDetailView { DataContext = panel.Detail };
            var window = new Window { Width = 900, Height = 1200, Content = view };
            window.Show();
            Layouts.Settle(window);
            var rows = view.GetVisualDescendants().OfType<StackPanel>().Where(r => r.Classes.Contains("check-row") && r.IsEffectivelyVisible).ToList();
            var ends = rows.Select(r => r.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible && t.Text is { Length: > 0 } && !t.GetVisualAncestors().OfType<Panel>().Any(p => p.Classes.Contains("requeue")))
                .Max(t => Math.Round(Boxes.Of(t, view).Right))).ToList();
            var requeue = rows.SelectMany(r => r.GetVisualDescendants().OfType<Panel>()).Count(p => p.Classes.Contains("requeue") && p.IsVisible);
            window.Close();
            return (ends, requeue);
        });

        await Assert.That(edges.requeue).IsGreaterThan(0);
        await Assert.That(edges.ends.Count).IsGreaterThan(edges.requeue);
        await Assert.That(edges.ends.Distinct().Count()).IsEqualTo(1);
    }
}
