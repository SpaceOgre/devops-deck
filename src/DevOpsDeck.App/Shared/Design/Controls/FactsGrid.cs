using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// One fact of a pane: a small muted label over its value, which wraps. The value is <see cref="Text"/> after
/// <see cref="Leading"/> (an avatar, a status), or the content (a link); <see cref="Note"/> is a muted line under it. A fact
/// without a value is not there: never an empty label, never 0 for what is not known.
/// </summary>
[PseudoClasses(":text")]
public class Fact : ContentControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<Fact, string?>(nameof(Label));

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<Fact, string?>(nameof(Text));

    public static readonly StyledProperty<string?> NoteProperty =
        AvaloniaProperty.Register<Fact, string?>(nameof(Note));

    public static readonly StyledProperty<object?> LeadingProperty =
        AvaloniaProperty.Register<Fact, object?>(nameof(Leading));

    static Fact()
    {
        FocusableProperty.OverrideDefaultValue<Fact>(false);
    }

    public Fact() => IsVisible = false;

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>The value; with a content, what a screen reader says for it.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? Note
    {
        get => GetValue(NoteProperty);
        set => SetValue(NoteProperty, value);
    }

    public object? Leading
    {
        get => GetValue(LeadingProperty);
        set => SetValue(LeadingProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FactAutomationPeer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == ContentProperty)
        {
            IsVisible = Content is not null || !string.IsNullOrEmpty(Text);
            PseudoClasses.Set(":text", Content is null);
        }
    }
}

/// <summary>A fact as one text: its label, value and note.</summary>
internal sealed class FactAutomationPeer(Fact owner) : ContentControlAutomationPeer(owner)
{
    protected override string? GetNameCore() =>
        string.Join(", ", new[] { string.IsNullOrEmpty(owner.Text) ? owner.Label : $"{owner.Label}: {owner.Text}", owner.Note }.Where(t => !string.IsNullOrEmpty(t)));

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;
}

/// <summary>
/// A pane's <see cref="Fact"/>s in columns of one width: as many as fit at <see cref="MinColumnWidth"/>, at most
/// <see cref="MaxColumns"/> and never fewer than two. A fact that is not there leaves no hole. While more facts are being
/// read (<see cref="IsFilling"/>) it keeps room for one more row, and until its <see cref="Subject"/> changes it does not get
/// lower, so what is under it does not jump up.
/// </summary>
public class FactsGrid : Panel
{
    /// <summary>The most facts beside each other.</summary>
    public const int MaxColumns = 4;

    private const int MinColumns = 2;

    public static readonly StyledProperty<double> MinColumnWidthProperty =
        AvaloniaProperty.Register<FactsGrid, double>(nameof(MinColumnWidth));

    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<FactsGrid, double>(nameof(ColumnSpacing));

    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<FactsGrid, double>(nameof(RowSpacing));

    public static readonly StyledProperty<bool> IsFillingProperty =
        AvaloniaProperty.Register<FactsGrid, bool>(nameof(IsFilling));

    public static readonly StyledProperty<object?> SubjectProperty =
        AvaloniaProperty.Register<FactsGrid, object?>(nameof(Subject));

    private (double Width, double Height) _kept;

    static FactsGrid()
    {
        AffectsMeasure<FactsGrid>(MinColumnWidthProperty, ColumnSpacingProperty, RowSpacingProperty, IsFillingProperty, SubjectProperty);
        SubjectProperty.Changed.AddClassHandler<FactsGrid>((grid, _) => grid._kept = default);
    }

    /// <summary>More facts are being read.</summary>
    public bool IsFilling
    {
        get => GetValue(IsFillingProperty);
        set => SetValue(IsFillingProperty, value);
    }

    /// <summary>What the facts are about (the item's id); null: the grid is as high as its facts.</summary>
    public object? Subject
    {
        get => GetValue(SubjectProperty);
        set => SetValue(SubjectProperty, value);
    }

    public double MinColumnWidth
    {
        get => GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    public double ColumnSpacing
    {
        get => GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    /// <summary>The columns at a width; the widths where it changes are in the tests' <c>LayoutWidths</c>.</summary>
    public static int ColumnsFor(double width, double minColumn, double spacing) =>
        double.IsInfinity(width) ? MaxColumns : (int)Math.Clamp(Math.Floor((width + spacing) / (minColumn + spacing)), MinColumns, MaxColumns);

    protected override Size MeasureOverride(Size availableSize)
    {
        var columns = ColumnsFor(availableSize.Width, MinColumnWidth, ColumnSpacing);
        var column = double.IsInfinity(availableSize.Width) ? MinColumnWidth : ColumnWidth(availableSize.Width, columns);
        foreach (var child in Children)
        {
            child.Measure(new Size(column, double.PositiveInfinity));
        }

        var rows = Rows(columns).ToList();
        var height = rows.Sum(HeightOf) + (Math.Max(0, rows.Count - 1) * RowSpacing);
        if (IsFilling && rows.Count > 0)
        {
            // As high as the plainest fact: one with a note is higher than what comes.
            height += RowSpacing + rows.Min(r => r.Min(c => c.DesiredSize.Height));
        }

        if (Subject is not null)
        {
            // Another width lays the facts out anew: what was kept says nothing there.
            height = _kept.Width == availableSize.Width ? Math.Max(height, _kept.Height) : height;
            _kept = (availableSize.Width, height);
        }

        return new Size(rows.Count == 0 ? 0 : (columns * column) + ((columns - 1) * ColumnSpacing), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = ColumnsFor(finalSize.Width, MinColumnWidth, ColumnSpacing);
        var column = ColumnWidth(finalSize.Width, columns);
        var y = 0.0;
        foreach (var row in Rows(columns))
        {
            for (var i = 0; i < row.Length; i++)
            {
                row[i].Arrange(new Rect(i * (column + ColumnSpacing), y, column, HeightOf(row)));
            }

            y += HeightOf(row) + RowSpacing;
        }

        return finalSize;
    }

    private IEnumerable<Control[]> Rows(int columns) => Children.Where(c => c.IsVisible).Chunk(columns);

    // Whole pixels: each column is placed on one, so a part of a pixel would push the last one out.
    private double ColumnWidth(double width, int columns) => Math.Max(0, Math.Floor((width - ((columns - 1) * ColumnSpacing)) / columns));

    private static double HeightOf(Control[] row) => row.Max(c => c.DesiredSize.Height);
}
