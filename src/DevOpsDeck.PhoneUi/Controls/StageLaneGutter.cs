using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Features.Pipelines;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// The lines at the left of one row of a run's stages: which stage waits for which. A stage's own row has its status at the
/// node; a row under it (a job, a step) is only passed by the lines that go on.
/// </summary>
internal sealed class StageLaneGutter : Decorator
{
    private const double Corner = 8;

    // A line ends at the ring of the status icon, not inside it.
    private const double Ring = Sizes.Icon / 2;

    /// <summary>A lane holds a row's status icon.</summary>
    internal const double LaneWidth = Sizes.Icon + Sizes.SmallGap;

    // The first lane's middle is where a row's icon stands without lines.
    internal const double Before = Sizes.Edge - (Sizes.SmallGap / 2);

    // The middle of the icon of a row's first line: the row's inset, the icon's own and half of it.
    private const double NodeY = Sizes.IconGap + 2 + (Sizes.Icon / 2);

    internal static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<StageLaneGutter, IBrush?>(nameof(Stroke));

    private readonly StageLaneRow _row;
    private readonly int _lanes;
    private readonly bool _isStage;

    static StageLaneGutter() => AffectsRender<StageLaneGutter>(StrokeProperty);

    /// <param name="row">The stage's place among the lines.</param>
    /// <param name="lanes">How many lanes all rows have.</param>
    /// <param name="mark">The stage's status for its own row; null for a row under it.</param>
    internal StageLaneGutter(StageLaneRow row, int lanes, Control? mark)
    {
        (_row, _lanes, _isStage) = (row, lanes, mark is not null);
        Child = mark;
        VerticalAlignment = VerticalAlignment.Stretch;
    }

    internal IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    private static double At(int lane) => Before + (lane * LaneWidth) + (LaneWidth / 2);

    protected override Size MeasureOverride(Size availableSize)
    {
        Child?.Measure(Size.Infinity);
        return new Size(Before + (_lanes * LaneWidth), 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is { } child)
        {
            var size = child.DesiredSize;
            child.Arrange(new Rect(At(_row.Lane) - (size.Width / 2), NodeY - (size.Height / 2), size.Width, size.Height));
        }

        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Stroke is not { } brush)
        {
            return;
        }

        var pen = new Pen(brush, 2);
        var height = Bounds.Height;
        foreach (var lane in _isStage ? _row.Through : _row.Below)
        {
            context.DrawLine(pen, new Point(At(lane), 0), new Point(At(lane), height));
        }

        if (!_isStage)
        {
            return;
        }

        var node = new Point(At(_row.Lane), NodeY);
        foreach (var lane in _row.In)
        {
            Draw(context, pen, new Point(At(lane), 0), node);
        }

        foreach (var lane in _row.Out)
        {
            Draw(context, pen, new Point(At(lane), height), node);
        }
    }

    // From the far end of a lane along it, then round a corner into the node.
    private static void Draw(DrawingContext context, Pen pen, Point far, Point node)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(far, isFilled: false);
            var down = far.Y < node.Y ? -1 : 1;
            var end = new Point(node.X, node.Y + (down * Ring));
            if (Math.Abs(far.X - node.X) >= 0.5)
            {
                var radius = Math.Min(Corner, Math.Abs(far.X - node.X));
                var across = node.X > far.X ? 1 : -1;
                end = new Point(node.X - (across * Ring), node.Y);
                path.LineTo(new Point(far.X, node.Y + (down * radius)));
                path.QuadraticBezierTo(new Point(far.X, node.Y), new Point(far.X + (across * radius), node.Y));
            }

            path.LineTo(end);
            path.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, pen, geometry);
    }
}
