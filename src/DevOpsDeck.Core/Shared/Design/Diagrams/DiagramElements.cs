using System.Globalization;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>What the drawings the app writes itself are made of: elements and colours as the drawing library names them.</summary>
internal static class DiagramElements
{
    public const string TextColour = "var(--fg)";
    public const string LineColour = "var(--line)";
    public const string Accent = "var(--accent)";

    private const double Small = 12;

    private static readonly XNamespace _svg = "http://www.w3.org/2000/svg";

    /// <summary>The drawing itself, still empty.</summary>
    public static XElement Root(DiagramColours colours, double width, double height) =>
        Element("svg", ("viewBox", $"0 0 {Number(width)} {Number(height)}"), ("width", Number(width)), ("height", Number(height)),
            ("style", $"--bg:{Hex(colours.Background)};--fg:{Hex(colours.Text)};--line:{Hex(colours.Line)};--accent:{Hex(colours.Accent)};--fs-xs:0.75rem;--fs-s:0.875rem"));

    /// <summary>The end of a line.</summary>
    /// <param name="kind">What the drawing is, as its name starts with that.</param>
    /// <param name="reference">What of it is at the line's end.</param>
    public static XElement Marker(string kind, string name, int reference, XElement shape) =>
        new(_svg + "marker", new XAttribute("id", $"{kind}-mk-{name}"), new XAttribute("refX", reference), new XAttribute("refY", 6), new XAttribute("orient", "auto"), shape);

    /// <summary>One that is filled.</summary>
    public static XElement Marker(string kind, string name, int reference, string points) =>
        Marker(kind, name, reference, Element("polygon", ("points", points), ("fill", LineColour), ("stroke", LineColour), ("stroke-width", "1")));

    /// <summary>Lines of words from <paramref name="top"/> down.</summary>
    public static void Write(XElement parent, BrokenWords words, double x, double top, double anchor, double size, double height, int weight, string colour)
    {
        // Without words it is there too: a message that says nothing says so. The middle of a small letter is in the middle of its line.
        var y = top + (height / 2) + (size * 0.35);
        var text = Element("text", ("x", Number(x)), ("y", Number(y)), ("text-anchor", anchor > 0 ? "middle" : "start"), ("font-size", size > Small ? "var(--fs-s)" : "var(--fs-xs)"), ("font-weight", Number(weight)), ("fill", colour));
        foreach (var (i, line) in words.Lines.Index())
        {
            text.Add(Element("tspan", ("x", Number(x)), ("dy", i == 0 ? "0" : Number(height))));
            text.Elements().Last().Value = DiagramText.Written(line);
        }

        parent.Add(text);
    }

    public static XElement Rectangle(double left, double top, double right, double bottom, double round, string fill, string? stroke, double width)
    {
        var box = Element("rect", ("x", Number(left)), ("y", Number(top)), ("width", Number(right - left)), ("height", Number(bottom - top)), ("rx", Number(round)), ("ry", Number(round)), ("fill", fill));
        if (stroke is not null)
        {
            box.Add(new XAttribute("stroke", stroke), new XAttribute("stroke-width", Number(width)));
        }

        return box;
    }

    public static XElement Group() => new(_svg + "g");

    public static XElement Element(string name, params (string Name, string Value)[] attributes) => new(_svg + name, attributes.Select(a => new XAttribute(a.Name, a.Value)));

    public static XElement Element(string name, params XElement[] parts) => new(_svg + name, parts);

    public static string Mix(string colour, int part, string with) => $"color-mix(in srgb, {colour} {part}%, var({with}))";

    public static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Hex(DiagramColour colour) => $"#{colour.R:x2}{colour.G:x2}{colour.B:x2}";
}
