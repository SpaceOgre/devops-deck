using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using DevOpsDeck.App.UiTests.Support;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>The phone's long columns, of which only the rows near the screen are drawn (linked from the Android project).</summary>
public class RowsPanelTests
{
    private const double Width = 360;
    private const double Height = 700;

    [Test]
    public async Task A_change_of_width_keeps_the_row_at_the_top_where_it_is()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var page = new Page(new Border { Height = 100 });
            var list = page.Add(0, 600);

            page.ScrollTo(6000);
            var (row, y) = page.Top();
            await Assert.That(row).IsGreaterThan(50);

            page.Turn(800);
            await Assert.That(page.Top().Row).IsEqualTo(row);
            await Assert.That(page.Top().Y).IsEqualTo(y).Within(1);

            page.Turn(Width);
            await Assert.That(page.Top().Row).IsEqualTo(row);
            await Assert.That(page.Top().Y).IsEqualTo(y).Within(1);
            await Assert.That(list.Children.Count).IsLessThan(100);
            page.Window.Close();
            return true;
        });
    }

    [Test]
    public async Task Of_two_lists_in_one_scroll_viewer_the_one_at_the_top_keeps_its_row()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var page = new Page(new Border { Height = 100 });
            page.Add(0, 200);
            page.Content.Children.Add(new Border { Height = 40 });
            var second = page.Add(1000, 200);

            // In the first list, and then in the second, under all of the first.
            foreach (var into in new[] { 3000.0, second.TranslatePoint(default, page.Content)!.Value.Y + 2000 })
            {
                page.ScrollTo(into);
                var (row, y) = page.Top();
                page.Turn(800);
                await Assert.That(page.Top().Row).IsEqualTo(row);
                // The row is lower now: it cannot begin further above the screen than it is high.
                var wide = page.Top().Y;
                await Assert.That(wide).IsBetween(y - 1, 0);
                page.Turn(Width);
                await Assert.That(page.Top().Row).IsEqualTo(row);
                await Assert.That(page.Top().Y).IsEqualTo(wide).Within(1);
            }

            await Assert.That(page.Top().Row).IsGreaterThan(999);
            page.Window.Close();
            return true;
        });
    }

    [Test]
    public async Task The_rows_stand_in_their_order_also_after_going_down_and_up_again()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var page = new Page();
            var list = page.Add(0, 600);

            foreach (var offset in new[] { 3000.0, 9000, 8500, 4000, 3500, 0, 1500, 800 })
            {
                page.ScrollTo(offset);
                await Assert.That(Drawn(list)).IsInOrder();
            }

            page.Window.Close();
            return true;
        });
    }

    [Test]
    public async Task A_read_while_scrolled_adds_removes_and_changes_rows_in_their_places()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var page = new Page();
            var list = page.Add(0, 300);
            page.ScrollTo(3000);
            var top = page.Top().Row;

            // Above the screen, on it and under it.
            var rows = Enumerable.Range(0, 300).ToList();
            rows.Insert(0, 5000);
            rows.Remove(top + 2);
            rows[rows.IndexOf(top + 3)] = 5001;
            rows.Insert(rows.IndexOf(top + 5), 5002);
            rows.RemoveAt(rows.Count - 1);
            list.Show(rows);
            page.Settle();

            await Assert.That(list.Rows).IsEquivalentTo(rows);
            var drawn = Drawn(list).ToList();
            await Assert.That(drawn.Select(row => rows.IndexOf(row))).IsInOrder();
            await Assert.That(drawn).Contains(5001);
            await Assert.That(drawn).Contains(5002);
            await Assert.That(drawn).DoesNotContain(top + 2);
            page.Window.Close();
            return true;
        });
    }

    [Test]
    public async Task A_key_that_comes_twice_is_two_rows()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var page = new Page();
            // As a screen keeps its parts: by name, the same control for what it was drawn from.
            var parts = new Dictionary<string, (object?[] From, Control Drawn)>();
            var list = new RowsPanel<LazyPart>(
                page.Scroll,
                part => parts.TryGetValue(part.Name, out var known) && known.From.SequenceEqual(part.From)
                    ? known.Drawn
                    : (parts[part.Name] = (part.From, part.Draw())).Drawn,
                (_, _) => 40,
                part => part.Name,
                (part, time) => part.Again(time));
            page.Content.Children.Add(list);

            static LazyPart Part(int i, string text) => new($"row {i}", [text], () => new TextBlock { Text = text, Height = 40 });
            list.Show([Part(1, "a"), Part(1, "a"), Part(2, "b"), Part(1, "c")]);
            page.Settle();
            await Assert.That(Said(list)).IsEquivalentTo(["a", "a", "b", "c"]);
            await Assert.That(page.Scroll.Extent.Height).IsEqualTo(Math.Max(160, page.Scroll.Viewport.Height));

            // Read again with one more of them.
            list.Show([Part(0, "z"), Part(1, "a"), Part(1, "d"), Part(2, "b"), Part(1, "a"), Part(1, "a")]);
            page.Settle();
            await Assert.That(Said(list)).IsEquivalentTo(["z", "a", "d", "b", "a", "a"]);
            page.Window.Close();
            return true;
        });
    }

    private static IEnumerable<string> Said(Panel list) => list.Children.Select(c => ((TextBlock)c).Text!);

    private static IEnumerable<int> Drawn(Panel list) => list.Children.Select(c => (int)c.Tag!);

    /// <summary>A row of words: the narrower the page, the higher it is.</summary>
    private sealed class Words(int length) : Control
    {
        protected override Size MeasureOverride(Size availableSize) => new(0, 20 * Math.Ceiling(length / availableSize.Width));
    }

    private sealed class Page
    {
        private readonly List<RowsPanel<int>> _lists = [];

        internal Page(params Control[] above)
        {
            Content = new StackPanel { Background = Brushes.Transparent };
            Content.Children.AddRange(above);
            Scroll = new ScrollViewer { Content = Content };
            Window = new Window { Width = Width, Height = Height, Content = Scroll };
            Window.Show();
            Settle();
        }

        internal Window Window { get; }

        internal ScrollViewer Scroll { get; }

        internal StackPanel Content { get; }

        internal RowsPanel<int> Add(int first, int count)
        {
            // What is said of a row's height is only about right.
            var list = new RowsPanel<int>(Scroll, i => new Words(300 + (i % 7 * 300)) { Tag = i }, (i, width) => 20 * (300 + (i % 7 * 300)) / Math.Max(1, width));
            list.Show([.. Enumerable.Range(first, count)]);
            Content.Children.Add(list);
            _lists.Add(list);
            Settle();
            return list;
        }

        internal void Settle()
        {
            Layouts.Settle(Window);
            Layouts.SettleWithRenderTick();
            Layouts.Settle(Window);
        }

        internal void ScrollTo(double offset)
        {
            Scroll.Offset = new Vector(0, offset);
            Settle();
        }

        internal void Turn(double width)
        {
            Window.Width = width;
            Settle();
        }

        // The first drawn row with a part of it on the screen, and how far under the screen's top it begins.
        internal (int Row, double Y) Top() => _lists
            .SelectMany(list => list.Children)
            .Select(c => (Row: (int)c.Tag!, c.TranslatePoint(default, Scroll)!.Value.Y, c.Bounds.Height))
            .Where(r => r.Y + r.Height > 0.5)
            .OrderBy(r => r.Y)
            .Select(r => (r.Row, r.Y))
            .First();
    }
}
