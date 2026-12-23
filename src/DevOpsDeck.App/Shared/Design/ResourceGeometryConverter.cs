using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// Turns an icon's resource key (<c>Icon.Settings</c>) into its geometry, so view models can name an icon
/// without holding an Avalonia type.
/// </summary>
public sealed class ResourceGeometryConverter : IValueConverter
{
    public static ResourceGeometryConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string key && Application.Current is { } app && app.TryGetResource(key, null, out var resource)
            ? resource as Geometry
            : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
