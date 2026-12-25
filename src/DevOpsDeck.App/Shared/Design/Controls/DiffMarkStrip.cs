using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A narrow strip beside a diff's scroll bar that maps the whole file onto its height (<see cref="Source"/>'s content):
/// three lanes, the changes (removed left, added right), the comment threads, and the matching word's or the find box's
/// places (<see cref="Marks"/>). A mark is at least 2 px high and marks that land on the same pixel are drawn once, so
/// thousands cost what the strip's height does. A click on or near a mark runs <see cref="MarkCommand"/> with it (the
/// view model goes there and opens a collapsed region). Colours come from the tokens.
/// </summary>
public sealed class DiffMarkStrip : Control
{
    public static readonly StyledProperty<DiffView?> SourceProperty =
        AvaloniaProperty.Register<DiffMarkStrip, DiffView?>(nameof(Source));

    public static readonly StyledProperty<IReadOnlyList<DiffMark>?> MarksProperty =
        AvaloniaProperty.Register<DiffMarkStrip, IReadOnlyList<DiffMark>?>(nameof(Marks));

    public static readonly StyledProperty<ICommand?> MarkCommandProperty =
        AvaloniaProperty.Register<DiffMarkStrip, ICommand?>(nameof(MarkCommand));

    // How far from a mark (px) a click still takes it.
    private const double ClickSlack = 4;

    private const double MinMarkHeight = 2;

    static DiffMarkStrip()
    {
        AffectsRender<DiffMarkStrip>(MarksProperty);
    }

    // Kept between renders and pointer moves: the brushes (per theme), the pixel rows drawn, the marks sorted by row, and
    // the pixel row the pointer was last over.
    private Dictionary<DiffMarkKind, IBrush>? _brushes;
    private readonly HashSet<(DiffMarkKind, int)> _drawn = [];
    private DiffMark[]? _sorted;
    private int _hoverY = int.MinValue;

    public DiffMarkStrip()
    {
        ActualThemeVariantChanged += (_, _) =>
        {
            _brushes = null;
            InvalidateVisual();
        };
    }

    /// <summary>The diff whose rows the marks stand for: its content height is the strip's scale.</summary>
    public DiffView? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public IReadOnlyList<DiffMark>? Marks
    {
        get => GetValue(MarksProperty);
        set => SetValue(MarksProperty, value);
    }

    /// <summary>Run with the <see cref="DiffMark"/> clicked.</summary>
    public ICommand? MarkCommand
    {
        get => GetValue(MarkCommandProperty);
        set => SetValue(MarkCommandProperty, value);
    }

    /// <summary>Where a mark is drawn: its lane's left edge and width, its top and height, for the strip's current size.</summary>
    public Rect? RectOf(DiffMark mark)
    {
        if (Source is not { } source || source.Bounds.Height <= 0 || Bounds.Height <= 0 || mark.Row < -1)
        {
            return null;
        }

        // Row -1: the threads above the first row, at the top.
        var scale = Bounds.Height / source.Bounds.Height;
        var top = mark.Row < 0 ? 0 : source.RowTop(mark.Row) * scale;
        var height = Math.Max(MinMarkHeight, source.RowHeight * scale);
        var lane = Bounds.Width / 3;
        var (x, w) = mark.Kind switch
        {
            DiffMarkKind.Removed => (0, lane / 2),
            DiffMarkKind.Added => (lane / 2, lane / 2),
            DiffMarkKind.Thread => (lane, lane),
            DiffMarkKind.Word or DiffMarkKind.Find or DiffMarkKind.CurrentFind => (lane * 2, lane),
        };
        return new Rect(x, Math.Min(top, Math.Max(0, Bounds.Height - height)), w, height);
    }

