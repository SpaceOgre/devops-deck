using System.Globalization;
using System.Text;
using System.Xml.Linq;
using static DevOpsDeck.App.Shared.Design.Diagrams.DiagramElements;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Writes a flowchart as the drawing library would: the same classes, notes and shapes, which <see cref="DiagramSvg"/> and
/// <see cref="DiagramFacts"/> know. Each kind of thing has a layer, so a later one lies on those before.
/// </summary>
internal sealed class FlowDrawing(DiagramColours colours)
{
    private const double Corner = 8;
    private const string Plain = "#646464";

    // One after the other for the groups of a chart.
    private static readonly string[] _groupColours = ["#4e79a7", "#f28e2b", "#59a14f", "#b07aa1", "#76b7b2", "#e15759", "#edc948", "#9c755f"];

    private readonly XElement _groups = DiagramElements.Group();
    private readonly XElement _links = DiagramElements.Group();
    private readonly List<XElement> _headings = [];
    private readonly XElement _words = DiagramElements.Group();
    private readonly XElement _parts = DiagramElements.Group();

    public void Group(string id, string heading, int number, double left, double top, double right, double bottom)
    {
        var colour = _groupColours[number % _groupColours.Length];
        var (edge, strip, below) = (Mix(colour, 42, "--bg"), Mix(colour, 22, "--bg"), top + FlowAlong.Heading);
        var group = Element("g", ("class", "subgraph"), ("data-id", id), ("data-label", DiagramText.Written(heading)));
        var head = string.Create(CultureInfo.InvariantCulture, $"M{left:0.##},{below:0.##} L{left:0.##},{top + 12:0.##} Q{left:0.##},{top:0.##} {left + 12:0.##},{top:0.##} L{right - 12:0.##},{top:0.##} Q{right:0.##},{top:0.##} {right:0.##},{top + 12:0.##} L{right:0.##},{below:0.##} Z");
        group.Add(
            Rectangle(left, top, right, bottom, 12, Mix(colour, 7, "--bg"), edge, 1.25),
            Element("path", ("d", head), ("fill", strip)),
            Element("line", ("x1", Number(left)), ("y1", Number(below)), ("x2", Number(right)), ("y2", Number(below)), ("stroke", edge), ("stroke-width", "1.25")));
        _groups.Add(group);

        // A link into the group goes behind its heading.
        var words = DiagramElements.Group();
        Write(words, new([heading], 0), left + 12, top + 5, 0, FlowShapes.Size, FlowShapes.LineHeight, 600, Mix(colour, 44, "--fg"));
        var width = DiagramPlaces.WidthOf(heading, FlowShapes.Size, isBold: true);
        _headings.Add(Rectangle(left + 9, top + 3, left + width + 15, below - 3, 0, strip, null, 0));
        _headings.AddRange(words.Elements());
    }

    /// <summary>A link along <paramref name="points"/>, with round corners.</summary>
    public void Link(FlowLink link, string from, string to, IReadOnlyList<DiagramPoint> points, BrokenWords words)
    {
        var line = Element("path", ("class", "edge"), ("data-from", from), ("data-to", to), ("data-style", NameOf(link.Style)), ("d", Way(points)), ("fill", "none"), ("stroke", LineColour), ("stroke-width", link.Style == FlowStyle.Thick ? "3" : "1.5"));
        if (link.Words.Length > 0)
        {
            line.Add(new XAttribute("data-label", DiagramText.Written(string.Join(' ', words.Lines))));
        }

        if (link.Style == FlowStyle.Dotted)
        {
            line.Add(new XAttribute("stroke-dasharray", "5 4"));
        }

        if (link.StartsWithHead)
        {
            line.Add(new XAttribute("marker-start", "url(#flow-mk-arrow-s)"));
        }

        if (link.EndsWithHead)
        {
            line.Add(new XAttribute("marker-end", "url(#flow-mk-arrow)"));
        }

        _links.Add(line);
    }

    /// <summary>The words of a link, in a frame on it.</summary>
    public void Words(string from, string to, BrokenWords words, DiagramPoint middle)
    {
        var (width, height) = FlowSizes.LabelOf(words);
        var label = Element("g", ("class", "edge-label"), ("data-from", from), ("data-to", to), ("data-label", DiagramText.Written(string.Join(' ', words.Lines))));
        var (x, y) = (width / 2d, height / 2d);
        label.Add(Rectangle(middle.X - x, middle.Y - y, middle.X + x, middle.Y + y, 11, "var(--bg)", LineColour, 1.25));
        Write(label, words, middle.X, middle.Y - y + 3, 0.5, FlowSizes.Small, FlowSizes.SmallLine, 500, TextColour);
        _words.Add(label);
    }

    public void Part(FlowPart part, BrokenWords words, DiagramPoint middle, (int Width, int Height) size)
    {
        var node = Element("g", ("class", "node"), ("data-id", part.Id), ("data-shape", FlowShapes.NameOf(part.Shape)));
        var colour = part.Shape is FlowShape.Diamond ? Accent : Plain;
        node.Add(ShapeOf(part.Shape, middle, size, Mix(colour, 11, "--bg"), Mix(colour, 74, "--fg")));
        var top = middle.Y - (words.Lines.Count * FlowShapes.LineHeight / 2d) + (part.Shape == FlowShape.Cylinder ? FlowShapes.CylinderCap / 2 : 0);
        Write(node, words, middle.X + MiddleOf(part.Shape), top, 0.5, FlowShapes.Size, FlowShapes.LineHeight, 500, TextColour);
        _parts.Add(node);
    }

