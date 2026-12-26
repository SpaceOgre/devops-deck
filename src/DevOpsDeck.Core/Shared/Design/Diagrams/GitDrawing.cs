using System.Xml.Linq;
using static DevOpsDeck.App.Shared.Design.Diagrams.DiagramElements;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Writes a git graph, with the classes and notes that <see cref="DiagramFacts"/> and <see cref="DiagramPlaces"/> know. Each kind
/// of thing has a layer, so a later one lies on those before: a branch's own line on those that leave it.
/// </summary>
internal sealed class GitDrawing(DiagramColours colours)
{
    private const string Inside = "var(--bg)";

    private readonly XElement _lanes = Group();
    private readonly XElement _forks = Group();
    private readonly XElement _others = Group();
    private readonly XElement _own = Group();
    private readonly XElement _names = Group();
    private readonly XElement _commits = Group();

    public static string NameOf(GitMark mark) => mark switch
    {
        GitMark.Normal => "normal",
        GitMark.Reverse => "reverse",
        GitMark.Highlight => "highlight",
        GitMark.Merge => "merge",
        GitMark.CherryPick => "cherry-pick",
    };

    public static string NameOf(GitTie tie) => tie switch
    {
        GitTie.Lane => "lane",
        GitTie.Fork => "fork",
        GitTie.Merge => "merge",
        GitTie.CherryPick => "cherry-pick",
    };

    /// <summary>The pale line that shows how a branch goes on.</summary>
    public void Lane(int lane, IReadOnlyList<DiagramPoint> points) =>
        _lanes.Add(Element("path", ("class", "gitgraph-lane"), ("d", Way(points)), ("fill", "none"), ("stroke", Mix(ColourOf(lane), 45, "--bg")), ("stroke-width", "1"), ("stroke-dasharray", "2 4")));

    /// <summary>A branch's name in its frame.</summary>
    public void Name(int lane, BrokenWords name, DiagramPoint middle)
    {
        var (width, height) = GitSizes.NameOf(name);
        var box = Element("g", ("class", "gitgraph-branch"));
        box.Add(Rectangle(middle.X - (width / 2), middle.Y - (height / 2), middle.X + (width / 2), middle.Y + (height / 2), 6, Mix(ColourOf(lane), 18, "--bg"), Strong(lane), 1.25));
        Write(box, name, middle.X, middle.Y - (name.Lines.Count * GitSizes.LineHeight / 2d), 0.5, GitSizes.Letters, GitSizes.LineHeight, 600, TextColour);
        _names.Add(box);
    }

    /// <summary>A line from a commit to a later one, with round corners. That of a cherry-pick is dashed, as it is no part of the history.</summary>
    public void Link(GitLink link, int to, int lane, IReadOnlyList<DiagramPoint> points)
    {
        var line = Element("path", ("class", "gitgraph-link"), ("data-from", $"{link.From}"), ("data-to", $"{to}"), ("data-kind", NameOf(link.Tie)), ("d", Way(points)), ("fill", "none"), ("stroke", Strong(lane)), ("stroke-width", link.Tie == GitTie.CherryPick ? "1.5" : "2.5"));
        if (link.Tie == GitTie.CherryPick)
        {
            line.Add(new XAttribute("stroke-dasharray", "5 4"));
        }

        var layer = link.Tie switch
        {
            GitTie.Lane => _own,
            GitTie.Fork => _forks,
            GitTie.Merge or GitTie.CherryPick => _others,
        };
        layer.Add(line);
    }

