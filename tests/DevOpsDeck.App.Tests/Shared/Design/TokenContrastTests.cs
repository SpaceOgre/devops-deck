using System.Globalization;
using System.Xml.Linq;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>
/// Guards the colour tokens in src/DevOpsDeck.App/Shared/Design/Tokens.axaml: text, status and environment
/// colours must reach WCAG AA (4.5:1) on every background they are used on, in both themes, and the focus ring
/// 3:1 against the surfaces. Change a colour so that a pair drops below and this fails.
/// </summary>
public class TokenContrastTests
{
    private static readonly string[] _themes = ["Dark", "Light"];

    private static readonly string[] _textSurfaces =
        ["Surface.App", "Surface.Panel", "Surface.Raised", "Surface.Hover", "Surface.Selected", "Surface.Selected.Inactive"];

    private static readonly string[] _statuses = ["Succeeded", "Failed", "Running", "Waiting", "Neutral"];

    private static readonly string[] _environments = ["Orange", "Green", "Teal", "Slate"];

    private static readonly string[] _phases = ["Development", "Test", "Release", "Running"];

    private static readonly string[] _syntax =
        ["Keyword", "String", "Comment", "Number", "Type", "Function", "Punctuation", "Added", "Removed"];

    /// <summary>Every (foreground, background) pair that must reach 4.5:1.</summary>
    public static IEnumerable<(string Foreground, string Background)> TextPairs()
    {
        foreach (var text in new[] { "Text.Primary", "Text.Secondary", "Text.Muted" })
        {
            foreach (var surface in _textSurfaces)
            {
                yield return (text, surface);
            }
        }

        foreach (var surface in new[] { "Surface.App", "Surface.Panel", "Surface.Raised" })
        {
            yield return ("Text.Accent", surface);
        }

        foreach (var fill in new[] { "Accent", "Accent.Hover", "Accent.Pressed" })
        {
            yield return ("Text.OnAccent", fill);
        }

        foreach (var fill in new[] { "Danger", "Danger.Hover", "Danger.Pressed" })
        {
            yield return ("Text.OnDanger", fill);
        }

        var tones = _statuses.Select(s => $"Status.{s}").Concat(_environments.Select(e => $"Environment.{e}"));
        foreach (var tone in tones)
        {
            // On its own subtle background (badges) and on the surfaces rows sit on (status text and icons).
            yield return ($"{tone}.Foreground", $"{tone}.Background");
            foreach (var surface in _textSurfaces)
            {
                yield return ($"{tone}.Foreground", surface);
            }
        }

        // The Releases calendar: a phase's word on its tint and on the panel, and the words on a solid bar.
        foreach (var phase in _phases)
        {
            yield return ($"Phase.{phase}.Foreground", $"Phase.{phase}.Background");
            yield return ($"Phase.{phase}.Foreground", "Surface.Panel");
        }

        foreach (var fill in _phases.Select(p => $"Phase.{p}").Concat(_environments.Select(e => $"Environment.{e}")).Append("Status.Neutral"))
        {
            yield return ("Text.OnSolid", $"{fill}.Foreground");
        }

        // The calendar's "today" chip: the panel's colour on the text colour.
        yield return ("Surface.Panel", "Text.Primary");

        // A file's icon (FileIcon) sits on whatever surface its row has: the tree, the palette.
        foreach (var token in FileType.All.Select(type => type.Token).Distinct())
        {
            foreach (var surface in _textSurfaces)
            {
                yield return (token, surface);
            }
        }

        // Syntax colours sit on the code block's surface (MarkdownCodeBlockBackground is Surface.Raised).
        foreach (var syntax in _syntax)
        {
            yield return ($"Syntax.{syntax}", "Surface.Raised");
        }

        // The diff viewer: code (plain, coloured), line numbers, notes and the +/- marks on its row colours.
        foreach (var row in new[] { "Diff.Added.Line", "Diff.Added.Word", "Diff.Removed.Line", "Diff.Removed.Word", "Diff.Selection" })
        {
            foreach (var text in new[] { "Text.Primary", "Text.Secondary", "Text.Muted", "Status.Succeeded.Foreground", "Status.Failed.Foreground" })
            {
                yield return (text, row);
            }

            foreach (var syntax in _syntax)
            {
                yield return ($"Syntax.{syntax}", row);
            }
        }

        // The diff's matching word and found places: the code's colours on each fill (drawn over the plain, added and
        // removed rows, whose own colour the fill replaces under the word).
        foreach (var fill in new[] { "Diff.Word.Match", "Diff.Find.Match", "Diff.Find.Current" })
        {
            foreach (var text in new[] { "Text.Primary", "Text.Secondary", "Text.Muted", "Status.Succeeded.Foreground", "Status.Failed.Foreground" })
            {
                yield return (text, fill);
            }

            foreach (var syntax in _syntax)
            {
                yield return ($"Syntax.{syntax}", fill);
            }
        }

        // A job log (LogLines): a found place is marked with the waiting tone's background under the line's own text.
        foreach (var text in new[] { "Text.Primary", "Text.Accent", "Status.Failed.Foreground", "Status.Waiting.Foreground" })
        {
            yield return (text, "Status.Waiting.Background");
        }

        // A comment's thumb (CommentBlock's likes) on a thread (Surface.Panel): the ghost button's count, hovered, and
        // marked as yours (the Surface.Selected fill under Text.Primary).
        yield return ("Text.Secondary", "Surface.Panel");
        yield return ("Text.Primary", "Surface.Hover");
        yield return ("Text.Primary", "Surface.Selected");

        // A CountPill's number: on the panel, hovered and chosen.
        foreach (var fill in new[] { "Surface.App", "Surface.Panel", "Surface.Hover", "Surface.Selected" })
        {
            yield return ("Status.Waiting.Foreground", fill);
        }

        // An avatar's initials on its neutral circle.
        yield return ("Avatar.Foreground", "Avatar.Background");

        // The outlined draft badge has no fill: its text sits on whatever surface the row or header has.
        foreach (var surface in _textSurfaces)
        {
            yield return ("Badge.Draft.Foreground", surface);
        }
    }

