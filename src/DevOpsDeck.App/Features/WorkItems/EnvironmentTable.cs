using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The work item pane's Environments section as a table that keeps its columns together: one change column for every
/// row (its header included), as wide as the widest change needs up to <see cref="ChangeMaxWidth"/>, and the
/// environment cells right after it. The table is as wide as that and no wider (left-aligned, within its own
/// <c>MaxWidth</c>), so on a wide pane the cells stay next to the change they belong to. Each environment column is as
/// wide as its header badge or widest cell needs, at least <see cref="CellWidth"/> (before: a long
/// environment name was clipped mid-word in a fixed-width column). In a narrow pane (the side pane, narrow mode's stage)
/// the change column gives way first, down to <see cref="ChangeMinWidth"/>; then the widest environment columns
/// narrow, no further than <see cref="CellWidth"/>, and their header badge trims with an ellipsis; and when the columns
/// at their narrowest still do not fit (four or five environments in the side pane) the change column gives way again,
/// down to <see cref="ChangeFloorWidth"/> (its icon and id), and below that the columns share what is left, so no
/// environment column is cut off.
/// </summary>
/// <remarks>
/// Two passes: the content is measured once without a width limit, each <see cref="EnvironmentTableRow"/> reporting its
/// change's natural width and each <see cref="EnvironmentColumnsPanel"/> its columns' natural widths; then again at the
/// table's width, each row laying its change out at the column's width and its cells at <see cref="ColumnWidths"/>.
/// </remarks>
public sealed class EnvironmentTable : Decorator
{
    public static readonly StyledProperty<double> ChangeMaxWidthProperty =
        AvaloniaProperty.Register<EnvironmentTable, double>(nameof(ChangeMaxWidth), double.PositiveInfinity);

    public static readonly StyledProperty<double> ChangeMinWidthProperty =
        AvaloniaProperty.Register<EnvironmentTable, double>(nameof(ChangeMinWidth));

    public static readonly StyledProperty<double> ChangeFloorWidthProperty =
        AvaloniaProperty.Register<EnvironmentTable, double>(nameof(ChangeFloorWidth));

    public static readonly StyledProperty<double> CellWidthProperty =
        AvaloniaProperty.Register<EnvironmentTable, double>(nameof(CellWidth));

    public static readonly StyledProperty<double> GapProperty =
        AvaloniaProperty.Register<EnvironmentTable, double>(nameof(Gap));

    private readonly List<double> _columnsNatural = [];
    private double _changeNatural;
    private double _cellsNatural;

    static EnvironmentTable()
    {
        AffectsMeasure<EnvironmentTable>(ChangeMaxWidthProperty, ChangeMinWidthProperty, ChangeFloorWidthProperty, CellWidthProperty, GapProperty);
    }

    /// <summary>
    /// The change column's narrowest before the environment columns narrow (a token,
    /// <c>Size.EnvironmentTable.Change.Min</c>); a change that needs less keeps its own width.
    /// </summary>
    public double ChangeMinWidth
    {
        get => GetValue(ChangeMinWidthProperty);
        set => SetValue(ChangeMinWidthProperty, value);
    }

    /// <summary>
    /// The change column's narrowest when the environment columns at their narrowest do not fit beside
    /// <see cref="ChangeMinWidth"/> (a token, <c>Size.EnvironmentTable.Change.Floor</c>: its icon and id).
    /// </summary>
    public double ChangeFloorWidth
    {
        get => GetValue(ChangeFloorWidthProperty);
        set => SetValue(ChangeFloorWidthProperty, value);
    }

    /// <summary>An environment column's narrowest (a token, <c>Size.ReleaseCell</c>).</summary>
    public double CellWidth
    {
        get => GetValue(CellWidthProperty);
        set => SetValue(CellWidthProperty, value);
    }

    /// <summary>Each environment column's width, for the second pass and the arrange.</summary>
    internal IReadOnlyList<double> ColumnWidths { get; private set; } = [];

    /// <summary>The change column's widest (a token, <c>Size.EnvironmentTable.Change.Max</c>).</summary>
    public double ChangeMaxWidth
    {
        get => GetValue(ChangeMaxWidthProperty);
        set => SetValue(ChangeMaxWidthProperty, value);
    }

