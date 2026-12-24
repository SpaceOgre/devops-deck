using System.Globalization;
using Avalonia.Data.Converters;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>A tree row's indent: its depth times the token given as the parameter.</summary>
public sealed class IndentConverter : IValueConverter
{
    public static IndentConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int depth && parameter is double step ? Math.Max(0, depth) * step : 0d;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
