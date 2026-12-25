using System.Globalization;
using System.Text;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.Utilities;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Design.TextFind;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A file's diff (<see cref="DiffLayout"/>), drawn row by row: line numbers, a +/− mark, the code with its syntax
/// colours (<see cref="OldTokens"/>, <see cref="NewTokens"/>) and its changed words, one column (unified) or two (side
/// by side). Rows have one height (<c>Size.Diff.Row</c>) and only those in view are laid out (it sits in a vertical
/// <see cref="ScrollViewer"/>, which gives it its viewport), so a 20,000-line file costs what a screenful does.
/// Long lines scroll sideways together (<see cref="HorizontalOffset"/>, with a scroll bar the view binds to
/// <see cref="HorizontalExtent"/> and <see cref="TextViewportWidth"/>; Shift+wheel and a sideways wheel scroll too); the
/// line numbers stay. Tabs show at <see cref="TabWidth"/> columns. Text selects with the mouse within one side (side by
/// side) or across rows (unified), a double click a word, a triple click a line, Ctrl+A everything, and copies
/// (<see cref="SelectedText"/>, Ctrl+C) without line numbers, marks, gap or note rows. A click on a gap row runs
/// <see cref="ExpandCommand"/> with its <see cref="DiffRow"/>.
/// <para>
/// Between the rows it holds <see cref="Annotations"/> (a comment thread under the line it is on, or above the first
/// row), each drawn by <see cref="AnnotationTemplate"/> as a real control: full width in unified, on its own side side
/// by side (the other side is filled), stacked when several share a row. Rows stay one height and only the annotated
/// ones are followed by a band of the annotations' measured height, so a row's place is its index times the height
/// plus the bands above it (a binary search over the bands, not a pass over the rows), and virtualisation, scrolling
/// and side-by-side alignment hold. A line cursor (<see cref="CursorRow"/>, <see cref="CursorSide"/>) is outlined and
/// shows a "+" in the gutter, as the line under the pointer does; a click on the "+" runs <see cref="CommentCommand"/>
/// and a click on a line <see cref="LineCommand"/>, each with a <see cref="DiffLineTarget"/>. <see cref="Highlights"/>
/// mark the lines a thread covers.
/// </para>
/// <para>
/// The matching word (<see cref="WordMatches"/>) is outlined wherever it appears, and the find box's places
/// (<see cref="FindMatches"/>, the current one <see cref="CurrentFind"/> stronger) are shaded; both are drawn under the
/// text on both sides. A click (the caret in a word), a double click (the word) or a selection within one line runs
/// <see cref="WordCommand"/> with the identifier there (<see cref="WordMatch"/>), or null for none.
/// </para>
/// </summary>
public sealed class DiffView : Control
{
    /// <summary>Columns per tab stop.</summary>
    public const int TabWidth = 4;

    /// <summary>A line longer than this shows its start and "…" (laying out a megabyte line on every frame would stall the window); copying a selection still gives all of it.</summary>
    public const int MaxDisplayChars = 4000;

    /// <summary>
    /// Screenshots set it: the rows are drawn whatever the viewport says (a full-height image renders the control off
    /// any scroll viewer), at most <see cref="MaxDrawnEverything"/> of them.
    /// </summary>
    public static bool DrawsEverything { get; set; }

    /// <summary>The most rows drawn at once while <see cref="DrawsEverything"/>.</summary>
    public const int MaxDrawnEverything = 2000;

    /// <summary>Laid out rows kept for reuse; past this the ones out of view are dropped.</summary>
    private const int MaxCachedRows = 600;

    public static readonly StyledProperty<DiffLayout?> LayoutProperty =
        AvaloniaProperty.Register<DiffView, DiffLayout?>(nameof(Layout));

    public static readonly StyledProperty<IReadOnlyList<SyntaxToken[]>?> OldTokensProperty =
        AvaloniaProperty.Register<DiffView, IReadOnlyList<SyntaxToken[]>?>(nameof(OldTokens));

    public static readonly StyledProperty<IReadOnlyList<SyntaxToken[]>?> NewTokensProperty =
        AvaloniaProperty.Register<DiffView, IReadOnlyList<SyntaxToken[]>?>(nameof(NewTokens));

    public static readonly StyledProperty<int> CurrentChangeProperty =
        AvaloniaProperty.Register<DiffView, int>(nameof(CurrentChange), -1);

    public static readonly StyledProperty<ICommand?> ExpandCommandProperty =
        AvaloniaProperty.Register<DiffView, ICommand?>(nameof(ExpandCommand));

    public static readonly StyledProperty<IReadOnlyList<DiffAnnotation>?> AnnotationsProperty =
        AvaloniaProperty.Register<DiffView, IReadOnlyList<DiffAnnotation>?>(nameof(Annotations));

    public static readonly StyledProperty<IDataTemplate?> AnnotationTemplateProperty =
        AvaloniaProperty.Register<DiffView, IDataTemplate?>(nameof(AnnotationTemplate));

    public static readonly StyledProperty<IReadOnlyList<DiffHighlight>?> HighlightsProperty =
        AvaloniaProperty.Register<DiffView, IReadOnlyList<DiffHighlight>?>(nameof(Highlights));

    public static readonly StyledProperty<int> CursorRowProperty =
        AvaloniaProperty.Register<DiffView, int>(nameof(CursorRow), -1);

    public static readonly StyledProperty<DiffSide?> CursorSideProperty =
        AvaloniaProperty.Register<DiffView, DiffSide?>(nameof(CursorSide));

    public static readonly StyledProperty<ICommand?> LineCommandProperty =
        AvaloniaProperty.Register<DiffView, ICommand?>(nameof(LineCommand));

    public static readonly StyledProperty<ICommand?> CommentCommandProperty =
        AvaloniaProperty.Register<DiffView, ICommand?>(nameof(CommentCommand));

    public static readonly StyledProperty<double> HorizontalOffsetProperty =
        AvaloniaProperty.Register<DiffView, double>(nameof(HorizontalOffset), coerce: (o, v) => ((DiffView)o).CoerceOffset(v));

    public static readonly DirectProperty<DiffView, double> HorizontalExtentProperty =
        AvaloniaProperty.RegisterDirect<DiffView, double>(nameof(HorizontalExtent), v => v.HorizontalExtent);

    public static readonly DirectProperty<DiffView, double> TextViewportWidthProperty =
        AvaloniaProperty.RegisterDirect<DiffView, double>(nameof(TextViewportWidth), v => v.TextViewportWidth);

    public static readonly DirectProperty<DiffView, double> HorizontalScrollMaximumProperty =
        AvaloniaProperty.RegisterDirect<DiffView, double>(nameof(HorizontalScrollMaximum), v => v.HorizontalScrollMaximum);

    public static readonly StyledProperty<DiffMatches?> WordMatchesProperty =
        AvaloniaProperty.Register<DiffView, DiffMatches?>(nameof(WordMatches));

    public static readonly StyledProperty<DiffMatches?> FindMatchesProperty =
        AvaloniaProperty.Register<DiffView, DiffMatches?>(nameof(FindMatches));

    public static readonly StyledProperty<int> CurrentFindProperty =
        AvaloniaProperty.Register<DiffView, int>(nameof(CurrentFind), -1);

    public static readonly StyledProperty<ICommand?> WordCommandProperty =
        AvaloniaProperty.Register<DiffView, ICommand?>(nameof(WordCommand));

    private readonly Dictionary<(int Row, DiffSide Side), RowText> _rows = [];

    // Whether the last press was on the text (not on a line number): only then does a click pick a word.
    private bool _pressInText;
    private Rect _viewport;
    private Metrics? _metrics;
    private double _horizontalExtent;
    private double _textViewportWidth;
    private double _horizontalMaximum;
    private int _longestLine;
    private int _hoverRow = -1;
    private DiffLineTarget? _hoverLine;

    // The annotations' controls, by their content (kept while the content stays, so a reload rebuilds nothing), and
    // where each sits: the row it follows (-1: above the first row), its side, and its offset in that row's band.
    private readonly Dictionary<object, Placed> _placed = new(ReferenceEqualityComparer.Instance);

    // The bands under annotated rows, by row, with the height of every band before each (for a row's place).
    private int[] _bandRows = [];
    private double[] _bandHeights = [];
    private double[] _bandsBefore = [];
    private double _topBand;

    // The selection: from the anchor to the caret, on one side (side by side) or the rows' shown text (unified: null).
    private TextPoint? _anchor;
    private TextPoint? _caret;
    private DiffSide? _selectionSide;
    private bool _selecting;

