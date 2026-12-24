using System.Globalization;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// The colours and sizes the drawing library writes: <c>#rrggbb</c>, <c>var(--name, fallback)</c> and
/// <c>color-mix(in srgb, a n%, b)</c>. Nothing else is understood, so an address in a colour is no colour.
/// </summary>
internal sealed partial class DiagramPaint
{
    private const int MaxDepth = 12;

    private readonly Dictionary<string, string> _names = [];

    [GeneratedRegex(@"(?<name>--[a-z_-]+)\s*:\s*(?<value>[^;{}]+)", RegexOptions.CultureInvariant)]
    private static partial Regex Named();

    /// <summary>Takes the names a <c>style</c> gives a value.</summary>
    public void Learn(string css)
    {
        foreach (Match named in Named().Matches(css))
        {
            _names[named.Groups["name"].Value] = named.Groups["value"].Value.Trim();
        }
    }

    /// <summary>The colour, or null for none.</summary>
    public DiagramColour? Colour(string? value) => value is null or "none" ? null : Read(value.Trim(), 0);

    /// <summary>A size in pixels: a number, or a name's in <c>rem</c>.</summary>
    public double Size(string value)
    {
        var text = value.StartsWith("var(", StringComparison.Ordinal) && value.EndsWith(')') && _names.TryGetValue(value[4..^1], out var named) ? named : value;
        return text.EndsWith("rem", StringComparison.Ordinal) ? Number(text[..^3]) * 16
            : Number(text.EndsWith("px", StringComparison.Ordinal) ? text[..^2] : text);
    }

    public static double Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : throw Refused();

    private static DiagramNotDrawnException Refused() => new(DiagramSvg.Unknown);

    private DiagramColour Read(string value, int depth)
    {
        if (depth > MaxDepth)
        {
            throw Refused();
        }

        if (value is ['#', ..] && value.Length == 7 && int.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
        {
            return new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        if (Inside(value, "var(") is { } name)
        {
            var parts = Parts(name);
            return _names.TryGetValue(parts[0], out var known) ? Read(known, depth + 1)
                : parts.Count == 2 ? Read(parts[1], depth + 1)
                : throw Refused();
        }

        if (Inside(value, "color-mix(") is { } mix && Parts(mix) is ["in srgb", var first, var second] && first.EndsWith('%'))
        {
            var space = first.LastIndexOf(' ');
            var part = Math.Clamp(Number(first[(space + 1)..^1]) / 100, 0, 1);
            var (a, b) = (Read(first[..Math.Max(space, 0)], depth + 1), Read(second, depth + 1));
            return new(Mix(a.R, b.R, part), Mix(a.G, b.G, part), Mix(a.B, b.B, part));
        }

        throw Refused();
    }

    private static byte Mix(byte a, byte b, double part) => (byte)Math.Round((a * part) + (b * (1 - part)));

    private static string? Inside(string value, string start) =>
        value.StartsWith(start, StringComparison.Ordinal) && value.EndsWith(')') ? value[start.Length..^1] : null;

    // Split at the commas that are not within brackets.
    private static List<string> Parts(string text)
    {
        var parts = new List<string>();
        var (depth, start) = (0, 0);
        for (var i = 0; i < text.Length; i++)
        {
            depth += text[i] == '(' ? 1 : text[i] == ')' ? -1 : 0;
            if (text[i] == ',' && depth == 0)
            {
                parts.Add(text[start..i].Trim());
                start = i + 1;
            }
        }

        parts.Add(text[start..].Trim());
        return parts;
    }
}
