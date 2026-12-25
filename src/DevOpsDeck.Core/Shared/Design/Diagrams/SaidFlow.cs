using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>A flowchart. Of two labels and shapes the last counts.</summary>
internal sealed partial class SaidFlow : SaidParts
{
    // How many parts and groups, and how many groups in each other.
    private const int MostThings = 250;
    private const int MostDeep = 16;

    // By how it is written, the longer ones first.
    private static readonly (string Open, string Close, FlowShape Shape)[] _shapes =
    [
        ("(((", ")))", FlowShape.DoubleCircle), ("((", "))", FlowShape.Circle), ("([", "])", FlowShape.Stadium), ("(", ")", FlowShape.Rounded), ("[[", "]]", FlowShape.Subroutine), ("[(", ")]", FlowShape.Cylinder),
        ("[/", "/]", FlowShape.Parallelogram), ("[\\", "\\]", FlowShape.ParallelogramAlt), ("[/", "\\]", FlowShape.Trapezoid), ("[\\", "/]", FlowShape.TrapezoidAlt), ("[", "]", FlowShape.Rectangle),
        ("{{", "}}", FlowShape.Hexagon), ("{", "}", FlowShape.Diamond), (">", "]", FlowShape.Asymmetric),
    ];

    private static readonly System.Buffers.SearchValues<char> _ends = System.Buffers.SearchValues.Create("-=.~");