    /// <summary>
    /// The mark nearest to a point of the strip (within a few pixels), preferring the lane under it. The marks are kept
    /// sorted by row (a mark's top grows with its row), so this looks only at those near the point.
    /// </summary>
    public DiffMark? MarkAt(Point point)
    {
        var sorted = SortedMarks();
        if (sorted.Length == 0 || Source is not { } source || source.Bounds.Height <= 0 || Bounds.Height <= 0)
        {
            return null;
        }

        // The first mark whose bottom reaches the point's slack.
        var scale = Bounds.Height / source.Bounds.Height;
        var reach = point.Y - ClickSlack - Math.Max(MinMarkHeight, source.RowHeight * scale);
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (RectOf(sorted[mid]) is { } r && r.Top < reach)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        DiffMark? best = null;
        var bestDistance = double.MaxValue;
        for (var i = lo; i < sorted.Length; i++)
        {
            var mark = sorted[i];
            if (RectOf(mark) is not { } rect)
            {
                continue;
            }

            if (rect.Top > point.Y + ClickSlack)
            {
                break;
            }

            var dy = point.Y < rect.Top ? rect.Top - point.Y : point.Y > rect.Bottom ? point.Y - rect.Bottom : 0;
            if (dy > ClickSlack)
            {
                continue;
            }

            var distance = dy + (point.X >= rect.Left && point.X <= rect.Right ? 0 : ClickSlack);
            if (distance < bestDistance)
            {
                best = mark;
                bestDistance = distance;
            }
        }

        return best;
    }

    // The marks sorted by row, built once per Marks.
    private DiffMark[] SortedMarks()
    {
        if (_sorted is null)
        {
            _sorted = [.. Marks ?? []];
            Array.Sort(_sorted, static (a, b) => a.Row.CompareTo(b.Row));
        }

        return _sorted;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MarksProperty)
        {
            _sorted = null;
        }

        if (change.Property == SourceProperty)
        {
            (change.OldValue as DiffView)?.PropertyChanged -= OnSourceChanged;
            (change.NewValue as DiffView)?.PropertyChanged += OnSourceChanged;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brush("Surface.Panel"), new Rect(Bounds.Size));
        context.FillRectangle(Brush("Border.Subtle"), new Rect(0, 0, 1, Bounds.Height));
        if (Marks is not { Count: > 0 } marks)
        {
            return;
        }

        var brushes = _brushes ??= new Dictionary<DiffMarkKind, IBrush>
        {
            [DiffMarkKind.Removed] = Brush("Status.Failed.Foreground"),
            [DiffMarkKind.Added] = Brush("Status.Succeeded.Foreground"),
            [DiffMarkKind.Thread] = Brush("Text.Accent"),
            [DiffMarkKind.Word] = Brush("Diff.Word.Match.Border"),
            [DiffMarkKind.Find] = Brush("Diff.Find.Match.Border"),
            [DiffMarkKind.CurrentFind] = Brush("Diff.Find.Current.Border"),
        };

        // One rectangle per kind and pixel row: thousands of places draw as many rectangles as the strip is high. The
        // current place is drawn last, over the others, a little wider.
        var drawn = _drawn;
        drawn.Clear();
        DiffMark? current = null;
        foreach (var mark in marks)
        {
            if (mark.Kind == DiffMarkKind.CurrentFind)
            {
                current = mark;
                continue;
            }

            if (RectOf(mark) is { } rect && drawn.Add((mark.Kind, (int)rect.Top)))
            {
                context.FillRectangle(brushes[mark.Kind], rect.Deflate(new Thickness(1, 0, 0, 0)));
            }
        }

        if (current is { } c && RectOf(c) is { } box)
        {
            context.FillRectangle(brushes[DiffMarkKind.CurrentFind], new Rect(Bounds.Width / 3, box.Y - 1, (Bounds.Width * 2 / 3) - 1, box.Height + 2));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || MarkAt(e.GetPosition(this)) is not { } mark)
        {
            return;
        }

        if (MarkCommand is { } command && command.CanExecute(mark))
        {
            command.Execute(mark);
        }

        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        // Only when the pointer reaches another pixel row (or the marks changed: _hoverY is reset with them).
        var point = e.GetPosition(this);
        var y = (int)point.Y;
        if (y == _hoverY && _sorted is not null)
        {
            return;
        }

        _hoverY = y;
        Cursor = MarkAt(point) is not null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
    }

    private void OnSourceChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == BoundsProperty || e.Property == DiffView.LayoutProperty)
        {
            InvalidateVisual();
        }
    }

    private IBrush Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Transparent;
}
