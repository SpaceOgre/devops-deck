using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// The badge tone of an environment, from the <c>colour</c> the profile gives it, whatever the environment is called: one of
/// the four <see cref="Colours"/> is a badge in that colour's <c>Environment.*</c> tokens; any other colour is a neutral
/// badge with the colour as a dot beside it (<see cref="ColourOf(string?)"/>), because a colour from data never colours
/// text; no colour is a neutral badge.
/// </summary>
public static class EnvironmentTone
{
    /// <summary>The colours that have a badge of their own, as a profile writes them, in the order they are offered.</summary>
    public static IReadOnlyList<(string Hex, BadgeTone Tone)> Colours { get; } =
    [
        ("#E07B39", BadgeTone.Orange),
        ("#3FA34D", BadgeTone.Green),
        ("#2BA39A", BadgeTone.Teal),
        ("#64748B", BadgeTone.Slate),
    ];

    /// <summary>The tone of the profile's environment with this name; neutral when the profile does not list it.</summary>
    public static BadgeTone Of(ConnectionProfile? profile, string environment) => Of(profile?.Environment(environment)?.Colour);

    /// <summary>The tone of a profile's <paramref name="colour"/>.</summary>
    public static BadgeTone Of(string? colour) => HexColour.Parse(colour) is { } value
        ? Colours.FirstOrDefault(c => HexColour.Parse(c.Hex) == value).Tone
        : BadgeTone.Neutral;

    /// <summary>The dot beside the badge of the profile's environment with this name, or null.</summary>
    public static HexColour? ColourOf(ConnectionProfile? profile, string environment) => ColourOf(profile?.Environment(environment)?.Colour);

    /// <summary>The dot beside the badge: a colour without a badge of its own, else null.</summary>
    public static HexColour? ColourOf(string? colour) => Of(colour) == BadgeTone.Neutral ? HexColour.Parse(colour) : null;
}
