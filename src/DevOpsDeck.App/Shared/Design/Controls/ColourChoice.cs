using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// One colour out of a few (an environment's colour in Settings › Team profile): a row of round swatches
/// (<see cref="ColourSwatch"/> items), the chosen one ringed in <c>Accent</c>, "none" drawn as an empty ring with a slash,
/// the name as tooltip. A list underneath: Left/Right move, the focus ring shows on the keyboard's focus. Bind
/// <c>ItemsSource</c> and <c>SelectedItem</c>.
/// </summary>
public class ColourChoice : ListBox
{
    protected override Type StyleKeyOverride => typeof(ColourChoice);
}

/// <summary>A colour to choose in a <see cref="ColourChoice"/>: <c>#RRGGBB</c> (as data writes it) or none, and its name.</summary>
/// <param name="Hex">The colour, or null for none.</param>
/// <param name="Name">The colour in words (the tooltip).</param>
public sealed record ColourSwatch(string? Hex, string Name)
{
    /// <summary>The colour to draw, or null (none, or not a colour).</summary>
    public HexColour? Colour => HexColour.Parse(Hex);

    /// <summary>Whether this is the "none" choice.</summary>
    public bool IsNone => Hex is null;
}
