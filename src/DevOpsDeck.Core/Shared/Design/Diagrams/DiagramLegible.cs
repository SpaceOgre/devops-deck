using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Whether every word of a drawing can be read: no other word lies on it, nothing is drawn over it, and no edge of anything
/// runs through it. It looks at all shapes in the order they are drawn, whatever they are a part of.
/// </summary>
internal static class DiagramLegible
{
    // How far something may reach into the space of a word: letters seldom fill it.
    private const double Slack = 2;

    // What is pale and runs behind words: lines up from a date, and the edge of a box around some of a sequence.
    private static readonly string[] _behind = ["drop-line", "gantt-axis", "actor-box"];

    private static readonly string[] _links = ["edge", "class-relationship", "er-relationship", "req-relation"];

    /// <summary>Whether all words among <paramref name="shapes"/> can be read.</summary>
    public static bool IsAll(IReadOnlyList<PlacedShape> shapes)
    {
        var outlines = shapes.Index().Where(s => s.Item.Shape is DiagramOutline o && (o.Fill is not null || o.Pen is not null)).Select(s => new Drawn(s.Index, (DiagramOutline)s.Item.Shape, s.Item.From)).ToList();
        var words = shapes.Index().Where(s => s.Item.Shape is DiagramWords).Select(s => (At: s.Index, s.Item.From, Area: Area.Of(s.Item.Shape))).ToList();
        for (var i = 0; i < words.Count; i++)
        {
            var (at, from, area) = words[i];
            if (words.Skip(i + 1).Any(w => w.Area.Meets(area)) || outlines.Exists(o => o.Area.Meets(area) && Spoils(o, at, from, area)))
            {
                return false;
            }
        }

        return true;

        bool Spoils(Drawn outline, int at, XElement from, Area area)
        {
            if (outline.At > at)
            {
                return outline.Shape.Fill is not null ? outline.Crosses(area) || outline.IsAround(area) : !IsBehind(outline.From, from) && outline.Crosses(area);
            }

            // What lies between the two hides the edge.
            return !IsBehind(outline.From, from) && outline.Crosses(area)
                && !outlines.Exists(o => o.At > outline.At && o.At < at && o.Shape.Fill is not null && o.Area.Meets(area) && !o.Crosses(area) && o.IsAround(area));
        }
    }

    // A line into a group may run through its heading, which stands in the drawing itself and not in the group.
    private static bool IsBehind(XElement line, XElement words) =>
        Array.Exists(_behind, b => Is(line, b)) || (words.Parent?.Attribute("class") is null && Array.Exists(_links, l => Is(line, l)));

    private static bool Is(XElement element, string name) => Has(element, name) || (element.Parent is { } parent && Has(parent, name));

    private static bool Has(XElement element, string name) => element.Attribute("class")?.Value.Split(' ').Contains(name) == true;

    private readonly record struct Area(double Left, double Top, double Right, double Bottom)
    {
        public DiagramPoint Middle => new((Left + Right) / 2, (Top + Bottom) / 2);

        public static Area Of(DiagramShape shape) => DiagramPlaces.BoundsOf(shape) is var (left, top, right, bottom) ? new(left + Slack, top + Slack, right - Slack, bottom - Slack) : default;

        public static Area Of(DiagramPoint[] points) => new(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));

        public bool Meets(Area other) => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;

        // Whether a straight piece goes through it.
        public bool IsCutBy(DiagramPoint a, DiagramPoint b)
        {
            var (from, to) = (0d, 1d);
            return Cut(a.X, b.X - a.X, Left, Right, ref from, ref to) && Cut(a.Y, b.Y - a.Y, Top, Bottom, ref from, ref to);
        }

        private static bool Cut(double start, double by, double low, double high, ref double from, ref double to)
        {
            if (Math.Abs(by) < 1e-9)
            {
                return start > low && start < high;
            }

            var (first, last) = ((low - start) / by, (high - start) / by);
            from = Math.Max(from, Math.Min(first, last));
            to = Math.Min(to, Math.Max(first, last));
            return from < to;
        }
    }

    // An outline where it is drawn: moved, and turned if it is the head of a line.
    private sealed class Drawn
    {
        private readonly DiagramPoint[] _points;

        public Drawn(int at, DiagramOutline shape, XElement from)
        {
            (At, Shape, From) = (at, shape, from);
            var (sin, cos) = Math.SinCos(shape.Turn * Math.PI / 180);
            _points = [.. shape.Points.Select(p => new DiagramPoint(shape.Offset.X + (p.X * cos) - (p.Y * sin), shape.Offset.Y + (p.X * sin) + (p.Y * cos)))];
            Area = Area.Of(_points);
        }

        public int At { get; }

        public DiagramOutline Shape { get; }

        public XElement From { get; }

        public Area Area { get; }

        public bool Crosses(Area area) => _points.Skip(1).Zip(_points, (b, a) => area.IsCutBy(a, b)).Any(cuts => cuts);

        public bool IsAround(Area area) => DiagramPath.Holds(_points, area.Middle);
    }
}