    public void Commit(int index, GitCommit commit, string branch, GitSizes sizes, DiagramPoint middle, bool isUpright)
    {
        var drawn = Element("g", ("class", "commit"), ("data-index", $"{index}"), ("data-branch", branch), ("data-type", NameOf(commit.Mark)));
        drawn.Add(MarkOf(commit.Mark, middle.X, middle.Y, Strong(commit.Lane)));
        var beside = middle.X + GitSizes.Dot + GitSizes.Room;
        if (sizes.Name is { } name)
        {
            var height = name.Lines.Count * GitSizes.LineHeight;
            Write(drawn, name, isUpright ? beside : middle.X, isUpright ? middle.Y - (height / 2d) : middle.Y + GitSizes.Dot + GitSizes.Room, isUpright ? 0 : 0.5, GitSizes.Letters, GitSizes.LineHeight, 500, TextColour);
            beside += name.Width + GitSizes.Room;
        }

        // From the top in the order of the text.
        var left = isUpright ? beside : middle.X - (sizes.TagsWidth / 2);
        var top = isUpright ? middle.Y - (sizes.TagsHeight / 2d) : middle.Y - GitSizes.Dot - GitSizes.Room - sizes.TagsHeight;
        foreach (var tag in sizes.Tags)
        {
            Tag(drawn, tag, left, top, left + sizes.TagsWidth);
            top += GitSizes.HeightOf(tag) + GitSizes.Room;
        }

        _commits.Add(drawn);
    }

    public XElement Whole(double width, double height)
    {
        var drawing = Root(colours, width, height);
        drawing.Add(_lanes, _forks, _others, _own, _names, _commits);
        return drawing;
    }

    private static string ColourOf(int lane) => Palette[lane % Palette.Length];

    // Strong enough beside the background in both themes.
    private static string Strong(int lane) => Mix(ColourOf(lane), 68, "--fg");

    private static void Tag(XElement commit, BrokenWords words, double left, double top, double right)
    {
        var bottom = top + GitSizes.HeightOf(words);
        var middle = (top + bottom) / 2;
        var corners = string.Join(' ', ((double X, double Y)[])[(left, middle), (left + 7, top), (right, top), (right, bottom), (left + 7, bottom)] is var all ? all.Select(c => $"{Number(c.X)},{Number(c.Y)}") : []);
        commit.Add(
            Element("polygon", ("points", corners), ("fill", Mix(LineColour, 14, "--bg")), ("stroke", LineColour), ("stroke-width", "1")),
            Element("circle", ("cx", Number(left + 9)), ("cy", Number(middle)), ("r", "1.5"), ("fill", "none"), ("stroke", LineColour), ("stroke-width", "1")));
        Write(commit, words, left + GitSizes.TagPoint, top + 2, 0, GitSizes.Letters, GitSizes.LineHeight, 500, TextColour);
    }

    // The first shape is the commit itself; what is drawn in it has no filling, so that it is no thing of its own.
    private static IEnumerable<XElement> MarkOf(GitMark mark, double x, double y, string colour)
    {
        return mark switch
        {
            GitMark.Normal => [Dot(7)],
            GitMark.Reverse => [Dot(9), Stroke($"M{At(-4, -4)} L{At(4, 4)}"), Stroke($"M{At(-4, 4)} L{At(4, -4)}")],
            GitMark.Highlight => [Rectangle(x - 9, y - 9, x + 9, y + 9, 2, colour, null, 0), Rectangle(x - 5, y - 5, x + 5, y + 5, 1, "none", Inside, 2)],
            GitMark.Merge => [Dot(9), Ring(0, 0, 5.5, 2)],
            GitMark.CherryPick => [Dot(9), Ring(-3, 2.5, 1.2, 2.4), Ring(3, 2.5, 1.2, 2.4), Stroke($"M{At(-3, 1)} L{At(1, -5)} L{At(3, 1)}", 1.2)],
        };

        XElement Dot(double r) => Element("circle", ("cx", Number(x)), ("cy", Number(y)), ("r", Number(r)), ("fill", colour));

        XElement Ring(double right, double down, double r, double width) =>
            Element("circle", ("cx", Number(x + right)), ("cy", Number(y + down)), ("r", Number(r)), ("fill", "none"), ("stroke", Inside), ("stroke-width", Number(width)));

        XElement Stroke(string way, double width = 2) => Element("path", ("d", way), ("fill", "none"), ("stroke", Inside), ("stroke-width", Number(width)), ("stroke-linecap", "round"));

        string At(double right, double down) => $"{Number(x + right)},{Number(y + down)}";
    }
}
