using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// The Pipelines page's pickers in the real (headless) window with the list pane at its minimum width
/// (<c>Size.ListPane.Min</c>) and at its default: the scope, window and pipelines pickers, the filter box and buttons, the
/// hidden-pipelines chip and "Show more" all stay inside the list pane and lie over nothing; the pipelines picker keeps
/// its minimum; and the open picker's list fits the window.
/// </summary>
public class PipelinesFilterRowLayoutTests
{
    private static readonly string[] _actions = ["window:30", "hide-pipeline:web Nightly"];

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task The_pickers_the_chip_and_show_more_fit_the_list_pane(bool narrowest)
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            var min = TokenOf("Size.ListPane.Min");
            if (narrowest)
            {
                test.Services.Settings.Update(s => s with { ListPaneWidth = min });
            }

            var (shell, window) = ShellWindow.Create(test);
            window.Show();
            try
            {
                shell.Start(PipelinesFeature.PageKey);
                await shell.WhenIdleAsync();
                foreach (var action in _actions)
                {
                    if (!shell.StartAction(action))
                    {
                        found.Add($"{action} did not start");
                    }

                    await shell.WhenIdleAsync();
                }

                await Layouts.SettleAsync(window);
                var view = window.GetVisualDescendants().OfType<PipelinesView>().Single();
                var list = Boxes.OrEmpty(view.FindControl<Control>("ListFrame")!, window);
                if (narrowest && Math.Abs(list.Width - min) > 1)
                {
                    found.Add($"the list pane is {list.Width} px, not its minimum {min}");
                }

                var parts = new (string Name, Control Control)[]
                {
                    ("scope", view.FindControl<Control>("ScopePicker")!),
                    ("window", view.FindControl<Control>("WindowPicker")!),
                    ("pipelines", view.FindControl<Control>("PipelinePicker")!),
                    ("filter box", view.FindControl<Control>("SearchBox")!),
                    ("hidden chip", view.FindControl<Control>("HiddenChip")!),
                };
                var boxes = parts.Select(p => (p.Name, Box: Boxes.OrEmpty(p.Control, window), p.Control.IsEffectivelyVisible)).ToList();
                foreach (var (name, box, visible) in boxes)
                {
                    if (!visible || box.Width < 1)
                    {
                        found.Add($"{name} is not shown");
                    }
                    else if (box.X < list.X - 0.5 || box.Right > list.Right + 0.5)
                    {
                        found.Add($"{name} ({box}) leaves the list pane ({list})");
                    }
                }

                for (var i = 0; i < boxes.Count; i++)
                {
                    for (var j = i + 1; j < boxes.Count; j++)
                    {
                        if (Overlaps(boxes[i].Box, boxes[j].Box))
                        {
                            found.Add($"{boxes[i].Name} {boxes[i].Box} lies over {boxes[j].Name} {boxes[j].Box} in {list}");
                        }
                    }
                }

                var picker = boxes.Single(b => b.Name == "pipelines").Box;
                if (picker.Width < TokenOf("Size.ViewPicker.Min") - 0.5)
                {
                    found.Add($"the pipelines picker is {picker.Width} px, under its minimum");
                }

                // The 30-day answer without web Nightly has more completed runs than the first screenful.
                var more = view.FindControl<Button>("CompletedMoreButton")!;
                var moreBox = Boxes.OrEmpty(more, window);
                if (!more.IsEffectivelyVisible || moreBox.X < list.X - 0.5 || moreBox.Right > list.Right + 0.5)
                {
                    found.Add($"Show more ({moreBox}) is not shown inside the list pane");
                }

                // Open: its list (in the overlay) fits the window.
                var page = (PipelinesViewModel)shell.CurrentPage!;
                page.Panel.IsPickerOpen = true;
                await page.Panel.PickerRead;
                await Layouts.SettleAsync(window);
                var search = window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == CheckListPicker.PartSearch);
                if (search is null || !search.IsEffectivelyVisible)
                {
                    found.Add("the open picker shows no search box");
                }
                else
                {
                    var frame = Boxes.OrEmpty(search.GetVisualAncestors().OfType<Border>().First(b => b.Bounds.Width > search.Bounds.Width + 1), window);
                    if (frame.Right > window.Bounds.Width + 0.5 || frame.Bottom > window.Bounds.Height + 0.5)
                    {
                        found.Add($"the open picker ({frame}) leaves the window");
                    }
                }

                if (page.Panel.Picker.Count != 11)
                {
                    found.Add($"the picker lists {page.Panel.Picker.Count} pipelines, not 11");
                }
            }
            finally
            {
                window.Close();
            }

            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    private static double TokenOf(string key) => (double)Application.Current!.FindResource(key)!;

    private static bool Overlaps(Rect a, Rect b)
    {
        var overlap = a.Intersect(b);
        return overlap.Width > 0.5 && overlap.Height > 0.5;
    }
}