    public XElement Whole(double width, double height)
    {
        var drawing = Root(colours, width, height);
        drawing.Add(Element("defs", Marker("flow", "arrow", 10, "0,1.5 10,6 0,10.5"), Marker("flow", "arrow-s", 0, "10,1.5 0,6 10,10.5")), _groups, _parts, _links);
        drawing.Add(_headings);
        drawing.Add(_words);
        return drawing;
    }

    public static string NameOf(FlowStyle style) => style switch
    {
        FlowStyle.Solid => "solid",
        FlowStyle.Dotted => "dotted",
        FlowStyle.Thick => "thick",
        FlowStyle.Hidden => "hidden",
    };

    // Where the room for words is in a shape that points to one side.
    private static double MiddleOf(FlowShape shape) => shape == FlowShape.Asymmetric ? FlowShapes.Slant / 2 : 0;

    private static IEnumerable<XElement> ShapeOf(FlowShape shape, DiagramPoint middle, (int Width, int Height) size, string fill, string edge)
    {
        var (left, top, right, bottom) = (middle.X - (size.Width / 2d), middle.Y - (size.Height / 2d), middle.X + (size.Width / 2d), middle.Y + (size.Height / 2d));
        var paint = ((string, string)[])[("fill", fill), ("stroke", edge), ("stroke-width", "1.25")];
        var corners = FlowShapes.CornersOf(shape, size.Width, size.Height);
        return corners.Length > 0
            ? [Element("polygon", [("points", string.Join(' ', corners.Select(c => $"{Number(middle.X + c.X)},{Number(middle.Y + c.Y)}"))), .. paint])]
            : shape switch
            {
                FlowShape.Circle => [Circle(0)],
                FlowShape.DoubleCircle => [Circle(0), Circle(FlowShapes.DoubleRing)],
                FlowShape.Cylinder =>
                [
                    Element("path", [("d", Drum()), .. paint]),
                    Element("ellipse", [("cx", Number(middle.X)), ("cy", Number(top + FlowShapes.CylinderCap)), ("rx", Number(size.Width / 2d)), ("ry", Number(FlowShapes.CylinderCap)), .. paint]),
                ],
                FlowShape.Subroutine => [Box(), Upright(left + FlowShapes.Frame), Upright(right - FlowShapes.Frame)],
                FlowShape.Rectangle or FlowShape.Rounded or FlowShape.Stadium => [Box()],

                // Those with corners.
                FlowShape.Diamond or FlowShape.Hexagon or FlowShape.Parallelogram or FlowShape.ParallelogramAlt or FlowShape.Trapezoid or FlowShape.TrapezoidAlt or FlowShape.Asymmetric => [],
            };

        XElement Box() => Rectangle(left, top, right, bottom, FlowShapes.RoundOf(shape, size.Height), fill, edge, 1.25);

        XElement Circle(double within) => Element("circle", [("cx", Number(middle.X)), ("cy", Number(middle.Y)), ("r", Number((size.Width / 2d) - within)), .. paint]);

        XElement Upright(double x) => Element("line", ("x1", Number(x)), ("y1", Number(top)), ("x2", Number(x)), ("y2", Number(bottom)), ("stroke", edge), ("stroke-width", "1.25"));

        string Drum()
        {
            var (upper, lower) = (top + FlowShapes.CylinderCap, bottom - FlowShapes.CylinderCap);
            var round = $"A{Number(size.Width / 2d)},{Number(FlowShapes.CylinderCap)} 0 0";
            return $"M{Number(left)},{Number(upper)} L{Number(left)},{Number(lower)} {round} 0 {Number(right)},{Number(lower)} L{Number(right)},{Number(upper)} {round} 0 {Number(left)},{Number(upper)} Z";
        }
    }

    private static string Way(IReadOnlyList<DiagramPoint> points)
    {
        var way = new StringBuilder($"M{At(points[0])}");
        for (var i = 1; i < points.Count - 1; i++)
        {
            var (before, corner, after) = (points[i - 1], points[i], points[i + 1]);
            var round = Math.Min(Corner, Math.Min(Far(before, corner), Far(corner, after)) / 2);
            way.Append(CultureInfo.InvariantCulture, $" L{At(Toward(corner, before, round))} Q{At(corner)} {At(Toward(corner, after, round))}");
        }

        return way.Append(CultureInfo.InvariantCulture, $" L{At(points[^1])}").ToString();

        static string At(DiagramPoint point) => $"{Number(point.X)},{Number(point.Y)}";
        static double Far(DiagramPoint a, DiagramPoint b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
        static DiagramPoint Toward(DiagramPoint from, DiagramPoint to, double by) => Far(from, to) is > 0 and var far ? new(from.X + ((to.X - from.X) * by / far), from.Y + ((to.Y - from.Y) * by / far)) : from;
    }
}