    static DiffView()
    {
        FocusableProperty.OverrideDefaultValue<DiffView>(true);
        AffectsMeasure<DiffView>(LayoutProperty);
        AffectsRender<DiffView>(
            CurrentChangeProperty, HorizontalOffsetProperty, HighlightsProperty, CursorRowProperty, CursorSideProperty, WordMatchesProperty,
            FindMatchesProperty, CurrentFindProperty);
        AffectsMeasure<DiffView>(AnnotationTemplateProperty);
    }

    public DiffView()
    {
        EffectiveViewportChanged += (_, e) =>
        {
            _viewport = e.EffectiveViewport;
            InvalidateVisual();
        };
        ActualThemeVariantChanged += (_, _) => Reset();
        Cursor = new Cursor(StandardCursorType.Ibeam);
    }

    public DiffLayout? Layout
    {
        get => GetValue(LayoutProperty);
        set => SetValue(LayoutProperty, value);
    }

    /// <summary>The old side's syntax tokens, one array per line; null: no colours.</summary>
    public IReadOnlyList<SyntaxToken[]>? OldTokens
    {
        get => GetValue(OldTokensProperty);
        set => SetValue(OldTokensProperty, value);
    }

    /// <summary>The new side's syntax tokens, one array per line; null: no colours.</summary>
    public IReadOnlyList<SyntaxToken[]>? NewTokens
    {
        get => GetValue(NewTokensProperty);
        set => SetValue(NewTokensProperty, value);
    }

    /// <summary>The change F7 last went to (an index into <see cref="DiffLayout.ChangeRows"/>), marked in the margin; -1 for none.</summary>
    public int CurrentChange
    {
        get => GetValue(CurrentChangeProperty);
        set => SetValue(CurrentChangeProperty, value);
    }

    /// <summary>Run with the gap's <see cref="DiffRow"/> when a gap row is clicked.</summary>
    public ICommand? ExpandCommand
    {
        get => GetValue(ExpandCommandProperty);
        set => SetValue(ExpandCommandProperty, value);
    }

    /// <summary>What sits between the rows (comment threads), each under its row on its side; drawn by <see cref="AnnotationTemplate"/>.</summary>
    public IReadOnlyList<DiffAnnotation>? Annotations
    {
        get => GetValue(AnnotationsProperty);
        set => SetValue(AnnotationsProperty, value);
    }

    /// <summary>Builds an annotation's control from its content.</summary>
    public IDataTemplate? AnnotationTemplate
    {
        get => GetValue(AnnotationTemplateProperty);
        set => SetValue(AnnotationTemplateProperty, value);
    }

    /// <summary>Lines a thread covers: a bar beside them, and on the selected thread's the characters shaded.</summary>
    public IReadOnlyList<DiffHighlight>? Highlights
    {
        get => GetValue(HighlightsProperty);
        set => SetValue(HighlightsProperty, value);
    }

    /// <summary>The line cursor's row (outlined, with a "+" in the gutter); -1 for none.</summary>
    public int CursorRow
    {
        get => GetValue(CursorRowProperty);
        set => SetValue(CursorRowProperty, value);
    }

    /// <summary>The line cursor's side, side by side (null: the row's own side).</summary>
    public DiffSide? CursorSide
    {
        get => GetValue(CursorSideProperty);
        set => SetValue(CursorSideProperty, value);
    }

    /// <summary>Run with a <see cref="DiffLineTarget"/> when a line is clicked (the cursor goes there).</summary>
    public ICommand? LineCommand
    {
        get => GetValue(LineCommandProperty);
        set => SetValue(LineCommandProperty, value);
    }

    /// <summary>Run with a <see cref="DiffLineTarget"/> when a line's "+" is clicked (a comment on it).</summary>
    public ICommand? CommentCommand
    {
        get => GetValue(CommentCommandProperty);
        set => SetValue(CommentCommandProperty, value);
    }

    /// <summary>How far the code is scrolled sideways, in pixels (both sides together).</summary>
    public double HorizontalOffset
    {
        get => GetValue(HorizontalOffsetProperty);
        set => SetValue(HorizontalOffsetProperty, value);
    }

    /// <summary>The width of the longest line shown.</summary>
    public double HorizontalExtent
    {
        get => _horizontalExtent;
        private set => SetAndRaise(HorizontalExtentProperty, ref _horizontalExtent, value);
    }

    /// <summary>The width the code has (one side's, side by side).</summary>
    public double TextViewportWidth
    {
        get => _textViewportWidth;
        private set => SetAndRaise(TextViewportWidthProperty, ref _textViewportWidth, value);
    }

    /// <summary>How far <see cref="HorizontalOffset"/> can go: 0 when every line fits.</summary>
    public double HorizontalScrollMaximum
    {
        get => _horizontalMaximum;
        private set => SetAndRaise(HorizontalScrollMaximumProperty, ref _horizontalMaximum, value);
    }

    /// <summary>The matching word's places, outlined (null or none: nothing).</summary>
    public DiffMatches? WordMatches
    {
        get => GetValue(WordMatchesProperty);
        set => SetValue(WordMatchesProperty, value);
    }

    /// <summary>The find box's places, shaded.</summary>
    public DiffMatches? FindMatches
    {
        get => GetValue(FindMatchesProperty);
        set => SetValue(FindMatchesProperty, value);
    }

    /// <summary>The current find place's index in <see cref="FindMatches"/> (shaded stronger and outlined), or -1.</summary>
    public int CurrentFind
    {
        get => GetValue(CurrentFindProperty);
        set => SetValue(CurrentFindProperty, value);
    }

    /// <summary>Run with a <see cref="DiffWordPick"/>: the word under the caret or selected (null when there is none) and where the caret is.</summary>
    public ICommand? WordCommand
    {
        get => GetValue(WordCommandProperty);
        set => SetValue(WordCommandProperty, value);
    }

    /// <summary>A row's height, from <c>Size.Diff.Row</c>.</summary>
    public double RowHeight => GetMetrics().RowHeight;

    /// <summary>One character's width in the code's font (monospaced): where a column is, for tests.</summary>
    public double CharWidth => GetMetrics().CharWidth;

    /// <summary>Whether text is selected.</summary>
    public bool HasSelection => _anchor is { } a && _caret is { } c && a != c && SelectedText is { Length: > 0 };

    /// <summary>The selected text, line by line, without line numbers or marks; null when nothing is selected.</summary>
    public string? SelectedText
    {
        get
        {
            if (Layout is not { } layout || _anchor is not { } anchor || _caret is not { } caret || anchor == caret)
            {
                return null;
            }

            var (start, end) = anchor.CompareTo(caret) <= 0 ? (anchor, caret) : (caret, anchor);
            var text = new StringBuilder();
            var first = true;
            for (var row = start.Row; row <= end.Row && row < layout.Rows.Count; row++)
            {
                if (LineOf(layout, row, _selectionSide) is not { } line)
                {
                    continue;
                }

                var from = row == start.Row ? Math.Min(start.Column, line.Length) : 0;
                var to = row == end.Row ? Math.Min(end.Column, line.Length) : line.Length;
                if (!first)
                {
                    text.Append(Environment.NewLine);
                }

                text.Append(line, from, Math.Max(0, to - from));
                first = false;
            }

            return first ? null : text.ToString();
        }
    }

    /// <summary>The selection as rows and characters, or null when nothing is selected.</summary>
    public DiffTextRange? SelectedRange
    {
        get
        {
            if (_anchor is not { } anchor || _caret is not { } caret || anchor == caret)
            {
                return null;
            }

            var (start, end) = anchor.CompareTo(caret) <= 0 ? (anchor, caret) : (caret, anchor);
            return new DiffTextRange(start.Row, start.Column, end.Row, end.Column, _selectionSide);
        }
    }

    /// <summary>Raised when the selection changed (a drag ended, Ctrl+A, cleared).</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>The columns at a width (tests check nothing overlaps down to a pane's minimum).</summary>
    public DiffColumns ColumnsAt(double width) => Columns(GetMetrics(), width);

