using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.LogText;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// What is found in a log is marked where its characters are drawn: on a group's title too, whose text starts two
/// characters further right (after the fold mark).
/// </summary>
public class LogLinesMarksTests
{
    [Test]
    public async Task A_found_place_in_a_group_title_is_marked_two_characters_further_right_as_its_text_is()
    {
        var (plain, title, width) = await HeadlessApp.RunAsync(() =>
        {
            var document = LogParser.Parse("log", ["needle in a line", "##[group]needle in a title", "inside", "##[endgroup]"]);
            var lines = new LogLines
            {
                Outline = new LogOutline(document),
                Foreground = Brushes.Black,
                Background = Brushes.White,
                Match = Brushes.Red,
                CurrentMatch = Brushes.Red,
            };
            var window = new Window { Width = 600, Height = 200, Content = lines };
            window.Show();
            window.UpdateLayout();
            var line = Marked(window, lines, new LogMatch(0, 0, 6));
            var group = Marked(window, lines, new LogMatch(1, 0, 6));
            window.Close();
            return Task.FromResult((line.Left, group.Left, line.Right - line.Left));
        });

        // Six characters wide, so two are a third of it.
        await Assert.That(width).IsGreaterThan(20);
        await Assert.That(title - plain).IsBetween((width / 3) - 2, (width / 3) + 2);
    }

    // The leftmost and rightmost red pixel once only match is marked.
    private static (int Left, int Right) Marked(Window window, LogLines lines, LogMatch match)
    {
        lines.SetMatches([match], 0);
        using var frame = window.CaptureRenderedFrame()!;
        using var pixels = frame.Lock();
        var row = new byte[pixels.RowBytes];
        var (left, right) = (int.MaxValue, -1);
        for (var y = 0; y < pixels.Size.Height; y++)
        {
            System.Runtime.InteropServices.Marshal.Copy(pixels.Address + (y * pixels.RowBytes), row, 0, row.Length);
            for (var x = 0; x < pixels.Size.Width; x++)
            {
                // Red has one of the outer channels full and the other two empty, in RGBA as in BGRA.
                var (a, green, b) = (row[x * 4], row[(x * 4) + 1], row[(x * 4) + 2]);
                if (green < 40 && Math.Max(a, b) > 200 && Math.Min(a, b) < 40)
                {
                    (left, right) = (Math.Min(left, x), Math.Max(right, x));
                }
            }
        }

        return (left, right);
    }
}
