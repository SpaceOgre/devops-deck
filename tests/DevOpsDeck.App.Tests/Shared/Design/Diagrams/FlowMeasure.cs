using System.Globalization;
using System.Xml.Linq;
using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>Where everything of a flowchart's drawing is, read from its elements, and what is wrong with it.</summary>
internal sealed class FlowMeasure
{
    private const double Near = 0.6;

    private readonly Area _whole;
    private readonly List<(string What, XElement Holder, Area Area)> _words = [];
    private readonly Dictionary<string, (Area Box, Area Heading)> _groups;
    private readonly List<(string From, string To, Area Box)> _labels;
    private readonly List<XElement> _drawn;

    public FlowMeasure(XElement drawing)
    {
        var size = drawing.Attribute("viewBox")!.Value.Split(' ').Select(Read).ToList();
        _whole = new(0, 0, size[2], size[3]);
        foreach (var line in drawing.Descendants().Where(e => e.Name.LocalName == "tspan"))
        {
            var text = line.Parent!;
            var y = Number(text, "y") + line.ElementsBeforeSelf().Append(line).Sum(s => Number(s, "dy"));
            var letters = text.Attribute("font-size")!.Value.Contains("xs", StringComparison.Ordinal) ? 12 : 14;
            var width = DiagramPlaces.WidthOf(DiagramText.Shown(line.Value), letters, text.Attribute("font-weight")!.Value == "600");
            var left = Number(line, "x") - (text.Attribute("text-anchor")!.Value == "middle" ? width / 2 : 0);
            _words.Add((line.Value, text.Parent!, Moved(line, new(left, y - (letters * 0.75), left + width, y + (letters * 0.2)))));
        }

        _drawn = [.. Of("node")];
        Parts = _drawn.ToDictionary(n => Data(n, "id"), ShapeOf, StringComparer.Ordinal);
        _groups = Of("subgraph").ToDictionary(g => Data(g, "id"), g =>
        {
            var box = Box(g.Elements().First());
            return (box, box with { Bottom = Number(g.Elements().Last(), "y1") + Shift(g).Y });
        }, StringComparer.Ordinal);
        _labels = [.. Of("edge-label").Select(l => (Data(l, "from"), Data(l, "to"), Box(l.Elements().First())))];
        Links = [.. Of("edge").Select(e => new Link(Data(e, "from"), Data(e, "to"), $"{Data(e, "style")} {e.Attribute("marker-start") is not null}", e.Attribute("data-label") is not null, Seen(e), Corners(e)))];

        IEnumerable<XElement> Of(string name) => drawing.Descendants().Where(e => e.Attribute("class")?.Value == name);
    }

    public Dictionary<string, Shape> Parts { get; }

    public List<Link> Links { get; }