    /// <summary>Selects every line of the side the selection is on (side by side: the new side unless the old one was picked).</summary>
    public void SelectAll()
    {
        if (Layout is not { Rows.Count: > 0 } layout)
        {
            return;
        }

        _selectionSide = layout.Mode == DiffMode.SideBySide ? _selectionSide ?? DiffSide.Right : null;
        _anchor = new TextPoint(0, 0);
        var last = layout.Rows.Count - 1;
        _caret = new TextPoint(last, LineOf(layout, last, _selectionSide)?.Length ?? 0);
        InvalidateVisual();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Forgets the selection.</summary>
    public void ClearSelection()
    {
        var had = _anchor is not null;
        _anchor = _caret = null;
        InvalidateVisual();
        if (had)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Copies the selected text to the window's clipboard; nothing when none is selected.</summary>
    public async Task CopySelectionAsync()
    {
        if (SelectedText is { Length: > 0 } text && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    /// <summary>Scrolls so that <paramref name="row"/> shows with a few rows above it.</summary>
    public void ScrollToRow(int row)
    {
        var h = RowHeight;
        var top = RowTop(Math.Max(0, row - 3));
        this.BringIntoView(new Rect(0, top, 1, Math.Max(h * 10, RowTop(row) - top + (h * 4))));
    }

    /// <summary>
    /// Scrolls to <paramref name="row"/> (as <see cref="ScrollToRow"/>) and sideways so that the characters from
    /// <paramref name="start"/> show on the side given (unified: null), when they are past the text's width.
    /// </summary>
    public void ScrollToRange(int row, DiffSide? side, int start, int length)
    {
        ScrollToRow(row);
        if (Layout is not { } layout || row < 0 || row >= layout.Rows.Count || layout.Rows[row].Kind is DiffRowKind.Gap or DiffRowKind.NoNewline)
        {
            return;
        }

        var m = GetMetrics();
        var shown = side ?? (layout.Rows[row].HasNew ? DiffSide.Right : DiffSide.Left);
        if (shown == DiffSide.Left ? !layout.Rows[row].HasOld : !layout.Rows[row].HasNew)
        {
            return;
        }

        var text = RowTextOf(layout, row, shown, m, Brushes());
        var from = text.Layout.HitTestTextPosition(text.ToDisplay(start)).X;
        var to = text.Layout.HitTestTextPosition(text.ToDisplay(start + length)).X;
        var view = TextViewportWidth;
        if (from < HorizontalOffset || to > HorizontalOffset + view - m.Pad)
        {
            HorizontalOffset = Math.Max(0, from - (view / 3));
        }
    }

    /// <summary>Scrolls just enough to show <paramref name="row"/> (the line cursor).</summary>
    public void BringRowIntoView(int row)
    {
        if (row >= 0)
        {
            this.BringIntoView(new Rect(0, RowTop(row), 1, RowHeight));
        }
    }

    /// <summary>Scrolls so that <paramref name="row"/> and the band under it (a thread) show, as much as fits.</summary>
    public void ScrollToBand(int row)
    {
        var top = row < 0 ? 0 : RowTop(row);
        var bottom = row < 0 ? _topBand : RowTop(row) + RowHeight + BandAfter(row);
        this.BringIntoView(new Rect(0, top, 1, Math.Max(RowHeight, bottom - top)));
    }

    /// <summary>Where a row starts: its index times the row height plus every band above it.</summary>
    public double RowTop(int row)
    {
        if (row <= 0)
        {
            return _topBand;
        }

        // The bands of rows before this one.
        var index = Array.BinarySearch(_bandRows, row - 1);
        var count = index >= 0 ? index + 1 : ~index;
        var before = count == 0 ? 0 : _bandsBefore[count - 1] + _bandHeights[count - 1];
        return _topBand + (row * GetMetrics().RowHeight) + before;
    }

    /// <summary>The height of the band under a row (0 without annotations), or above the first row for -1.</summary>
    public double BandAfter(int row)
    {
        if (row < 0)
        {
            return _topBand;
        }

        var index = Array.BinarySearch(_bandRows, row);
        return index >= 0 ? _bandHeights[index] : 0;
    }

    /// <summary>The rows in view now (first, last), for tests and the view model's "where am I".</summary>
    public (int First, int Last) VisibleRows()
    {
        var rect = ViewRect();
        var count = Layout?.Rows.Count ?? 0;
        if (count == 0)
        {
            return (0, -1);
        }

        return (Math.Clamp(RowAtOrBefore(rect.Top), 0, count - 1), Math.Clamp(RowAtOrBefore(Math.Max(rect.Top, rect.Bottom - 0.5)), 0, count - 1));
    }

    /// <summary>The annotation controls (tests).</summary>
    internal IEnumerable<Control> AnnotationControls => _placed.Values.Select(p => p.Control);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width;
        MeasureAnnotations(width);
        var rows = Layout?.Rows.Count ?? 0;
        return new Size(width, rows == 0 ? _topBand : RowTop(rows - 1) + GetMetrics().RowHeight + BandAfter(rows - 1));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        UpdateHorizontal(finalSize.Width);
        var m = GetMetrics();
        foreach (var placed in _placed.Values)
        {
            var (x, w) = AnnotationColumn(m, finalSize.Width, placed.Annotation);
            var y = (placed.Annotation.Row < 0 ? 0 : RowTop(placed.Annotation.Row) + m.RowHeight) + placed.Offset;
            placed.Control.Arrange(new Rect(x, y, w, placed.Control.DesiredSize.Height));
        }

        return finalSize;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LayoutProperty)
        {
            if (change.OldValue is DiffLayout old && change.NewValue is DiffLayout next && ReferenceEquals(old.Diff, next.Diff) && old.Mode == next.Mode)
            {
                // A gap opened: the rows moved; keep the selection only when the rows it spans are the same.
                ClearSelection();
            }
            else
            {
                ClearSelection();
                _longestLine = -1;
            }

            Reset();
        }
        else if (change.Property == OldTokensProperty || change.Property == NewTokensProperty)
        {
            Reset();
        }
        else if (change.Property == AnnotationsProperty || change.Property == AnnotationTemplateProperty)
        {
            SyncAnnotations();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Reset();
    }

    public override void Render(DrawingContext context)
    {
        if (Layout is not { } layout)
        {
            return;
        }

        var m = GetMetrics();
        var brushes = Brushes();
        var width = Bounds.Width;
        var columns = Columns(m, width);
        var (first, last) = VisibleRows();
        var change = CurrentChange >= 0 && CurrentChange < layout.ChangeRows.Count ? layout.ChangeRows[CurrentChange] : -1;
        if (layout.Rows.Count == 0)
        {
            return;
        }

        DrawBandFillers(context, brushes, columns, layout, width, first, last);
        for (var row = first; row <= last; row++)
        {
            var y = RowTop(row);
            var r = layout.Rows[row];
            var rowRect = new Rect(0, y, width, m.RowHeight);
            switch (r.Kind)
            {
                case DiffRowKind.Gap:
                    context.FillRectangle(row == _hoverRow ? brushes.GapHover : brushes.Gap, rowRect);
                    DrawLabel(context, m, Gap(r.Count), brushes.Accent, columns.UnifiedText.X, y, columns.UnifiedText.Width);
                    continue;
                case DiffRowKind.NoNewline:
                    if (layout.Mode == DiffMode.Unified)
                    {
                        DrawLabel(context, m, NoNewlineText, brushes.Muted, columns.UnifiedText.X, y, columns.UnifiedText.Width);
                    }
                    else
                    {
                        if (r.HasOld)
                        {
                            DrawLabel(context, m, NoNewlineText, brushes.Muted, columns.LeftText.X, y, columns.LeftText.Width);
                        }

                        if (r.HasNew)
                        {
                            DrawLabel(context, m, NoNewlineText, brushes.Muted, columns.RightText.X, y, columns.RightText.Width);
                        }
                    }

                    continue;
            }

            if (layout.Mode == DiffMode.Unified)
            {
                var side = r.HasNew ? DiffSide.Right : DiffSide.Left;
                var background = r.Kind switch
                {
                    DiffRowKind.Added => brushes.AddedLine,
                    DiffRowKind.Removed => brushes.RemovedLine,
                    DiffRowKind.Context or DiffRowKind.Changed or DiffRowKind.Gap or DiffRowKind.NoNewline => null,
                };
                if (background is not null)
                {
                    context.FillRectangle(background, rowRect);
                }

                DrawNumber(context, m, brushes, r.HasOld ? r.OldLine + 1 : 0, columns.OldNumber, y);
                DrawNumber(context, m, brushes, r.HasNew ? r.NewLine + 1 : 0, columns.NewNumber, y);
                DrawMark(context, m, r.Kind, columns.UnifiedMark, y, brushes);
                DrawText(context, m, brushes, layout, row, side, null, columns.UnifiedText, y);
            }
            else
            {
                DrawSide(context, m, brushes, layout, row, DiffSide.Left, columns, y);
                DrawSide(context, m, brushes, layout, row, DiffSide.Right, columns, y);
                context.FillRectangle(brushes.Divider, new Rect(columns.RightNumber.X - 1, y, 1, m.RowHeight));
            }
        }

        if (change >= 0)
        {
            var end = change;
            while (end + 1 < layout.Rows.Count && layout.Rows[end + 1].Kind is DiffRowKind.Added or DiffRowKind.Removed or DiffRowKind.Changed or DiffRowKind.NoNewline)
            {
                end++;
            }

            var changeTop = RowTop(change);
            context.FillRectangle(brushes.CurrentChange, new Rect(0, changeTop, 2, RowTop(end) + m.RowHeight - changeTop));
        }

        DrawHighlights(context, m, brushes, layout, columns, first, last);
        DrawCursor(context, m, brushes, layout, columns, width);
        TrimCache(first, last);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Layout is not { } layout || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !ReferenceEquals(e.Source, this))
        {
            return;
        }

        Focus(NavigationMethod.Pointer);
        var point = e.GetPosition(this);
        var row = RowAt(point.Y);
        if (row < 0)
        {
            return;
        }

        if (PlusAt(layout, row, point) is { } plus)
        {
            if (CommentCommand is { } comment && comment.CanExecute(plus))
            {
                comment.Execute(plus);
            }

            e.Handled = true;
            return;
        }

        if (layout.Rows[row].Kind == DiffRowKind.Gap)
        {
            if (ExpandCommand is { } command && command.CanExecute(layout.Rows[row]))
            {
                command.Execute(layout.Rows[row]);
            }

            e.Handled = true;
            return;
        }

        var side = layout.Mode == DiffMode.SideBySide ? point.X < Columns(GetMetrics(), Bounds.Width).RightNumber.X ? DiffSide.Left : DiffSide.Right : (DiffSide?)null;
        var column = ColumnAt(layout, row, side, point.X);

        // A click on a line number (left of the text) moves the line cursor and picks no word.
        _pressInText = point.X > TextLeft(side);
        if (e.ClickCount == 2 && LineOf(layout, row, side) is { } line)
        {
            var (start, length) = WordAt(line, column);
            _selectionSide = side;
            _anchor = new TextPoint(row, start);
            _caret = new TextPoint(row, start + length);
        }
        else if (e.ClickCount >= 3 && LineOf(layout, row, side) is { } whole)
        {
            _selectionSide = side;
            _anchor = new TextPoint(row, 0);
            _caret = new TextPoint(row, whole.Length);
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _anchor is not null && _selectionSide == side)
        {
            _caret = new TextPoint(row, column);
        }
        else
        {
            _selectionSide = side;
            _anchor = _caret = new TextPoint(row, column);
        }

        if (e.ClickCount == 1 && LineCommand is { } lineCommand && TargetOf(layout, row, side) is { } clicked && lineCommand.CanExecute(clicked))
        {
            lineCommand.Execute(clicked);
        }

        _selecting = e.ClickCount == 1;
        e.Pointer.Capture(this);
        if (!_selecting)
        {
            PickWord();
        }

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Layout is not { } layout)
        {
            return;
        }

        var point = e.GetPosition(this);
        var row = ReferenceEquals(e.Source, this) || _selecting ? RowAt(point.Y) : -1;
        var hover = row >= 0 && layout.Rows[row].Kind == DiffRowKind.Gap ? row : -1;
        var line = row >= 0 && CommentCommand is not null ? TargetOf(layout, row, SideAt(layout, point.X)) : null;
        var onPlus = row >= 0 && PlusAt(layout, row, point) is not null;
        if (hover != _hoverRow || line != _hoverLine)
        {
            _hoverRow = hover;
            _hoverLine = line;
            InvalidateVisual();
        }

        Cursor = new Cursor(hover >= 0 || onPlus ? StandardCursorType.Hand : StandardCursorType.Ibeam);

        if (!_selecting || _anchor is null)
        {
            return;
        }

        row = Math.Clamp(RowAtOrBefore(Math.Clamp(point.Y, 0, Math.Max(0, Bounds.Height - 1))), 0, layout.Rows.Count - 1);
        _caret = new TextPoint(row, ColumnAt(layout, row, _selectionSide, point.X));
        this.BringIntoView(new Rect(0, RowTop(row), 1, RowHeight));
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var was = _selecting;
        _selecting = false;
        e.Pointer.Capture(null);
        if (was)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            PickWord();
        }
    }

