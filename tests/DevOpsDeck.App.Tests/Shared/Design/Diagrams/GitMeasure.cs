using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>Where everything of a git graph's drawing is and what it says, read from its elements, and what is wrong with it.</summary>
internal sealed partial class GitMeasure
{
    private const double Near = 0.6;

    private readonly Area _whole;
    private readonly List<(string What, XElement Holder, Area Area)> _words = [];
    private readonly List<(string What, XElement Holder, Area Area)> _frames;
    private readonly List<Commit> _commits;
    private readonly List<Link> _links;

    public GitMeasure(XElement drawing)
    {
        var size = drawing.Attribute("viewBox")!.Value.Split(' ').Select(Read).ToList();
        _whole = new(0, 0, size[2], size[3]);
        foreach (var line in drawing.Descendants().Where(e => e.Name.LocalName == "tspan"))
        {
            var text = line.Parent!;
            var y = Number(text, "y") + line.ElementsBeforeSelf().Append(line).Sum(s => Number(s, "dy"));
            var width = DiagramPlaces.WidthOf(DiagramText.Shown(line.Value), 12, text.Attribute("font-weight")!.Value == "600");
            var left = Number(line, "x") - (text.Attribute("text-anchor")!.Value == "middle" ? width / 2 : 0);
            _words.Add((line.Value, text, Moved(line, new(left, y - 9, left + width, y + 2.4))));
        }

        Lanes = [.. Of("gitgraph-branch").Select(b => (Said(b.Elements().Last()), Box(b.Elements().First())))];
        _commits = [.. Of("commit").Select(c => new Commit(Data(c, "branch"), Data(c, "type"), Box(c.Elements().First()), [.. c.Elements().Where(e => e.Name.LocalName == "text").Select(t => (Said(t), t.ElementsBeforeSelf().LastOrDefault(e => e.Name.LocalName is "polygon" or "text")?.Name.LocalName == "polygon"))]))];
        _frames = [.. Of("commit").Elements().Where(e => e.Name.LocalName == "polygon").Concat(Of("gitgraph-branch").Elements().Where(e => e.Name.LocalName == "rect")).Select(f => (f.Name.LocalName, f, Box(f)))];
        _links = [.. Of("gitgraph-link").Select(l => new Link(int.Parse(Data(l, "from"), CultureInfo.InvariantCulture), int.Parse(Data(l, "to"), CultureInfo.InvariantCulture), Data(l, "kind"), Corners(l)))];
        Colours = Of("gitgraph-link").Select(l => l.Attribute("stroke")!.Value).ToList();

        IEnumerable<XElement> Of(string name) => drawing.Descendants().Where(e => e.Attribute("class")?.Value == name);
    }

    public List<(string Name, Area Box)> Lanes { get; }

    public IReadOnlyList<string> Colours { get; }

    public IEnumerable<DiagramPoint> Dots => _commits.Select(c => c.Dot.Middle);

    /// <summary>
    /// Each commit as "branch|look|name|tags|lines", a line by the number of the commit it comes from, without spaces, as words may
    /// be broken there.
    /// </summary>
    public List<string> Says() => [.. _commits.Select((c, i) => $"{Close(c.Branch)}|{c.Look}|{string.Concat(c.Words.Where(w => !w.IsTag).Select(w => w.Text))}|{string.Join(',', c.Words.Where(w => w.IsTag).Select(w => w.Text))}|{string.Join(',', _links.Where(l => l.To == i).Select(l => $"{l.From}{l.Kind}").Order(StringComparer.Ordinal))}")];

    /// <summary>What is wrong with it, in words.</summary>
    public IEnumerable<string> Faults(string way)
    {
        var dots = _commits.Select((c, i) => (What: $"commit {i}", Area: c.Dot)).ToList();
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

            foreach (var dot in dots.Where(d => d.Area.Meets(area)))
            {
                yield return $"words on {dot.What}: {what}";
            }

            // Words stand in the frame drawn right before them, or in none.
            var own = holder.ElementsBeforeSelf().LastOrDefault(e => e.Name.LocalName is "polygon" or "rect" or "text");
            foreach (var frame in _frames.Where(f => f.Holder == own ? !f.Area.Holds(area) : f.Area.Meets(area)))
            {
                yield return $"words on the edge of a {frame.What}: {what}";
            }
        }

