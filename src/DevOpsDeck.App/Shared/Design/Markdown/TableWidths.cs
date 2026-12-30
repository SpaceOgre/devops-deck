using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// How narrow a drawn table's columns may be: as wide as the longest word of its cells, measured as it is drawn (a bold
/// heading and code are wider), and as a short text in one line, up to <see cref="Words"/> characters. A word longer than
/// <see cref="LongestWord"/> characters may break. A path breaks at its separators (<see cref="PathBreaksExtension"/>).
/// </summary>
internal static class TableWidths
{
    // In characters of the cell's text.
    private const int Words = 12;
    private const int LongestWord = 24;

    /// <summary>Sets each column's least width and returns their sum. The table must be in the tree, so its styles are on it.</summary>
    internal static double Apply(Grid table)
    {
        var least = new double[table.ColumnDefinitions.Count];
        foreach (var cell in table.Children.OfType<Border>())
        {
            var column = Grid.GetColumn(cell);
            if (Grid.GetColumnSpan(cell) != 1 || column >= least.Length)
            {
                continue;
            }

            var edges = cell.Padding.Left + cell.Padding.Right + cell.BorderThickness.Left + cell.BorderThickness.Right;
            foreach (var text in cell.GetSelfAndLogicalDescendants().OfType<TextBlock>())
            {
                // One more, as a width that is exactly the word's can round to a break.
                least[column] = Math.Max(least[column], Math.Ceiling(Least(text) + edges) + 1);
            }
        }

        for (var i = 0; i < least.Length; i++)
        {
            table.ColumnDefinitions[i].MinWidth = least[i];
        }

        return least.Sum();
    }

    private static double Least(TextBlock text)
    {
        var line = new Line();
        if (text.Inlines is { Count: > 0 } inlines)
        {
            Read(inlines, line);
        }
        else
        {
            line.Add(text.Text, new Typeface(text.FontFamily, text.FontStyle, text.FontWeight), text.FontSize);
        }

        line.EndWord();
        var character = Width("n", new Typeface(text.FontFamily), text.FontSize);
        return Math.Max(Math.Min(line.Whole, Words * character), line.Longest);
    }

    private static void Read(InlineCollection inlines, Line line)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Run run:
                    line.Add(run.Text, new Typeface(run.FontFamily, run.FontStyle, run.FontWeight), run.FontSize);
                    break;
                case Span span:
                    Read(span.Inlines, line);
                    break;
                case LineBreak:
                    line.EndWord();
                    break;
                case InlineUIContainer { Child: { } child }:
                    child.Measure(Size.Infinity);
                    line.Add(child.DesiredSize.Width, 1);
                    break;
            }
        }
    }

    private static double Width(string text, Typeface typeface, double size) =>
        new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, null).WidthIncludingTrailingWhitespace;

    /// <summary>A cell's words as they are read: the widest of them, and all of them in one line.</summary>
    private sealed class Line
    {
        private readonly StringBuilder _piece = new();
        private double _word;
        private int _letters;

        internal double Longest { get; private set; }

        internal double Whole { get; private set; }

        internal void Add(string? text, Typeface typeface, double size)
        {
            foreach (var c in text ?? string.Empty)
            {
                if (c is ' ' or '\n' or '\t' or PathBreaksExtension.Break)
                {
                    Flush(typeface, size);
                    EndWord();
                    if (c != PathBreaksExtension.Break)
                    {
                        Whole += Width(" ", typeface, size);
                    }
                }
                else
                {
                    _piece.Append(c);
                }
            }

            Flush(typeface, size);
        }

        internal void Add(double width, int letters)
        {
            _word += width;
            _letters += letters;
            Whole += width;
        }

        internal void EndWord()
        {
            // Counted in the word's own letters: code is wider than the text around it.
            Longest = Math.Max(Longest, _letters > LongestWord ? _word * LongestWord / _letters : _word);
            _word = 0;
            _letters = 0;
        }

        private void Flush(Typeface typeface, double size)
        {
            if (_piece.Length > 0)
            {
                Add(Width(_piece.ToString(), typeface, size), _piece.Length);
                _piece.Clear();
            }
        }
    }
}