    // The matching word: the identifier the caret is in, or the selection when it is one identifier on one line; null
    // for whitespace, punctuation or a selection over more (WordMatch's rules). Nothing for a click left of the text.
    private void PickWord()
    {
        if (WordCommand is not { } command || Layout is not { } layout || _anchor is not { } anchor || _caret is not { } caret
            || (anchor == caret && !_pressInText))
        {
            return;
        }

        string? word = null;
        if (anchor.Row == caret.Row && LineOf(layout, anchor.Row, _selectionSide) is { } line)
        {
            var from = Math.Min(Math.Min(anchor.Column, caret.Column), line.Length);
            var to = Math.Min(Math.Max(anchor.Column, caret.Column), line.Length);
            word = from == to ? WordMatch.WordAt(line, from) : WordMatch.WordOf(line[from..to]);
        }

        var pick = new DiffWordPick(word, caret.Row, _selectionSide, caret.Column);
        if (command.CanExecute(pick))
        {
            command.Execute(pick);
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hoverRow >= 0 || _hoverLine is not null)
        {
            _hoverRow = -1;
            _hoverLine = null;
            InvalidateVisual();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        // Sideways: a sideways wheel or Shift and the wheel. Up and down are the scroll viewer's.
        var sideways = e.Delta.X != 0 ? e.Delta.X : e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? e.Delta.Y : 0;
        if (sideways != 0 && HorizontalScrollMaximum > 0)
        {
            HorizontalOffset -= sideways * GetMetrics().CharWidth * 6;
            e.Handled = true;
            return;
        }

        base.OnPointerWheelChanged(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!ReferenceEquals(e.Source, this))
        {
            return;
        }

        var command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (command && e.Key == Key.A)
        {
            SelectAll();
            e.Handled = true;
        }
        else if (command && e.Key == Key.C && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && HasSelection)
        {
            _ = CopySelectionAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.Left && HorizontalOffset > 0)
        {
            HorizontalOffset -= GetMetrics().CharWidth * 4;
            e.Handled = true;
        }
        else if (e.Key == Key.Right && HorizontalScrollMaximum > 0)
        {
            HorizontalOffset += GetMetrics().CharWidth * 4;
            e.Handled = true;
        }
    }


    // Space above each annotation in its band, and under the last one.
    private const double AnnotationGap = 4;

    // The "+" a line takes a comment by: its size and where it sits in the line number's column.
    private const double PlusSize = 14;

    private sealed class Placed(DiffAnnotation annotation, Control control)
    {
        public DiffAnnotation Annotation { get; set; } = annotation;

        public Control Control { get; } = control;

        public double Offset { get; set; }
    }

    // Keeps one control per annotation content: a content shown before keeps its control (and what it drew), a new one
    // gets one from the template, one gone loses it.
    private void SyncAnnotations()
    {
        var annotations = Annotations ?? [];
        var keep = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var annotation in annotations)
        {
            keep.Add(annotation.Content);
        }

        foreach (var gone in _placed.Where(p => !keep.Contains(p.Key)).ToList())
        {
            VisualChildren.Remove(gone.Value.Control);
            LogicalChildren.Remove(gone.Value.Control);
            _placed.Remove(gone.Key);
        }

        foreach (var annotation in annotations)
        {
            if (_placed.TryGetValue(annotation.Content, out var placed))
            {
                placed.Annotation = annotation;
                continue;
            }

            var control = new ContentControl { Content = annotation.Content, ContentTemplate = AnnotationTemplate };
            _placed[annotation.Content] = new Placed(annotation, control);
            LogicalChildren.Add(control);
            VisualChildren.Add(control);
        }

        InvalidateMeasure();
        InvalidateVisual();
    }

