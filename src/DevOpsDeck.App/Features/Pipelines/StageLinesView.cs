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
        double Left(int column) => column * (boxWidth + sizes.Gap);
        double Middle(double row) => (row * (sizes.Height + sizes.RowGap)) + (sizes.Height / 2);

        var chosen = Enumerable.Range(0, _picture.Items.Count).Where(i => _picture.Items[i].IsChosen).Select(i => (int?)i).FirstOrDefault();
        var plain = new Pen(Brush("Border.Strong"), 1.5);
        var lit = new Pen(Brush("Accent"), 2);

        // Where lines of a gap go down or up: one place for each set of stages they come from, so they are not mixed up.
        var sources = boxes.Lines
            .GroupBy(l => (Column: boxes.Boxes[l.To].Column - 1, l.To))
            .ToDictionary(g => g.Key.To, g => string.Join(',', g.Select(l => l.From).Order()));
        var lanes = boxes.Lines
            .GroupBy(l => boxes.Boxes[l.To].Column - 1)
            .ToDictionary(g => g.Key, g => g.Select(l => sources[l.To]).Distinct().Order(StringComparer.Ordinal).ToList());

        // The lit lines last, over the others.
        foreach (var line in boxes.Lines.OrderBy(l => l.To == chosen))
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                var from = boxes.Boxes[line.From];
                var to = boxes.Boxes[line.To];
                var row = from.Row;
                path.BeginFigure(new Point(Left(from.Column) + boxWidth, Middle(row)), isFilled: false);
                for (var column = from.Column; column < to.Column; column++)
                {
                    var last = column == to.Column - 1;
                    var next = last ? to.Row : line.Between[column - from.Column];
                    var set = lanes[to.Column - 1];
                    var key = sources[line.To];
                    var share = last ? (set.IndexOf(key) + 1.0) / (set.Count + 1) : 0.5;
                    var turn = Left(column) + boxWidth + (sizes.Gap * share);
                    Step(path, turn, Middle(row), Middle(next), Left(column + 1));
                    if (!last)
                    {
                        path.LineTo(new Point(Left(column + 1) + boxWidth, Middle(next)));
                    }

                    row = next;
                }

                path.EndFigure(isClosed: false);
            }

            context.DrawGeometry(null, line.To == chosen ? lit : plain, geometry);
        }
    }

    // Across to the turn, up or down with rounded corners, and on to the next column.
    private static void Step(StreamGeometryContext path, double turn, double from, double to, double end)
    {
        if (Math.Abs(to - from) < 0.5)
        {
            path.LineTo(new Point(end, to));
            return;
        }

        var radius = Math.Min(Corner, Math.Abs(to - from) / 2);
        var sign = to > from ? 1 : -1;
        path.LineTo(new Point(turn - radius, from));
        path.QuadraticBezierTo(new Point(turn, from), new Point(turn, from + (sign * radius)));
        path.LineTo(new Point(turn, to - (sign * radius)));
        path.QuadraticBezierTo(new Point(turn, to), new Point(turn + radius, to));
        path.LineTo(new Point(end, to));
    }

    private IBrush? Brush(string key) => this.TryFindResource(key, ActualThemeVariant, out var value) ? value as IBrush : null;
}
