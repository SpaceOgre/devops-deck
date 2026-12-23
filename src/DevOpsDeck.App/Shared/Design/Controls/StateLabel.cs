using Avalonia;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A state as Azure DevOps shows it: a <see cref="ColourDot"/> in the state's own colour, then its name in neutral
/// text (so the text's contrast never depends on the data's colour).
/// </summary>
public class StateLabel : ColourDot
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<StateLabel, string?>(nameof(Text));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }
}