        var things = dots.Concat(_frames.Select(f => (f.What, f.Area))).ToList();
        foreach (var (i, (what, area)) in things.Index())
        {
            foreach (var other in things.Skip(i + 1).Where(t => t.Area.Meets(area)))
            {
                yield return $"{what} on {other.What}";
            }
        }

        foreach (var (i, link) in _links.Index())
        {
            var name = $"{link.Kind} from {link.From} to {link.To}";
            if (link.Pieces.Any(p => Math.Abs(p.A.X - p.B.X) > Near && Math.Abs(p.A.Y - p.B.Y) > Near))
            {
                yield return $"a slanted line: {name}";
            }

            if (!IsSame(link.Points[0], _commits[link.From].Dot.Middle) || !IsSame(link.Points[^1], _commits[link.To].Dot.Middle))
            {
                yield return $"a line that does not reach its ends: {name}";
            }

            foreach (var (what, _) in things.Concat(_words.Select(w => (w.What, w.Area))).Where(t => !IsSame(t.Area.Middle, link.Points[0]) && !IsSame(t.Area.Middle, link.Points[^1]) && link.Pieces.Any(p => Around(p).Meets(t.Area))))
            {
                yield return $"a line through {what}: {name}";
            }

            // No line goes farther aside than its ends are, so none crosses its own branch.
            var (first, end) = (Aside(link.Points[0]), Aside(link.Points[^1]));
            if (link.Points.Any(p => Aside(p) < Math.Min(first, end) - Near || Aside(p) > Math.Max(first, end) + Near))
            {
                yield return $"a line that goes round: {name}";
            }

            foreach (var other in _links.Skip(i + 1).Where(o => link.Kind == "fork" && o.Kind == "fork" && o.From == link.From && o.Pieces.Any(p => link.Pieces.Any(q => Crosses(p, q) || Crosses(q, p)))))
            {
                yield return $"two branches that cross where they start: {name} and to {other.To}";
            }

            // Lines that leave one commit or come to one may do so together.
            foreach (var other in _links.Skip(i + 1).Where(o => o.From != link.From && o.To != link.To && o.Pieces.Any(p => link.Pieces.Any(q => RunsAlong(p, q)))))
            {
                yield return $"two lines as one: {name} and {other.Kind} from {other.From} to {other.To}";
            }
        }

        foreach (var (i, commit) in _commits.Index())
        {
            var (at, last) = (Far(commit.Dot.Middle), i == 0 ? double.MinValue : Far(_commits[i - 1].Dot.Middle));
            if (at < last + 30)
            {
                yield return $"commit {i} is not clearly after the one before";
            }

            if (Lanes.Count > 0 && Lanes.Find(l => l.Name == Close(commit.Branch)).Box is var box && (Math.Abs(Aside(box.Middle) - Aside(commit.Dot.Middle)) > Near || Far(box.Middle) >= at))
            {
                yield return $"commit {i} is not on its branch";
            }
        }

        if (!Lanes.Select(l => Aside(l.Box.Middle)).SequenceEqual(Lanes.Select(l => Aside(l.Box.Middle)).Order()))
        {
            yield return "the branches are not in their order";
        }

