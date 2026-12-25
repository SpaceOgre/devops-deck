using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>Parts with lines between them, in groups: what a flowchart and a state diagram share.</summary>
internal abstract class SaidParts : DiagramSaid
{
    private readonly HashSet<string> _groups = new(StringComparer.Ordinal);

    // The groups that are open, each with its words, its name and what was named in it; and what is in which, by the words.
    private readonly Stack<(string Words, string? Id, List<string> Named)> _open = [];
    private readonly Dictionary<string, string> _in = new(StringComparer.Ordinal);
    private readonly List<(string Words, string? Id, string? In)> _headed = [];

    // Each part, with its shape and words once they are given.
    private readonly Dictionary<string, (string Shape, string? Words)?> _parts = new(StringComparer.Ordinal);

    /// <summary>Whether a part named in two groups is in the last of them; else it is in the first that ends.</summary>
    protected abstract bool IsInLast { get; }

    protected void Mention(string id)
    {
        _parts.TryAdd(id, null);
        Name(id);
    }

    /// <summary>Notes that something was named in the group that is open.</summary>
    protected void Name(string id)
    {
        if (_open.TryPeek(out var group))
        {
            group.Named.Add(id);
            if (IsInLast)
            {
                _in[id] = group.Words;
            }
        }
    }

    protected bool IsLabelled(string id) => _parts.GetValueOrDefault(id) is not null;

    protected void Label(string id, string shape, string? words)
    {
        _parts[id] = (shape, words);
        Name(id);
    }

    protected void Group(string? id, string words)
    {
        Facts.Add("subgraph");
        Facts.AddWords(words);
        Places.Add("heading", words, words);
        _headed.Add((words, id, _open.TryPeek(out var outer) ? outer.Words : null));
        _open.Push((words, id, []));
        if (id is not null && !_groups.Add(id))
        {
            throw new DiagramNotDrawnException("Two groups of it have one name.");
        }
    }

    protected void EndGroup()
    {
        var (words, id, named) = _open.Pop();
        foreach (var name in named.Where(n => n != id))
        {
            _in.TryAdd(name, words);
        }
    }

    protected void Line(string from, string to, string style, bool startsWithHead, bool endsWithHead, string words) =>
        Facts.Add("edge", from, to, style, style == "dotted" ? "dashed" : string.Empty, startsWithHead ? "arrow-s" : string.Empty, endsWithHead ? "arrow" : string.Empty, words);

    /// <summary>What a part without a shape or words of its own is.</summary>
    protected abstract (string Shape, string Words) Plain(string id);

    public override void End()
    {
        base.End();

        // A group that a line names is no part, unless it is also given a shape: then there are two things of one name.
        foreach (var (id, given) in _parts.Where(p => p.Value is not null || !_groups.Contains(p.Key)))
        {
            var plain = Plain(id);
            Facts.Add("node", id, given?.Shape ?? plain.Shape, given?.Words ?? plain.Words);
            In(id, _in.GetValueOrDefault(id));
        }

        foreach (var (words, id, outer) in _headed)
        {
            Places.Add("group", words, outer ?? (id is null ? null : _in.GetValueOrDefault(id)));
        }
    }

    protected void In(string id, string? group)
    {
        if (_headed.Count > 0)
        {
            Places.Add("in", id, group);
        }
    }
}

/// <summary>A flowchart. Of two labels and shapes the last counts.</summary>
internal sealed class SaidFlow : SaidParts
{
    // By how it is written, the longer ones first.
    private static readonly (string Open, string Close, string Shape)[] _shapes =
    [
        ("(((", ")))", "doublecircle"), ("((", "))", "circle"), ("([", "])", "stadium"), ("(", ")", "rounded"), ("[[", "]]", "subroutine"), ("[(", ")]", "cylinder"),
        ("[/", "/]", "parallelogram"), ("[\\", "\\]", "parallelogramalt"), ("[/", "\\]", "trapezoid"), ("[\\", "/]", "trapezoidalt"), ("[", "]", "rectangle"),
        ("{{", "}}", "hexagon"), ("{", "}", "diamond"), (">", "]", "asymmetric"),
    ];

    protected override bool IsInLast => false;

