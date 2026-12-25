using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// The price for the lines <see cref="LongTextPresenter"/> keeps: after every edit it lays out what Avalonia's own presenter
/// lays out for the same text, and puts the caret and a click where that one puts them.
/// </summary>
public sealed class LongTextPresenterTests
{
    private const int Edits = 400;

    private static readonly string[] _pieces =
    [
        "a", "é", " ", "\n", "word ", "**bold**", "\n\n", "- one\n- two\n- three\n", "שלום עולם ", "\nمرحبا بالعالم 123 abc\n", "👩‍👩‍👧 ", "🇸🇪", "e\u0301", "\t", "\r\n", "\r", "\u2028",
        "a line that is far too long for the box and is wrapped once or twice, with שלום and 👍 in it, before it ends\n",
        "averyveryveryveryveryveryveryveryveryveryveryveryveryverylongwordthathasnoplacetobreak",
    ];

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public async Task Every_edit_lays_out_what_the_plain_presenter_lays_out(int seed)
    {
        var seen = new HashSet<string>();
        var problems = await InBoxesAsync((window, own, plain) =>
        {
            var random = new Random(seed);
            own.Text = string.Concat(Enumerable.Range(0, 60).Select(i => $"Line {i} {_pieces[random.Next(_pieces.Length)]}\n"));
            for (var i = 0; i < Edits; i++)
            {
                var length = own.Text!.Length;
                var what = "at the start";
                switch (i == 0 ? -1 : random.Next(14))
                {
                    case -1:
                        break;
                    case < 5:
                        what = "a piece typed or pasted";
                        own.CaretIndex = random.Next(length + 1);
                        own.SelectedText = _pieces[random.Next(_pieces.Length)];
                        break;
                    case 5 or 6:
                        what = "a part deleted";
                        own.SelectionStart = random.Next(length + 1);
                        own.SelectionEnd = Math.Min(length, own.SelectionStart + random.Next(30));
                        own.SelectedText = string.Empty;
                        break;
                    case 7:
                        what = "undone";
                        own.Undo();
                        break;
                    case 8:
                        what = "done again";
                        own.Redo();
                        break;
                    case 9:
                        what = "the whole text replaced, most of it the same";
                        var lines = own.Text.Split('\n').ToList();
                        lines.RemoveAt(random.Next(lines.Count));
                        lines.Insert(random.Next(lines.Count + 1), "Theirs " + _pieces[random.Next(_pieces.Length)]);
                        own.Text = string.Join('\n', lines);
                        break;
                    case 10:
                        what = "another width";
                        window.Width = 300 + (2 * random.Next(20, 300));
                        break;
                    case 11:
                        what = "the other theme";
                        window.RequestedThemeVariant = window.RequestedThemeVariant == ThemeVariant.Dark ? ThemeVariant.Light : ThemeVariant.Dark;
                        break;
                    case 12:
                        what = "other looks";
                        own.TextWrapping = plain.TextWrapping = random.Next(3) == 0 ? TextWrapping.NoWrap : TextWrapping.Wrap;
                        own.FontSize = plain.FontSize = random.Next(12, 16);
                        own.FlowDirection = plain.FlowDirection = random.Next(3) == 0 ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                        break;
                    case 13:
                        what = "a character being composed";
                        own.CaretIndex = random.Next(length + 1);
                        plain.Text = own.Text;
                        plain.CaretIndex = own.CaretIndex;
                        PresenterOf(own).PreeditText = PresenterOf(plain).PreeditText = "ñ文";
                        if (Difference(window, own, plain, random) is { } composing)
                        {
                            return $"edit {i}, {what}: {composing}";
                        }

                        PresenterOf(own).PreeditText = PresenterOf(plain).PreeditText = null;
                        break;
                }

                seen.Add(what);
                plain.Text = own.Text;
                (plain.CaretIndex, plain.SelectionStart, plain.SelectionEnd) = (own.CaretIndex, own.SelectionStart, own.SelectionEnd);
                if (Difference(window, own, plain, random) is { } difference)
                {
                    return $"edit {i}, {what}: {difference}";
                }
            }

            return null;
        });

        await Assert.That(problems).IsNull();
        await Assert.That(seen.Count).IsEqualTo(10);
    }