    /// <summary>Every (graphic, background) pair that must reach 3:1: borders, outlines, marks and the accent's fills.</summary>
    public static IEnumerable<(string Foreground, string Background)> NonTextPairs()
    {
        foreach (var surface in _textSurfaces)
        {
            yield return ("Badge.Draft.Border", surface);
        }

        // A Switch's outline, on and off (its fill alone does not reach 3:1), and a chosen ChoiceButton's, on the
        // surfaces a settings row or a pane has: never in a hovered or selected list row.
        foreach (var surface in new[] { "Surface.App", "Surface.Panel", "Surface.Raised" })
        {
            yield return ("Accent.Hover", surface);
            yield return ("Text.Muted", surface);
        }

        // The outlines that set a matching word and a found place apart from the row they sit on (plain, added, removed,
        // and a changed word's colour), and the marks beside the scroll bar on the strip's surface.
        // Also over the selection's and the selected thread's shading (Diff.Selection, drawn under the outlines), and the
        // word's outline over a found place's fill (a word that is also found). The cursor row has no fill of its own (its
        // 1 px outline goes round the row), so on it a place sits on the row backgrounds above.
        foreach (var outline in new[] { "Diff.Word.Match.Border", "Diff.Find.Match.Border", "Diff.Find.Current.Border" })
        {
            foreach (var row in new[] { "Surface.Panel", "Surface.Raised", "Diff.Added.Line", "Diff.Added.Word", "Diff.Removed.Line", "Diff.Removed.Word", "Diff.Selection" })
            {
                yield return (outline, row);
            }
        }

        foreach (var fill in new[] { "Diff.Find.Match", "Diff.Find.Current" })
        {
            yield return ("Diff.Word.Match.Border", fill);
        }

        // A Switch's knob on its track.
        yield return ("Text.OnAccent", "Accent");
        yield return ("Text.OnAccent", "Accent.Hover");
        yield return ("Text.Secondary", "Surface.Hover");

        foreach (var mark in new[] { "Status.Succeeded.Foreground", "Status.Failed.Foreground", "Text.Accent" })
        {
            yield return (mark, "Surface.Panel");
        }

        // A primary button, a ticked box and the open tab's line, on the page, a pane and a raised card.
        foreach (var surface in new[] { "Surface.App", "Surface.Panel", "Surface.Raised" })
        {
            yield return ("Accent", surface);
        }
    }

    public static IEnumerable<Func<(string Theme, string Foreground, string Background)>> NonTextCases() =>
        from theme in _themes
        from pair in NonTextPairs()
        select (Func<(string, string, string)>)(() => (theme, pair.Foreground, pair.Background));

    public static IEnumerable<Func<(string Theme, string Foreground, string Background)>> TextCases() =>
        from theme in _themes
        from pair in TextPairs()
        select (Func<(string, string, string)>)(() => (theme, pair.Foreground, pair.Background));

    public static IEnumerable<Func<(string Theme, string Surface)>> FocusCases() =>
        from theme in _themes
        from surface in _textSurfaces
        select (Func<(string, string)>)(() => (theme, surface));

    [Test]
    [MethodDataSource(nameof(TextCases))]
    public async Task Text_reaches_AA(string theme, string foreground, string background)
    {
        var ratio = RatioOf(theme, foreground, background);

        await Assert.That(ratio)
            .IsGreaterThanOrEqualTo(Contrast.MinimumText)
            .Because($"{theme}: {foreground} on {background} is {ratio.ToString("0.00", CultureInfo.InvariantCulture)}:1");
    }