    public override bool Takes(Match statement)
    {
        if (statement.Groups["close"].Success)
        {
            EndGroup();
            return true;
        }

        if (statement.Groups["open"].Success)
        {
            var name = statement.Groups["named"] is { Success: true } named && !named.Value.Any(char.IsWhiteSpace) ? named.Value : null;
            Group(name, Words(statement, "t")!);
            return true;
        }

        var parts = new List<Capture>();
        foreach (Capture id in statement.Groups["id"].Captures)
        {
            Mention(id.Value);
            parts.Add(id);
        }

        foreach (Capture node in statement.Groups["node"].Captures)
        {
            var id = statement.Groups["named"].Captures.First(n => n.Index == node.Index);
            var form = node.Value[id.Length..];
            Label(id.Value, _shapes.First(s => form.StartsWith(s.Open, StringComparison.Ordinal) && form.EndsWith(s.Close, StringComparison.Ordinal)).Shape, WordsIn(statement, node)!.Value.Words);
            parts.Add(id);
        }

        var links = statement.Groups["link"].Captures;
        for (var i = 0; i < links.Count; i++)
        {
            var words = WordsIn(statement, links[i]);
            var line = links[i].Value;
            line = (words is { } w ? line.Remove(w.At.Index - links[i].Index, w.At.Length) : line).TrimEnd('|', ' ', '"');

            // "~~~" only keeps a distance.
            if (line.StartsWith('~'))
            {
                continue;
            }

            var style = line.Contains("==", StringComparison.Ordinal) ? "thick" : line.Contains('.', StringComparison.Ordinal) ? "dotted" : "solid";
            foreach (var from in Between(i == 0 ? 0 : links[i - 1].Index, links[i].Index))
            {
                foreach (var to in Between(links[i].Index, i + 1 == links.Count ? int.MaxValue : links[i + 1].Index))
                {
                    Line(from, to, style, line.StartsWith('<'), line.EndsWith('>'), words?.Words ?? string.Empty);
                }
            }
        }

        return true;

        IEnumerable<string> Between(int start, int end) => parts.Where(p => p.Index >= start && p.Index < end).Select(p => p.Value);
    }

    // The library cannot read "A --> |yes| B": the space goes in front of the line, so that all else stays in its place.
    public override void Keep(KeptStatements kept, string line, Match statement, bool isOutermost)
    {
        foreach (var gap in statement.Groups["gap"].Captures.Where(g => g.Length > 0))
        {
            var start = statement.Groups["link"].Captures.Last(l => l.Index < gap.Index).Index;
            line = line.Remove(gap.Index, gap.Length).Insert(start, gap.Value);
        }

        base.Keep(kept, line, statement, isOutermost);
    }

    protected override (string Shape, string Words) Plain(string id) => ("rectangle", id);

    private static (Capture At, string Words)? WordsIn(Match statement, Capture part) =>
        statement.Groups["t"].Captures.FirstOrDefault(t => t.Index >= part.Index && t.Index + t.Length <= part.Index + part.Length) is { } at ? (at, DiagramText.Said(at.Value)) : null;
}

/// <summary>A state diagram. A second description would be a second line in the state, which the library leaves out.</summary>
internal sealed class SaidStates : SaidParts
{
    // The groups that are open, each by a number: "[*]" is another start or end in each.
    private readonly Stack<int> _open = new([0]);
    private readonly HashSet<(int Group, string Name)> _ends = [];
    private readonly List<(string Name, string? Group)> _marks = [];
    private readonly Dictionary<int, string> _words = [];
    private int _count;

    protected override bool IsInLast => true;

    public override void End()
    {
        base.End();
        _marks.ForEach(m => In(m.Name, m.Group));
    }

    public override bool Takes(Match statement)
    {
        if (statement.Groups["close"].Success)
        {
            _open.Pop();
            EndGroup();
            return true;
        }

        About = statement.Groups["id"].Value;
        if (statement.Groups["remark"] is { Success: true } remark)
        {
            TakeNote(remark.Value);
        }

        var ids = statement.Groups["id"].Captures.Concat(statement.Groups["named"].Captures).Select(c => c.Value).ToList();
        if (ids.Exists(i => i.StartsWith("_start", StringComparison.Ordinal) || i.StartsWith("_end", StringComparison.Ordinal)))
        {
            // What the library calls "[*]".
            return false;
        }

        if (statement.Groups["link"].Success)
        {
            var (from, to) = (Mark(ids[0], DiagramFacts.Start), Mark(ids[1], DiagramFacts.End));
            Line(from, to, "solid", false, true, Words(statement, "t") ?? string.Empty);
            return true;
        }

        if (ids is not [var id])
        {
            return true;
        }

        if (statement.Groups["open"].Success)
        {
            Group(id, Words(statement, "t") ?? id);
            _open.Push(++_count);
            _words[_count] = Words(statement, "t") ?? id;
            return true;
        }

        if (statement.Groups["shape"] is { Success: true } shape || statement.Groups["says"].Success)
        {
            var isNew = !IsLabelled(id);
            Label(id, statement.Groups["says"].Success ? "rounded" : statement.Groups["shape"].Value == "choice" ? "diamond" : "forkjoin", Words(statement, "t") ?? string.Empty);
            return isNew;
        }

        Mention(id);
        return true;

        string Mark(string name, string end)
        {
            if (name != "[*]")
            {
                Mention(name);
                return name;
            }

            if (_ends.Add((_open.Peek(), end)))
            {
                Facts.Add("node", end, end == DiagramFacts.Start ? "statestart" : "stateend", string.Empty);
                _marks.Add((end, _words.GetValueOrDefault(_open.Peek())));
            }

            return end;
        }
    }

    protected override (string Shape, string Words) Plain(string id) => ("rounded", id);
}