    // Measures every annotation at its column's width and works out the bands: per row, the full-width ones stacked, then
    // the taller of the two sides' stacks.
    private void MeasureAnnotations(double width)
    {
        var m = GetMetrics();
        var annotations = Annotations ?? [];
        var bands = new SortedDictionary<int, (double Full, double Left, double Right)>();
        double top = 0;
        foreach (var annotation in annotations)
        {
            if (!_placed.TryGetValue(annotation.Content, out var placed))
            {
                continue;
            }

            var (_, w) = AnnotationColumn(m, width, annotation);
            placed.Control.Measure(new Size(Math.Max(1, w), double.PositiveInfinity));
            var height = placed.Control.DesiredSize.Height + AnnotationGap;
            if (annotation.Row < 0)
            {
                placed.Offset = top + AnnotationGap;
                top += height;
                continue;
            }

            bands.TryGetValue(annotation.Row, out var band);
            var side = Layout?.Mode == DiffMode.SideBySide ? annotation.Side : null;
            switch (side)
            {
                case DiffSide.Left:
                    placed.Offset = band.Left + AnnotationGap;
                    band.Left += height;
                    break;
                case DiffSide.Right:
                    placed.Offset = band.Right + AnnotationGap;
                    band.Right += height;
                    break;
                case null:
                    placed.Offset = band.Full + AnnotationGap;
                    band.Full += height;
                    break;
            }

            bands[annotation.Row] = band;
        }

        // Side annotations sit under the row's full-width ones.
        foreach (var placed in _placed.Values)
        {
            if (placed.Annotation.Row >= 0 && Layout?.Mode == DiffMode.SideBySide && placed.Annotation.Side is not null
                && bands.TryGetValue(placed.Annotation.Row, out var band))
            {
                placed.Offset += band.Full;
            }
        }

        var count = Layout?.Rows.Count ?? 0;
        var rows = bands.Where(b => b.Key < count).ToList();
        _topBand = top > 0 ? top + AnnotationGap : 0;
        _bandRows = [.. rows.Select(b => b.Key)];
        _bandHeights = [.. rows.Select(b => b.Value.Full + Math.Max(b.Value.Left, b.Value.Right) + AnnotationGap)];
        _bandSides = [.. rows.Select(b => (b.Value.Full > 0 ? 4 : 0) | (b.Value.Left > 0 ? 1 : 0) | (b.Value.Right > 0 ? 2 : 0))];
        _bandsBefore = new double[_bandRows.Length];
        double sum = 0;
        for (var i = 0; i < _bandRows.Length; i++)
        {
            _bandsBefore[i] = sum;
            sum += _bandHeights[i];
        }


    }

    private int[] _bandSides = [];

    // Where an annotation is drawn across: above the first row the whole width; unified from the mark column on; side
    // by side within its side, from its mark column on.
    private (double X, double Width) AnnotationColumn(Metrics m, double width, DiffAnnotation annotation)
    {
        var columns = Columns(m, width);
        var right = m.Pad;
        if (annotation.Row < 0)
        {
            return (m.Pad, Math.Max(1, width - (2 * m.Pad)));
        }

        var side = Layout?.Mode == DiffMode.SideBySide ? annotation.Side : null;
        return side switch
        {
            DiffSide.Left => (columns.LeftMark.X, Math.Max(1, columns.RightNumber.X - 1 - columns.LeftMark.X - right)),
            DiffSide.Right => (columns.RightMark.X, Math.Max(1, width - columns.RightMark.X - right)),
            null => (columns.UnifiedMark.X, Math.Max(1, width - columns.UnifiedMark.X - right)),
        };
    }

    // Side by side, a band holding one side's threads leaves the other side's part filled, as a missing line is.
    private void DrawBandFillers(DrawingContext context, DiffBrushes brushes, DiffColumns columns, DiffLayout layout, double width, int first, int last)
    {
        if (layout.Mode != DiffMode.SideBySide)
        {
            return;
        }

        var h = GetMetrics().RowHeight;
        for (var i = 0; i < _bandRows.Length; i++)
        {
            var row = _bandRows[i];
            if (row < first - 1 || row > last)
            {
                continue;
            }

            var top = RowTop(row) + h;
            var height = _bandHeights[i];
            var sides = _bandSides[i];
            if ((sides & 4) == 0)
            {
                if ((sides & 1) == 0)
                {
                    context.FillRectangle(brushes.Filler, new Rect(0, top, columns.RightNumber.X - 1, height));
                }

                if ((sides & 2) == 0)
                {
                    context.FillRectangle(brushes.Filler, new Rect(columns.RightNumber.X, top, width - columns.RightNumber.X, height));
                }
            }

            context.FillRectangle(brushes.Divider, new Rect(columns.RightNumber.X - 1, top, 1, height));
        }
    }

    // A bar beside the lines each thread covers: Accent for the selected thread's, Border.Strong for the others'.
    private void DrawHighlights(DrawingContext context, Metrics m, DiffBrushes brushes, DiffLayout layout, DiffColumns columns, int first, int last)
    {
        foreach (var highlight in Highlights ?? [])
        {
            var from = Math.Max(first, highlight.FirstRow);
            var to = Math.Min(last, highlight.LastRow);
            if (from > to)
            {
                continue;
            }

            var x = layout.Mode == DiffMode.Unified ? columns.UnifiedMark.X : highlight.Side == DiffSide.Left ? columns.LeftMark.X : columns.RightMark.X;
            var top = RowTop(from);
            var bottom = RowTop(to) + m.RowHeight;
            context.FillRectangle(highlight.IsSelected ? brushes.CurrentChange : brushes.ThreadBar, new Rect(x, top, 2, bottom - top));
        }
    }

    // The characters of the selected thread on a row's side (from its first to its last character), or null.
    private (int Start, int Length)? ShadedOn(DiffLayout layout, int row, DiffSide side, int lineLength)
    {
        foreach (var highlight in Highlights ?? [])
        {
            if (!highlight.IsSelected || highlight.StartColumn < 0 || row < highlight.FirstRow || row > highlight.LastRow)
            {
                continue;
            }

            var r = layout.Rows[row];
            if ((highlight.Side == DiffSide.Left ? !r.HasOld : !r.HasNew) || (layout.Mode == DiffMode.SideBySide && side != highlight.Side))
            {
                continue;
            }

            var from = row == highlight.FirstRow ? Math.Min(highlight.StartColumn, lineLength) : 0;
            var to = row == highlight.LastRow ? Math.Min(highlight.EndColumn, lineLength) : lineLength;
            return to > from ? (from, to - from) : null;
        }

        return null;
    }

    // The line cursor's outline, and the "+" on it and on the line under the pointer.
    private void DrawCursor(DrawingContext context, Metrics m, DiffBrushes brushes, DiffLayout layout, DiffColumns columns, double width)
    {
        if (CursorRow >= 0 && CursorRow < layout.Rows.Count)
        {
            var y = RowTop(CursorRow);
            var side = layout.Mode == DiffMode.SideBySide ? CursorSide ?? (layout.Rows[CursorRow].HasNew ? DiffSide.Right : DiffSide.Left) : (DiffSide?)null;
            var rect = side switch
            {
                DiffSide.Left => new Rect(0, y, columns.RightNumber.X - 1, m.RowHeight),
                DiffSide.Right => new Rect(columns.RightNumber.X, y, width - columns.RightNumber.X, m.RowHeight),
                null => new Rect(0, y, width, m.RowHeight),
            };
            context.DrawRectangle(null, new Pen(brushes.CurrentChange, 1), rect.Deflate(0.5));
            if (CommentCommand is not null && TargetOf(layout, CursorRow, side) is { } target)
            {
                DrawPlus(context, m, brushes, columns, target, y);
            }
        }

        if (_hoverLine is { } hover && hover.Row < layout.Rows.Count && hover != new DiffLineTarget(CursorRow, CursorSide))
        {
            DrawPlus(context, m, brushes, columns, hover, RowTop(hover.Row));
        }
    }

    private static void DrawPlus(DrawingContext context, Metrics m, DiffBrushes brushes, DiffColumns columns, DiffLineTarget target, double y)
    {
        var rect = PlusRect(m, columns, target, y);
        context.DrawRectangle(brushes.CurrentChange, null, rect, 3, 3);
        using var layout = new TextLayout("+", m.UiTypeface, m.FontSize, brushes.OnAccent);
        layout.Draw(context, new Point(rect.X + ((rect.Width - layout.Width) / 2), rect.Y + ((rect.Height - layout.Height) / 2)));
    }

    private static Rect PlusRect(Metrics m, DiffColumns columns, DiffLineTarget target, double y)
    {
        var x = target.Side == DiffSide.Right ? columns.RightNumber.X : columns.OldNumber.X;
        return new Rect(x + 2, y + ((m.RowHeight - PlusSize) / 2), PlusSize, PlusSize);
    }

    // The line a press on a row's "+" comments on, or null when the press is not on it.
    private DiffLineTarget? PlusAt(DiffLayout layout, int row, Point point)
    {
        if (CommentCommand is null || TargetOf(layout, row, SideAt(layout, point.X)) is not { } target)
        {
            return null;
        }

        var m = GetMetrics();
        return PlusRect(m, Columns(m, Bounds.Width), target, RowTop(row)).Inflate(2).Contains(point) ? target : null;
    }

