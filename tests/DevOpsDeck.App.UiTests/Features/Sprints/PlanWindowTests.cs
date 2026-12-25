using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Sprints;

/// <summary>
/// The Plan view in the real Sprints page: its keys, dragging across and onto a name in an open chooser, and its layout
/// from wide to the narrowest window.
/// </summary>
public class PlanWindowTests
{
    [Test]
    public async Task Space_ticks_S_moves_H_and_L_switch_side_and_Alt_up_orders()
    {
        var problems = await OnPlan(async (window, page, found) =>
        {
            var board = page.Plan;
            await Press(window, Key.Space, PhysicalKey.Space);
            await Press(window, Key.J, PhysicalKey.J);
            await Press(window, Key.Space, PhysicalKey.Space);
            if (board.Left.Ticked.Count != 2)
            {
                found.Add($"ticked {board.Left.Ticked.Count} after Space, J, Space");
            }

            await Press(window, Key.S, PhysicalKey.S);
            if (board.Draft.Count != 2)
            {
                found.Add($"{board.Draft.Count} moved after S");
            }

            await Press(window, Key.L, PhysicalKey.L);
            if (!board.Right.IsActive)
            {
                found.Add("L did not go to the right side");
            }

            await Press(window, Key.J, PhysicalKey.J);
            var selected = board.Selected?.Id;
            await Press(window, Key.Up, PhysicalKey.ArrowUp, RawInputModifiers.Alt);
            var first = board.Right.Rows[0].Id;
            if (selected is null || first != selected || board.Selected?.Id != selected)
            {
                found.Add($"after Alt+Up: selected {board.Selected?.Id}, first {first}, was {selected}");
            }

            await Press(window, Key.H, PhysicalKey.H);
            if (!board.Left.IsActive)
            {
                found.Add("H did not go back to the left side");
            }

            await Press(window, Key.Space, PhysicalKey.Space);
            await Press(window, Key.Escape, PhysicalKey.Escape);
            if (board.Left.Ticked.Count != 0)
            {
                found.Add("Esc did not clear the ticks");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_story_dragged_to_the_other_side_is_moved_in_the_plan_only()
    {
        var problems = await OnPlan(async (window, page, found) =>
        {
            var from = Centre(window, Row(window, 4165));
            var to = Centre(window, Row(window, 4170));

            await Drag(window, from, to);

            if (page.Plan.Draft.Find(4165)?.Target.Name != "Sprint 25" || page.HasUnsent)
            {
                found.Add($"draft {page.Plan.Draft.Find(4165)?.Target.Name ?? "nothing"}, unsent {page.HasUnsent}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Ticked_stories_are_dragged_together_onto_a_name_in_an_open_chooser()
    {
        var problems = await OnPlan(async (window, page, found) =>
        {
            var board = page.Plan;
            await Press(window, Key.Space, PhysicalKey.Space);
            await Press(window, Key.J, PhysicalKey.J);
            await Press(window, Key.Space, PhysicalKey.Space);
            var ticked = board.Left.Ticked.ToList();
            board.Right.IsChooserOpen = true;
            await Layouts.SettleAsync(window);
            var choice = window.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && b.DataContext is PlanChoice { Name: "Sprint 24", IsEnabled: true });

            await Drag(window, Centre(window, Row(window, ticked[0])), Centre(window, choice));

            if (board.Draft.Count != 2 || board.Draft.Items.Any(i => i.Target.Name != "Sprint 24"))
            {
                found.Add($"draft {string.Join(", ", board.Draft.Items.Select(i => $"{i.Id} to {i.Target.Name}"))}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_name_in_an_open_chooser_takes_the_drop_also_over_rows_of_the_sprint_under_it()
    {
        var problems = await OnPlan(async (window, page, found) =>
        {
            var board = page.Plan;
            await Press(window, Key.S, PhysicalKey.S);
            await Press(window, Key.S, PhysicalKey.S);
            board.Right.IsChooserOpen = true;
            await Layouts.SettleAsync(window);
            var rows = board.Right.Rows.Count;
            var covered = 0;
            var choices = window.GetVisualDescendants().OfType<Button>()
                .Where(b => b.IsEffectivelyVisible && b.DataContext is PlanChoice { IsEnabled: true }).ToList();
            foreach (var choice in choices.Where(c => (PlanChoice)c.DataContext! is { Place.IsFinished: false, Name: not "Sprint 25" }))
            {
                var at = Centre(window, choice);
                if (window.GetVisualDescendants().OfType<ListBoxItem>().Any(i => i.IsEffectivelyVisible && i.DataContext is PlanRow row
                    && board.Right.Rows.Contains(row) && Boxes.OrEmpty(i, window).Contains(at)))
                {
                    covered++;
                    var name = ((PlanChoice)choice.DataContext!).Name;
                    var id = board.Left.Rows.First(r => !r.IsChild).Id;
                    await Drag(window, Centre(window, Row(window, id)), at);
                    var went = board.Draft.Find(id)?.Target.Name;
                    if (went != name)
                    {
                        found.Add($"dropped on {name}, went to {went ?? "nowhere"}");
                    }

                    break;
                }
            }

            if (rows < 4 || covered == 0)
            {
                found.Add($"{rows} rows under the chooser, {covered} names over one");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_name_cut_out_of_an_open_chooser_takes_no_drop()
    {
        var problems = await OnPlan(async (window, page, found) =>
        {
            var board = page.Plan;
            board.Right.IsChooserOpen = true;
            await Layouts.SettleAsync(window);
            var choice = window.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && b.DataContext is PlanChoice { Name: "Sprint 24", IsEnabled: true });
            var chooser = choice.GetVisualAncestors().OfType<Border>().First(b => b.Name == "Chooser");
            var at = Centre(window, choice);
            chooser.MaxHeight = choice.TranslatePoint(default, chooser)!.Value.Y - 4;
            await Layouts.SettleAsync(window);

            await Drag(window, Centre(window, Row(window, 4165)), at);

            if (board.Draft.Find(4165)?.Target.Name == "Sprint 24")
            {
                found.Add("dropped into a name that is cut out of sight");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_stories_done_badge_says_what_it_counts_on_hover_and_to_a_screen_reader()
    {
        var problems = await OnPlan(async (window, page, found) =>
        {
            await Layouts.SettleAsync(window);
            var badges = window.GetVisualDescendants().OfType<Badge>()
                .Where(b => b.IsEffectivelyVisible && b.DataContext is PlanRow row && b.Text == row.Badge && row.Badge.EndsWith(" done", StringComparison.Ordinal))
                .ToList();
            foreach (var badge in badges)
            {
                var row = (PlanRow)badge.DataContext!;
                var tip = ToolTip.GetTip(badge) as string;
                if (tip != row.Item.ProgressToolTip || AutomationProperties.GetName(badge) != tip)
                {
                    found.Add($"#{row.Id}: tooltip {tip}, name {AutomationProperties.GetName(badge)}");
                }
            }

            if (badges.Count == 0)
            {
                found.Add("no done badge is shown");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_held_S_moves_once()
    {
        var problems = await OnPlan(async (window, page, found) =>
        {
            window.KeyPress(Key.S, RawInputModifiers.None, PhysicalKey.S, null);
            window.KeyPress(Key.S, RawInputModifiers.None, PhysicalKey.S, null);
            window.KeyPress(Key.S, RawInputModifiers.None, PhysicalKey.S, null);
            window.KeyRelease(Key.S, RawInputModifiers.None, PhysicalKey.S, null);
            await Layouts.SettleAsync(window);
            if (page.Plan.Draft.Count != 1)
            {
                found.Add($"{page.Plan.Draft.Count} moved by a held S");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_bar_and_the_sides_stay_inside_the_window_from_wide_to_narrow()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, test, found) =>
        {
            // A long report of an earlier send, above the bar.
            PlanStore.For(test.Services, test.Services.Connection.Primary!).Report = string.Join(' ', Enumerable.Repeat("Not moved: 4165, someone changed it while you planned.", 40));
            await Open(window, shell);
            var page = (SprintsViewModel)shell.CurrentPage!;
            page.Plan.MoveAcross();
            var min = (int)(double)Application.Current!.FindResource("Size.Window.MinWidth")!;
            var both = LayoutWidths.PlanBothSidesFrom() + LayoutWidths.Token("Size.Rail");
            window.Height = (double)Application.Current!.FindResource("Size.Window.MinHeight")!;
            foreach (var width in LayoutWidths.NamedOnly(1440, min))
            {
                window.Width = width;
                await Layouts.SettleAsync(window);
                Check(window, width, width >= both, found);
            }

            foreach (var width in new[] { (int)both - 1, (int)both, (int)both + 1 }.Where(w => w >= min))
            {
                window.Width = width;
                await Layouts.SettleAsync(window);
                Check(window, width, width >= both, found);
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    private static void Check(MainWindow window, int width, bool both, List<string> found)
    {
        var view = window.GetVisualDescendants().OfType<PlanView>().Single();
        var sides = view.GetVisualDescendants().OfType<PlanSideView>().Where(s => s.IsEffectivelyVisible).ToList();
        if (sides.Count != (both ? 2 : 1))
        {
            found.Add($"{width}: {sides.Count} sides shown");
        }

        var area = Boxes.OrEmpty(view, window);
        var buttons = view.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.Content is string text && (text.StartsWith("Review", StringComparison.Ordinal) || text == "Discard" || text == "Dismiss"))
            .ToList();
        if (buttons.Count != 3)
        {
            found.Add($"{width}: {buttons.Count} of Dismiss, Discard and Review");
        }

        foreach (var button in buttons)
        {
            var box = Boxes.OrEmpty(button, window);
            if (box.Right > area.Right + 0.5 || box.X < area.X - 0.5 || box.Bottom > area.Bottom + 0.5 || box.Width < 1)
            {
                found.Add($"{width}: {button.Content} {box} leaves {area}");
            }
        }

        if (sides.Any(s => s.Bounds.Height < 100))
        {
            found.Add($"{width}: the report leaves a side {sides.Min(s => s.Bounds.Height)} high");
        }

        if (sides.Count == 2 && Boxes.OrEmpty(sides[0], window).Intersect(Boxes.OrEmpty(sides[1], window)).Width > 0.5)
        {
            found.Add($"{width}: the sides overlap");
        }
    }

    [Test]
    public async Task Shift_T_in_a_work_item_pane_beside_adds_a_tag_and_never_reaches_the_lists()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await Open(window, shell);
            var page = (SprintsViewModel)shell.CurrentPage!;
            var tab = (WorkItemItemTab)shell.OpenBeside(WorkItemItemTab.RefOf(4101))!;
            shell.StartAction("focus:side");
            await shell.WhenIdleAsync();
            await tab.WhenIdleAsync();
            await Layouts.SettleAsync(window);

            var selected = page.Plan.Selected?.Id;
            await Press(window, Key.T, PhysicalKey.T, RawInputModifiers.Shift);
            var editor = tab.Detail.TagEditing;
            await editor.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            if (!editor.IsPickerOpen)
            {
                found.Add($"Shift+T opened nothing; focused {shell.Panes.Focused}");
            }

            foreach (var (key, physical) in new[] { (Key.Space, PhysicalKey.Space), (Key.S, PhysicalKey.S), (Key.L, PhysicalKey.L), (Key.Delete, PhysicalKey.Delete) })
            {
                await Press(window, key, physical);
            }

            await Press(window, Key.Down, PhysicalKey.ArrowDown, RawInputModifiers.Alt);
            if (page.Plan.Left.Ticked.Count != 0 || page.Plan.Draft.Count != 0 || page.Plan.Right.IsActive || page.Plan.Selected?.Id != selected)
            {
                found.Add($"the lists moved: ticked {page.Plan.Left.Ticked.Count}, draft {page.Plan.Draft.Count}, right {page.Plan.Right.IsActive}");
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    private static Task<List<string>> OnPlan(Func<MainWindow, SprintsViewModel, List<string>, Task> body) =>
        ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await Open(window, shell);
            await body(window, (SprintsViewModel)shell.CurrentPage!, found);
        });

    private static async Task Open(MainWindow window, MainWindowViewModel shell)
    {
        shell.NavigateTo("sprints");
        foreach (var action in new[] { "view:plan", "select-work-item:4165", "focus:list" })
        {
            await shell.WhenIdleAsync();
            shell.StartAction(action);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
        }
    }

    private static async Task Press(Window window, Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, physical, null);
        window.KeyRelease(key, modifiers, physical, null);
        await Layouts.SettleAsync(window);
    }

    private static async Task Drag(Window window, Point from, Point to)
    {
        window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        await Layouts.SettleAsync(window);
        window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
        await Layouts.SettleAsync(window);
    }

    private static ListBoxItem Row(Window window, int id) => window.GetVisualDescendants()
        .OfType<ListBoxItem>()
        .Single(i => i.IsEffectivelyVisible && i.DataContext is PlanRow row && row.Id == id);

    private static Point Centre(Window window, Control target) =>
        target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
}
