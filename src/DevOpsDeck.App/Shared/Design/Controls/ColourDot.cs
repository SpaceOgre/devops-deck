using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// An 8 px dot in a colour that comes from data (<see cref="Colour"/>, a work item state's colour from Azure DevOps),
/// with a thin neutral ring so a white dot on the light theme or a dark one on the dark theme still reads. Without a
/// colour it shows <see cref="Status"/>'s token colour instead.
/// </summary>
public class ColourDot : TemplatedControl
{
    public static readonly StyledProperty<IBrush?> ColourProperty =
        AvaloniaProperty.Register<ColourDot, IBrush?>(nameof(Colour));

    public static readonly StyledProperty<StatusKind> StatusProperty =
        AvaloniaProperty.Register<ColourDot, StatusKind>(nameof(Status));

    /// <summary>The dot's colour; null shows <see cref="Status"/>'s colour.</summary>
    public IBrush? Colour
    {
        get => GetValue(ColourProperty);
        set => SetValue(ColourProperty, value);
    }

    /// <summary>The fallback when there is no <see cref="Colour"/>.</summary>
    public StatusKind Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }
}
