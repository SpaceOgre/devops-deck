using System.Globalization;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// WCAG 2.x contrast: relative luminance of sRGB colours and the ratio between two of them (1 to 21).
/// Body and status text must reach <see cref="MinimumText"/> on their backgrounds.
/// </summary>
public static class Contrast
{
    /// <summary>WCAG AA for normal-size text.</summary>
    public const double MinimumText = 4.5;

    /// <summary>WCAG AA for user-interface components and graphics, such as the focus ring.</summary>
    public const double MinimumNonText = 3.0;

    /// <summary>The tokens that hold the surfaces text stands on.</summary>
    public static IReadOnlyList<string> TextSurfaces { get; } =
        ["Surface.App", "Surface.Panel", "Surface.Raised", "Surface.Hover", "Surface.Selected", "Surface.Selected.Inactive"];

    public static double Ratio(string foregroundHex, string backgroundHex) =>
        Ratio(ParseHex(foregroundHex), ParseHex(backgroundHex));

    public static double Ratio((byte R, byte G, byte B) foreground, (byte R, byte G, byte B) background)
    {
        var a = RelativeLuminance(foreground);
        var b = RelativeLuminance(background);
        var (lighter, darker) = a >= b ? (a, b) : (b, a);
        return (lighter + 0.05) / (darker + 0.05);
    }

    public static double RelativeLuminance((byte R, byte G, byte B) color) =>
        (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));

    /// <summary>
    /// Reads <c>#RRGGBB</c>, or <c>#AARRGGBB</c> when fully opaque. A translucent colour has no contrast of its
    /// own (it depends on what is under it), so it is rejected.
    /// </summary>
    public static (byte R, byte G, byte B) ParseHex(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        var digits = hex.StartsWith('#') ? hex[1..] : hex;
        if (digits.Length == 8)
        {
            if (!digits.StartsWith("FF", StringComparison.OrdinalIgnoreCase))
            {
                throw new FormatException($"'{hex}' is translucent; contrast needs an opaque colour.");
            }

            digits = digits[2..];
        }

        if (digits.Length != 6 || !uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            throw new FormatException($"'{hex}' is not a #RRGGBB colour.");
        }

        return ((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private static double Linear(byte channel)
    {
        var c = channel / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}
