using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// Which stage waits for which, in a real (headless) <see cref="PipelineRunDetailView"/>: boxes where they fit and lanes
/// where they do not, a box chosen with a click, the list going to its stage, and Esc ending the choice.
/// </summary>
public class RunStagePictureWindowTests
{
    [Test]
    public async Task Boxes_or_lanes_by_the_room_and_a_chosen_box_takes_the_list_to_its_stage()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var tab = new PipelineRunItemTab(9200, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            await tab.Detail.Picture.Loaded;
            var view = new PipelineRunDetailView { DataContext = tab.Detail };
            var window = new Window { Width = 900, Height = 520, Content = view };
            window.Show();
            Layouts.Settle(window);
            var found = new List<string>();
            var picture = tab.Detail.Picture;
            var scroll = view.FindControl<ScrollViewer>("StagesScroll")!;

            if (picture.Mode != StagePictureMode.Boxes)
            {
                found.Add($"900 px shows {picture.Mode}, not boxes");
            }

            var boxes = view.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is StageBoxItem && b.IsEffectivelyVisible).ToList();
            if (boxes.Count != 7)
            {
                found.Add($"{boxes.Count} boxes, not 7");
            }

            var prod = boxes.First(b => ((StageBoxItem)b.DataContext!).Name == "Deploy to Prod");
            var at = Boxes.Of(prod, window).Center;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Layouts.Settle(window);
            var list = view.FindControl<ItemsControl>("StageList")!;
            var row = list.ContainerFromIndex(picture.Rows.Count - 1)!;
            var top = row.TranslatePoint(default, scroll)!.Value.Y;
            if (scroll.Offset.Y <= 0 || top < -0.5 || top > scroll.Viewport.Height - 10)
            {
                found.Add($"Prod's row is at {top:0} of {scroll.Viewport.Height:0}, the list at {scroll.Offset.Y:0}");
            }

            var lit = picture.Items.Where(i => i.IsLit).Select(i => i.Name).ToList();
            if (picture.Items.Count(i => i.IsChosen) != 1 || !lit.SequenceEqual(["Smoke tests", "Deploy to Demo"]))
            {
                found.Add($"lit {string.Join(", ", lit)}");
            }

            // And one after the other, so that the four columns do not divide them all.
            foreach (var width in LayoutWidths.Sweep(440, 900).Concat([847, 848, 849, 850]))
            {
                window.Width = width;
                Layouts.Settle(window);
                var fits = picture.Sizes.Fits(picture.Boxes!, picture.Width);
                var expected = fits ? StagePictureMode.Boxes : StagePictureMode.Lanes;
                if (picture.Mode != expected)
                {
                    found.Add($"{width} px shows {picture.Mode}, not {expected}");
                }

                if (scroll.Extent.Width > scroll.Viewport.Width + 0.5)
                {
                    found.Add($"{width} px scrolls sideways ({scroll.Extent.Width:0} in {scroll.Viewport.Width:0})");
                }

                var right = view.GetVisualDescendants().OfType<Button>()
                    .Where(b => b.DataContext is StageBoxItem && b.IsEffectivelyVisible)
                    .Select(b => b.TranslatePoint(new Point(b.Bounds.Width, 0), view)!.Value.X)
                    .DefaultIfEmpty(0)
                    .Max();
                var section = view.FindControl<Border>("PictureSection")!;
                if (fits && right > section.TranslatePoint(new Point(section.Bounds.Width, 0), view)!.Value.X + 0.1)
                {
                    found.Add($"{width} px cuts a box off at {right:0}");
                }
            }

            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task In_the_app_the_main_area_shows_boxes_and_Esc_ends_the_choice_before_anything_else()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                var tab = (PipelineRunItemTab)shell.OpenBeside(new ItemRef("pipelinerun", "9200"))!;
                await shell.WhenIdleAsync();
                await tab.Detail.Picture.Loaded;
                await Layouts.SettleAsync(window);
                var picture = tab.Detail.Picture;
                if (picture.Mode != StagePictureMode.Lanes)
                {
                    found.Add($"the side pane shows {picture.Mode}, not lanes");
                }

                shell.StartAction("open-in-main");
                await Layouts.SettleAsync(window);
                if (picture.Mode != StagePictureMode.Boxes)
                {
                    found.Add($"the main area shows {picture.Mode}, not boxes");
                }

                var prod = window.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.IsEffectivelyVisible && b.DataContext is StageBoxItem { Name: "Deploy to Prod" });
                var at = Boxes.Of(prod, window).Center;
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
                await Layouts.SettleAsync(window);
                if (picture.Chosen is null)
                {
                    found.Add("a click chose nothing");
                }

                Keys.Press(window, Key.Escape, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                if (picture.Chosen is not null || !prod.IsEffectivelyVisible)
                {
                    found.Add("Esc did not end the choice and leave the run where it is");
                }
            },
            startPage: PipelinesFeature.PageKey);

        await Assert.That(problems).IsEmpty();
    }
}
