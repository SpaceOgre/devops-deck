using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Sprints;

/// <summary>
/// The Plan view in the real Sprints page: its keys, dragging across and onto a name in an open chooser, and its layout
/// from wide to the narrowest window.
/// </summary>
public class PlanWindowTests
{
    private static readonly string[] _menuEntries = ["Copy id", "Copy link", "Open in browser"];
    private static readonly string[] _ends = ["Esc", "a drop", "a lost capture", "the page left"];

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

    [Test]
    public async Task A_plan_drag_says_what_a_drop_does_and_marks_where_it_goes()
    {
        var problems = await OnPlan(async (window, page, found) =>
        {
            var board = page.Plan;
            var view = window.GetVisualDescendants().OfType<PlanView>().Single();
            var sides = view.GetVisualDescendants().OfType<PlanSideView>().ToList();
            Border Marked(int side) => sides[side].FindControl<Border>("DropFrame")!;
            var own = Centre(window, Row(window, 4165));
            var first = board.Left.Rows.First(r => !r.IsChild && r.Id != 4165).Id;
            var above = Row(window, first).TranslatePoint(new Point(40, 3), window)!.Value;
            var other = Centre(window, Row(window, 4170));

            // The cursor says whether it can be let go; the line and the frame say what that would do.
            window.MouseDown(own, MouseButton.Left, RawInputModifiers.None);
            foreach (var (where, at, cursor, line, marked) in new[]
            {
                ("own row", own + new Point(6, 0), HandCursors.Shown, false, false),
                ("own side, another place", above, HandCursors.Shown, true, false),
                ("the other side", other, HandCursors.Shown, true, true),
                ("outside", new Point(window.Bounds.Width / 2, 4), "No", false, false),
            })
            {
                window.MouseMove(at, RawInputModifiers.LeftMouseButton);
                await Layouts.SettleAsync(window);
                var lined = sides.Any(s => s.Drop is not null);
                if (view.Cursor?.ToString() != cursor || lined != line || Marked(1).IsVisible != marked || Marked(0).IsVisible || Cards(window).Count() != 1)
                {
                    found.Add($"{where}: cursor {view.Cursor}, line {lined}, marked {Marked(0).IsVisible}/{Marked(1).IsVisible}, {Cards(window).Count()} cards");
                }
            }

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(other, MouseButton.Left, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (Cards(window).Any() || view.Cursor is not null || Marked(1).IsVisible || board.Draft.Count != 0)
            {
                found.Add($"after Esc: {Cards(window).Count()} cards, cursor {view.Cursor}, draft {board.Draft.Count}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_drag_of_ticked_stories_says_how_many_and_marks_the_name_it_goes_to()
    {
        var problems = await OnPlan(async (window, page, found) =>
        {
            var board = page.Plan;
            var view = window.GetVisualDescendants().OfType<PlanView>().Single();
            await Press(window, Key.Space, PhysicalKey.Space);
            await Press(window, Key.J, PhysicalKey.J);
            await Press(window, Key.Space, PhysicalKey.Space);
            board.Right.IsChooserOpen = true;
            await Layouts.SettleAsync(window);
            var choice = window.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && b.DataContext is PlanChoice { Name: "Sprint 24", IsEnabled: true });

            window.MouseDown(Centre(window, Row(window, board.Left.Ticked.First())), MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(Centre(window, choice), RawInputModifiers.LeftMouseButton);
            window.MouseMove(Centre(window, choice), RawInputModifiers.LeftMouseButton);
            await Layouts.SettleAsync(window);
            var card = Cards(window).SingleOrDefault();
            if (card is not { Text: "2 stories", Data: null } || view.Cursor?.ToString() != HandCursors.Shown || !choice.Classes.Contains("plan-drop"))
            {
                found.Add($"card {card?.Text}, cursor {view.Cursor}, marked {choice.Classes.Contains("plan-drop")}");
            }

            window.MouseUp(Centre(window, choice), MouseButton.Left, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (Cards(window).Any() || view.Cursor is not null || board.Draft.Count != 2)
            {
                found.Add($"after the drop: {Cards(window).Count()} cards, draft {board.Draft.Count}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_plan_drag_whose_capture_is_taken_is_cancelled()
    {
        var problems = await OnPlan(async (window, page, found) =>
        {
            IPointer? pointer = null;
            window.AddHandler(InputElement.PointerMovedEvent, (_, e) => pointer = e.Pointer, handledEventsToo: true);
            var other = Centre(window, Row(window, 4170));
            window.MouseDown(Centre(window, Row(window, 4165)), MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(other, RawInputModifiers.LeftMouseButton);
            window.MouseMove(other, RawInputModifiers.LeftMouseButton);
            await Layouts.SettleAsync(window);
            pointer!.Capture(null);
            await Layouts.SettleAsync(window);
            window.MouseUp(other, MouseButton.Left, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            var view = window.GetVisualDescendants().OfType<PlanView>().Single();
            if (Cards(window).Any() || view.Cursor is not null || page.Plan.Draft.Count != 0)
            {
                found.Add($"{Cards(window).Count()} cards, cursor {view.Cursor}, draft {page.Plan.Draft.Count}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task No_tooltip_opens_under_a_drag_and_they_open_again_after_it()
    {
        var problems = await OnPlan(async (window, page, found) =>
        {
            var view = window.GetVisualDescendants().OfType<PlanView>().Single();
            var own = Centre(window, Row(window, 4165));
            var other = Centre(window, Row(window, 4170));
            IPointer? pointer = null;
            window.AddHandler(InputElement.PointerMovedEvent, (_, e) => pointer = e.Pointer, handledEventsToo: true);
            IEnumerable<Control> Open() => window.GetVisualDescendants().OfType<Control>().Where(ToolTip.GetIsOpen);

            // No delay, so a tooltip that may open does so as soon as the pointer is on its control.
            foreach (var tipped in window.GetVisualDescendants().OfType<Control>().Where(c => ToolTip.GetTip(c) is not null))
            {
                ToolTip.SetShowDelay(tipped, 0);
            }

            // Away and onto the row until its tooltip is open: one move can hit the frame drawn before.
            Task RestOn(Point at, int id) => Wait.UntilAsync(
                () => Open().Any(c => (c.DataContext as PlanRow)?.Id == id),
                $"the tooltip of {id}",
                () =>
                {
                    window.MouseMove(new Point(window.Bounds.Width / 2, 4), RawInputModifiers.None);
                    Layouts.SettleWithRenderTick();
                    window.MouseMove(at, RawInputModifiers.None);
                    Layouts.SettleWithRenderTick();
                });

            // One open before the press.
            await RestOn(own, 4165);

            foreach (var end in _ends)
            {
                // Each press at its own spot: two at one spot soon after each other are a double click, which opens the story.
                window.MouseDown(own + new Point(30 * Array.IndexOf(_ends, end), 0), MouseButton.Left, RawInputModifiers.None);
                window.MouseMove(other, RawInputModifiers.LeftMouseButton);
                window.MouseMove(other + new Point(2, 0), RawInputModifiers.LeftMouseButton);
                await Layouts.SettleAsync(window);
                if (Cards(window).Count() != 1 || Open().Any() || ToolTip.GetServiceEnabled(view))
                {
                    found.Add($"during the drag before {end}: {Cards(window).Count()} cards, {Open().Count()} tooltips, enabled {ToolTip.GetServiceEnabled(view)}");
                }

                if (end == "Esc")
                {
                    // Nor one of the window around the page.
                    var outside = window.GetVisualDescendants().OfType<Control>().First(c => ToolTip.GetTip(c) is not null
                        && c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c.Bounds.Width > 0 && !view.IsVisualAncestorOf(c));
                    window.MouseMove(Centre(window, outside), RawInputModifiers.LeftMouseButton);
                    await Layouts.SettleAsync(window);
                    if (Open().Any())
                    {
                        found.Add("a tooltip outside the page opened during the drag");
                    }

                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                }
                else if (end == "a lost capture")
                {
                    pointer!.Capture(null);
                }
                else if (end == "the page left")
                {
                    ((MainWindowViewModel)window.DataContext!).NavigateTo("home");
                    await Layouts.UntilAsync(window, () => !Cards(window).Any());
                }

                // A drop back on its own row changes nothing, so the rows stay where they were.
                window.MouseMove(own, RawInputModifiers.LeftMouseButton);
                window.MouseUp(own, MouseButton.Left, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                if (!ToolTip.GetServiceEnabled(view) || window.IsSet(ToolTip.ServiceEnabledProperty))
                {
                    found.Add($"after {end}: tooltips not put back");
                }

                if (end == "the page left")
                {
                    break;
                }

                await RestOn(other, 4170);
                await RestOn(own, 4165);
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_double_click_opens_the_story_beside_but_not_on_its_tick_box_or_chevron()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await Open(window, shell);
            var page = (SprintsViewModel)shell.CurrentPage!;
            var story = page.Plan.Left.Rows.First(r => r.CanFold).Id;

            foreach (var part in new[] { typeof(CheckBox), typeof(Button) })
            {
                var control = Row(window, story).GetVisualDescendants().OfType<Button>()
                    .First(b => b.IsEffectivelyVisible && b.GetType() == part);
                await DoubleClick(window, Centre(window, control));
                if (shell.SidePane.ActiveTab is not null)
                {
                    found.Add($"a double click on the {part.Name} opened {shell.SidePane.ActiveTab.Title}");
                }
            }

            var title = page.Plan.Left.Rows.Single(r => r.Id == story).Item.Title;
            var row = Row(window, story);
            var at = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(at, MouseButton.Left, RawInputModifiers.None);
            window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(at + new Point(0, 40), RawInputModifiers.LeftMouseButton);
            await Layouts.SettleAsync(window);
            if (Cards(window).Any())
            {
                found.Add("the second press of a double click started a drag");
            }

            window.MouseUp(at + new Point(0, 40), MouseButton.Left, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (shell.SidePane.ActiveTab?.Title != title)
            {
                found.Add($"a double click on the row opened {shell.SidePane.ActiveTab?.Title ?? "nothing"}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_rows_menu_opens_the_story_beside_first_and_by_Enter()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, test, found) =>
        {
            await Open(window, shell);
            var page = (SprintsViewModel)shell.CurrentPage!;
            var title = page.Plan.Left.Rows.Single(r => r.Id == 4165).Item.Title;

            // By the menu key, on the row that has the keyboard (Shift+F10 is Windows' own, the same request).
            window.GetVisualDescendants().OfType<PlanView>().Single().FocusRows();
            await Layouts.SettleAsync(window);
            await Press(window, Key.Apps, PhysicalKey.ContextMenu);
            var menu = MenuKeys.MenuOf(window.FocusManager?.GetFocusedElement())
                ?? window.GetVisualDescendants().OfType<ContextMenu>().FirstOrDefault();
            var first = menu?.Items.OfType<MenuItem>().First();
            if (first is not { Header: RowContextMenu.OpenBesideHeader, InputGesture: { Key: Key.Enter, KeyModifiers: KeyModifiers.None } })
            {
                found.Add($"the menu starts with {first?.Header ?? "nothing"}, {first?.InputGesture}");
                return;
            }

            var shownKey = first.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "PART_InputGestureText")?.Text;
            if (shownKey != "Enter")
            {
                found.Add($"the menu shows the key as {shownKey ?? "nothing"}");
            }

            // Enter right after it opened, and Enter on a line that was gone to, which is that line's.
            await Press(window, Key.Enter, PhysicalKey.Enter);
            if (shell.SidePane.ActiveTab?.Title != title)
            {
                found.Add($"Enter: {shell.SidePane.ActiveTab?.Title ?? "nothing"} beside, not {title}");
            }

            shell.SidePane.CloseAll();
            await Layouts.SettleAsync(window);
            window.GetVisualDescendants().OfType<PlanView>().Single().FocusRows();
            await Layouts.SettleAsync(window);
            await Press(window, Key.Apps, PhysicalKey.ContextMenu);
            await Press(window, Key.Down, PhysicalKey.ArrowDown);
            await Press(window, Key.Down, PhysicalKey.ArrowDown);
            await Press(window, Key.Enter, PhysicalKey.Enter);
            if (shell.SidePane.ActiveTab is not null || test.Clipboard.Copied.Count != 1)
            {
                found.Add($"Enter on the second line: {shell.SidePane.ActiveTab?.Title ?? "nothing"} beside, {test.Clipboard.Copied.Count} copied");
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task The_send_window_shows_no_picture_for_nobody_and_keeps_the_texts_in_line()
    {
        var problems = await OnPlan(async (window, page, found) =>
        {
            var board = page.Plan;
            var stories = board.Left.Rows.Where(r => !r.IsChild).ToList();
            var assigned = stories.First(r => r.Item.AssignedToPerson is not null);
            var nobody = stories.FirstOrDefault(r => r.Item.AssignedToPerson is null);
            if (nobody is null)
            {
                found.Add("no story of the left side is unassigned");
                return;
            }

            board.Left.Selection.SelectRow(assigned);
            board.Tick(assigned);
            board.Tick(nobody);
            board.MoveAcross();
            _ = board.ReviewAsync();
            await Layouts.UntilAsync(window, () => window.GetVisualDescendants().OfType<PlanReviewView>().Any(), "the send window");
            await Layouts.SettleAsync(window);

            var view = window.GetVisualDescendants().OfType<PlanReviewView>().Single();
            var lines = view.GetVisualDescendants().OfType<Avatar>()
                .Select(a => (Avatar: a, Line: (PlanReviewLine)a.DataContext!, Title: a.FindAncestorOfType<Grid>()!.GetVisualDescendants().OfType<TextBlock>()
                    .First(t => t.Text == ((PlanReviewLine)a.DataContext!).Title)))
                .ToList();
            if (lines.Count != 2 || lines.Count(l => l.Line.Person is null) != 1)
            {
                found.Add($"{lines.Count} lines, {lines.Count(l => l.Line.Person is null)} of nobody");
                return;
            }

            foreach (var (avatar, line, _) in lines)
            {
                if (avatar.IsEffectivelyVisible != line.Person is not null)
                {
                    found.Add($"{line.Title}: picture shown {avatar.IsEffectivelyVisible}");
                }
            }

            var starts = lines.Select(l => l.Title.TranslatePoint(default, window)!.Value.X).ToList();
            if (Math.Abs(starts[0] - starts[1]) > 0.5 || starts[0] <= view.TranslatePoint(default, window)!.Value.X)
            {
                found.Add($"the titles start at {starts[0]} and {starts[1]}");
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task The_rows_menu_and_its_keys_copy_and_open_the_row_it_was_opened_on()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, test, found) =>
        {
            await Open(window, shell);
            var page = (SprintsViewModel)shell.CurrentPage!;

            // A row of the other side, so the menu also has to move the keys there.
            Row(window, 4170).RaiseEvent(new ContextRequestedEventArgs());
            await Layouts.SettleAsync(window);
            var menu = MenuKeys.MenuOf(window.FocusManager?.GetFocusedElement())
                ?? window.GetVisualDescendants().OfType<ContextMenu>().FirstOrDefault();
            if (menu is null || !page.Plan.Right.IsActive)
            {
                found.Add($"menu {menu is not null}, right side active {page.Plan.Right.IsActive}");
                return;
            }

            var entries = menu.Items.OfType<MenuItem>().ToDictionary(i => (string)i.Header!);
            // The key it names is the one that works here: Enter opens the row beside.
            if (entries["Open in browser"].InputGesture is not { Key: Key.O, KeyModifiers: KeyModifiers.None })
            {
                found.Add($"the menu names {entries["Open in browser"].InputGesture} for Open in browser");
            }

            foreach (var header in _menuEntries)
            {
                entries[header].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Layouts.SettleAsync(window);
            }

            menu.Close();
            await Layouts.SettleAsync(window);
            Check("the menu", "4170", opened: 1);

            test.Clipboard.Copied.Clear();
            test.Launcher.Opened.Clear();
            await Press(window, Key.C, PhysicalKey.C, RawInputModifiers.Control);
            await Press(window, Key.C, PhysicalKey.C, RawInputModifiers.Control | RawInputModifiers.Shift);
            await Press(window, Key.O, PhysicalKey.O);
            Check("the keys", "4170", opened: 1);

            test.Clipboard.Copied.Clear();
            test.Launcher.Opened.Clear();
            var context = new FeatureContext(test.Services, new RecordingNavigator { CurrentPage = page });
            var commands = SprintsFeature.Commands(context)
                .Where(c => c.Title is "Work item: copy id" or "Work item: copy link" or "Work item: open in browser")
                .OrderBy(c => c.Title, StringComparer.Ordinal)
                .ToList();
            foreach (var command in commands)
            {
                command.Run();
                await Layouts.SettleAsync(window);
            }

            if (commands.Count != 3)
            {
                found.Add($"{commands.Count} palette commands");
            }

            Check("the palette", "4170", opened: 1);

            void Check(string how, string id, int opened)
            {
                var copied = test.Clipboard.Copied;
                if (copied.Count != 2 || copied[0] != id || !copied[1].EndsWith("/" + id, StringComparison.Ordinal) || test.Launcher.Opened.Count != opened
                    || !test.Launcher.Opened[0].AbsoluteUri.EndsWith("/" + id, StringComparison.Ordinal))
                {
                    found.Add($"{how}: copied [{string.Join(", ", copied)}], opened [{string.Join(", ", test.Launcher.Opened)}]");
                }
            }
        });

        await Assert.That(problems).IsEmpty();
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

    private static IEnumerable<DragCard> Cards(Window window) => window.GetVisualDescendants().OfType<DragCard>();

    private static async Task DoubleClick(Window window, Point at)
    {
        for (var i = 0; i < 2; i++)
        {
            window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(at, MouseButton.Left, RawInputModifiers.None);
        }

        await Layouts.SettleAsync(window);
    }
}
