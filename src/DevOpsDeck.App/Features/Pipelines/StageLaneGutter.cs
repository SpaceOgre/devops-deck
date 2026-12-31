using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The lines at the left of one stage in the narrow form, as high as everything under the stage, with its mark (the one
/// child, its status) where its own line meets them.
/// </summary>
public sealed class StageLaneGutter : Decorator
{
    private const double Corner = 8;

    public static readonly StyledProperty<StageLaneRow?> RowProperty =
        AvaloniaProperty.Register<StageLaneGutter, StageLaneRow?>(nameof(Row));

    public static readonly StyledProperty<int> LanesProperty =
        AvaloniaProperty.Register<StageLaneGutter, int>(nameof(Lanes));

    public static readonly StyledProperty<double> LaneWidthProperty =
        AvaloniaProperty.Register<StageLaneGutter, double>(nameof(LaneWidth), 16);

    /// <summary>The height of the stage's own line, whose middle the mark stands at.</summary>
    public static readonly StyledProperty<double> HeadHeightProperty =
        AvaloniaProperty.Register<StageLaneGutter, double>(nameof(HeadHeight), 32);

    static StageLaneGutter()
    {
        AffectsMeasure<StageLaneGutter>(RowProperty, LanesProperty, LaneWidthProperty, HeadHeightProperty);
        AffectsRender<StageLaneGutter>(RowProperty, LanesProperty, LaneWidthProperty, HeadHeightProperty);
    }

    public StageLaneGutter() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public StageLaneRow? Row
    {
        get => GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    public int Lanes
    {
        get => GetValue(LanesProperty);
        set => SetValue(LanesProperty, value);
    }

    public double LaneWidth
    {
        get => GetValue(LaneWidthProperty);
        set => SetValue(LaneWidthProperty, value);
    }

    public double HeadHeight
    {
        get => GetValue(HeadHeightProperty);
        set => SetValue(HeadHeightProperty, value);
    }

    private double At(int lane) => (lane * LaneWidth) + (LaneWidth / 2);

    protected override Size MeasureOverride(Size availableSize)
    {
        Child?.Measure(Size.Infinity);
        return new Size(Lanes * LaneWidth, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is { } child)
        {
            var size = child.DesiredSize;
            child.Arrange(new Rect(At(Row?.Lane ?? 0) - (size.Width / 2), (HeadHeight / 2) - (size.Height / 2), size.Width, size.Height));
        }

        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Row is not { } row || !this.TryFindResource("Border.Strong", ActualThemeVariant, out var value) || value is not IBrush brush)
        {
            return;
        }

        var pen = new Pen(brush, 2);
        var (x, y, height) = (At(row.Lane), HeadHeight / 2, Bounds.Height);
        foreach (var lane in row.Through)
        {
            context.DrawLine(pen, new Point(At(lane), 0), new Point(At(lane), height));
        }

        foreach (var lane in row.In)
        {
            Draw(context, pen, new Point(At(lane), 0), new Point(x, y));
        }

        foreach (var lane in row.Out)
        {
            Draw(context, pen, new Point(At(lane), height), new Point(x, y));
        }
    }

    // From the far end of a lane along it, then round a corner into the mark.
    private static void Draw(DrawingContext context, Pen pen, Point far, Point mark)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(far, isFilled: false);
            if (Math.Abs(far.X - mark.X) < 0.5)
            {
                path.LineTo(mark);
            }
            else
            {
                var radius = Math.Min(Corner, Math.Abs(far.X - mark.X));
                var down = far.Y < mark.Y ? -1 : 1;
                var across = mark.X > far.X ? 1 : -1;
                path.LineTo(new Point(far.X, mark.Y + (down * radius)));
                path.QuadraticBezierTo(new Point(far.X, mark.Y), new Point(far.X + (across * radius), mark.Y));
                path.LineTo(mark);
            }

            path.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, pen, geometry);
    }
}
