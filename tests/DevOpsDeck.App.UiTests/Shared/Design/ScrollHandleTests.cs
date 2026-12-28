using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>The phone's scroll handle, linked from the Android project: when it is there, what a drag does and what it says.</summary>
public class ScrollHandleTests
{
    private const double Width = 360;
    private const double Height = 700;

    [Test]
    public async Task It_comes_on_a_long_page_that_is_scrolled_and_takes_no_touch_once_gone()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var page = Page.Of(Rows(100));
            await Assert.That(page.Handle.IsShown).IsFalse();

            page.ScrollTo(200);
            await Assert.That(page.Handle.IsShown).IsTrue();
            await Assert.That(page.HitsHandle()).IsTrue();
            await Assert.That(AutomationProperties.GetAccessibilityView(page.Handle.Parts.Touch))
                .IsEqualTo(AccessibilityView.Raw);

            page.Handle.Linger = TimeSpan.FromMilliseconds(10);
            page.ScrollTo(300);
            await Wait.UntilAsync(() => !page.Handle.IsShown, "the handle to go", Layouts.SettleWithRenderTick);
            await Assert.That(page.HitsHandle()).IsFalse();
            // Another filter puts a list at its top: the handle stays away.
            page.ScrollTo(0);
            await Assert.That(page.Handle.IsShown).IsFalse();

