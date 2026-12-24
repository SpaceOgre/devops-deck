using System.Globalization;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// The top of a run's and a pipeline's pane from a side pane's narrowest to a wide one, with usual and large text: one row
/// of buttons with nothing lost, nothing past the edge, the box above the buttons.
/// </summary>
public class PipelineRunPaneTopViewTests
{
    private static readonly bool[] _textSizes = [false, true];

    private static readonly int[] _widths = [400, 480, 560, 640, 760, 900, 1100];

    [Test]
    public async Task The_panes_keep_every_action_and_the_box_above_them_at_every_width()
    {
        var (wrong, looked) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new PipelinesViewModel(test.Services.Connection.Current!, test.Services, null);
            page.OnShown();
            await page.WhenLoadedAsync();
            _ = page.StartAction("scope:everyone");
            await page.WhenLoadedAsync();
            var run = new PipelineRunDetailView { DataContext = page.Panel.Detail };
            var pipeline = new PipelineDetailView { DataContext = page.PipelineList.Detail };
            var window = new Window { Width = 900, Height = 900 };
            window.Show();
            var found = new List<string>();
            var count = 0;
            (Control View, string[] Actions, bool HasBox)[] stops =
            [
                (run, ["select-run:9117"], true), (run, ["select-run:9113"], true), (run, ["select-run:9125"], true),
                (run, ["select-run:9130"], true), (run, ["select-run:9111"], false),
                (pipeline, ["view:pipelines", "select-pipeline:52"], true), (pipeline, ["select-pipeline:50"], false),
            ];
            foreach (var (view, actions, hasBox) in stops)
            {
                foreach (var action in actions)
                {
                    if (!page.StartAction(action))
                    {
                        found.Add($"{action} did not start");
                    }

                    await page.WhenLoadedAsync();
                }

                await page.Panel.Detail.AllLoaded;
                if (actions[^1] == "select-run:9113")
                {
                    // A long name keeps the reason after it.
                    var row = page.Panel.Detail.Selected!;
                    row.Update(row.Snapshot! with { RequestedFor = "Alexandra Maximiliana Example-Sample of the Platform and Tooling Team" }, fixtures.Time.GetUtcNow());
                }

                window.Content = view;
                foreach (var large in _textSizes)
                {
                    view.Classes.Set("large-text", large);
                    foreach (var width in _widths)
                    {
                        Layouts.ToWidth(window, width);
                        var where = string.Create(CultureInfo.InvariantCulture, $"{actions[^1]} {width}{(large ? " large" : string.Empty)}");
                        var buttons = view.GetVisualDescendants().OfType<ActionRow>().Single();
                        var box = view.GetVisualDescendants().OfType<AttentionBox>().Single();
                        count++;
                        found.AddRange(ActionRows.WrongIn(buttons).Select(w => $"{where}: {w}"));
                        found.AddRange(ActionRows.PastTheEdge(view, width).Select(w => $"{where}: {w}"));
                        if (box.IsEffectivelyVisible != hasBox)
                        {
                            found.Add($"{where}: the box is {(hasBox ? "missing" : "there")}");
                        }
                        else if (hasBox && Boxes.Of(box, view).Bottom > Boxes.Of(buttons, view).Y)
                        {
                            found.Add($"{where}: the box is not above the buttons");
                        }
                    }
                }
            }

            window.Close();
            return (found, count);
        });

        await Assert.That(wrong).IsEmpty();
        await Assert.That(looked).IsEqualTo(98);
    }
}