    // The parts and groups as they are drawn: what they are in is known at the end.
    private readonly Dictionary<string, (FlowShape Shape, string Words)?> _named = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];
    private readonly List<(string? Id, string Words, int? In)> _groups = [];
    private readonly Stack<(int Group, List<string> Named)> _open = [];
    private readonly Dictionary<string, int> _in = new(StringComparer.Ordinal);
    private readonly List<(string From, string To, FlowStyle Style, bool StartsWithHead, bool EndsWithHead, string Words, int Length)> _links = [];
    private FlowWay _direction;

    protected override bool IsInLast => false;

    public override void TakeHeader(Match line)
    {
        base.TakeHeader(line);
        _direction = line.Groups["way"].Value switch
        {
            "BT" => FlowWay.Up,
            "LR" => FlowWay.Right,
            "RL" => FlowWay.Left,
            _ => FlowWay.Down,
        };
    }

    // The library gets nothing of it.
    public override void Keep(KeptStatements kept, string line, Match statement, bool isOutermost)
    {
    }

    public override XElement Draw(DiagramColours colours, CancellationToken cancellationToken) => FlowLayout.Draw(Read(), colours, cancellationToken);

    public override bool Takes(Match statement)
    {
        if (statement.Groups["close"].Success)
        {
            EndGroup();
            var (ended, inside) = _open.Pop();
            foreach (var one in inside.Where(n => n != _groups[ended].Id))
            {
                _in.TryAdd(one, ended);
            }

            return true;
        }

        if (statement.Groups["open"].Success)
        {
            var title = Written(statement.Groups["t"].Captures[0].Value);
            var name = statement.Groups["named"] is { Success: true } named && !named.Value.Any(char.IsWhiteSpace) ? named.Value : null;
            Group(name, DiagramText.Said(title));
            _groups.Add((name, title, _open.TryPeek(out var outer) ? outer.Group : null));
            _open.Push((_groups.Count - 1, []));
            return true;
        }

        if (statement.Groups["inner"].Success)
        {
            return _open.Count > 0;
        }

        var parts = statement.Groups["id"].Captures.Concat(statement.Groups["named"].Captures).OrderBy(p => p.Index).ToList();
        foreach (var part in parts)
        {
            if (statement.Groups["node"].Captures.FirstOrDefault(n => n.Index == part.Index) is { } node)
            {
                var form = node.Value[part.Length..];
                var shape = _shapes.First(s => form.StartsWith(s.Open, StringComparison.Ordinal) && form.EndsWith(s.Close, StringComparison.Ordinal)).Shape;
                var words = Written(WordsIn(statement, node)!.Value);
                Label(part.Value, FlowShapes.NameOf(shape), DiagramText.Said(words));
                Note(part.Value);
                _named[part.Value] = (shape, words);
            }
            else
            {
                Mention(part.Value);
                Note(part.Value);
            }
        }

        var links = statement.Groups["link"].Captures;
        for (var i = 0; i < links.Count; i++)
        {
            var at = WordsIn(statement, links[i]);
            var words = string.IsNullOrWhiteSpace(at?.Value) ? string.Empty : Written(at.Value);
            var line = links[i].Value;
            var (before, after) = at is not null ? (line[..(at.Index - links[i].Index)], line[(at.Index - links[i].Index + at.Length)..]) : (line, string.Empty);
            line = (before + after).TrimEnd('|', ' ', '"');

            // Its end says how long it is: "-->" is one row, "--->" two.
            var end = after.AsSpan().IndexOfAny(_ends) >= 0 ? after : before;
            var length = Math.Max(1, line.Contains('.', StringComparison.Ordinal) ? end.Count(c => c == '.') : end.Count(c => c is '-' or '=' or '~') - (end.Contains('>', StringComparison.Ordinal) ? 1 : 2));

            // "~~~" only keeps a distance.
            var isHidden = line.StartsWith('~');
            var style = line.Contains("==", StringComparison.Ordinal) ? FlowStyle.Thick : line.Contains('.', StringComparison.Ordinal) ? FlowStyle.Dotted : FlowStyle.Solid;
            foreach (var from in Between(i == 0 ? 0 : links[i - 1].Index, links[i].Index))
            {
                foreach (var to in Between(links[i].Index, i + 1 == links.Count ? int.MaxValue : links[i + 1].Index))
                {
                    if (!isHidden)
                    {
                        Line(from, to, FlowDrawing.NameOf(style), line.StartsWith('<'), line.EndsWith('>'), DiagramText.Said(words));
                    }

                    _links.Add((from, to, isHidden ? FlowStyle.Hidden : style, line.StartsWith('<'), line.EndsWith('>'), words, length));
                }
            }
        }

        return true;

        IEnumerable<string> Between(int start, int end) => parts.Where(p => p.Index >= start && p.Index < end).Select(p => p.Value);
    }

    private void Note(string id)
    {
        if (_named.TryAdd(id, null))
        {
            _order.Add(id);
        }

        if (_open.TryPeek(out var group))
        {
            group.Named.Add(id);
        }
    }

    private Flow Read()
    {
        var groups = _groups.Index().Where(g => g.Item.Id is not null).ToDictionary(g => g.Item.Id!, g => g.Index, StringComparer.Ordinal);
        if (groups.Keys.Any(g => _named.GetValueOrDefault(g) is not null))
        {
            throw new DiagramNotDrawnException("A group and a part of it have one name.");
        }

        var parts = _order.Where(id => !groups.ContainsKey(id)).ToList();
        var numbers = parts.Index().ToDictionary(p => p.Item, p => p.Index, StringComparer.Ordinal);
        if (parts.Count + _groups.Count == 0)
        {
            throw new DiagramNotDrawnException("It is empty.");
        }

        if (parts.Count + _groups.Count > MostThings)
        {
            throw new DiagramNotDrawnException("It is too large to draw.");
        }

        var flow = new Flow(
            _direction,
            [.. parts.Select(id => new FlowPart(id, _named[id]?.Shape ?? FlowShape.Rectangle, _named[id]?.Words ?? id, In(id)))],
            [.. _groups.Select(g => new FlowGroup(g.Id, g.Words, g.In ?? (g.Id is null ? null : In(g.Id))))],
            [.. _links.Select(l => new FlowLink(End(l.From), End(l.To), l.Style, l.StartsWithHead, l.EndsWithHead, l.Words, l.Length))]);
        if (Enumerable.Range(0, flow.Groups.Count).Any(g => flow.Around(new(g, true)).Take(MostDeep).Count() == MostDeep))
        {
            throw new DiagramNotDrawnException("Its groups are in each other in a way the app does not draw.");
        }

        return flow.Links.Any(l => l.Style != FlowStyle.Hidden && (l is { IsSelf: true, From.IsGroup: true } || IsAround(l.From, l.To) || IsAround(l.To, l.From)))
            ? throw new DiagramNotDrawnException("A line of it goes from a group to what is in it.")
            : flow;

        int? In(string id) => _in.TryGetValue(id, out var group) ? group : null;
        FlowEnd End(string id) => groups.TryGetValue(id, out var group) ? new(group, true) : new(numbers[id], false);
        bool IsAround(FlowEnd outer, FlowEnd inner) => outer.IsGroup && flow.Around(inner).Contains(outer.Index);
    }

    protected override (string Shape, string Words) Plain(string id) => (FlowShapes.NameOf(FlowShape.Rectangle), id);

    private static Capture? WordsIn(Match statement, Capture part) =>
        statement.Groups["t"].Captures.FirstOrDefault(t => t.Index >= part.Index && t.Index + t.Length <= part.Index + part.Length);

    // Mermaid breaks a line at "\n" too. Bold and other looks are refused: the words would have their signs in them.
    private static string Written(string words) => Look().IsMatch(words)
        ? throw new DiagramNotDrawnException("The app would leave out a part of it.")
        : words.Replace("\\n", "<br>", StringComparison.Ordinal);

    [GeneratedRegex(@"`|~~\S|\*\S[^*]*\*", RegexOptions.CultureInvariant)]
    private static partial Regex Look();
}
