using Avalonia;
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
/// Rearranging the backlog in the real Sprints page: a drag with its drop line, Esc, the Alt keys, and the filter row and
/// heading inside the narrowest list in both views.
/// </summary>
public class BacklogDragWindowTests
{
    private static readonly string[] _setup = ["view:backlog", "select-work-item:4165", "focus:list"];

    [Test]
    public async Task A_dragged_story_shows_a_line_and_is_sent_when_let_go()
    {
        var problems = await OnBacklog(async (window, page, _, found) =>
        {
            var line = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "DropLine");
            var from = Centre(window, Row(window, 4165));
            var target = Row(window, 4160);
            var above = target.TranslatePoint(new Point(target.Bounds.Width / 2, 3), window)!.Value;

            window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(above, RawInputModifiers.LeftMouseButton);
            await Layouts.SettleAsync(window);
            if (!line.IsVisible || page.Backlog.Drop is null || page.HasUnsent)
            {
                found.Add($"while dragging: line {line.IsVisible}, drop {page.Backlog.Drop}");
            }

            window.MouseUp(above, MouseButton.Left, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            await page.Backlog.WhenMovesSettledAsync();
            await Layouts.SettleAsync(window);
            if (line.IsVisible || First(page) != 4165)
            {
                found.Add($"after the drop: line {line.IsVisible}, first {First(page)}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_click_that_slips_on_a_task_says_nothing_until_the_pointer_leaves_the_row()
    {
        var problems = await OnBacklog(async (window, page, _, found) =>
        {
            page.StartAction("expand-all");
            await Layouts.SettleAsync(window);
            var child = page.Backlog.Groups[0].Rows.First(r => r.IsChild);
            var row = Row(window, child.Id);
            var at = Centre(window, row);

            window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(at + new Point(6, 0), RawInputModifiers.LeftMouseButton);
            await Layouts.SettleAsync(window);
            if (page.Panes.Notice is not null)
            {
                found.Add($"still on the row: {page.Panes.Notice}");
            }

            window.MouseMove(at + new Point(0, row.Bounds.Height), RawInputModifiers.LeftMouseButton);
            await Layouts.SettleAsync(window);
            if (page.Panes.Notice != OrderReasons.ChildReason)
            {
                found.Add($"off the row: {page.Panes.Notice ?? "no notice"}");
            }

            window.MouseUp(at + new Point(0, row.Bounds.Height), MouseButton.Left, RawInputModifiers.None);
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Esc_cancels_a_drag()
    {
        var problems = await OnBacklog(async (window, page, _, found) =>
        {
            var line = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "DropLine");
            var target = Row(window, 4160);
            var above = target.TranslatePoint(new Point(target.Bounds.Width / 2, 3), window)!.Value;
            window.MouseDown(Centre(window, Row(window, 4165)), MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(above, RawInputModifiers.LeftMouseButton);
            await Layouts.SettleAsync(window);

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(above, MouseButton.Left, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            await page.Backlog.WhenMovesSettledAsync();

            if (line.IsVisible || page.Backlog.Drop is not null || page.HasUnsent || First(page) != 4160)
            {
                found.Add($"after Esc: line {line.IsVisible}, drop {page.Backlog.Drop}, first {First(page)}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Alt_up_and_alt_home_move_the_selected_story_and_keep_the_focus()
    {
        var problems = await OnBacklog(async (window, page, test, found) =>
        {
            window.KeyPress(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);
            window.KeyRelease(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);
            await Layouts.SettleAsync(window);
            var order = page.Backlog.Groups[0].Rows.Select(r => r.Id).ToList();
            if (order.IndexOf(4165) != 1 || page.Backlog.Detail.Selected?.Id != 4165)
            {
                found.Add($"after Alt+Up: [{string.Join(", ", order)}]");
            }

            window.KeyPress(Key.Home, RawInputModifiers.Alt, PhysicalKey.Home, null);
            window.KeyRelease(Key.Home, RawInputModifiers.Alt, PhysicalKey.Home, null);
            await Layouts.SettleAsync(window);
            if (First(page) != 4165 || Row(window, 4165) is not { IsSelected: true })
            {
                found.Add($"after Alt+Home: first {First(page)}");
            }

            test.Time.Advance(BacklogBoard.ReorderPause);
            await page.Backlog.WhenMovesSettledAsync();
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    [Arguments("view:sprints")]
    [Arguments("view:backlog")]
    public async Task The_filter_row_and_heading_stay_inside_the_narrowest_list(string view)
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, test, found) =>
        {
            var min = (double)Application.Current!.FindResource("Size.ListPane.Min")!;
            test.Services.Settings.Update(s => s with { ListPaneWidth = min });
            window.Width = (double)Application.Current!.FindResource("Size.Window.MinWidth")!;
            shell.NavigateTo("sprints");
            await shell.WhenIdleAsync();
            shell.StartAction(view);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);

            var frame = window.GetVisualDescendants().OfType<SprintsView>().Single().FindControl<Control>("ListFrame")!;
            var list = Boxes.OrEmpty(frame, window);
            var parts = frame.GetVisualDescendants().OfType<Control>()
                .Where(c => c is Button or TextBox or ComboBox && c.IsEffectivelyVisible
                    && c.FindAncestorOfType<ListBox>() is null && c.FindAncestorOfType<TextBox>() is null)
                .Select(c => (Name: $"{c.GetType().Name} {(c as ContentControl)?.Content}", Box: Boxes.OrEmpty(c, window)))
                .ToList();
            if (parts.Count < 4)
            {
                found.Add($"only {parts.Count} controls above the list");
            }

            for (var i = 0; i < parts.Count; i++)
            {
                if (parts[i].Box.X < list.X - 0.5 || parts[i].Box.Right > list.Right + 0.5)
                {
                    found.Add($"{parts[i].Name} {parts[i].Box} leaves the list {list}");
                }

                for (var j = i + 1; j < parts.Count; j++)
                {
                    var over = parts[i].Box.Intersect(parts[j].Box);
                    if (over.Width > 0.5 && over.Height > 0.5)
                    {
                        found.Add($"{parts[i].Name} {parts[i].Box} lies over {parts[j].Name} {parts[j].Box}");
                    }
                }
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_card_follows_the_pointer_and_the_cursor_says_what_a_drop_does()
    {
        var problems = await OnBacklog(async (window, page, _, found) =>
        {
            var view = window.GetVisualDescendants().OfType<SprintsView>().Single();
            var target = Row(window, 4160);
            var above = target.TranslatePoint(new Point(target.Bounds.Width / 2, 3), window)!.Value;
            var own = Centre(window, Row(window, 4165));
            var title = page.Detail.Selected!.Title;
            var sprint = page.Backlog.Groups.First(g => g.Rows.Count > 0 && g.Rows.All(r => r.Id != 4165)).Rows[0].Id;

            window.MouseDown(own, MouseButton.Left, RawInputModifiers.None);
            foreach (var (where, at, cursor, line) in new[]
            {
                ("own row", own + new Point(6, 0), HandCursors.Shown, false),
                ("another place in the group", above, HandCursors.Shown, true),
                ("a story of another group", Centre(window, Row(window, sprint)), "No", false),
                ("the toolbar", new Point(window.Bounds.Width / 2, 4), "No", false),
                ("the corner", new Point(window.Bounds.Width - 2, window.Bounds.Height - 2), "No", false),
            })
            {
                window.MouseMove(at, RawInputModifiers.LeftMouseButton);
                await Layouts.SettleAsync(window);
                var dropLine = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "DropLine");
                if (view.Cursor?.ToString() != cursor || dropLine.IsVisible != line)
                {
                    found.Add($"{where}: cursor {view.Cursor}, not {cursor}; line {dropLine.IsVisible}");
                }

                var card = Cards(window).SingleOrDefault();
                var box = card is null ? default : Boxes.OrEmpty(card, window);
                if (card is null || card.Text != title || card.Data is null || card.IsHitTestVisible || box.Width < 1
                    || box.X < 0 || box.Y < 0 || box.Right > window.Bounds.Width + 0.5 || box.Bottom > window.Bounds.Height + 0.5)
                {
                    found.Add($"{where}: card {card?.Text} {box}");
                }
            }

            window.MouseUp(new Point(window.Bounds.Width / 2, 4), MouseButton.Left, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (Cards(window).Any() || view.Cursor is not null || page.HasUnsent)
            {
                found.Add($"after a drop nowhere: {Cards(window).Count()} cards, cursor {view.Cursor}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    [Arguments("drop")]
    [Arguments("esc")]
    [Arguments("capture")]
    [Arguments("page")]
    public async Task The_card_is_gone_when_the_drag_ends(string how)
    {
        var problems = await OnBacklog(async (window, page, _, found) =>
        {
            IPointer? pointer = null;
            window.AddHandler(InputElement.PointerMovedEvent, (_, e) => pointer = e.Pointer, handledEventsToo: true);
            var target = Row(window, 4160);
            var above = target.TranslatePoint(new Point(target.Bounds.Width / 2, 3), window)!.Value;
            window.MouseDown(Centre(window, Row(window, 4165)), MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(above, RawInputModifiers.LeftMouseButton);
            window.MouseMove(above, RawInputModifiers.LeftMouseButton);
            await Layouts.SettleAsync(window);
            if (Cards(window).Count() != 1)
            {
                found.Add($"{Cards(window).Count()} cards while dragging");
            }

            switch (how)
            {
                case "drop":
                    window.MouseUp(above, MouseButton.Left, RawInputModifiers.None);
                    break;
                case "esc":
                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    break;
                case "capture":
                    pointer!.Capture(null);
                    break;
                default:
                    page.StartAction("view:sprints");
                    break;
            }

            await Layouts.UntilAsync(window, () => !Cards(window).Any(), $"the card to go after {how}");
            await page.Backlog.WhenMovesSettledAsync();
            var view = window.GetVisualDescendants().OfType<SprintsView>().SingleOrDefault();
            if (view?.Cursor is not null)
            {
                found.Add($"{how}: the cursor is still {view.Cursor}");
            }

            if (how != "drop" && (page.HasUnsent || page.Backlog.Drop is not null))
            {
                found.Add($"{how}: unsent {page.HasUnsent}, drop {page.Backlog.Drop}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    private static Task<List<string>> OnBacklog(Func<MainWindow, SprintsViewModel, Tests.Support.TestServices, List<string>, Task> body) =>
        ShellWindow.RunAsync(async (window, shell, test, found) =>
        {
            shell.NavigateTo("sprints");
            foreach (var action in _setup)
            {
                await shell.WhenIdleAsync();
                shell.StartAction(action);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
            }

            await body(window, (SprintsViewModel)shell.CurrentPage!, test, found);
        });

    private static int First(SprintsViewModel page) => page.Backlog.Groups[0].Rows[0].Id;

    private static ListBoxItem Row(Window window, int id) => window.GetVisualDescendants()
        .OfType<ListBoxItem>()
        .Single(i => i.IsEffectivelyVisible && i.DataContext is WorkItemRowViewModel row && row.Id == id);

    private static Point Centre(Window window, Control target) =>
        target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;

    private static IEnumerable<DragCard> Cards(Window window) => window.GetVisualDescendants().OfType<DragCard>();
}
