using Avalonia;
using Avalonia.Media;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// The type scale on a phone: the design's four sizes, larger than on a desktop and times Android's font size setting.
/// Set over the tokens, so linked styles (Markdown) use them too.
/// </summary>
internal static class PhoneType
{
    private static readonly (string Key, double Size)[] _scale =
    [
        (TextSize.Small, 13),
        (TextSize.Base, 15),
        (TextSize.Large, 17),
        (TextSize.Heading, 22),
        // The theme's own controls: text boxes, switches, menus.
        ("ControlContentThemeFontSize", 15),
    ];

    /// <summary>Android's font size setting, 1 when it is not changed.</summary>
    internal static double Factor { get; private set; }

    /// <summary>The app's name under its logo: one line, also on a narrow phone with the largest text.</summary>
    internal static double Name => Math.Round(28 * Math.Min(Factor, 1.5), 1);

    /// <summary>How small a place's title may be drawn, as a part of its size: 17, the size of a type's name.</summary>
    internal static double SmallestTitle => 17 / (22 * Math.Min(Math.Max(1, Factor), 1.3));

    /// <summary>True when the sizes changed: what was drawn with the old ones has to be drawn again.</summary>
    internal static bool Apply(Application app, double factor)
    {
        if (Factor == factor)
        {
            return false;
        }

        Factor = factor;
        foreach (var (key, size) in _scale)
        {
            app.Resources[key] = Math.Round(size * factor, 1);
        }

        // Sizes where there is no room for the largest settings. They are sizes of their own, not ones set on the words: a
        // new theme gives every text its token's size again.
        foreach (var (key, size) in new[] { (TextSize.InBar, 13), (TextSize.Place, 22), (TextSize.Type, 17), (TextSize.Number, 15) })
        {
            app.Resources[key] = Math.Round(size * Math.Min(factor, 1.3), 1);
        }

        app.Resources[TextSize.Name] = Name;

        // Inter is in the app for diagrams alone: Android's own font, which also has every alphabet a name is written in.
        app.Resources["Font.Ui"] = FontFamily.Default;
        app.Resources["Font.Mono"] = new FontFamily("monospace");

        // No list of fonts by name, as the desktop has: Android gives its symbol and emoji fonts only for a character. Asked for by name, Avalonia
        // remembers that there is none, and then draws an empty box for every character it would take from that font.
        app.Resources["Font.Emoji"] = FontFamily.Default;
        return true;
    }
}
