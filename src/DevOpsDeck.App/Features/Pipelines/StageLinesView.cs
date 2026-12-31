using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The lines between the boxes of <see cref="RunStagePicture"/>, drawn behind them at the places
/// <see cref="StageBoxesPanel"/> puts them. A line over several columns passes between the boxes there.
/// </summary>
public sealed class StageLinesView : Control
{
    private const double Corner = 8;

    private RunStagePicture? _picture;

    public StageLinesView() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Follow(DataContext as RunStagePicture);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as RunStagePicture);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void Follow(RunStagePicture? picture)
    {
        if (ReferenceEquals(picture, _picture))
        {
            return;
        }

        if (_picture is not null)
        {
            _picture.Redrawn -= OnRedrawn;
        }

        _picture = picture;
        if (picture is not null)
        {
            picture.Redrawn += OnRedrawn;
        }

        InvalidateVisual();
    }

    private void OnRedrawn(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_picture is not { Boxes: { } boxes } || _picture.Items.Count != boxes.Boxes.Count || Bounds.Width <= 0)
        {
            return;
        }

        var sizes = _picture.Sizes;
        var boxWidth = sizes.WidthFor(boxes.Columns, Bounds.Width);
        Point At(StagePoint point) => new(
            (point.Column * (boxWidth + sizes.Gap)) + boxWidth + (point.Gap * sizes.Gap),
            (point.Row * (sizes.Height + sizes.RowGap)) + (sizes.Height / 2));

        var chosen = Enumerable.Range(0, _picture.Items.Count).Where(i => _picture.Items[i].IsChosen).Select(i => (int?)i).FirstOrDefault();
        var plain = new Pen(Brush("Border.Strong"), 1.5);
        var lit = new Pen(Brush("Accent"), 2);

        // The lit lines last, over the others.
        foreach (var line in boxes.Lines.OrderBy(l => l.To == chosen))
        {
            Draw(context, line.To == chosen ? lit : plain, [.. line.Corners.Select(At)]);
        }
    }

    // Through the corners, each one rounded as far as the stretches at it allow.
    private static void Draw(DrawingContext context, Pen pen, IReadOnlyList<Point> points)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(points[0], isFilled: false);
            for (var i = 1; i + 1 < points.Count; i++)
            {
                var (before, corner, after) = (points[i - 1], points[i], points[i + 1]);
                var (into, away) = (Length(corner - before), Length(after - corner));
                var turns = Math.Abs(before.X - corner.X) < 0.5 != Math.Abs(corner.X - after.X) < 0.5;
                if (!turns || into < 0.5 || away < 0.5)
                {
                    path.LineTo(corner);
                    continue;
                }

                var radius = Math.Min(Corner, Math.Min(into, away) / 2);
                path.LineTo(corner + ((before - corner) * (radius / into)));
                path.QuadraticBezierTo(corner, corner + ((after - corner) * (radius / away)));
            }

            path.LineTo(points[^1]);
            path.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, pen, geometry);
    }

    private static double Length(Point point) => Math.Sqrt((point.X * point.X) + (point.Y * point.Y));

    private IBrush? Brush(string key) => this.TryFindResource(key, ActualThemeVariant, out var value) ? value as IBrush : null;
}
