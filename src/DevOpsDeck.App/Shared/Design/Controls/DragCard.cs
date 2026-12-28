using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The card that follows the pointer while a row is dragged (<see cref="RowDrag"/>): the row's icon and title, trimmed, or
/// the words for several rows ("3 stories"), without an icon. It takes no pointer input.
/// </summary>
public class DragCard : TemplatedControl
{
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<DragCard, Geometry?>(nameof(Data));

    public static readonly StyledProperty<HexColour?> ColourProperty = AvaloniaProperty.Register<DragCard, HexColour?>(nameof(Colour));

    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<DragCard, string?>(nameof(Text));

    /// <summary>The icon, or null for none.</summary>
    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <summary>The icon's colour from data.</summary>
    public HexColour? Colour
    {
        get => GetValue(ColourProperty);
        set => SetValue(ColourProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }
}