    /// <summary>What is wrong with it, in words.</summary>
    public IEnumerable<string> Faults()
    {
        // Words are in the picture, apart, and in the box of what they belong to.
        foreach (var (i, (what, holder, area)) in _words.Index())
        {
            if (!_whole.Holds(area))
            {
                yield return $"outside the picture: {what}";
            }

            if (_words.Skip(i + 1).Any(w => w.Area.Meets(area)))
            {
                yield return $"words on words: {what}";
            }

            if (holder.Attribute("data-id")?.Value is { } id && !Parts[id].Holds(area))
            {
                yield return $"words out of their part: {what}";
            }

            if (holder.Attribute("class")?.Value == "edge-label" && !_labels.Exists(l => l.Box.Holds(area)))
            {
                yield return $"words out of their frame: {what}";
            }
        }

        // No two things are on each other.
        var things = Parts.Select(p => (Name: p.Key, p.Value.Box)).Concat(_labels.Select(l => (Name: $"words of {l.From} to {l.To}", l.Box))).Concat(_groups.Select(g => (Name: $"heading of {g.Key}", Box: g.Value.Heading))).ToList();
        foreach (var (i, (name, box)) in things.Index())
        {
            foreach (var other in things.Skip(i + 1).Where(o => o.Box.Meets(box)))
            {
                yield return $"{name} on {other.Name}";
            }

            foreach (var (group, _) in _groups.Where(g => g.Value.Box.Meets(box) && !g.Value.Box.Holds(box)))
            {
                yield return $"{name} on the edge of {group}";
            }
        }

        foreach (var (i, (group, (box, _))) in _groups.Index())
        {
            foreach (var (other, _) in _groups.Skip(i + 1).Where(g => g.Value.Box.Meets(box) && !g.Value.Box.Holds(box) && !box.Holds(g.Value.Box)))
            {
                yield return $"{group} on the edge of {other}";
            }
        }

        foreach (var link in Links)
        {
            var name = $"{link.From} to {link.To}";
            if (link.Pieces.Any(p => Math.Abs(p.A.X - p.B.X) > Near && Math.Abs(p.A.Y - p.B.Y) > Near))
            {
                yield return $"a slanted link: {name}";
            }

            if (!Reaches(link.From, link.Points[0]) || !Reaches(link.To, link.Points[^1]))
            {
                yield return $"a link that does not reach its ends: {name}";
            }

            foreach (var (part, _) in Parts.Where(p => link.Pieces.Any(s => IsCrossed(p.Value, s))))
            {
                yield return $"a link through {part}: {name}";
            }

            // Its own words lie on it, and those of no other.
            var on = _labels.Where(l => link.Pieces.Any(p => Around(p).Meets(l.Box))).ToList();
            if (on.Count != (link.HasWords ? 1 : 0) || on.Exists(l => l.From != link.From || l.To != link.To))
            {
                yield return $"a link beside its words or through others: {name}";
            }
        }

        // Two links meet only where they cross. Those that look the same may leave a part together, and once apart they stay so.
        foreach (var (i, link) in Links.Index())
        {
            foreach (var other in Links.Skip(i + 1).Where(o => AreAlong(link, o)))
            {
                yield return $"two links along each other: {link.From} to {link.To} and {other.From} to {other.To}";
            }
        }

        static bool IsCrossed(Shape shape, (DiagramPoint A, DiagramPoint B) piece)
        {
            // Where the piece could be in it, every other pixel, as far in as a line is wide.
            var length = Math.Abs(piece.A.X - piece.B.X) + Math.Abs(piece.A.Y - piece.B.Y);
            if (!Around(piece).Meets(shape.Box))
            {
                return false;
            }

            for (var at = 0d; at <= length; at += 2)
            {
                var by = length == 0 ? 0 : at / length;
                if (shape.Depth(new(piece.A.X + ((piece.B.X - piece.A.X) * by), piece.A.Y + ((piece.B.Y - piece.A.Y) * by))) > 1.5)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>What is not in exactly the groups it should be in.</summary>
    public IEnumerable<string> Misplaced(IReadOnlyDictionary<string, List<string>> around) =>
        from thing in around
        let box = Parts.TryGetValue(thing.Key, out var part) ? part.Box : _groups[thing.Key].Box
        from g in _groups
        where g.Key != thing.Key && !around.GetValueOrDefault(g.Key, []).Contains(thing.Key) && g.Value.Box.Holds(box) != thing.Value.Contains(g.Key)
        select $"{thing.Key} is {(thing.Value.Contains(g.Key) ? "not " : string.Empty)}in {g.Key}";

    /// <summary>A link in one form, to compare: "A &lt;..&gt; B: words" is dotted with a head at both ends.</summary>
    public static string Say(string from, string look, string to, string words) => $"{from} {look} {to}{(words.Length > 0 ? $": {words}" : string.Empty)}";

    /// <summary>The links as they look, by their dashes, width, heads and the words that are written on them; those between the same two in any order.</summary>
    public IEnumerable<string> Says()
    {
        var written = _labels.ToList();
        foreach (var link in Links)
        {
            // Its own words lie on it (Faults).
            var words = string.Empty;
            if (written.FindIndex(l => link.Pieces.Any(p => Around(p).Meets(l.Box))) is >= 0 and var i)
            {
                words = string.Join(' ', _words.Where(w => w.Holder.Attribute("class")?.Value == "edge-label" && written[i].Box.Holds(w.Area)).OrderBy(w => w.Area.Top).Select(w => System.Net.WebUtility.HtmlDecode(w.What)));
                written.RemoveAt(i);
            }

            yield return Say(link.From, link.Seen, link.To, words);
        }
    }

    /// <summary>A part as it looks: its shape and its words, a "/" between their lines.</summary>
    public IEnumerable<string> Named() => _drawn.Select(n => $"{Data(n, "id")} {Data(n, "shape")} {string.Join('/', n.Descendants().Where(e => e.Name.LocalName == "tspan").Select(t => System.Net.WebUtility.HtmlDecode(t.Value)))}");

    /// <summary>The groups around a part, by where it stands.</summary>
    public IEnumerable<string> Around(string part) => _groups.Where(g => g.Value.Box.Holds(Parts[part].Box)).Select(g => g.Key);

    /// <summary>How often two links cross.</summary>
    public int Crossings() => Links.Index().Sum(l => Links.Skip(l.Index + 1).Sum(o => l.Item.Pieces.Sum(p => o.Pieces.Count(q => Around(p, 0).Crosses(Around(q, 0))))));

    private static string Seen(XElement edge) =>
        $"{(edge.Attribute("marker-start") is null ? string.Empty : "<")}{(edge.Attribute("stroke-dasharray") is not null ? ".." : Number(edge, "stroke-width") > 2 ? "==" : "--")}{(edge.Attribute("marker-end") is null ? string.Empty : ">")}";

    private bool Reaches(string name, DiagramPoint point) =>
        Parts.TryGetValue(name, out var part) ? Math.Abs(part.Depth(point)) < 1.5 : _groups[name].Box.Depth(point) is > -Near and < Near;

    private static bool AreAlong(Link one, Link other)
    {
        var (left, right) = (one.Points, other.Points);
        if (one.From == other.From && one.Look == other.Look)
        {
            (left, right) = ([.. left], [.. right]);
            while (left.Count > 1 && right.Count > 1 && Far(left[0], right[0]) < Near)
            {
                // The shorter of the first two pieces, if both go the same way, is one they have together.
                var (a, b) = (Far(left[0], left[1]), Far(right[0], right[1]));
                var (shorter, longer) = a <= b ? (left, right) : (right, left);
                if (Far(shorter[1], longer[1]) > Math.Abs(a - b) + Near)
                {
                    break;
                }

                shorter.RemoveAt(0);
                longer[0] = shorter[0];
                if (Far(longer[0], longer[1]) < Near)
                {
                    longer.RemoveAt(0);
                }
            }
        }

        return left.Zip(left.Skip(1)).Any(p => right.Zip(right.Skip(1)).Any(q => AreAlong(p, q)));

        static double Far(DiagramPoint a, DiagramPoint b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
    }

    private static bool AreAlong((DiagramPoint A, DiagramPoint B) one, (DiagramPoint A, DiagramPoint B) other)
    {
        var (p, q) = (Around(one, 0), Around(other, 0));
        return (p.IsFlat == q.IsFlat || p.IsDot || q.IsDot) && Math.Abs(p.IsFlat ? p.Top - q.Top : p.Left - q.Left) < 4
            && Math.Min(p.IsFlat ? p.Right : p.Bottom, p.IsFlat ? q.Right : q.Bottom) - Math.Max(p.IsFlat ? p.Left : p.Top, p.IsFlat ? q.Left : q.Top) > 1;
    }

    private static Area Around((DiagramPoint A, DiagramPoint B) piece, double room = 1) =>
        new(Math.Min(piece.A.X, piece.B.X) - room, Math.Min(piece.A.Y, piece.B.Y) - room, Math.Max(piece.A.X, piece.B.X) + room, Math.Max(piece.A.Y, piece.B.Y) + room);

    // "M a L b Q corner c L d": where it starts, its corners and where it ends.
    private static List<DiagramPoint> Corners(XElement path)
    {
        var by = Shift(path);
        var ways = path.Attribute("d")!.Value.Split(['M', 'L', 'Q'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => p.Split(' ')).ToList();
        return [.. ((string[])[ways[0][0], .. ways.Where(w => w.Length == 2).Select(w => w[0]), ways[^1][0]]).Select(p => p.Split(',')).Select(p => new DiagramPoint(Read(p[0]) + by.X, Read(p[1]) + by.Y))];
    }

    private static Shape ShapeOf(XElement node)
    {
        var first = node.Elements().First();
        var by = Shift(first);
        switch (first.Name.LocalName)
        {
            case "rect":
                return new Rounded(Box(first), Math.Min(Number(first, "rx"), Math.Min(Number(first, "width"), Number(first, "height")) / 2));
            case "circle":
                var (x, y, r) = (Number(first, "cx") + by.X, Number(first, "cy") + by.Y, Number(first, "r"));
                return new Rounded(new(x - r, y - r, x + r, y + r), r);
            case "polygon":
                return new Cornered(first.Attribute("points")!.Value.Split(' ').Select(p => p.Split(',')).Select(p => new DiagramPoint(Read(p[0]) + by.X, Read(p[1]) + by.Y)).ToList());
            default:
                var lid = node.Elements().First(e => e.Name.LocalName == "ellipse");
                var (width, cap, middle, top) = (Number(lid, "rx"), Number(lid, "ry"), Number(lid, "cx") + by.X, Number(lid, "cy") + by.Y);
                var bottom = Read(first.Attribute("d")!.Value.Split('L')[1].Split(' ')[0].Split(',')[1]) + by.Y;
                return new Drum(middle, width, cap, top, bottom);
        }
    }

    private static Area Box(XElement box) => Moved(box, new(Number(box, "x"), Number(box, "y"), Number(box, "x") + Number(box, "width"), Number(box, "y") + Number(box, "height")));

    private static Area Moved(XElement part, Area area) => Shift(part) is var (x, y) ? new(area.Left + x, area.Top + y, area.Right + x, area.Bottom + y) : area;

    private static DiagramPoint Shift(XElement part) => part.Ancestors().Select(a => a.Attribute("transform")?.Value).OfType<string>().Select(t => t[10..^1].Split(',')).Aggregate(new DiagramPoint(0, 0), (sum, t) => new(sum.X + Read(t[0]), sum.Y + Read(t[1])));

    private static string Data(XElement element, string name) => element.Attribute("data-" + name)!.Value;

    private static double Number(XElement element, string name) => element.Attribute(name)?.Value is { } value ? Read(value) : 0;

    private static double Read(string number) => double.Parse(number, CultureInfo.InvariantCulture);

    internal readonly record struct Area(double Left, double Top, double Right, double Bottom)
    {
        public double MiddleX => (Left + Right) / 2;

        public double MiddleY => (Top + Bottom) / 2;

        public bool IsFlat => Bottom - Top < Right - Left;

        public bool IsDot => Bottom - Top < Near && Right - Left < Near;

        public bool Meets(Area other) => Left < other.Right - Near && other.Left < Right - Near && Top < other.Bottom - Near && other.Top < Bottom - Near;

        public bool Holds(Area other) => other.Left >= Left - Near && other.Right <= Right + Near && other.Top >= Top - Near && other.Bottom <= Bottom + Near;

        public bool Crosses(Area other) => IsFlat != other.IsFlat && Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;

        /// <summary>How far in a point is; less than 0 outside.</summary>
        public double Depth(DiagramPoint point) => Math.Min(Math.Min(point.X - Left, Right - point.X), Math.Min(point.Y - Top, Bottom - point.Y));
    }

    internal sealed record Link(string From, string To, string Look, bool HasWords, string Seen, List<DiagramPoint> Points)
    {
        public IEnumerable<(DiagramPoint A, DiagramPoint B)> Pieces => Points.Zip(Points.Skip(1));
    }

    /// <summary>The outline of a part.</summary>
    internal abstract record Shape(Area Box)
    {
        /// <summary>How far in a point is, up or down or to a side; less than 0 outside.</summary>
        public abstract double Depth(DiagramPoint point);

        public bool Holds(Area area) => ((DiagramPoint[])[new(area.Left, area.Top), new(area.Right, area.Top), new(area.Left, area.Bottom), new(area.Right, area.Bottom)]).All(p => Depth(p) > -Near);
    }

    private sealed record Rounded(Area Box, double Round) : Shape(Box)
    {
        public override double Depth(DiagramPoint point)
        {
            var (x, y) = (Math.Abs(point.X - Box.MiddleX) - ((Box.Right - Box.Left) / 2) + Round, Math.Abs(point.Y - Box.MiddleY) - ((Box.Bottom - Box.Top) / 2) + Round);
            return Round - Math.Sqrt(Math.Pow(Math.Max(x, 0), 2) + Math.Pow(Math.Max(y, 0), 2)) - Math.Min(Math.Max(x, y), 0);
        }
    }

    private sealed record Cornered(List<DiagramPoint> Points) : Shape(new Area(Points.Min(p => p.X), Points.Min(p => p.Y), Points.Max(p => p.X), Points.Max(p => p.Y)))
    {
        public override double Depth(DiagramPoint point)
        {
            var edges = Points.Zip(Points.Skip(1).Append(Points[0])).ToList();
            var far = edges.Min(e =>
            {
                var (x, y) = (e.Second.X - e.First.X, e.Second.Y - e.First.Y);
                var by = Math.Clamp((((point.X - e.First.X) * x) + ((point.Y - e.First.Y) * y)) / ((x * x) + (y * y)), 0, 1);
                return Math.Sqrt(Math.Pow(e.First.X + (x * by) - point.X, 2) + Math.Pow(e.First.Y + (y * by) - point.Y, 2));
            });
            var isIn = edges.Count(e => e.First.Y > point.Y != e.Second.Y > point.Y && point.X < ((e.Second.X - e.First.X) * (point.Y - e.First.Y) / (e.Second.Y - e.First.Y)) + e.First.X) % 2 == 1;
            return isIn ? far : -far;
        }
    }

    private sealed record Drum(double Middle, double Width, double Cap, double Upper, double Lower) : Shape(new Area(Middle - Width, Upper - Cap, Middle + Width, Lower + Cap))
    {
        public override double Depth(DiagramPoint point)
        {
            var aside = Width - Math.Abs(point.X - Middle);
            var cap = Cap * Math.Sqrt(Math.Max(0, 1 - Math.Pow((point.X - Middle) / Width, 2)));
            return Math.Min(aside, Math.Min(point.Y - Upper + cap, Lower + cap - point.Y));
        }
    }
}
