using Avalonia;
using Avalonia.Controls.Primitives;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The header above a group of rows: a small title, an optional count and optional trailing content (actions).
/// </summary>
public class SectionHeader : TemplatedControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<SectionHeader, string?>(nameof(Title));

    public static readonly StyledProperty<string?> CountProperty =
        AvaloniaProperty.Register<SectionHeader, string?>(nameof(Count));

    public static readonly StyledProperty<object?> TrailingProperty =
        AvaloniaProperty.Register<SectionHeader, object?>(nameof(Trailing));

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Count
    {
        get => GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    public object? Trailing
    {
        get => GetValue(TrailingProperty);
        set => SetValue(TrailingProperty, value);
    }
}