        double Far(DiagramPoint p) => way switch { "TB" => p.Y, "BT" => -p.Y, _ => p.X };
        double Aside(DiagramPoint p) => way is "TB" or "BT" ? p.X : p.Y;
    }

    public static string Close(string words) => string.Concat(words.Where(c => !char.IsWhiteSpace(c)));

    private static string Said(XElement text) => Close(string.Concat(text.Elements().Select(t => DiagramText.Shown(t.Value))));

    private static bool IsSame(DiagramPoint a, DiagramPoint b) => Math.Abs(a.X - b.X) <= Near && Math.Abs(a.Y - b.Y) <= Near;

    private static Area Around((DiagramPoint A, DiagramPoint B) p) => new(Math.Min(p.A.X, p.B.X) - 1, Math.Min(p.A.Y, p.B.Y) - 1, Math.Max(p.A.X, p.B.X) + 1, Math.Max(p.A.Y, p.B.Y) + 1);

    // One to the side and one up or down, each through the middle of the other.
    private static bool Crosses((DiagramPoint A, DiagramPoint B) level, (DiagramPoint A, DiagramPoint B) upright) =>
        IsWithin(upright.A.X, level.A.X, level.B.X) && IsWithin(level.A.Y, upright.A.Y, upright.B.Y);

    private static bool IsWithin(double at, double a, double b) => at > Math.Min(a, b) + Near && at < Math.Max(a, b) - Near;

    private static bool RunsAlong((DiagramPoint A, DiagramPoint B) p, (DiagramPoint A, DiagramPoint B) q)
    {
        var (a, b) = (Around(p), Around(q));
        var (wide, high) = (Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left), Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top));
        return wide > 0 && high > 0 && Math.Max(wide, high) > 4;
    }

    // With the corners as they were before they were made round.
    private static List<DiagramPoint> Corners(XElement line)
    {
        var way = line.Attribute("d")!.Value;
        List<DiagramPoint> points = [At(Start().Match(way)), .. Round().Matches(way).Select(At), At(Last().Match(way))];
        return [.. points.Select(p => new DiagramPoint(p.X + Shift(line).X, p.Y + Shift(line).Y))];

        static DiagramPoint At(Match m) => new(Read(m.Groups[1].Value), Read(m.Groups[2].Value));
    }

    private static Area Box(XElement shape)
    {
        var area = shape.Name.LocalName switch
        {
            "rect" => new Area(Number(shape, "x"), Number(shape, "y"), Number(shape, "x") + Number(shape, "width"), Number(shape, "y") + Number(shape, "height")),
            "circle" => new Area(Number(shape, "cx") - Number(shape, "r"), Number(shape, "cy") - Number(shape, "r"), Number(shape, "cx") + Number(shape, "r"), Number(shape, "cy") + Number(shape, "r")),
            _ => Of([.. shape.Attribute("points")!.Value.Split(' ').Select(p => p.Split(',')).Select(p => new DiagramPoint(Read(p[0]), Read(p[1])))]),
        };
        return Moved(shape, area);

        static Area Of(List<DiagramPoint> points) => new(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
    }

    private static Area Moved(XElement element, Area area) => Shift(element) is var (x, y) ? new(area.Left + x, area.Top + y, area.Right + x, area.Bottom + y) : area;

    // Only a test moves things.
    private static DiagramPoint Shift(XElement element)
    {
        var moves = element.Ancestors().Select(a => a.Attribute("transform")?.Value).OfType<string>().Select(t => t["translate(".Length..^1].Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)).ToList();
        return new(moves.Sum(m => Read(m[0])), moves.Sum(m => Read(m[1])));
    }

    private static string Data(XElement element, string name) => element.Attribute("data-" + name)!.Value;

    private static double Number(XElement element, string name) => Read(element.Attribute(name)?.Value ?? "0");

    private static double Read(string number) => double.Parse(number, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^M([\d.-]+),([\d.-]+)")]
    private static partial Regex Start();

    [GeneratedRegex(@"Q([\d.-]+),([\d.-]+)")]
    private static partial Regex Round();

    [GeneratedRegex(@"L([\d.-]+),([\d.-]+)$")]
    private static partial Regex Last();

    internal readonly record struct Area(double Left, double Top, double Right, double Bottom)
    {
        public DiagramPoint Middle => new((Left + Right) / 2, (Top + Bottom) / 2);

        public bool Meets(Area other) => Left < other.Right - Near && other.Left < Right - Near && Top < other.Bottom - Near && other.Top < Bottom - Near;

        public bool Holds(Area other) => other.Left >= Left - Near && other.Right <= Right + Near && other.Top >= Top - Near && other.Bottom <= Bottom + Near;
    }

    private sealed record Commit(string Branch, string Look, Area Dot, List<(string Text, bool IsTag)> Words);

    private sealed record Link(int From, int To, string Kind, List<DiagramPoint> Points)
    {
        public IEnumerable<(DiagramPoint A, DiagramPoint B)> Pieces => Points.Zip(Points.Skip(1));
    }
}
