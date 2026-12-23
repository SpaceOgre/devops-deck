using System.Globalization;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// A colour read from data rather than from a token (a work item state's colour from Azure DevOps): a plain value,
/// so view models carry it without an Avalonia type. <see cref="HexColourBrushConverter"/> turns it into a brush.
/// </summary>
/// <param name="R">Red.</param>
/// <param name="G">Green.</param>
/// <param name="B">Blue.</param>
/// <param name="A">Alpha; 255 is opaque.</param>
public readonly record struct HexColour(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>
    /// Reads <c>RRGGBB</c> or <c>AARRGGBB</c> (as Azure DevOps and .NET write an alpha), with or without a leading
    /// <c>#</c>, surrounding spaces ignored. Anything else, null or empty included, is not a colour.
    /// </summary>
    public static bool TryParse(string? text, out HexColour colour)
    {
        colour = default;
        var span = text.AsSpan().Trim();
        if (span.StartsWith("#"))
        {
            span = span[1..];
        }

        if ((span.Length != 6 && span.Length != 8)
            || !uint.TryParse(span, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        var alpha = span.Length == 8 ? (byte)(value >> 24) : (byte)255;
        colour = new HexColour((byte)(value >> 16), (byte)(value >> 8), (byte)value, alpha);
        return true;
    }

    /// <summary>The colour in <paramref name="text"/>, or null when it is not one (see <see cref="TryParse"/>).</summary>
    public static HexColour? Parse(string? text) => TryParse(text, out var colour) ? colour : null;

    /// <summary><c>#RRGGBB</c>, or <c>#AARRGGBB</c> when not opaque.</summary>
    public override string ToString() => A == 255
        ? string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}")
        : string.Create(CultureInfo.InvariantCulture, $"#{A:X2}{R:X2}{G:X2}{B:X2}");
}
