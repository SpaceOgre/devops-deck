using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// Turns a <see cref="HexColour"/> from a view model into a brush; null (no colour) stays null, so
/// <see cref="Controls.ColourDot"/> falls back to its status token.
/// </summary>
public sealed class HexColourBrushConverter : IValueConverter
{
    public static HexColourBrushConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is HexColour c ? new ImmutableSolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B)) : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
