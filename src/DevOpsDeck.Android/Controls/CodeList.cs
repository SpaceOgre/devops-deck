using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.LogText;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// A file's rows in one column (<see cref="RowsPanel"/> builds those near the screen), moved sideways with a finger
/// (<see cref="SideDrag"/>) or wrapped. Rows that stay the same when a gap opens keep their place, and so does the screen.
/// </summary>
internal sealed class CodeList : Panel
{
    private const double SignWidth = 14;
    private const double LinePadding = 1;

    private readonly SideScroll _side = new();
    private readonly Func<FileRow, Control> _between;
    private readonly ScrollViewer _scroll;
    private readonly RowsPanel _rows;
    private readonly Border _bar;
    private readonly double _characterWidth;
    private double _numberWidth;
    private double _textWidth;
    private IReadOnlyDictionary<LineKey, FoundInLine> _found = new Dictionary<LineKey, FoundInLine>();
    private IReadOnlyList<FileRow> _shown = [];

    // Where "Next change" went last, to go on from there while nobody has moved the screen.
    private (IReadOnlyList<FileRow> Rows, double Offset, int Block)? _jump;

    /// <param name="between">Draws every row that is not a line of code.</param>
    internal CodeList(Func<FileRow, Control> between)
    {
        _between = between;
        _characterWidth = new FormattedText("0", Ui.English, FlowDirection.LeftToRight, new Typeface(Mono), CodeSize, Brushes.Black).Width;
        Background = Brushes.Transparent;

        // Only up and down: the sideways direction is SideDrag's (why is written there).
        _scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _rows = new RowsPanel(_scroll, Draw, HeightOf);
        _scroll.Content = _rows;
        _bar = new Border
        {
            Height = 3,
            CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false,
        }.Token(Border.BackgroundProperty, "Text.Muted");
        Children.Add(_scroll);
        Children.Add(_bar);
        SizeChanged += (_, _) => Fit();
        _side.Changed += MoveBar;
        SideDrag.Attach(this, _side);
    }