    // Why the class is there: without this it could be right and as slow as the plain one.
    [Test]
    public async Task A_letter_leaves_the_lines_above_it_as_they_were_shaped()
    {
        var problems = await InBoxesAsync((window, own, plain) =>
        {
            own.Text = plain.Text = string.Concat(Enumerable.Range(0, 100).Select(i => $"Line {i}\n"));
            Layouts.Settle(window);
            var (before, plainBefore) = (Shaped(own), Shaped(plain));
            foreach (var box in new[] { own, plain })
            {
                box.CaretIndex = box.Text!.IndexOf("Line 50", StringComparison.Ordinal);
                box.SelectedText = "x";
            }

            Layouts.Settle(window);
            var (after, plainAfter) = (Shaped(own), Shaped(plain));
            var kept = before.Zip(after).TakeWhile(p => ReferenceEquals(p.First, p.Second)).Count();
            return (kept, ReferenceEquals(plainBefore[0], plainAfter[0])) == (50, false) ? null : $"{kept} lines were kept, and the plain presenter keeps {ReferenceEquals(plainBefore[0], plainAfter[0])}";
        });

        await Assert.That(problems).IsNull();
    }

    private static List<ShapedTextRun> Shaped(TextBox box) => [.. PresenterOf(box).TextLayout.TextLines.SelectMany(l => l.TextRuns).OfType<ShapedTextRun>()];

    private static Task<string?> InBoxesAsync(Func<Window, TextBox, TextBox, string?> check) =>
        HeadlessApp.RunAsync(() =>
        {
            var own = Box("LongTextBox");
            var plain = Box(null);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Children = { own, plain } };
            Grid.SetColumn(plain, 1);
            var window = new Window { Content = grid, Width = 900, Height = 600, RequestedThemeVariant = ThemeVariant.Dark };
            window.Show();
            try
            {
                Layouts.Settle(window);
                return Task.FromResult(PresenterOf(own) is LongTextPresenter && PresenterOf(plain) is not LongTextPresenter ? check(window, own, plain) : "the boxes have the wrong presenters");
            }
            finally
            {
                window.Close();
            }
        });

    private static TextBox Box(string? theme)
    {
        var box = new TextBox { AcceptsReturn = true, NewLine = "\n", TextWrapping = TextWrapping.Wrap, SelectionForegroundBrush = null, Classes = { "mono" } };
        if (theme is not null)
        {
            box.Theme = (ControlTheme)Application.Current!.FindResource(theme)!;
        }

        return box;
    }

    private static TextPresenter PresenterOf(TextBox box) => box.GetVisualDescendants().OfType<TextPresenter>().Single();

    private static string? Difference(Window window, TextBox own, TextBox plain, Random random)
    {
        Layouts.Settle(window);
        var (a, b) = (PresenterOf(own), PresenterOf(plain));
        if (a.Bounds.Size != b.Bounds.Size || a.CursorRectangle != b.CursorRectangle)
        {
            return $"size {a.Bounds.Size} and {b.Bounds.Size}, caret {a.CursorRectangle} and {b.CursorRectangle}";
        }

        var (mine, theirs) = (Lines(a), Lines(b));
        var at = mine.Zip(theirs).TakeWhile(p => p.First == p.Second).Count();
        if (at < Math.Max(mine.Count, theirs.Count))
        {
            return $"line {at} is\n{mine.ElementAtOrDefault(at)}\nand not\n{theirs.ElementAtOrDefault(at)}";
        }

        for (var i = 0; i < 5; i++)
        {
            var point = new Point(random.NextDouble() * a.Bounds.Width, random.NextDouble() * a.Bounds.Height);
            var index = random.Next((own.Text?.Length ?? 0) + 1);
            var (hit, plainHit) = (a.TextLayout.HitTestPoint(point), b.TextLayout.HitTestPoint(point));
            if (!hit.Equals(plainHit) || a.TextLayout.HitTestTextPosition(index) != b.TextLayout.HitTestTextPosition(index))
            {
                return $"a click at {point} is {hit.TextPosition} and {plainHit.TextPosition}, character {index} at {a.TextLayout.HitTestTextPosition(index)} and {b.TextLayout.HitTestTextPosition(index)}";
            }
        }

        return null;
    }

    // Each line as it is drawn: where it is, its glyphs and their colour.
    private static List<string> Lines(TextPresenter presenter) =>
        [.. presenter.TextLayout.TextLines.Select(line => string.Create(CultureInfo.InvariantCulture, $"{line.FirstTextSourceIndex}+{line.Length} at {line.Start:0.###}, {line.WidthIncludingTrailingWhitespace:0.###} x {line.Height:0.###}, base {line.Baseline:0.###}: ")
            + string.Join(" | ", line.TextRuns.Select(run => run switch
            {
                ShapedTextRun shaped => $"{run.Text} {Colour(run)} {shaped.ShapedBuffer.BidiLevel} {shaped.GlyphRun.GlyphTypeface.FamilyName} "
                    + string.Join(',', shaped.GlyphRun.GlyphInfos.Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.GlyphIndex}:{g.GlyphAdvance:0.##}"))),
                _ => $"{run.GetType().Name} {run.Length}",
            })))];

    private static string Colour(TextRun run) => (run.Properties?.ForegroundBrush as ISolidColorBrush)?.Color.ToString() ?? "none";
}
