using Avalonia;
using Avalonia.Controls.Primitives;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// Why something failed, above the list it concerns: a failed status dot and the message, wrapped. Hidden while
/// <see cref="Text"/> is null (bind it to a page's <c>Error</c>).
/// </summary>
public class ErrorBanner : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<ErrorBanner, string?>(nameof(Text));

    public ErrorBanner() => IsVisible = false;

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty)
        {
            IsVisible = Text is not null;
        }
    }
}
