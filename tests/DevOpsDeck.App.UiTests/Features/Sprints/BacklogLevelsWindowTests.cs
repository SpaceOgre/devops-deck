using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Sprints;

/// <summary>The Backlog view's level chooser, New button and tick in the window, at every width the list pane can have.</summary>
public class BacklogLevelsWindowTests
{
    private static readonly string[] _levels = ["level:Ideas", "level:Stories"];
    private static readonly string[] _everyLevel = ["level:Epics", "level:Features", "level:Ideas", "level:Stories"];

    [Test]
    public async Task The_filter_row_holds_the_level_and_one_new_button_at_every_width_of_the_list()
    {
        var swept = 0;
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo("sprints");
            foreach (var level in _levels)
            {
                await shell.WhenIdleAsync();
                shell.StartAction(level);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var view = window.GetVisualDescendants().OfType<SprintsView>().Single();
                var panes = view.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "Panes");
                var list = view.GetVisualDescendants().OfType<PaneFrame>().Single(f => f.Name == "ListFrame");
                foreach (var width in new[] { LayoutWidths.Token("Size.ListPane.Min"), LayoutWidths.Token("Size.ListPane") - 1, LayoutWidths.Token("Size.ListPane") })
                {
                    panes.ColumnDefinitions[0].Width = new GridLength(width);
                    await Layouts.SettleAsync(window);
                    var shown = list.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToList();
                    var buttons = shown.OfType<Button>().Where(b => ((b as ActionButton)?.Text ?? b.Content as string) is "New idea" or "New user story").ToList();
                    if (buttons.Count != 1)
                    {
                        found.Add($"{level} at {width}: {buttons.Count} New buttons");
                    }

                    foreach (var control in shown.Where(c => c is ComboBox || c.Name == "SearchBox").Concat(buttons))
                    {
                        var left = control.TranslatePoint(default, list)?.X ?? double.NaN;
                        if (!(left >= 0 && left + control.Bounds.Width <= list.Bounds.Width + 0.5) || control.Bounds.Width < 60)
                        {
                            found.Add($"{level} at {width}: {control.GetType().Name} spans {left:0}-{left + control.Bounds.Width:0} of {list.Bounds.Width:0}");
                        }
                    }

                    swept++;
                }
            }
        });

        await Assert.That(problems).IsEmpty();
        await Assert.That(swept).IsEqualTo(6);
    }

    [Test]
    public async Task The_new_buttons_text_is_never_cut_when_a_level_with_a_longer_name_is_shown_in_a_narrow_window()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                shell.NavigateTo("sprints");
                foreach (var level in _everyLevel)
                {
                    shell.StartAction(level);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                    var page = (SprintsViewModel)shell.CurrentPage!;
                    var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == page.Backlog.NewStoryText);
                    var given = button.Bounds.Width;
                    button.InvalidateMeasure();
                    foreach (var part in button.GetVisualDescendants().OfType<Control>())
                    {
                        part.InvalidateMeasure();
                    }

                    await Layouts.SettleAsync(window);
                    if (Math.Abs(button.Bounds.Width - given) > 0.5)
                    {
                        found.Add($"{level}: {page.Backlog.NewStoryText} had {given:0} px and needs {button.Bounds.Width:0}");
                    }
                }
            },
            width: 1000);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Another_level_chosen_in_the_list_takes_the_keys_and_the_drop_line_with_it()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo("sprints");
            await shell.WhenIdleAsync();
            shell.StartAction("view:backlog");
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var page = (SprintsViewModel)shell.CurrentPage!;
            var picker = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.IsEffectivelyVisible && c.ItemsSource == page.Levels.Options);
            picker.SelectedItem = page.Levels.Options.Single(o => o.Name == "Ideas");
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            if (page.Levels.Selected?.Name != "Ideas" || picker.SelectedItem != page.Levels.Selected || page.Backlog.Detail.Selected?.Id != 4320)
            {
                found.Add($"chosen: {page.Levels.Selected?.Name}, selected {page.Backlog.Detail.Selected?.Id}");
            }

            page.Backlog.Drop = page.Backlog.DropAt(4322, 4320, lowerHalf: false);
            await Layouts.SettleAsync(window);
            if (!window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "DropLine").IsVisible)
            {
                found.Add("no drop line on the level");
            }

            page.Backlog.Drop = null;
            window.GetVisualDescendants().OfType<SprintsView>().Single().GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "BacklogList").Focus();
            window.KeyPress(Key.C, RawInputModifiers.None, PhysicalKey.C, "c");
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            if (shell.Services.Actions.Pending?.Title != "New idea")
            {
                found.Add($"C opened {shell.Services.Actions.Pending?.Title ?? "nothing"}");
            }

            shell.Services.Actions.Cancel();
        });

        await Assert.That(problems).IsEmpty();
    }
}
