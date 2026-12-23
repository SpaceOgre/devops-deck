using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// Tints ranges of a <see cref="TextBox"/>'s text (the mentions chosen in a message), drawn over the box from its text
/// layout: it takes no input and changes nothing in the box. Put it in the same panel as the box.
/// </summary>
public class TextHighlights : Control
{
    public static readonly StyledProperty<TextBox?> TargetProperty =
        AvaloniaProperty.Register<TextHighlights, TextBox?>(nameof(Target));

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<TextHighlights, IBrush?>(nameof(Fill));

    public static readonly DirectProperty<TextHighlights, IReadOnlyList<(int Start, int Length)>> RangesProperty =
        AvaloniaProperty.RegisterDirect<TextHighlights, IReadOnlyList<(int Start, int Length)>>(nameof(Ranges), o => o.Ranges, (o, v) => o.Ranges = v);

    private IReadOnlyList<(int Start, int Length)> _ranges = [];
    private Rect[] _drawn = [];

    static TextHighlights() => AffectsRender<TextHighlights>(FillProperty);

    public TextHighlights()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    /// <summary>The box whose text is tinted.</summary>
    public TextBox? Target
    {
        get => GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>The ranges of the text to tint.</summary>
    public IReadOnlyList<(int Start, int Length)> Ranges
    {
        get => _ranges;
        set
        {
            SetAndRaise(RangesProperty, ref _ranges, value ?? []);
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _drawn = Rects();
        foreach (var rect in _drawn)
        {
            context.DrawRectangle(Fill, null, new RoundedRect(rect, 3));
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == TargetProperty)
        {
            change.GetOldValue<TextBox?>()?.LayoutUpdated -= OnTargetLayout;
            change.GetNewValue<TextBox?>()?.LayoutUpdated += OnTargetLayout;
        }
    }

    // The box scrolls, wraps and grows: draw again when the rectangles moved.
    private void OnTargetLayout(object? sender, EventArgs e)
    {
        if ((_ranges.Count > 0 || _drawn.Length > 0) && !Rects().SequenceEqual(_drawn))
        {
            InvalidateVisual();
        }
    }

    private Rect[] Rects()
    {
        if (_ranges.Count == 0 || Target is not { IsEffectivelyVisible: true } box
            || box.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault() is not { } presenter
            || presenter.TranslatePoint(default, this) is not { } origin)
        {
            return [];
        }

        // Only what the box shows: its text scrolls inside it.
        var view = presenter.FindAncestorOfType<ScrollViewer>() is { } scroll && scroll.TranslatePoint(default, this) is { } corner
            ? new Rect(corner, scroll.Bounds.Size)
            : new Rect(Bounds.Size);
        var length = box.Text?.Length ?? 0;
        return [.. _ranges
            .Where(r => r.Start >= 0 && r.Start + r.Length <= length)
            .SelectMany(r => presenter.TextLayout.HitTestTextRange(r.Start, r.Length))
            .Select(r => r.Translate(origin).Intersect(view))
            .Where(r => r.Width > 0 && r.Height > 0)];
    }
}
