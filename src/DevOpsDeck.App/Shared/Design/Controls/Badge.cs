using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A short label on a subtle background: neutral, a status or an environment, or outlined for a draft
/// (<see cref="BadgeTone"/>).
/// </summary>
public class Badge : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<Badge, string?>(nameof(Text));

    public static readonly StyledProperty<BadgeTone> ToneProperty =
        AvaloniaProperty.Register<Badge, BadgeTone>(nameof(Tone));

    public static readonly StyledProperty<TextTrimming> TextTrimmingProperty =
        TextBlock.TextTrimmingProperty.AddOwner<Badge>();

    public Badge() => ToneClasses.Apply(PseudoClasses, Tone);

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public BadgeTone Tone
    {
        get => GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    /// <summary>
    /// How the text trims when the badge is given less than it needs (none by default: a badge is laid out whole). A
    /// badge that may be narrowed sets <c>CharacterEllipsis</c> and names its full text in a tooltip.
    /// </summary>
    public TextTrimming TextTrimming
    {
        get => GetValue(TextTrimmingProperty);
        set => SetValue(TextTrimmingProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ToneProperty)
        {
            ToneClasses.Apply(PseudoClasses, Tone);
        }
    }
}
