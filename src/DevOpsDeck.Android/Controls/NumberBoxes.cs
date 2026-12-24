using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>Boxes in one row, or two to a row when the words of one would not fit, as with Android's larger text sizes.</summary>
internal sealed class NumberBoxes : Panel
{
    private int _columns = 4;

    /// <summary>One box: a number, and under it what it counts.</summary>
    internal static Border Box(string number, string name, string colour = "Text.Primary")
    {
        var big = Ui.Text(number, TextSize.Heading, colour, bold: true, wrap: false);
        var small = Ui.Small(name);
        big.HorizontalAlignment = small.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border
        {
            Child = Ui.Column(2, big, small),
            Padding = new Thickness(Sizes.SmallGap, Sizes.Gap),
            CornerRadius = new CornerRadius(Sizes.Radius),
            BorderThickness = new Thickness(1),
        }.Token(Border.BorderBrushProperty, "Border.Subtle").Token(Border.BackgroundProperty, "Surface.Raised");
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var widest = 0.0;
        foreach (var child in Children)
        {
            child.Measure(Size.Infinity);
            widest = Math.Max(widest, child.DesiredSize.Width);
        }

        var columns = Columns(availableSize.Width, widest);
        // A window that is not there yet has no width: never a negative one.
        var cell = new Size(Math.Max(0, availableSize.Width - (Sizes.Gap * (columns - 1))) / columns, double.PositiveInfinity);
        var height = 0.0;
        for (var i = 0; i < Children.Count; i += columns)
        {
            var row = 0.0;
            foreach (var child in Children.Skip(i).Take(columns))
            {
                child.Measure(cell);
                row = Math.Max(row, child.DesiredSize.Height);
            }

            height += row + (i > 0 ? Sizes.Gap : 0);
        }

        return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : (widest * Children.Count) + (Sizes.Gap * (Children.Count - 1)), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = Math.Max(0, finalSize.Width - (Sizes.Gap * (_columns - 1))) / _columns;
        var top = 0.0;
        for (var i = 0; i < Children.Count; i += _columns)
        {
            var row = Children.Skip(i).Take(_columns).Max(c => c.DesiredSize.Height);
            var left = 0.0;
            foreach (var child in Children.Skip(i).Take(_columns))
            {
                child.Arrange(new Rect(left, top, width, row));
                left += width + Sizes.Gap;
            }

            top += row + Sizes.Gap;
        }

        return finalSize;
    }

    private int Columns(double room, double widest) =>
        _columns = (widest * Children.Count) + (Sizes.Gap * (Children.Count - 1)) <= room ? Math.Max(Children.Count, 1) : 2;
}
