using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The boxes of <see cref="RunStagePicture"/> in their columns, one child per stage in the run's order; the lines between
/// them are <see cref="StageLinesView"/>'s, behind.
/// </summary>
public sealed class StageBoxesPanel : Panel
{
    private RunStagePicture? _picture;
    private double _boxWidth;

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

        OnRedrawn(this, EventArgs.Empty);
    }

    private void OnRedrawn(object? sender, EventArgs e)
    {
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_picture?.Boxes is not { } boxes || Children.Count != boxes.Boxes.Count || !double.IsFinite(availableSize.Width))
        {
            foreach (var child in Children)
            {
                child.Measure(default);
            }

            return default;
        }

        var sizes = _picture.Sizes;
        _boxWidth = sizes.WidthFor(boxes.Columns, availableSize.Width);
        foreach (var child in Children)
        {
            child.Measure(new Size(_boxWidth, sizes.Height));
        }

        return new Size(
            (boxes.Columns * _boxWidth) + ((boxes.Columns - 1) * sizes.Gap),
            (boxes.Rows * sizes.Height) + ((boxes.Rows - 1) * sizes.RowGap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_picture?.Boxes is { } boxes && Children.Count == boxes.Boxes.Count)
        {
            for (var i = 0; i < Children.Count; i++)
            {
                var box = boxes.Boxes[i];
                Children[i].Arrange(new Rect(Left(box.Column), Top(box.Row), _boxWidth, _picture.Sizes.Height));
            }
        }

        return finalSize;
    }

    private double Left(int column) => column * (_boxWidth + _picture!.Sizes.Gap);

    private double Top(double row) => row * (_picture!.Sizes.Height + _picture.Sizes.RowGap);


}