    private DiffSide? SideAt(DiffLayout layout, double x) =>
        layout.Mode == DiffMode.SideBySide ? x < Columns(GetMetrics(), Bounds.Width).RightNumber.X ? DiffSide.Left : DiffSide.Right : null;

    // A line of a row a comment can go on: a code row, and side by side a side that has a line.
    private static DiffLineTarget? TargetOf(DiffLayout layout, int row, DiffSide? side)
    {
        if (row < 0 || row >= layout.Rows.Count)
        {
            return null;
        }

        var r = layout.Rows[row];
        if (r.Kind is DiffRowKind.Gap or DiffRowKind.NoNewline)
        {
            return null;
        }

        return side switch
        {
            DiffSide.Left when !r.HasOld => null,
            DiffSide.Right when !r.HasNew => null,
            DiffSide.Left or DiffSide.Right or null => new DiffLineTarget(row, side),
        };
    }

    private const string NoNewlineText = "No newline at end of file";

    private static string Gap(int count) =>
        count == 1 ? "Show 1 more line" : $"Show {count.ToString("N0", CultureInfo.CurrentCulture)} more lines";

    private Rect ViewRect() => DrawsEverything || (_viewport.Width <= 0 && _viewport.Height <= 0)
        ? new Rect(0, 0, Bounds.Width, Math.Min(Bounds.Height, MaxDrawnEverything * RowHeight))
        : _viewport;

    // The row at a height, or -1 in a band or past the rows.
    private int RowAt(double y)
    {
        var row = RowAtOrBefore(y);
        return row >= 0 && y >= RowTop(row) && y < RowTop(row) + RowHeight ? row : -1;
    }

