using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Reads the drawing library's output into <see cref="DiagramShape"/>s. It is no SVG reader: it knows the few elements and
/// attributes that library writes, by a fixed list, and refuses the whole diagram for any other. There is no link, picture,
/// font, script or address in the list, so nothing in it can load or run anything; entities and a DOCTYPE are refused.
/// </summary>
internal static class DiagramSvg
{
    /// <summary>Said when the output holds something the app does not draw.</summary>
    public const string Unknown = "It has something the app cannot draw.";

    private const double MinimumContrast = Contrast.MinimumText;

    // What each element may have; "data-…" and "class" are allowed on all and only two classes are read.
    private static readonly Dictionary<string, string[]> _known = new(StringComparer.Ordinal)
    {
        ["svg"] = ["xmlns", "viewBox", "width", "height", "style", "role", "aria-label", "aria-labelledby"],
        ["style"] = [],
        ["title"] = ["id"],
        ["desc"] = ["id"],
        ["defs"] = [],
        ["g"] = ["transform", "fill", "stroke", "stroke-width", "stroke-linecap", "stroke-linejoin"],
        ["marker"] = ["id", "markerUnits", "markerWidth", "markerHeight", "refX", "refY", "orient"],
        ["rect"] = ["x", "y", "width", "height", "rx", "ry", .. _paint],
        ["circle"] = ["cx", "cy", "r", .. _paint],
        ["ellipse"] = ["cx", "cy", "rx", "ry", .. _paint],
        ["line"] = ["x1", "y1", "x2", "y2", "marker-start", "marker-end", .. _paint],
        ["path"] = ["d", "marker-start", "marker-end", .. _paint],
        ["polygon"] = ["points", .. _paint],
        ["polyline"] = ["points", "marker-start", "marker-end", .. _paint],
        ["text"] = ["x", "y", "dy", "text-anchor", "font-size", "font-weight", "font-style", "letter-spacing", "text-decoration", "fill"],
        ["tspan"] = ["x", "y", "dy", "font-weight", "font-style", "text-decoration"],
    };

    private static string[] _paint => ["fill", "stroke", "stroke-width", "stroke-dasharray", "stroke-linecap", "stroke-linejoin"];