    /// <summary>The space between the change column and the first cell.</summary>
    public double Gap
    {
        get => GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    /// <summary>True during the first pass: rows report their natural widths and lay nothing out.</summary>
    internal bool IsMeasuringNatural { get; private set; }

    /// <summary>The change column's width, for the second pass and the arrange.</summary>
    internal double ChangeWidth { get; private set; }

    /// <summary>The change column's width when nothing gives way: its widest change, up to <see cref="ChangeMaxWidth"/>.</summary>
    internal double ChangeNaturalWidth => Math.Min(_changeNatural, ChangeMaxWidth);

    /// <summary>Where the cells start: the change column and the gap.</summary>
    internal double CellsStart => ChangeWidth + (_cellsNatural > 0 ? Gap : 0);

    internal void Report(double change, double cells)
    {
        _changeNatural = Math.Max(_changeNatural, change);
        _cellsNatural = Math.Max(_cellsNatural, cells);
    }

    /// <summary>One column's content (a header or a cell) and the width it needs.</summary>
    internal void ReportColumn(int index, double width)
    {
        while (_columnsNatural.Count <= index)
        {
            _columnsNatural.Add(0);
        }

        _columnsNatural[index] = Math.Max(_columnsNatural[index], width);
    }

    /// <summary>
    /// The columns' widths in <paramref name="room"/>: each its natural width (at least <paramref name="minimum"/>);
    /// when they do not fit, the widest narrow first, all to one level, none below <paramref name="minimum"/>.
    /// </summary>
    internal static double[] Fit(IReadOnlyList<double> natural, double minimum, double room)
    {
        var widths = natural.Select(w => Math.Max(minimum, w)).ToArray();
        if (widths.Sum() <= room)
        {
            return widths;
        }

        // The level L with sum(min(width, L)) = room, found over the widths in descending order.
        var sorted = widths.OrderByDescending(w => w).ToArray();
        var level = minimum;
        var rest = widths.Sum();
        for (var i = 0; i < sorted.Length; i++)
        {
            rest -= sorted[i];
            var candidate = (room - rest) / (i + 1);
            var next = i + 1 < sorted.Length ? sorted[i + 1] : 0;
            if (candidate >= next)
            {
                level = Math.Max(minimum, candidate);
                break;
            }
        }

        return [.. widths.Select(w => Math.Min(w, level))];
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not { } child)
        {
            return default;
        }

        _changeNatural = 0;
        _cellsNatural = 0;
        _columnsNatural.Clear();
        IsMeasuringNatural = true;
        try
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        }
        finally
        {
            IsMeasuringNatural = false;
        }

        var columns = _columnsNatural.Select(w => Math.Max(CellWidth, w)).ToList();
        _cellsNatural = Math.Max(_cellsNatural, columns.Sum());
        var gap = _cellsNatural > 0 ? Gap : 0;
        var change = Math.Min(_changeNatural, ChangeMaxWidth);
        if (double.IsInfinity(availableSize.Width))
        {
            ChangeWidth = change;
            ColumnWidths = columns;
        }
        else
        {
            // The change column gives way first, down to its minimum; then the environment columns narrow, down to theirs;
            // then the change column again, down to its floor (its icon and id).
            var room = Math.Max(0, availableSize.Width - _cellsNatural - gap);
            ChangeWidth = Math.Min(change, Math.Max(room, Math.Min(change, ChangeMinWidth)));
            var cellsMin = columns.Count * CellWidth;
            if (availableSize.Width - ChangeWidth - gap < cellsMin)
            {
                ChangeWidth = Math.Min(ChangeWidth, Math.Max(availableSize.Width - gap - cellsMin, Math.Min(change, ChangeFloorWidth)));
            }

            // At the floor, and still too narrow (five environments in the side pane at its minimum): the columns share
            // what is left, each badge trimmed, rather than the last ones being cut off.
            var cellsRoom = Math.Max(0, availableSize.Width - ChangeWidth - gap);
            var cellMinimum = columns.Count > 0 ? Math.Min(CellWidth, cellsRoom / columns.Count) : CellWidth;
            ColumnWidths = Fit(columns, cellMinimum, cellsRoom);
        }

        var cells = ColumnWidths.Count > 0 ? ColumnWidths.Sum() : _cellsNatural;
        var width = ChangeWidth + gap + cells;
        child.Measure(new Size(width, availableSize.Height));
        return new Size(width, child.DesiredSize.Height);
    }
}

/// <summary>
/// One row of an <see cref="EnvironmentTable"/>: its first child is the change (or the section's title, on the header
/// row), its second the cells (or the environments' column headers), placed at the table's column.
/// </summary>
public sealed class EnvironmentTableRow : Panel
{
    private EnvironmentTable? Table => this.FindAncestorOfType<EnvironmentTable>();