    // The last row starting at or above a height (a band's row for a height in its band); -1 above the first.
    private int RowAtOrBefore(double y)
    {
        var count = Layout?.Rows.Count ?? 0;
        if (count == 0 || y < _topBand)
        {
            return count == 0 ? -1 : y < _topBand ? -1 : 0;
        }

        int lo = 0, hi = count - 1;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo + 1) / 2);
            if (RowTop(mid) <= y)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return lo;
    }

    private double CoerceOffset(double value) => Math.Clamp(double.IsNaN(value) ? 0 : value, 0, Math.Max(0, HorizontalScrollMaximum));

    private void UpdateHorizontal(double width)
    {
        var m = GetMetrics();
        var columns = Columns(m, width);
        if (_longestLine < 0 && Layout is { } layout)
        {
            _longestLine = Math.Min(MaxDisplayChars + 2, Math.Max(Longest(layout.Diff.Old.Lines), Longest(layout.Diff.New.Lines)));
        }

        TextViewportWidth = Layout?.Mode == DiffMode.SideBySide ? columns.LeftText.Width : columns.UnifiedText.Width;
        HorizontalExtent = (Math.Max(0, _longestLine) * m.CharWidth) + m.Pad;
        HorizontalScrollMaximum = Math.Max(0, HorizontalExtent - TextViewportWidth);
        CoerceValue(HorizontalOffsetProperty);
    }

    // The longest line in columns once tabs are expanded (cheap: one pass, no layout).
    private static int Longest(IReadOnlyList<string> lines)
    {
        var longest = 0;
        foreach (var line in lines)
        {
            var columns = line.Length;
            if (line.Contains('\t', StringComparison.Ordinal))
            {
                columns = 0;
                foreach (var c in line)
                {
                    columns += c == '\t' ? TabWidth - (columns % TabWidth) : 1;
                }
            }

            longest = Math.Max(longest, columns);
        }

        return longest;
    }

    private void DrawSide(DrawingContext context, Metrics m, DiffBrushes brushes, DiffLayout layout, int row, DiffSide side, DiffColumns columns, double y)
    {
        var r = layout.Rows[row];
        var has = side == DiffSide.Left ? r.HasOld : r.HasNew;
        var number = side == DiffSide.Left ? columns.OldNumber : columns.RightNumber;
        var text = side == DiffSide.Left ? columns.LeftText : columns.RightText;
        var mark = side == DiffSide.Left ? columns.LeftMark : columns.RightMark;
        var cell = new Rect(number.X, y, text.Right - number.X, m.RowHeight);
        if (!has)
        {
            context.FillRectangle(brushes.Filler, cell);
            return;
        }

        var kind = r.Kind == DiffRowKind.Context ? DiffRowKind.Context : side == DiffSide.Left ? DiffRowKind.Removed : DiffRowKind.Added;
        if (kind != DiffRowKind.Context)
        {
            context.FillRectangle(kind == DiffRowKind.Added ? brushes.AddedLine : brushes.RemovedLine, cell);
        }

        DrawNumber(context, m, brushes, (side == DiffSide.Left ? r.OldLine : r.NewLine) + 1, number, y);
        DrawMark(context, m, kind, mark, y, brushes);
        DrawText(context, m, brushes, layout, row, side, side, text, y);
    }

    private void DrawText(DrawingContext context, Metrics m, DiffBrushes brushes, DiffLayout layout, int row, DiffSide side, DiffSide? selectionSide, DiffColumn column, double y)
    {
        var text = RowTextOf(layout, row, side, m, brushes);
        var origin = new Point(column.X - HorizontalOffset, y + ((m.RowHeight - text.Layout.Height) / 2));
        using (context.PushClip(new Rect(column.X, y, Math.Max(0, column.Width), m.RowHeight)))
        {
            foreach (var word in text.Words)
            {
                DrawRange(context, text, word.Start, word.Length, side == DiffSide.Left ? brushes.RemovedWord : brushes.AddedWord, origin, y, m);
            }

            // The places' fills under the selected thread's and the selection's shading, their outlines over both, so a
            // place stays outlined inside a selection.
            DrawMatches(context, m, brushes, layout, row, side, text, origin, y, outlines: false);

            if (ShadedOn(layout, row, side, text.Source.Length) is { } shaded)
            {
                DrawRange(context, text, shaded.Start, shaded.Length, brushes.Selection, origin, y, m);
            }

            if (SelectionOn(row, selectionSide, text.Source.Length) is { } selected)
            {
                DrawRange(context, text, selected.Start, selected.Length, brushes.Selection, origin, y, m, extendToEnd: selected.ToEnd);
            }

            DrawMatches(context, m, brushes, layout, row, side, text, origin, y, outlines: true);

            text.Layout.Draw(context, origin);
        }
    }

    // The find box's places (shaded; the current one stronger, with a 2 px outline) and the matching word's (shaded,
    // outlined) on one side of a row, under its text: the fills, or (outlines) the outlines. The word's outline is drawn
    // after the find's, so a word that is also a found place keeps it.
    private void DrawMatches(DrawingContext context, Metrics m, DiffBrushes brushes, DiffLayout layout, int row, DiffSide side, RowText text, Point origin, double y, bool outlines)
    {
        var r = layout.Rows[row];
        var line = side == DiffSide.Left ? r.OldLine : r.NewLine;
        if (line < 0)
        {
            return;
        }

        if (FindMatches is { Count: > 0 } found)
        {
            var current = CurrentFind >= 0 && CurrentFind < found.Count ? found.All[CurrentFind] : (DiffMatch?)null;
            foreach (var range in found.On(side, line))
            {
                // Side by side an unchanged line's places are on both sides; the current one is outlined on the side it is.
                var isCurrent = current is { } c && c.Line == line && c.Start == range.Start
                    && (c.Side == side || (r.Kind == DiffRowKind.Context && layout.Mode == DiffMode.Unified));
                DrawBox(context, text, range, outlines ? null : isCurrent ? brushes.FindCurrent : brushes.FindMatch,
                    outlines ? new Pen(isCurrent ? brushes.FindCurrentBorder : brushes.FindMatchBorder, isCurrent ? 2 : 1) : null, origin, y, m);
            }
        }

        if (WordMatches is { Count: > 0 } words)
        {
            foreach (var range in words.On(side, line))
            {
                DrawBox(context, text, range, outlines ? null : brushes.WordMatch, outlines ? new Pen(brushes.WordMatchBorder, 1) : null, origin, y, m);
            }
        }
    }

    private static void DrawBox(DrawingContext context, RowText text, CharRange range, IBrush? fill, Pen? border, Point origin, double y, Metrics m)
    {
        var from = text.ToDisplay(range.Start);
        var to = text.ToDisplay(range.Start + range.Length);
        if (to <= from)
        {
            return;
        }

        foreach (var rect in text.Layout.HitTestTextRange(from, to - from))
        {
            var box = new Rect(origin.X + rect.X, y + 1, rect.Width, m.RowHeight - 2);
            if (fill is not null)
            {
                context.FillRectangle(fill, box);
            }

            if (border is not null)
            {
                context.DrawRectangle(border, box.Deflate(border.Thickness / 2));
            }
        }
    }

    private static void DrawRange(DrawingContext context, RowText text, int start, int length, IBrush brush, Point origin, double y, Metrics m, bool extendToEnd = false)
    {
        var from = text.ToDisplay(start);
        var to = text.ToDisplay(start + length);
        if (to > from)
        {
            foreach (var rect in text.Layout.HitTestTextRange(from, to - from))
            {
                context.FillRectangle(brush, new Rect(origin.X + rect.X, y, rect.Width, m.RowHeight));
            }
        }

        if (extendToEnd)
        {
            // A selection that goes on to the next line shows its line end as a space's width.
            var end = text.Layout.HitTestTextPosition(text.Display.Length);
            context.FillRectangle(brush, new Rect(origin.X + end.X, y, m.CharWidth, m.RowHeight));
        }
    }

    // The part of a row's line the selection covers (original columns), and whether it runs on past the line's end.
    private (int Start, int Length, bool ToEnd)? SelectionOn(int row, DiffSide? side, int lineLength)
    {
        if (_anchor is not { } anchor || _caret is not { } caret || anchor == caret || side != _selectionSide)
        {
            return null;
        }

        var (start, end) = anchor.CompareTo(caret) <= 0 ? (anchor, caret) : (caret, anchor);
        if (row < start.Row || row > end.Row)
        {
            return null;
        }

        var from = row == start.Row ? Math.Min(start.Column, lineLength) : 0;
        var to = row == end.Row ? Math.Min(end.Column, lineLength) : lineLength;
        return (from, Math.Max(0, to - from), row < end.Row);
    }

    private static void DrawNumber(DrawingContext context, Metrics m, DiffBrushes brushes, int number, DiffColumn column, double y)
    {
        if (number <= 0)
        {
            return;
        }

        using var layout = new TextLayout(number.ToString(CultureInfo.InvariantCulture), m.Typeface, m.FontSize, brushes.Muted);
        layout.Draw(context, new Point(column.Right - m.Pad - layout.Width, y + ((m.RowHeight - layout.Height) / 2)));
    }

    private static void DrawMark(DrawingContext context, Metrics m, DiffRowKind kind, DiffColumn column, double y, DiffBrushes brushes)
    {
        var (mark, brush) = kind switch
        {
            DiffRowKind.Added => ("+", brushes.AddedMark),
            DiffRowKind.Removed => ("−", brushes.RemovedMark),
            DiffRowKind.Context or DiffRowKind.Changed or DiffRowKind.Gap or DiffRowKind.NoNewline => (null, null),
        };
        if (mark is null)
        {
            return;
        }

        using var layout = new TextLayout(mark, m.Typeface, m.FontSize, brush);
        layout.Draw(context, new Point(column.X + ((column.Width - layout.Width) / 2), y + ((m.RowHeight - layout.Height) / 2)));
    }

    private static void DrawLabel(DrawingContext context, Metrics m, string text, IBrush brush, double x, double y, double width)
    {
        using var layout = new TextLayout(text, m.UiTypeface, m.FontSize, brush, maxWidth: Math.Max(1, width), textTrimming: TextTrimming.CharacterEllipsis);
        layout.Draw(context, new Point(x, y + ((m.RowHeight - layout.Height) / 2)));
    }

    // The line a row shows on a side (unified: null, its one line), or null for none.
    private static string? LineOf(DiffLayout layout, int row, DiffSide? side)
    {
        var r = layout.Rows[row];
        if (r.Kind is DiffRowKind.Gap or DiffRowKind.NoNewline)
        {
            return null;
        }

        return side switch
        {
            DiffSide.Left => r.HasOld ? layout.Diff.Old.Lines[r.OldLine] : null,
            DiffSide.Right => r.HasNew ? layout.Diff.New.Lines[r.NewLine] : null,
            null => r.HasNew ? layout.Diff.New.Lines[r.NewLine] : r.HasOld ? layout.Diff.Old.Lines[r.OldLine] : null,
        };
    }

    // Where a side's text starts (its line numbers are left of it).
    private double TextLeft(DiffSide? side)
    {
        var columns = Columns(GetMetrics(), Bounds.Width);
        return side switch
        {
            DiffSide.Left => columns.LeftText.X,
            DiffSide.Right => columns.RightText.X,
            null => columns.UnifiedText.X,
        };
    }

    private int ColumnAt(DiffLayout layout, int row, DiffSide? side, double x)
    {
        var m = GetMetrics();
        var columns = Columns(m, Bounds.Width);
        var text = side switch
        {
            DiffSide.Left => columns.LeftText,
            DiffSide.Right => columns.RightText,
            null => columns.UnifiedText,
        };
        if (LineOf(layout, row, side) is null)
        {
            return 0;
        }

        var shown = side ?? (layout.Rows[row].HasNew ? DiffSide.Right : DiffSide.Left);
        var rowText = RowTextOf(layout, row, shown, m, Brushes());
        if (x <= text.X)
        {
            return 0;
        }

        var hit = rowText.Layout.HitTestPoint(new Point(x - text.X + HorizontalOffset, rowText.Layout.Height / 2));
        return rowText.ToSource(hit.TextPosition + (hit.IsTrailing ? 1 : 0));
    }

    private static (int Start, int Length) WordAt(string line, int column)
    {
        foreach (var word in FileDiff.Words(line))
        {
            if (column >= word.Start && column < word.Start + word.Length)
            {
                return (word.Start, word.Length);
            }
        }

        return (Math.Min(column, line.Length), 0);
    }

    private RowText RowTextOf(DiffLayout layout, int row, DiffSide side, Metrics m, DiffBrushes brushes)
    {
        if (_rows.TryGetValue((row, side), out var known))
        {
            return known;
        }

        var r = layout.Rows[row];
        var index = side == DiffSide.Left ? r.OldLine : r.NewLine;
        var line = side == DiffSide.Left ? layout.Diff.Old.Lines[index] : layout.Diff.New.Lines[index];
        var tokens = side == DiffSide.Left ? OldTokens : NewTokens;
        var lineTokens = tokens is not null && index < tokens.Count ? tokens[index] : null;
        var words = r.Kind == DiffRowKind.Context ? [] : side == DiffSide.Left ? layout.Diff.OldWords(index) : layout.Diff.NewWords(index);
        var text = RowText.Create(line, lineTokens, words, m, brushes, ActualThemeVariant == ThemeVariant.Dark);
        _rows[(row, side)] = text;
        return text;
    }

    private void TrimCache(int first, int last)
    {
        if (_rows.Count <= MaxCachedRows)
        {
            return;
        }

        foreach (var key in _rows.Keys.Where(k => k.Row < first || k.Row > last).ToList())
        {
            _rows[key].Layout.Dispose();
            _rows.Remove(key);
        }
    }

    private void Reset()
    {
        foreach (var text in _rows.Values)
        {
            text.Layout.Dispose();
        }

        _rows.Clear();
        _metrics = null;
        _brushes = null;
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
    }

    private Metrics GetMetrics()
    {
        if (_metrics is { } known)
        {
            return known;
        }

        var family = Find<FontFamily>("Font.Mono") ?? FontFamily.Default;
        var ui = Find<FontFamily>("Font.Ui") ?? FontFamily.Default;
        var size = Find<double?>("FontSize.Small") ?? 12;
        var typeface = new Typeface(family);
        using var probe = new TextLayout("0000000000", typeface, size, null);
        var known2 = new Metrics(
            typeface,
            new Typeface(ui),
            size,
            Find<double?>("Size.Diff.Row") ?? 20,
            probe.Width / 10,
            Find<double?>("Size.Diff.LineNumber.Min") ?? 32,
            8,
            Layout is { } layout ? Math.Max(layout.Diff.Old.Lines.Count, layout.Diff.New.Lines.Count) : 0);
        _metrics = known2;
        return known2;
    }

    private DiffBrushes? _brushes;

    private DiffBrushes Brushes()
    {
        if (_brushes is { } known)
        {
            return known;
        }

        IBrush Of(string key) => Find<IBrush>(key) ?? Avalonia.Media.Brushes.Transparent;
        var brushes = new DiffBrushes(
            Of("Text.Primary"),
            Of("Text.Muted"),
            Of("Text.Accent"),
            Of("Diff.Added.Line"),
            Of("Diff.Added.Word"),
            Of("Diff.Removed.Line"),
            Of("Diff.Removed.Word"),
            Of("Diff.Selection"),
            Of("Status.Succeeded.Foreground"),
            Of("Status.Failed.Foreground"),
            Of("Surface.Panel"),
            Of("Surface.Raised"),
            Of("Surface.Hover"),
            Of("Border.Subtle"),
            Of("Accent"),
            Of("Border.Strong"),
            Of("Text.OnAccent"),
            Of("Diff.Word.Match"),
            Of("Diff.Word.Match.Border"),
            Of("Diff.Find.Match"),
            Of("Diff.Find.Match.Border"),
            Of("Diff.Find.Current"),
            Of("Diff.Find.Current.Border"));
        _brushes = brushes;
        return brushes;
    }

    private T? Find<T>(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is T typed ? typed : default;

    private static DiffColumns Columns(Metrics m, double width)
    {
        var digits = Math.Max(2, m.MaxLines.ToString(CultureInfo.InvariantCulture).Length);
        var number = Math.Max(m.LineNumberMin, Math.Ceiling((digits * m.CharWidth) + (2 * m.Pad)));
        var mark = Math.Ceiling(m.CharWidth * 2);
        var unifiedText = new DiffColumn((2 * number) + mark, Math.Max(0, width - (2 * number) - mark));
        var half = Math.Floor(width / 2);
        var leftText = new DiffColumn(number + mark, Math.Max(0, half - number - mark));
        var rightNumber = new DiffColumn(half + 1, number);
        var rightText = new DiffColumn(half + 1 + number + mark, Math.Max(0, width - half - 1 - number - mark));
        return new DiffColumns(
            new DiffColumn(0, number),
            new DiffColumn(number, number),
            new DiffColumn(2 * number, mark),
            unifiedText,
            new DiffColumn(number, mark),
            leftText,
            rightNumber,
            new DiffColumn(rightNumber.Right, mark),
            rightText);
    }

    private sealed record Metrics(
        Typeface Typeface, Typeface UiTypeface, double FontSize, double RowHeight, double CharWidth, double LineNumberMin, double Pad, int MaxLines);

    private sealed record DiffBrushes(
        IBrush Text,
        IBrush Muted,
        IBrush Accent,
        IBrush AddedLine,
        IBrush AddedWord,
        IBrush RemovedLine,
        IBrush RemovedWord,
        IBrush Selection,
        IBrush AddedMark,
        IBrush RemovedMark,
        IBrush Filler,
        IBrush Gap,
        IBrush GapHover,
        IBrush Divider,
        IBrush CurrentChange,
        IBrush ThreadBar,
        IBrush OnAccent,
        IBrush WordMatch,
        IBrush WordMatchBorder,
        IBrush FindMatch,
        IBrush FindMatchBorder,
        IBrush FindCurrent,
        IBrush FindCurrentBorder);

    private readonly record struct TextPoint(int Row, int Column) : IComparable<TextPoint>
    {
        public int CompareTo(TextPoint other) => Row != other.Row ? Row.CompareTo(other.Row) : Column.CompareTo(other.Column);
    }

    // One side of a row laid out: the line as shown (tabs expanded, very long lines cut), and how its columns map back.
    private sealed class RowText
    {
        private readonly int[]? _toDisplay;
        private readonly int[]? _toSource;

        private RowText(string source, string display, int[]? toDisplay, int[]? toSource, TextLayout layout, IReadOnlyList<CharRange> words)
        {
            Source = source;
            Display = display;
            _toDisplay = toDisplay;
            _toSource = toSource;
            Layout = layout;
            Words = words;
        }

        public string Source { get; }

        public string Display { get; }

        public TextLayout Layout { get; }

        public IReadOnlyList<CharRange> Words { get; }

        public int ToDisplay(int source)
        {
            source = Math.Clamp(source, 0, Source.Length);
            return _toDisplay is null ? Math.Min(source, Display.Length) : _toDisplay[source];
        }

        public int ToSource(int display)
        {
            display = Math.Clamp(display, 0, Display.Length);
            return _toSource is null ? Math.Min(display, Source.Length) : _toSource[display];
        }

        public static RowText Create(string line, SyntaxToken[]? tokens, IReadOnlyList<CharRange> words, Metrics m, DiffBrushes brushes, bool dark)
        {
            var cut = line.Length > MaxDisplayChars;
            var shown = cut ? line[..MaxDisplayChars] : line;
            int[]? toDisplay = null;
            int[]? toSource = null;
            string display;
            if (shown.Contains('\t', StringComparison.Ordinal) || cut)
            {
                var builder = new StringBuilder(shown.Length + 16);
                toDisplay = new int[line.Length + 1];
                var back = new List<int>(shown.Length + 16);
                for (var i = 0; i < shown.Length; i++)
                {
                    toDisplay[i] = builder.Length;
                    if (shown[i] == '\t')
                    {
                        var spaces = TabWidth - (builder.Length % TabWidth);
                        for (var s = 0; s < spaces; s++)
                        {
                            back.Add(s == 0 ? i : i + 1);
                        }

                        builder.Append(' ', spaces);
                    }
                    else
                    {
                        back.Add(i);
                        builder.Append(shown[i]);
                    }
                }

                for (var i = shown.Length; i <= line.Length; i++)
                {
                    toDisplay[i] = builder.Length;
                }

                back.Add(line.Length);
                if (cut)
                {
                    builder.Append(" …");
                    back.Add(line.Length);
                    back.Add(line.Length);
                }

                display = builder.ToString();
                toSource = [.. back];
            }
            else
            {
                display = shown;
            }

            var overrides = tokens is null ? null : Overrides(tokens, toDisplay, display.Length, m, dark);
            var layout = new TextLayout(display, m.Typeface, m.FontSize, brushes.Text, textStyleOverrides: overrides);
            return new RowText(line, display, toDisplay, toSource, layout, words);
        }

        private static List<ValueSpan<TextRunProperties>> Overrides(SyntaxToken[] tokens, int[]? toDisplay, int displayLength, Metrics m, bool dark)
        {
            var spans = new List<ValueSpan<TextRunProperties>>(tokens.Length);
            var source = 0;
            foreach (var token in tokens)
            {
                var start = source;
                source += token.Length;
                var (darkBrush, lightBrush) = SyntaxBrushes.Of(token.Kind);
                if (token.Kind == SyntaxKind.Plain || (dark ? darkBrush : lightBrush) is not { } brush)
                {
                    continue;
                }

                var from = toDisplay is null ? start : toDisplay[Math.Min(start, toDisplay.Length - 1)];
                var to = toDisplay is null ? source : toDisplay[Math.Min(source, toDisplay.Length - 1)];
                to = Math.Min(to, displayLength);
                if (to > from)
                {
                    spans.Add(new ValueSpan<TextRunProperties>(from, to - from, new GenericTextRunProperties(m.Typeface, fontRenderingEmSize: m.FontSize, foregroundBrush: brush)));
                }
            }

            return spans;
        }
    }
}

