namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// Makes a colour from data (a work item type's colour from Azure DevOps) readable as an outline icon on the theme's
/// surfaces. A dot has a neutral ring that carries it on any surface; a 1.5 px outline has none, so its own colour must
/// stand out: at least <see cref="Contrast.MinimumNonText"/> (3:1) against every surface it is drawn on. A text a
/// person coloured (a Markdown <c>span</c>) asks for <see cref="Contrast.MinimumText"/> the same way.
/// </summary>
public static class IconColour
{
    /// <summary>How far toward black or white one step moves the colour (of the remaining distance's whole).</summary>
    private const double Step = 0.05;

    /// <summary>
    /// <paramref name="colour"/> when it already reaches <paramref name="minimum"/> against every surface. Else the
    /// same hue made darker (on light surfaces) or lighter (on dark ones), in small steps, until it does: a yellow task
    /// stays a mustard yellow on the light theme instead of disappearing. Null (use the neutral colour) when there is no
    /// colour, it is not opaque, or no step reaches it.
    /// </summary>
    public static HexColour? Readable(HexColour? colour, IReadOnlyList<HexColour> surfaces, double minimum = Contrast.MinimumNonText)
    {
        ArgumentNullException.ThrowIfNull(surfaces);
        if (colour is not { A: 255 } c || surfaces.Count == 0)
        {
            return null;
        }

        if (surfaces.Any(s => s.A != 255))
        {
            return null;
        }

        // Light surfaces (luminance above the middle grey's) want a darker icon, dark ones a lighter one.
        var light = surfaces.Average(s => Contrast.RelativeLuminance((s.R, s.G, s.B))) > 0.18;
        var target = light ? (byte)0 : (byte)255;
        for (var i = 0; i <= 1 / Step; i++)
        {
            var amount = i * Step;
            var candidate = new HexColour(Mix(c.R, target, amount), Mix(c.G, target, amount), Mix(c.B, target, amount));
            if (surfaces.All(s => Contrast.Ratio((candidate.R, candidate.G, candidate.B), (s.R, s.G, s.B)) >= minimum))
            {
                return candidate;
            }
        }

        return null;
    }

    private static byte Mix(byte from, byte to, double amount) => (byte)Math.Round(from + ((to - from) * amount));
}