    internal bool Wraps
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                _rows.RedrawLines();
                Fit();
            }
        }
    }

    // A little under the text's size: code has more on a line than words.
    private static double CodeSize => Math.Round(13 * PhoneType.Factor, 1);

    // Said, not left to the font: another font for one character would make its line higher than was counted on.
    private static double LineHeight => Math.Round(CodeSize * 1.4);

    private static FontFamily Mono => Application.Current!.TryGetResource("Font.Mono", null, out var font) && font is FontFamily family ? family : FontFamily.Default;

    /// <summary>A <see cref="ScrollHandle"/> over <paramref name="whole"/>, which this list fills, saying the line at the top.</summary>
    internal ScrollHandle Handled(Control whole)
    {
        var handle = ScrollHandle.Over(whole, _scroll);
        handle.Word = _ => _rows.LineAtTop;
        return handle;
    }

    /// <summary>Shows <paramref name="rows"/>, changing only the part of the list that is another.</summary>
    internal void Show(IReadOnlyList<FileRow> rows)
    {
        // The widths first: the rows are built with them.
        var code = rows.OfType<CodeRow>().ToList();
        var numberWidth = ((code.Select(r => r.Number.Length).DefaultIfEmpty(0).Max() + 1) * _characterWidth) + Sizes.Gap;
        _textWidth = (code.Select(r => r.Text.Length + (r.Text.Count(c => c == '\t') * 3)).DefaultIfEmpty(0).Max() + 3) * _characterWidth;
        if (_numberWidth != numberWidth)
        {
            _numberWidth = numberWidth;
            _rows.RedrawLines();
        }

        _shown = rows;
        _rows.Show(rows);
        Fit();
    }

    /// <summary>Draws the comment threads again.</summary>
    internal void RedrawThreads() => _rows.RedrawThreads();

    internal bool HasCode => _shown.Any(r => r is CodeRow);

    internal bool HasChanges => ChangedBlocks.In(_shown).Count > 0;

    /// <summary>
    /// Goes to the next block of changed lines below the top, with a little above it. True when that began over from the
    /// first one.
    /// </summary>
    internal bool NextChange()
    {
        var blocks = ChangedBlocks.In(_shown);
        if (blocks.Count == 0)
        {
            return false;
        }

        var context = 3 * (LineHeight + (2 * LinePadding));
        var last = _jump is { } jump && ReferenceEquals(jump.Rows, _shown) && Math.Abs(_rows.Offset - jump.Offset) < LineHeight ? jump.Block : (int?)null;
        var (block, beganOver) = ChangedBlocks.Next([.. blocks.Select(_rows.TopOf)], _rows.Offset, last);

        // Twice: wrapped lines that are built on the way may be higher than was guessed.
        _rows.MoveTo(_rows.TopOf(blocks[block]) - context);
        _jump = (_shown, _rows.MoveTo(_rows.TopOf(blocks[block]) - context), block);
        return beganOver;
    }

    /// <summary>Does <paramref name="change"/>, which shows other rows, and leaves the line at the top where it was.</summary>
    internal void KeepPlace(Action change)
    {
        var before = _shown;
        var top = _rows.TopLine();
        change();
        if (top is { } at && _rows.Offset > 0 && ChangedBlocks.Kept(before, at.Row, _shown) is { } kept)
        {
            // A line further on than the one at the top comes to the top itself.
            _rows.MoveTo(_rows.TopOf(kept.Row) - (kept.From == at.Row ? at.Y : 0));
        }
    }

    /// <summary>Scrolls to the first row that <paramref name="wanted"/> accepts.</summary>
    internal void ScrollTo(Func<FileRow, bool> wanted, bool onlyWhenOut = false) => _rows.ScrollTo(wanted, onlyWhenOut);

    /// <summary>Marks the places that are found, drawing only the lines whose marks are others.</summary>
    internal void Mark(IReadOnlyDictionary<LineKey, FoundInLine> found)
    {
        if (ReferenceEquals(found, _found))
        {
            return;
        }

        var before = _found;
        _found = found;
        _rows.Redraw(line => !Equals(before.GetValueOrDefault(KeyOf(line)), found.GetValueOrDefault(KeyOf(line))));
    }

    /// <summary>Brings a line on the screen, and <paramref name="place"/> in it when it is moved sideways.</summary>
    internal void Reveal(LineKey line, CharRange? place)
    {
        CodeRow? shown = null;
        ScrollTo(r => r is CodeRow code && KeyOf(code) == line && (shown = code) is not null, onlyWhenOut: true);
        if (shown is null || place is not { } at || Wraps)
        {
            return;
        }

        var width = Bounds.Width - _numberWidth - SignWidth;
        var (from, to) = (Columns(shown.Text, at.Start) * _characterWidth, Columns(shown.Text, at.Start + at.Length) * _characterWidth);
        if (from < _side.Offset || to > _side.Offset + width)
        {
            // The start of the line stays in sight when the place is in it too.
            _side.MoveTo(to <= width ? 0 : from - (width / 3));
        }

        static int Columns(string text, int end) => end + (text.AsSpan(0, Math.Min(end, text.Length)).Count('\t') * 3);
    }

    /// <summary>A run that is found: with the word's own marks, and the one that is looked at the other way round.</summary>
    internal static Run Found(Run run, bool isCurrent) => isCurrent
        ? run.Token(TextElement.BackgroundProperty, "Diff.Find.Current.Border").Token(TextElement.ForegroundProperty, "Surface.Panel")
        : run.Token(TextElement.BackgroundProperty, "Diff.Find.Match");

    private static LineKey KeyOf(CodeRow row) => new(row.Number, row.Change);

    private Control Draw(FileRow row) => row is CodeRow line ? Line(line) : _between(row);

    private double HeightOf(CodeRow row, double width)
    {
        var columns = Math.Max(1, Math.Floor((width - _numberWidth - SignWidth) / _characterWidth));
        var lines = Wraps ? Math.Max(1, Math.Ceiling(row.Text.Length / columns)) : 1;
        return (lines * LineHeight) + (2 * LinePadding);
    }

    private void Fit()
    {
        _side.SetMax(Wraps ? 0 : _textWidth - (Bounds.Width - _numberWidth - SignWidth));
        MoveBar();
    }

    private void MoveBar()
    {
        var track = Bounds.Width;
        var shown = track - _numberWidth - SignWidth;
        _bar.IsVisible = _side.Max > 0;
        if (_side.Max > 0)
        {
            _bar.Width = Math.Max(24, track * shown / (shown + _side.Max));
            _bar.Margin = new Thickness((track - _bar.Width) * _side.Offset / _side.Max, 0, 0, 0);
        }
    }

    private Control Line(CodeRow row)
    {
        var (sign, line, word, spoken) = row.Change switch
        {
            LineChange.Added => ("+", "Diff.Added.Line", "Diff.Added.Word", "Added line"),
            LineChange.Removed => ("-", "Diff.Removed.Line", "Diff.Removed.Word", "Removed line"),
            LineChange.None => (" ", null, null, row.Log is LogLineKind.Error or LogLineKind.Warning ? $"{row.Log}, line" : "Line"),
        };
        var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(_numberWidth, GridUnitType.Pixel), new ColumnDefinition(SignWidth, GridUnitType.Pixel), new ColumnDefinition(GridLength.Star)] };
        var number = Cell(row.Number, "Text.Muted");
        number.TextAlignment = TextAlignment.Right;
        number.Margin = new Thickness(0, 0, Sizes.Gap, 0);
        grid.Children.Add(number);
        grid.Children.Add(Cell(sign, "Text.Secondary").At(column: 1));
        var text = Cell(string.Empty, row.Log switch
        {
            LogLineKind.Error => "Status.Failed.Foreground",
            LogLineKind.Warning => "Status.Waiting.Foreground",
            LogLineKind.Command => "Text.Accent",
            LogLineKind.Debug => "Text.Muted",
            LogLineKind.Plain or LogLineKind.Section or LogLineKind.Group or LogLineKind.EndGroup => "Text.Primary",
        });
        text.FontWeight = row.Log is LogLineKind.Section or LogLineKind.Group ? FontWeight.Bold : FontWeight.Normal;
        text.TextWrapping = Wraps ? TextWrapping.Wrap : TextWrapping.NoWrap;
        Fill(text.Inlines!, row, word, _found.GetValueOrDefault(KeyOf(row)));
        grid.Children.Add((Wraps ? text : (Control)new Slide(_side, text)).At(column: 2));
        var border = new Border { Child = grid, Padding = new Thickness(0, LinePadding) }.Named($"{spoken} {row.Number}: {row.Text}");
        return line is null ? border : border.Token(Border.BackgroundProperty, line);
    }

    private static TextBlock Cell(string value, string colour)
    {
        var block = new TextBlock { FontSize = CodeSize, LineHeight = LineHeight, Inlines = [] };
        if (value.Length > 0)
        {
            block.Inlines.Add(new Run(value));
        }

        return block.Token(TextBlock.FontFamilyProperty, "Font.Mono").Token(TextBlock.ForegroundProperty, colour);
    }

    // Splits the line where a syntax colour, a changed word or a found place begins or ends.
    private static void Fill(InlineCollection inlines, CodeRow row, string? wordBackground, FoundInLine? found)
    {
        var cuts = new SortedSet<int> { 0, row.Text.Length };
        var colours = new List<(int Start, int End, SyntaxKind Kind)>();
        var at = 0;
        foreach (var token in row.Tokens)
        {
            var start = Math.Min(at, row.Text.Length);
            var end = Math.Min(at + token.Length, row.Text.Length);
            colours.Add((start, end, token.Kind));
            cuts.Add(start);
            cuts.Add(end);
            at += token.Length;
        }

        foreach (var word in row.Words.Concat(found?.Places ?? []))
        {
            cuts.Add(Math.Min(word.Start, row.Text.Length));
            cuts.Add(Math.Min(word.Start + word.Length, row.Text.Length));
        }

        var points = cuts.ToArray();
        for (var i = 0; i + 1 < points.Length; i++)
        {
            var (from, to) = (points[i], points[i + 1]);
            var run = new Run(row.Text[from..to].Replace("\t", "    ", StringComparison.Ordinal));
            var kind = colours.FirstOrDefault(c => from >= c.Start && from < c.End).Kind;
            var place = found is null ? -1 : Enumerable.Range(0, found.Places.Count).FirstOrDefault(p => from >= found.Places[p].Start && from < found.Places[p].Start + found.Places[p].Length, -1);
            if (kind != SyntaxKind.Plain && (place < 0 || place != found!.Current))
            {
                run.Token(TextElement.ForegroundProperty, "Syntax." + (kind == SyntaxKind.StringLiteral ? "String" : kind.ToString()));
            }

            if (place >= 0)
            {
                Found(run, place == found!.Current);
            }
            else if (wordBackground is not null && row.Words.Any(w => from >= w.Start && from < w.Start + w.Length))
            {
                run.Token(TextElement.BackgroundProperty, wordBackground);
            }

            inlines.Add(run);
        }
    }
}