/// <summary>
/// Something drawn between a diff's rows (a comment thread): its content (given to the view's template, and the key its
/// control is kept by), the row it sits under (-1: above the first row), and side by side the side it is on (null: the
/// whole width).
/// </summary>
public sealed record DiffAnnotation(object Content, int Row, DiffSide? Side);

/// <summary>A line of a diff a click or the cursor is on: its row and, side by side, its side (unified: null).</summary>
public readonly record struct DiffLineTarget(int Row, DiffSide? Side);

/// <summary>A word picked in a diff (a click, a double click, a selection): the word (null: none), and the caret's row, side and column.</summary>
public readonly record struct DiffWordPick(string? Word, int Row, DiffSide? Side, int Column);

/// <summary>
/// Lines a thread covers: from the first row to the last, on a side, with a bar beside them; on the selected thread
/// (<paramref name="IsSelected"/>) the characters from <paramref name="StartColumn"/> on the first row to
/// <paramref name="EndColumn"/> on the last (0-based, the end excluded; -1: none) are shaded too.
/// </summary>
public readonly record struct DiffHighlight(int FirstRow, int LastRow, DiffSide Side, bool IsSelected, int StartColumn = -1, int EndColumn = -1);

/// <summary>A column of a diff row: where it starts and how wide it is.</summary>
public readonly record struct DiffColumn(double X, double Width)
{
    public double Right => X + Width;
}

/// <summary>
/// The columns of a diff row at one width: unified (old number, new number, mark, text) and side by side (each side's
/// number, mark and text).
/// </summary>
public readonly record struct DiffColumns(
    DiffColumn OldNumber,
    DiffColumn NewNumber,
    DiffColumn UnifiedMark,
    DiffColumn UnifiedText,
    DiffColumn LeftMark,
    DiffColumn LeftText,
    DiffColumn RightNumber,
    DiffColumn RightMark,
    DiffColumn RightText);
