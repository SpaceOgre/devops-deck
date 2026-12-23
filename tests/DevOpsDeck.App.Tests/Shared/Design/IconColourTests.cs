using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>
/// A work item type's colour as an outline icon: kept when it stands out from every surface (3:1), else made darker or
/// lighter in the same hue until it does, else neutral. Checked against the real tokens of both themes.
/// </summary>
public class IconColourTests
{
    private static readonly HexColour _story = new(0x00, 0x9C, 0xCC);
    private static readonly HexColour _task = new(0xF2, 0xCB, 0x1D);
    private static readonly HexColour _bug = new(0xCC, 0x29, 0x3D);

    private static List<HexColour> Surfaces(string theme)
    {
        var colours = TokenContrastTests.LoadColours(theme);
        return [.. ColourIcon.SurfaceKeys.Select(k => HexColour.Parse(colours[k])!.Value)];
    }

    private static double WorstRatio(HexColour colour, IEnumerable<HexColour> surfaces) =>
        surfaces.Min(s => Contrast.Ratio((colour.R, colour.G, colour.B), (s.R, s.G, s.B)));

    private static readonly string[] _themes = ["Dark", "Light"];

    // Azure DevOps's own type colours (story, task, bug, feature) and the extremes a custom process may pick.
    private static readonly string[] _colours = ["009CCC", "F2CB1D", "CC293D", "773B93", "FFFFFF", "000000", "B2B2B2"];

    public static IEnumerable<Func<(string Theme, string Colour)>> Cases() =>
        from theme in _themes
        from colour in _colours
        select (Func<(string, string)>)(() => (theme, colour));

    [Test]
    [MethodDataSource(nameof(Cases))]
    public async Task Every_type_colour_stands_out_from_every_surface(string theme, string colour)
    {
        var readable = IconColour.Readable(HexColour.Parse(colour), Surfaces(theme));

        await Assert.That(readable).IsNotNull();
        await Assert.That(WorstRatio(readable!.Value, Surfaces(theme))).IsGreaterThanOrEqualTo(Contrast.MinimumNonText);
    }

    [Test]
    public async Task A_colour_that_already_stands_out_is_kept_as_it_is()
    {
        await Assert.That(IconColour.Readable(_story, Surfaces("Dark"))).IsEqualTo(_story);
        await Assert.That(IconColour.Readable(_bug, Surfaces("Light"))).IsEqualTo(_bug);
        await Assert.That(IconColour.Readable(_task, Surfaces("Dark"))).IsEqualTo(_task);
    }

    [Test]
    public async Task A_yellow_task_on_the_light_theme_keeps_its_hue_but_darker()
    {
        var readable = IconColour.Readable(_task, Surfaces("Light"))!.Value;

        await Assert.That(readable).IsNotEqualTo(_task);
        // Darker in each channel, in the same proportions (red > green > blue): still a yellow.
        await Assert.That(readable.R < _task.R && readable.G < _task.G).IsTrue();
        await Assert.That(readable.R > readable.G && readable.G > readable.B).IsTrue();
    }

    [Test]
    public async Task A_dark_colour_on_the_dark_theme_is_made_lighter()
    {
        var navy = new HexColour(0x10, 0x20, 0x60);

        var readable = IconColour.Readable(navy, Surfaces("Dark"))!.Value;

        await Assert.That(readable.R > navy.R && readable.B > navy.B).IsTrue();
    }

    [Test]
    public async Task No_colour_or_a_translucent_one_is_neutral()
    {
        await Assert.That(IconColour.Readable(null, Surfaces("Dark"))).IsNull();
        await Assert.That(IconColour.Readable(new HexColour(0xCC, 0x29, 0x3D, 0x80), Surfaces("Dark"))).IsNull();
        await Assert.That(IconColour.Readable(_bug, [])).IsNull();
    }
}