    protected override Size MeasureOverride(Size availableSize)
    {
        var change = Children.Count > 0 ? Children[0] : null;
        var cells = Children.Count > 1 ? Children[1] : null;
        var table = Table;
        var natural = table is null || table.IsMeasuringNatural || double.IsInfinity(availableSize.Width);

        // The cells at the table's column widths (EnvironmentColumnsPanel reads them). A finite width in the second
        // pass and an infinite one in the first, so each pass measures them again rather than reusing the other's.
        cells?.Measure(new Size(natural ? double.PositiveInfinity : table!.ColumnWidths.Sum(), availableSize.Height));
        var cellsWidth = cells?.DesiredSize.Width ?? 0;
        if (natural)
        {
            change?.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            var changeWidth = NaturalWidth(change);
            table?.Report(changeWidth, cellsWidth);
            return new Size(changeWidth + cellsWidth, RowHeight(change, cells));
        }

        change?.Measure(new Size(table!.ChangeWidth, availableSize.Height));
        return new Size(availableSize.Width, RowHeight(change, cells));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var table = Table;
        var change = Children.Count > 0 ? Children[0] : null;
        var cells = Children.Count > 1 ? Children[1] : null;
        var changeWidth = table?.ChangeWidth ?? Math.Max(0, finalSize.Width - (cells?.DesiredSize.Width ?? 0));
        var cellsStart = table?.CellsStart ?? changeWidth;
        change?.Arrange(new Rect(0, 0, Math.Min(changeWidth, finalSize.Width), finalSize.Height));
        cells?.Arrange(new Rect(cellsStart, 0, cells.DesiredSize.Width, finalSize.Height));
        return finalSize;
    }

    private static double RowHeight(Control? change, Control? cells) =>
        Math.Max(change?.DesiredSize.Height ?? 0, cells?.DesiredSize.Height ?? 0);

    // A title-first row measured without a limit reports its parts without the spacing between them (it is laid out to
    // a finite width everywhere else), so its natural width here adds that spacing as RowFit counts it.
    private static double NaturalWidth(Control? change)
    {
        if (change is TitleFirstRowPanel row)
        {
            // The short status is a fallback for a narrow column, not part of its natural width: the full one is.
            var parts = row.Children.Where(c => c.IsVisible && c.DesiredSize.Width > 0 && TitleFirstRowPanel.GetRole(c) != RowRole.CompactBadges).ToList();
            return parts.Sum(c => c.DesiredSize.Width) + (row.Spacing * Math.Max(0, parts.Count - 1));
        }

        return change?.DesiredSize.Width ?? 0;
    }
}

/// <summary>
/// The environment columns of one <see cref="EnvironmentTableRow"/> (the header's column headers, or a change's cells):
/// the items panel of its cells, laying each at its column's width from the <see cref="EnvironmentTable"/>, so every
/// cell sits under its header and each column is as wide as its widest content needs.
/// </summary>
public sealed class EnvironmentColumnsPanel : Panel
{
    private EnvironmentTable? Table => this.FindAncestorOfType<EnvironmentTable>();

    protected override Size MeasureOverride(Size availableSize)
    {
        var table = Table;
        if (table is null || table.IsMeasuringNatural)
        {
            var natural = 0.0;
            var height = 0.0;
            for (var i = 0; i < Children.Count; i++)
            {
                var child = Children[i];
                child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
                var width = Math.Max(table?.CellWidth ?? 0, child.DesiredSize.Width);
                table?.ReportColumn(i, child.DesiredSize.Width);
                natural += width;
                height = Math.Max(height, child.DesiredSize.Height);
            }

            return new Size(natural, height);
        }

        var total = 0.0;
        var tallest = 0.0;
        for (var i = 0; i < Children.Count; i++)
        {
            var width = ColumnWidth(table, i);
            Children[i].Measure(new Size(width, availableSize.Height));
            total += width;
            tallest = Math.Max(tallest, Children[i].DesiredSize.Height);
        }

        return new Size(total, tallest);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var table = Table;
        var x = 0.0;
        for (var i = 0; i < Children.Count; i++)
        {
            var width = table is null ? Children[i].DesiredSize.Width : ColumnWidth(table, i);
            Children[i].Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width;
        }

        return finalSize;
    }

    private static double ColumnWidth(EnvironmentTable table, int index) =>
        index < table.ColumnWidths.Count ? table.ColumnWidths[index] : table.CellWidth;
}
