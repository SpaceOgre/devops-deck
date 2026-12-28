using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// One line that is drawn smaller where it does not fit, down to a part of its size, before it is cut. Its height stays
/// that of the line in full, so nothing under it moves.
/// </summary>
/// <param name="smallest">That part, 1 for not at all.</param>
/// <param name="needed">The width it is made smaller for, when not all of it has to be there; asked once it is measured.</param>
internal sealed class FitTitle(double smallest, Func<double>? needed = null) : Decorator
{
    private double _scale = 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not { } child)
        {
            return default;
        }

        child.Measure(Size.Infinity);
        var whole = child.DesiredSize;
        var width = needed?.Invoke() ?? whole.Width;
        _scale = width > availableSize.Width ? Math.Max(smallest, availableSize.Width / width) : 1;
        child.Measure(new Size(availableSize.Width / _scale, double.PositiveInfinity));
        return new Size(Math.Min(availableSize.Width, child.DesiredSize.Width * _scale), whole.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is { } child)
        {
            child.RenderTransformOrigin = new RelativePoint(0, 0.5, RelativeUnit.Relative);
            child.RenderTransform = _scale < 1 ? new ScaleTransform(_scale, _scale) : null;
            child.Arrange(new Rect(0, 0, finalSize.Width / _scale, finalSize.Height));
        }

        return finalSize;
    }
}