    [Test]
    [MethodDataSource(nameof(NonTextCases))]
    public async Task Graphics_reach_three_to_one(string theme, string foreground, string background)
    {
        var ratio = RatioOf(theme, foreground, background);

        await Assert.That(ratio)
            .IsGreaterThanOrEqualTo(Contrast.MinimumNonText)
            .Because($"{theme}: {foreground} on {background} is {ratio.ToString("0.00", CultureInfo.InvariantCulture)}:1");
    }

    [Test]
    [MethodDataSource(nameof(FocusCases))]
    public async Task Focus_ring_stands_out_from_surfaces(string theme, string surface)
    {
        var ratio = RatioOf(theme, "FocusRing", surface);

        await Assert.That(ratio).IsGreaterThanOrEqualTo(Contrast.MinimumNonText);
    }

    [Test]
    public async Task Both_themes_define_the_same_colour_tokens()
    {
        var dark = Colours("Dark").Keys.Order();
        var light = Colours("Light").Keys.Order();

        await Assert.That(dark).IsEquivalentTo(light);
    }

    [Test]
    public async Task Every_pair_names_existing_tokens()
    {
        var keys = Colours("Dark");
        var missing = TextPairs().Concat(NonTextPairs())
            .SelectMany(p => new[] { p.Foreground, p.Background })
            .Where(k => !keys.ContainsKey(k))
            .Distinct()
            .ToList();

        await Assert.That(missing).IsEmpty();
    }

    // A chosen mention's tint, and that of a line changed in a wiki page, is drawn over the message box (TextHighlights), so it colours the text and its background
    // alike. Text selected in the wiki's box sits on Diff.Selection. The box is Surface.App in dark and Surface.Panel in light (TextControlBackground).
    [Test]
    [Arguments("Mention.Highlight", "Dark", "Surface.App")]
    [Arguments("Mention.Highlight", "Light", "Surface.Panel")]
    [Arguments("Diff.Added.Tint", "Dark", "Surface.App")]
    [Arguments("Diff.Added.Tint", "Light", "Surface.Panel")]
    [Arguments("Mention.Highlight", "Dark", "Diff.Selection")]
    [Arguments("Mention.Highlight", "Light", "Diff.Selection")]
    [Arguments("Diff.Added.Tint", "Dark", "Diff.Selection")]
    [Arguments("Diff.Added.Tint", "Light", "Diff.Selection")]
    public async Task A_tinted_part_of_a_text_box_stays_readable(string token, string theme, string box)
    {
        var colours = Colours(theme);
        var tint = colours[token];

        var ratio = Contrast.Ratio(Over(tint, colours["Text.Primary"]), Over(tint, colours[box]));

        await Assert.That(ratio).IsGreaterThanOrEqualTo(Contrast.MinimumText);
    }

    // #AARRGGBB over an opaque #RRGGBB.
    private static string Over(string tint, string under)
    {
        static int Channel(string colour, int at) => int.Parse(colour.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var alpha = Channel(tint, 1) / 255.0;
        var start = under.Length - 6;
        return "#" + string.Concat(Enumerable.Range(0, 3).Select(i =>
            ((int)Math.Round((alpha * Channel(tint, 3 + (2 * i))) + ((1 - alpha) * Channel(under, start + (2 * i))))).ToString("X2", CultureInfo.InvariantCulture)));
    }

    private static double RatioOf(string theme, string foreground, string background)
    {
        var colours = Colours(theme);
        return Contrast.Ratio(colours[foreground], colours[background]);
    }

    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> _cache = [];

    private static IReadOnlyDictionary<string, string> Colours(string theme)
    {
        lock (_cache)
        {
            if (!_cache.TryGetValue(theme, out var colours))
            {
                colours = LoadColours(theme);
                _cache[theme] = colours;
            }

            return colours;
        }
    }

    /// <summary>Reads the SolidColorBrush tokens of one theme dictionary in Tokens.axaml.</summary>
    internal static IReadOnlyDictionary<string, string> LoadColours(string theme)
    {
        XNamespace avalonia = "https://github.com/avaloniaui";
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var path = Path.Combine(AppContext.BaseDirectory, "Shared", "Design", "Tokens.axaml");
        var document = XDocument.Load(path);
        var dictionary = document.Descendants(avalonia + "ResourceDictionary")
            .Single(d => (string?)d.Attribute(x + "Key") == theme);

        return dictionary.Elements(avalonia + "SolidColorBrush")
            .ToDictionary(e => (string)e.Attribute(x + "Key")!, e => (string)e.Attribute("Color")!);
    }
}
