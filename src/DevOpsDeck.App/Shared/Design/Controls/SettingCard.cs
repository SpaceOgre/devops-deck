using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A card of <see cref="SettingRow"/>s with a rule between them, under an optional heading with a "?" that opens Help.
/// Its items may also be another <see cref="ItemsControl"/> (rows from a list) laid out by a <see cref="RuledStackPanel"/>.
/// </summary>
public class SettingCard : ItemsControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<SettingCard, string?>(nameof(Title));

    public static readonly StyledProperty<string?> NoteProperty =
        AvaloniaProperty.Register<SettingCard, string?>(nameof(Note));

    public static readonly StyledProperty<ICommand?> HelpCommandProperty =
        AvaloniaProperty.Register<SettingCard, ICommand?>(nameof(HelpCommand));

    public static readonly StyledProperty<object?> HelpParameterProperty =
        AvaloniaProperty.Register<SettingCard, object?>(nameof(HelpParameter));

    public static readonly StyledProperty<string?> HelpTipProperty =
        AvaloniaProperty.Register<SettingCard, string?>(nameof(HelpTip));

    static SettingCard()
    {
        FocusableProperty.OverrideDefaultValue<SettingCard>(false);
    }

    /// <summary>The heading above the card, or null for none.</summary>
    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>One line under the heading, or null.</summary>
    public string? Note
    {
        get => GetValue(NoteProperty);
        set => SetValue(NoteProperty, value);
    }

    /// <summary>Opens Help about the card; the "?" shows only with it and a heading.</summary>
    public ICommand? HelpCommand
    {
        get => GetValue(HelpCommandProperty);
        set => SetValue(HelpCommandProperty, value);
    }

    public object? HelpParameter
    {
        get => GetValue(HelpParameterProperty);
        set => SetValue(HelpParameterProperty, value);
    }

    /// <summary>The "?"'s tooltip and name.</summary>
    public string? HelpTip
    {
        get => GetValue(HelpTipProperty);
        set => SetValue(HelpTipProperty, value);
    }

    // A row is its own container.
    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey) =>
        NeedsContainer<Control>(item, out recycleKey);
}

/// <summary>A vertical stack that draws a rule between its children; one that takes no room (hidden, empty) gets none.</summary>
public class RuledStackPanel : Panel
{
    private const double Rule = 1;

    public static readonly StyledProperty<IBrush?> RuleBrushProperty =
        AvaloniaProperty.Register<RuledStackPanel, IBrush?>(nameof(RuleBrush));

    // A Panel's own Render is sealed: the rules are drawn by a layer over the children, which is not one of them.
    private readonly RuleLayer _layer;

    static RuledStackPanel()
    {
        RuleBrushProperty.Changed.AddClassHandler<RuledStackPanel>((panel, _) => panel._layer.InvalidateVisual());
    }

    public RuledStackPanel()
    {
        _layer = new RuleLayer(this) { IsHitTestVisible = false };
        VisualChildren.Add(_layer);
    }

    public IBrush? RuleBrush
    {
        get => GetValue(RuleBrushProperty);
        set => SetValue(RuleBrushProperty, value);
    }

    /// <summary>Where the rules are, from the top (tests).</summary>
    public IReadOnlyList<double> Rules { get; private set; } = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        _layer.Measure(default);
        var (width, height) = (0d, 0d);
        foreach (var child in Children)
        {
            child.Measure(availableSize.WithHeight(double.PositiveInfinity));
            var size = child.DesiredSize;
            if (size.Height > 0)
            {
                height += size.Height + (height > 0 ? Rule : 0);
                width = Math.Max(width, size.Width);
            }
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var rules = new List<double>();
        var y = 0d;
        foreach (var child in Children)
        {
            var height = child.DesiredSize.Height;
            if (height > 0 && y > 0)
            {
                rules.Add(y);
                y += Rule;
            }

            child.Arrange(new Rect(0, y, finalSize.Width, height));
            y += height;
        }

        if (!rules.SequenceEqual(Rules))
        {
            Rules = rules;
            _layer.InvalidateVisual();
        }

        _layer.Arrange(new Rect(finalSize));
        return finalSize;
    }

    private sealed class RuleLayer(RuledStackPanel owner) : Control
    {
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (owner.RuleBrush is { } brush)
            {
                foreach (var y in owner.Rules)
                {
                    context.FillRectangle(brush, new Rect(0, y, Bounds.Width, Rule));
                }
            }
        }
    }
}