    /// <summary>Loads what the library wrote. Throws <see cref="DiagramNotDrawnException"/> when it is no plain XML.</summary>
    public static XElement Load(Stream svg)
    {
        try
        {
            using var reader = XmlReader.Create(svg, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XElement.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException e)
        {
            throw new DiagramNotDrawnException(Unknown, e);
        }
    }

    /// <summary>The shapes of <paramref name="root"/>, with its size. Throws <see cref="DiagramNotDrawnException"/> for anything it does not know.</summary>
    public static (double Width, double Height, List<PlacedShape> Shapes) Read(XElement root, DiagramColours colours)
    {
        var reading = new Reading(colours);
        reading.Learn(root);
        var box = (root.Attribute("viewBox")?.Value ?? string.Empty).Split(' ').Select(DiagramPaint.Number).ToArray();
        if (root.Name.LocalName != "svg" || box is not [_, _, > 0, > 0])
        {
            throw new DiagramNotDrawnException(Unknown);
        }

        var offset = new DiagramPoint(-box[0], -box[1]);
        reading.Children(root, new Inherited(offset, null, null, null));
        return Whole(box[2], box[3], reading.Shapes);
    }

    // The library does not make room for the words of a message, or for a note in front of the first part.
    private static (double Width, double Height, List<PlacedShape> Shapes) Whole(double width, double height, List<PlacedShape> shapes)
    {
        const double Margin = 8;
        var all = shapes.Select(s => DiagramPlaces.BoundsOf(s.Shape)).ToList();
        if (all.Count == 0)
        {
            return (width, height, shapes);
        }

        var (left, top) = (Before(all.Min(b => b.Left)), Before(all.Min(b => b.Top)));
        (width, height) = (After(width, all.Max(b => b.Right)) + left, After(height, all.Max(b => b.Bottom)) + top);
        return (width, height, left + top == 0 ? shapes : [.. shapes.Select(s => s with { Shape = Moved(s.Shape) })]);

        static double Before(double least) => least < 0 ? Margin - least : 0;
        static double After(double size, double most) => most > size ? most + Margin : size;

        DiagramShape Moved(DiagramShape shape) => shape switch
        {
            DiagramOutline o => o with { Offset = new(o.Offset.X + left, o.Offset.Y + top) },
            DiagramWords w => w with { At = new(w.At.X + left, w.At.Y + top) },
            _ => shape,
        };
    }

    private sealed record Inherited(DiagramPoint Offset, string? Fill, string? Stroke, string? StrokeWidth);

    private sealed record Marker(XElement Element, DiagramPoint Reference, bool TurnsAtStart);

    private sealed class Reading(DiagramColours colours)
    {
        private readonly DiagramPaint _paints = new();
        private readonly Dictionary<string, Marker> _markers = [];

        public List<PlacedShape> Shapes { get; } = [];

        /// <summary>Checks every element and attribute, then takes the named colours and the arrow heads.</summary>
        public void Learn(XElement root)
        {
            foreach (var element in root.DescendantsAndSelf())
            {
                if (!_known.TryGetValue(element.Name.LocalName, out var attributes)
                    || element.Attributes().Any(a => a.Name.LocalName != "class" && !a.Name.LocalName.StartsWith("data-", StringComparison.Ordinal) && !attributes.Contains(a.Name.LocalName)))
                {
                    throw new DiagramNotDrawnException(Unknown);
                }

                if (element.Name.LocalName == "style")
                {
                    _paints.Learn(element.Value);
                }
                else if (element.Name.LocalName == "marker" && element.Attribute("id")?.Value is { } id)
                {
                    _markers[id] = new(element, new(Number(element, "refX"), Number(element, "refY")), element.Attribute("orient")?.Value == "auto-start-reverse");
                }
            }

            _paints.Learn(root.Attribute("style")?.Value ?? string.Empty);
        }

        public void Children(XElement parent, Inherited from)
        {
            foreach (var element in parent.Elements())
            {
                Element(element, from);
            }
        }

        private void Element(XElement element, Inherited from)
        {
            switch (element.Name.LocalName)
            {
                case "g":
                    Children(element, new(
                        Moved(from.Offset, element.Attribute("transform")?.Value),
                        element.Attribute("fill")?.Value ?? from.Fill,
                        element.Attribute("stroke")?.Value ?? from.Stroke,
                        element.Attribute("stroke-width")?.Value ?? from.StrokeWidth));
                    break;
                case "text":
                    Text(element, from);
                    break;
                case "rect":
                    Outline(element, from, Rectangle(element));
                    break;
                case "circle":
                    Outline(element, from, Ellipse(element, Number(element, "r"), Number(element, "r")));
                    break;
                case "ellipse":
                    Outline(element, from, Ellipse(element, Number(element, "rx"), Number(element, "ry")));
                    break;
                case "line":
                    Outline(element, from, Invariant($"M{Number(element, "x1")},{Number(element, "y1")} L{Number(element, "x2")},{Number(element, "y2")}"));
                    break;
                case "path":
                    Outline(element, from, element.Attribute("d")?.Value ?? string.Empty);
                    break;
                case "polygon":
                    Outline(element, from, $"M{element.Attribute("points")?.Value.Trim()} Z");
                    break;
                case "polyline":
                    Outline(element, from, $"M{element.Attribute("points")?.Value.Trim()}");
                    break;
                default:
                    // style, defs with their markers, and the words for screen readers: not drawn themselves.
                    break;
            }
        }

        private void Outline(XElement element, Inherited from, string data, double turn = 0)
        {
            var points = DiagramPath.Read(data);
            if (points.Count == 0)
            {
                return;
            }

            // SVG's own first values: filled black, no line. The library always writes a fill.
            var fill = _paints.Colour(element.Attribute("fill")?.Value ?? from.Fill ?? "none");
            var stroke = _paints.Colour(element.Attribute("stroke")?.Value ?? from.Stroke);
            var width = _paints.Size(element.Attribute("stroke-width")?.Value ?? from.StrokeWidth ?? "1");
            var dashes = element.Attribute("stroke-dasharray")?.Value is { } dash and not "none" ? dash.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(DiagramPaint.Number).ToArray() : [];
            var pen = stroke is { } colour && width > 0 ? new DiagramPen(colour, width, dashes, element.Attribute("stroke-linecap")?.Value == "round") : null;
            Shapes.Add(new(new DiagramOutline(data, points, element.Name.LocalName is "line" or "polyline" ? null : fill, pen, from.Offset, turn), element));
            Head(element.Attribute("marker-start")?.Value, points, from.Offset, isStart: true);
            Head(element.Attribute("marker-end")?.Value, points, from.Offset, isStart: false);
        }

        // An arrow's head: its shapes at the line's end, turned the way the line goes there.
        private void Head(string? name, List<DiagramPoint> points, DiagramPoint offset, bool isStart)
        {
            if (name is null)
            {
                return;
            }

            if (!name.StartsWith("url(#", StringComparison.Ordinal) || !_markers.TryGetValue(name[5..^1], out var marker))
            {
                throw new DiagramNotDrawnException(Unknown);
            }

            var end = isStart ? points[0] : points[^1];
            var other = (isStart ? points.AsEnumerable() : points.AsEnumerable().Reverse()).FirstOrDefault(p => Math.Abs(p.X - end.X) + Math.Abs(p.Y - end.Y) > 0.01, end);
            var (dx, dy) = isStart ? (other.X - end.X, other.Y - end.Y) : (end.X - other.X, end.Y - other.Y);
            var angle = Math.Atan2(dy, dx) + (isStart && marker.TurnsAtStart ? Math.PI : 0);
            var (sin, cos) = Math.SinCos(angle);
            var (rx, ry) = (marker.Reference.X, marker.Reference.Y);
            var at = new DiagramPoint(offset.X + end.X - ((rx * cos) - (ry * sin)), offset.Y + end.Y - ((rx * sin) + (ry * cos)));
            foreach (var shape in marker.Element.Elements())
            {
                var data = shape.Name.LocalName switch
                {
                    "polygon" => $"M{shape.Attribute("points")?.Value.Trim()} Z",
                    "path" => shape.Attribute("d")?.Value ?? string.Empty,
                    "circle" => Ellipse(shape, Number(shape, "r"), Number(shape, "r")),
                    _ => throw new DiagramNotDrawnException(Unknown),
                };
                Outline(shape, new(at, null, null, null), data, angle * 180 / Math.PI);
            }
        }

        private void Text(XElement element, Inherited from)
        {
            var anchor = element.Attribute("text-anchor")?.Value switch { null or "start" => 0, "middle" => 0.5, "end" => 1d, _ => throw new DiagramNotDrawnException(Unknown) };
            var size = _paints.Size(element.Attribute("font-size")?.Value ?? "16");
            var at = new DiagramPoint(Number(element, "x"), Number(element, "y") + Number(element, "dy"));
            var colour = _paints.Colour(element.Attribute("fill")?.Value ?? from.Fill) ?? colours.Text;
            var isMono = element.Attribute("class")?.Value.Split(' ').Contains("mono") == true;
            var runs = new List<(string Text, XElement From)>();
            var lines = new List<(DiagramPoint At, List<(string Text, XElement From)> Runs)> { (at, runs) };
            foreach (var node in element.Nodes())
            {
                if (node is XText text)
                {
                    runs.Add((text.Value, element));
                }
                else if (node is XElement { Name.LocalName: "tspan" } span)
                {
                    Span(span);
                }
            }

            foreach (var (place, parts) in lines)
            {
                Line(place, parts);
            }

            void Span(XElement span)
            {
                if (span.Attribute("x") is not null || span.Attribute("dy") is not null || span.Attribute("y") is not null)
                {
                    at = new(span.Attribute("x") is null ? at.X : Number(span, "x"), (span.Attribute("y") is null ? at.Y : Number(span, "y")) + Number(span, "dy"));
                    lines.Add((at, runs = []));
                }

                foreach (var node in span.Nodes())
                {
                    if (node is XElement inner)
                    {
                        Span(inner);
                    }
                    else if (node is XText text)
                    {
                        runs.Add((text.Value, span));
                    }
                }
            }

            // A line has one look, that of its first words: the text is whole, a bold word in it is not bold.
            void Line(DiagramPoint place, List<(string Text, XElement From)> parts)
            {
                var words = DiagramText.Shown(string.Concat(parts.Select(p => p.Text))).ReplaceLineEndings(" ").Trim();
                if (words.Length == 0)
                {
                    return;
                }

                var first = parts.First(p => !string.IsNullOrWhiteSpace(p.Text)).From;
                string? Of(string name) => first.Attribute(name)?.Value ?? element.Attribute(name)?.Value;
                var where = new DiagramPoint(place.X + from.Offset.X, place.Y + from.Offset.Y);
                Shapes.Add(new(new DiagramWords(
                    words, where, anchor, size,
                    Of("font-weight") switch { null or "normal" => 400, "bold" => 700, var weight => (int)DiagramPaint.Number(weight) },
                    Of("font-style") == "italic", isMono, Of("text-decoration") == "underline",
                    Readable(colour, where with { Y = where.Y - (size * 0.35) })), element));
            }
        }

        // The colour, when it can be read on what is behind it, else the app's text or background colour, whichever can better.
        private DiagramColour Readable(DiagramColour colour, DiagramPoint at)
        {
            var behind = colours.Background;
            for (var i = Shapes.Count - 1; i >= 0; i--)
            {
                if (Shapes[i].Shape is DiagramOutline { Fill: { } fill } outline && DiagramPath.Holds(outline.Points, new(at.X - outline.Offset.X, at.Y - outline.Offset.Y)))
                {
                    behind = fill;
                    break;
                }
            }

            return Ratio(colour) >= MinimumContrast ? colour
                : Ratio(colours.Text) >= Ratio(colours.Background) ? colours.Text : colours.Background;

            double Ratio(DiagramColour text) => Contrast.Ratio((text.R, text.G, text.B), (behind.R, behind.G, behind.B));
        }

        private static DiagramPoint Moved(DiagramPoint offset, string? transform)
        {
            if (transform is null)
            {
                return offset;
            }

            var by = transform.StartsWith("translate(", StringComparison.Ordinal) && transform.EndsWith(')')
                ? transform[10..^1].Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)
                : [];
            return by is [var x, var y]
                ? new(offset.X + DiagramPaint.Number(x), offset.Y + DiagramPaint.Number(y))
                : throw new DiagramNotDrawnException(Unknown);
        }

        private static string Rectangle(XElement element)
        {
            var (x, y, w, h) = (Number(element, "x"), Number(element, "y"), Number(element, "width"), Number(element, "height"));
            var (r, b) = (x + w, y + h);
            var round = Math.Min(Math.Max(Number(element, "rx"), Number(element, "ry")), Math.Min(w, h) / 2);
            return round <= 0
                ? Invariant($"M{x},{y} H{r} V{b} H{x} Z")
                : Invariant($"M{x + round},{y} H{r - round} A{round},{round} 0 0 1 {r},{y + round} V{b - round} A{round},{round} 0 0 1 {r - round},{b} H{x + round} A{round},{round} 0 0 1 {x},{b - round} V{y + round} A{round},{round} 0 0 1 {x + round},{y} Z");
        }

        private static string Ellipse(XElement element, double rx, double ry)
        {
            var (x, y) = (Number(element, "cx"), Number(element, "cy"));
            return rx <= 0 || ry <= 0 ? string.Empty : Invariant($"M{x - rx},{y} A{rx},{ry} 0 1 1 {x + rx},{y} A{rx},{ry} 0 1 1 {x - rx},{y} Z");
        }

        private static double Number(XElement element, string name) => element.Attribute(name)?.Value is { } value ? DiagramPaint.Number(value) : 0;

        private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    }
}