            page.Window.Content = null;
            var shortPage = Page.Of(Rows(30));
            shortPage.ScrollTo(100);
            await Assert.That(shortPage.Handle.IsShown).IsFalse();
            page.Window.Close();
            shortPage.Window.Close();
            return true;
        });
    }

    [Test]
    public async Task Held_it_goes_through_the_page_and_stays_where_it_is_let_go()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var page = Page.Of(Rows(100));
            page.ScrollTo(0.25 * page.Max);
            var at = page.Centre();

            page.Window.MouseDown(at, MouseButton.Left);
            page.Settle();
            await Assert.That(page.Handle.IsHeld).IsTrue();
            await Assert.That(page.Scroll.Offset.Y).IsEqualTo(0.25 * page.Max).Within(1);

            // Half of the way that is left, with the grip where it was under the finger.
            var track = Height - ScrollHandle.TouchHeight - 8;
            page.Move(at.WithY(at.Y + (0.375 * track)));
            await Assert.That(page.Scroll.Offset.Y).IsEqualTo(0.625 * page.Max).Within(2);
            await Assert.That(page.Centre().Y).IsEqualTo(at.Y + (0.375 * track)).Within(1);

            page.Move(at.WithY(2000));
            await Assert.That(page.Scroll.Offset.Y).IsEqualTo(page.Max).Within(1);

            // The content grows while it is held at the end: it is still the end.
            page.Content.Children.AddRange(Rows(50).Children.ToList().Select(c => Detached(c)));
            page.Settle();
            await Assert.That(page.Scroll.Offset.Y).IsEqualTo(page.Max).Within(1);

            var left = page.Scroll.Offset.Y;
            page.Window.MouseUp(at.WithY(2000), MouseButton.Left);
            page.Settle();
            await Assert.That(page.Handle.IsHeld).IsFalse();
            await Assert.That(page.Scroll.Offset.Y).IsEqualTo(left);
            await Assert.That(page.Handle.IsShown).IsTrue();
            page.Window.Close();
            return true;
        });
    }

    [Test]
    public async Task It_stands_for_a_whole_list_of_which_only_the_rows_in_sight_are_drawn()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            const int count = 500;
            // Under a line of its own, as a sprint's rows are under its tabs; every other row is higher than said.
            var content = new StackPanel { Background = Brushes.Transparent, Children = { new Border { Height = 100 } } };
            var page = Page.Of(content);
            var list = new RowsPanel<int>(page.Scroll, i => new Border { Height = i % 2 == 0 ? 40 : 60, Tag = i }, (_, _) => 40);
            // Given its rows before it is on the screen, as when a read ends before the list was ever shown.
            list.Show([.. Enumerable.Range(0, count)]);
            content.Children.Add(list);
            page.Settle();

            // About as high as all of them, long before they are drawn.
            await Assert.That(page.Scroll.Extent.Height).IsBetween((count * 40) + 100, (count * 60) + 100);
            await Assert.That(list.Children.Count).IsBetween(1, 60);
            await Assert.That(list.IndexAtTop()).IsEqualTo(-1);

            page.ScrollTo(200);
            var at = page.Centre();
            page.Window.MouseDown(at, MouseButton.Left);
            page.Settle();
            var track = Height - ScrollHandle.TouchHeight - 8;
            page.Move(at.WithY(at.Y + (0.5 * track)));
            await Assert.That(list.IndexAtTop()).IsBetween(230, 280);
            await Assert.That(page.Centre().Y).IsEqualTo(at.Y + (0.5 * track)).Within(1);

            // One drag from there to the bottom reaches the last row, and it is on the screen.
            page.Move(at.WithY(2000));
            await Assert.That(page.Scroll.Offset.Y).IsEqualTo(page.Max).Within(1);
            await Assert.That(Drawn(list)).Contains(count - 1);
            await Assert.That(list.Children.Count).IsLessThan(100);
            page.Window.MouseUp(at.WithY(2000), MouseButton.Left);
            page.Settle();
            await Assert.That(page.Scroll.Offset.Y).IsEqualTo(page.Max).Within(1);

            // Read again, the same rows: what is on the screen stays.
            var left = page.Scroll.Offset.Y;
            list.Show([.. Enumerable.Range(0, count)]);
            page.Settle();
            await Assert.That(page.Scroll.Offset.Y).IsEqualTo(left);
            page.Window.Close();
            return true;
        });

        static IEnumerable<int> Drawn(Panel list) => list.Children.Select(c => (int)c.Tag!);
    }

    [Test]
    public async Task In_a_file_it_says_the_line_at_the_top_and_goes_where_there_is_no_room()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var page = Page.Of(new StackPanel());
            var list = new RowsPanel(page.Scroll, _ => new Border { Height = 20 }, (_, _) => 20);
            // Line 100 was removed; a comment stands above line 301.
            list.Show([.. Enumerable.Range(1, 3000).SelectMany(i =>
            {
                var line = new CodeRow(i.ToString(CultureInfo.InvariantCulture), i == 100 ? LineChange.Removed : LineChange.None, "x", [], []);
                return i == 301 ? [new NoteRow("A comment"), (FileRow)line] : new FileRow[] { line };
            })]);
            page.Scroll.Content = list;
            page.Settle();

            page.ScrollTo(99 * 20);
            await Assert.That(list.LineAtTop).IsEqualTo("Line 100");
            page.ScrollTo(300 * 20);
            await Assert.That(list.LineAtTop).IsEqualTo("Line 301");
            await Assert.That(page.Handle.IsShown).IsTrue();

            // The keyboard comes up over a phone on its side.
            page.Window.Height = ScrollHandleRules.Room - 20;
            page.Settle();
            await Assert.That(page.Handle.IsShown).IsFalse();
            page.ScrollTo(400 * 20);
            await Assert.That(page.Handle.IsShown).IsFalse();
            page.Window.Close();
            return true;
        });
    }

    [Test]
    public async Task It_says_the_heading_that_the_top_is_under_and_never_covers_itself()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var content = Rows(0);
            string[] names = ["Running", "Finished, with a very long heading that cannot possibly fit beside the handle at all"];
            foreach (var name in names)
            {
                var heading = new TextBlock { Text = name, Height = 40 };
                AutomationProperties.SetHeadingLevel(heading, 2);
                content.Children.Add(heading);
                content.Children.AddRange(Rows(60).Children.ToList().Select(Detached));
            }

            var page = Page.Of(content);
            page.Handle.Word = ScrollWords.Heading;
            page.ScrollTo(200);
            page.Window.MouseDown(page.Centre(), MouseButton.Left);
            page.Settle();
            await Assert.That(page.Handle.Said).IsEqualTo("Running");

            page.Move(page.Centre().WithY(Height - 30));
            await Assert.That(page.Handle.Said).StartsWith("Finished");
            var (touch, bubble) = page.Handle.Parts;
            await Assert.That(bubble.Bounds.Width).IsLessThanOrEqualTo(Width * 2 / 3);
            await Assert.That(bubble.Bounds.Right).IsLessThanOrEqualTo(touch.Bounds.Left);

            page.Window.MouseUp(page.Centre(), MouseButton.Left);
            page.Settle();
            await Assert.That(page.Handle.Said).IsNull();
            page.Window.Close();
            return true;
        });
    }

    [Test]
    public async Task In_a_text_it_says_the_last_heading_passed()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var lines = string.Join("\n\n", Enumerable.Range(0, 30).Select(i => $"Line {i} of it."));
            var text = new MarkdownView { Markdown = $"Before any.\n\n{lines}\n\n## Who is on call\n\n{lines}\n\n## When a deploy fails\n\n{lines}" };
            var content = new StackPanel { Children = { text } };
            var page = Page.Of(content);
            page.Handle.Word = scroll => text.HeadingAt(scroll) ?? "On call";

            page.ScrollTo(100);
            page.Window.MouseDown(page.Centre(), MouseButton.Left);
            page.Settle();
            await Assert.That(page.Handle.Said).IsEqualTo("On call");
            page.Move(page.Centre().WithY(Height - 30));
            await Assert.That(page.Handle.Said).IsEqualTo("When a deploy fails");
            page.Move(page.Centre().WithY(Height / 2));
            await Assert.That(page.Handle.Said).IsEqualTo("Who is on call");
            page.Window.Close();
            return true;
        });
    }

    private static StackPanel Rows(int count)
    {
        var rows = new StackPanel { Background = Brushes.Transparent };
        rows.Children.AddRange(Enumerable.Range(0, count).Select(_ => new Border { Height = 40 }));
        return rows;
    }

    private static Control Detached(Control control)
    {
        ((Panel)control.Parent!).Children.Remove(control);
        return control;
    }

    private sealed record Page(Window Window, ScrollViewer Scroll, ScrollHandle Handle, StackPanel Content)
    {
        internal double Max => Scroll.Extent.Height - Scroll.Viewport.Height;

        internal static Page Of(StackPanel content)
        {
            var scroll = new ScrollViewer { Content = content };
            var handle = ScrollHandle.Over(scroll);
            handle.Linger = TimeSpan.FromHours(1);
            var window = new Window { Width = Width, Height = Height, Content = handle };
            window.Show();
            var page = new Page(window, scroll, handle, content);
            page.Settle();
            return page;
        }

        internal void Settle()
        {
            Layouts.Settle(Window);
            Layouts.SettleWithRenderTick();
        }

        internal void ScrollTo(double offset)
        {
            Scroll.Offset = new Vector(0, offset);
            Settle();
        }

        internal Point Centre()
        {
            var touch = Handle.Parts.Touch;
            return touch.TranslatePoint(new Point(touch.Bounds.Width / 2, touch.Bounds.Height / 2), Window)!.Value;
        }

        internal void Move(Point to)
        {
            Window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            Settle();
        }

        // Whether a tap at the edge, where the handle is or was, would reach it.
        internal bool HitsHandle() => Window.InputHitTest(Centre()) is Visual hit
            && (ReferenceEquals(hit, Handle.Parts.Touch) || Handle.Parts.Touch.IsVisualAncestorOf(hit));
    }
}
