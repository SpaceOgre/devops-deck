using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// What a diagram consists of, as a list to compare: each part with its shape and words, each line with its ends, dashes and
/// heads, each member, message and task. <see cref="DiagramSaid"/> makes one from the text and <see cref="Of"/> one from the
/// drawing. They must be equal, or something was left out, added or changed on the way and the diagram is not shown.
/// The words are those written in the drawing, never what the drawing library notes about them.
/// </summary>
internal sealed class DiagramFacts
{
    /// <summary>The start and the end of a state diagram ("[*]"), of which each group has its own.</summary>
    public const string Start = "[*]>";
    public const string End = ">[*]";

    private const double Near = 2;

    // What is noted of an element, by its class; the first in this list that it has counts.
    private static readonly (string Class, string[] Attributes, Words Words)[] _known =
    [
        ("actor-bottom", [], Words.Unread),
        ("legend", [], Words.Unread),
        ("gantt-axis", [], Words.Unread),
        ("face", [], Words.Unread),
        ("message", ["from", "to", "line-style"], Words.Each),
        ("sequence-note", ["position", "actors"], Words.Joined),
        ("block", ["type"], Words.Joined),
        ("actor-box", ["actors"], Words.Joined),
        ("actor", ["id", "type"], Words.Joined),
        ("activation", ["actor"], Words.None),
        ("destroy", ["actor"], Words.None),
        ("class-relationship", ["from", "to"], Words.None),
        ("class-node", ["id"], Words.Rows),
        ("er-relationship", ["entity1", "entity2", "cardinality1", "cardinality2"], Words.None),
        ("req-node", ["id"], Words.Fields),
        ("req-relation", ["type", "from", "to"], Words.None),
        ("entity", ["id"], Words.Each),
        ("gantt-section", [], Words.Heading),
        ("gantt-task", ["index", "id", "start", "end", "state", "milestone"], Words.Joined),
        ("pie-slice", ["index", "label", "value"], Words.None),
        ("journey-task", ["index", "score", "section"], Words.Joined),
        ("actor-dot", [], Words.Joined),
        ("diagram-title", [], Words.Joined),
        ("commit", ["index", "branch", "type", "merge"], Words.Each),
        ("gitgraph-branch", [], Words.Joined),
        ("gitgraph-link", ["from", "to", "kind"], Words.None),
        ("timeline-period", ["index"], Words.Joined),
        ("timeline-event", ["period", "index"], Words.Joined),
        ("node", ["id", "shape"], Words.Joined),
        ("note", [], Words.Joined),
        ("edge-label", ["from", "to"], Words.Sorted),
    ];

    private readonly Dictionary<string, int> _facts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _words = new(StringComparer.Ordinal);

    private enum Words
    {
        None,

        // Not looked at, with all that is in it: said again elsewhere, or made by the library itself.
        Unread,
        Joined,
        Each,
        Sorted,
        Heading,
        Rows,
        Fields,
    }

    /// <summary>Adds one thing.</summary>
    /// <param name="kind">Its class in the drawing.</param>
    /// <param name="parts">What tells it from another, its words as <see cref="DiagramText"/> compares them.</param>
    public void Add(string kind, params IEnumerable<string?> parts) =>
        CollectionsMarshal.GetValueRefOrAddDefault(_facts, string.Join('\n', parts.Prepend(kind)), out _)++;

    /// <summary>Adds words that stand by themselves in the drawing, as a group's heading does.</summary>
    public void AddWords(string words) => CollectionsMarshal.GetValueRefOrAddDefault(_words, words, out _)++;

    /// <summary>Whether the drawing shows exactly this. It may have words of its own: percentages, an axis.</summary>
    public bool AreIn(DiagramFacts drawing) =>
        _facts.Count == drawing._facts.Count
        && _facts.All(f => drawing._facts.GetValueOrDefault(f.Key) == f.Value)
        && _words.All(w => drawing._words.GetValueOrDefault(w.Key) >= w.Value);

    /// <summary>What <paramref name="drawing"/> consists of.</summary>
    public static DiagramFacts Of(XElement drawing)
    {
        var facts = new DiagramFacts();
        new Reading(drawing, facts).Children(drawing);
        return facts;
    }

    /// <summary>A row of a class: its pieces in a fixed order, as a member's type and name change places.</summary>
    public static string Row(IEnumerable<string> pieces) =>
        string.Join(' ', pieces.SelectMany(p => p.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Order(StringComparer.Ordinal));

    /// <summary>A part's name as the text has it: the library numbers each "[*]".</summary>
    public static string? Name(string? id) =>
        id is null ? null : Numbered(id, "_start") ? Start : Numbered(id, "_end") ? End : id;

    /// <summary>A number, however many zeros it is written with.</summary>
    public static string Number(string number) =>
        double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value.ToString("R", CultureInfo.InvariantCulture) : number;

    private static bool Numbered(string id, string name) => id.StartsWith(name, StringComparison.Ordinal) && id.AsSpan(name.Length).IndexOfAnyExceptInRange('0', '9') < 0;

    private sealed class Reading
    {
        private readonly DiagramFacts _facts;
        private readonly List<(string Id, double Left, double Top, double Right, double Bottom)> _groups = [];
        private readonly List<XElement> _labels;
        private int _messages;

        public Reading(XElement drawing, DiagramFacts facts)
        {
            _facts = facts;
            _labels = [.. drawing.Descendants().Where(e => Has(e, "edge-label"))];
            foreach (var group in drawing.Descendants().Where(e => Has(e, "subgraph") && Data(e, "id") is not null))
            {
                if (group.Elements().FirstOrDefault(e => e.Name.LocalName == "rect") is { } box)
                {
                    var (x, y) = (Attribute(box, "x"), Attribute(box, "y"));
                    _groups.Add((Data(group, "id")!, x, y, x + Attribute(box, "width"), y + Attribute(box, "height")));
                }
            }
        }

        public void Children(XElement parent)
        {
            foreach (var element in parent.Elements())
            {
                Element(element);
            }
        }

        private void Element(XElement element)
        {
            if (Has(element, "edge"))
            {
                Edge(element);
                return;
            }

            if (element.Name.LocalName is "style" or "defs" or "desc" or "title")
            {
                return;
            }

            if (Array.Find(_known, k => Has(element, k.Class)) is not { Class: { } name } known)
            {
                if (element.Name.LocalName == "text")
                {
                    _facts.AddWords(DiagramText.Drawn(element.Value));
                }
                else if (Has(element, "subgraph") && Data(element, "id") is not null)
                {
                    _facts.Add("subgraph");
                }

                Children(element);
                return;
            }

            var parts = known.Attributes.Select(a => name == "pie-slice" ? Slice(element, a) : Data(element, a)).ToList();
            // Its state is one word there, and a critical task may also be over or under way: that is in how it looks.
            if (name == "gantt-task")
            {
                parts.Add(GanttTask.IsDone(element) ? "done" : null);
                parts.Add(GanttTask.IsActive(element) ? "active" : null);
            }

            var words = known.Words == Words.None ? [] : Texts(element).Select(t => DiagramText.Drawn(t.Value)).ToList();
            switch (known.Words)
            {
                case Words.Unread:
                    return;
                case Words.Heading:
                    // The tasks are inside it; those before the first section are in one without a heading.
                    if (element.Elements().Where(e => e.Name.LocalName == "text").Select(t => DiagramText.Drawn(t.Value)).FirstOrDefault() is { } heading)
                    {
                        _facts.Add(name, heading.ToUpperInvariant());
                    }

                    foreach (var part in element.Elements().Where(e => e.Name.LocalName != "text"))
                    {
                        Element(part);
                    }

                    return;
                case Words.Rows:
                    foreach (var row in Texts(element).GroupBy(t => t.Attribute("y")?.Value))
                    {
                        _facts.Add("row", parts[0], Row(row.Select(t => DiagramText.Shown(t.Value))));
                    }

                    return;
                case Words.Fields:
                    _facts.Add(name, [parts[0], .. words.Take(2).Select(w => w.ToUpperInvariant())]);
                    Fields(parts[0], [.. Texts(element).Skip(2)]);

                    return;
                case Words.Joined:
                    parts.Add(string.Concat(words));
                    break;
                case Words.Each:
                    parts.AddRange(words);
                    break;
                case Words.Sorted when words.Count == 0 || !_labels.Contains(element):
                    // One without words, or one that its line has taken.
                    return;
                case Words.Sorted:
                    parts.AddRange(words.Order(StringComparer.Ordinal));
                    break;
            }

            if (name == "message")
            {
                parts.Insert(0, $"{++_messages}");
                parts.AddRange(Line(element.Descendants().First(e => e.Name.LocalName is "line" or "polyline" or "path")));
            }
            else if (name == "block")
            {
                parts.Add($"{element.Elements().Count(e => e.Name.LocalName == "line" && e.Attribute("stroke-dasharray") is not null)}");
            }
            else if (known.Words == Words.None && element.Name.LocalName == "path" && name is "class-relationship" or "er-relationship")
            {
                parts.AddRange(Line(element));
            }

            _facts.Add(name, parts);
        }

        // The names of the fields stand in one column; what follows one is its value, a text for each line.
        private void Fields(string? id, List<XElement> texts)
        {
            var starts = Enumerable.Range(0, texts.Count).Where(i => texts[i].Attribute("x")?.Value == texts[0].Attribute("x")?.Value).ToList();
            foreach (var (start, end) in starts.Zip(starts.Skip(1).Append(texts.Count)))
            {
                var words = texts[start..end].Select(t => DiagramText.Drawn(t.Value).ToUpperInvariant()).ToList();
                _facts.Add("field", id, words[0], string.Concat(words.Skip(1)));
            }
        }

        // With the words that stand at it, which are elsewhere in the drawing under the same two names.
        private void Edge(XElement edge)
        {
            var (from, to) = (Data(edge, "from"), Data(edge, "to"));
            var says = DiagramText.Drawn(Data(edge, "label") ?? string.Empty);
            var label = says.Length == 0 ? null : _labels.Find(l => Data(l, "from") == from && Data(l, "to") == to && Said(l) == says);
            if (label is not null)
            {
                _labels.Remove(label);
            }

            var points = DiagramPath.Read(edge.Attribute("d")?.Value ?? string.Empty);
            if (points.Count > 0)
            {
                _facts.Add("edge", [At(points[0]) ?? Name(from), At(points[^1]) ?? Name(to), Data(edge, "style"), .. Line(edge), label is null ? string.Empty : says]);
            }

            static string Said(XElement label) => string.Concat(Texts(label).Select(t => DiagramText.Drawn(t.Value)));
        }

        // The group on whose edge a line ends: the library names a part in the group instead.
        private string? At(DiagramPoint end) => _groups
            .Where(g => end.X >= g.Left - Near && end.X <= g.Right + Near && end.Y >= g.Top - Near && end.Y <= g.Bottom + Near
                && Math.Min(Math.Min(Math.Abs(end.X - g.Left), Math.Abs(end.X - g.Right)), Math.Min(Math.Abs(end.Y - g.Top), Math.Abs(end.Y - g.Bottom))) <= Near)
            .Select(g => g.Id).FirstOrDefault();

        // "dashed", and the heads at its start and end, by their names in the library.
        private static IEnumerable<string> Line(XElement line) =>
            [line.Attribute("stroke-dasharray") is null ? string.Empty : "dashed", Head(line, "marker-start"), Head(line, "marker-end")];

        private static string Head(XElement line, string end) => line.Attribute(end)?.Value is { } head ? head[(head.LastIndexOf("-mk-", StringComparison.Ordinal) + 4)..].TrimEnd(')') : string.Empty;

        private static IEnumerable<XElement> Texts(XElement element) => element.DescendantsAndSelf().Where(e => e.Name.LocalName is "text" or "title");

        private static string? Slice(XElement slice, string name) => Data(slice, name) is not { } value ? null : name == "value" ? Number(value) : DiagramText.Drawn(value);

        private static string? Data(XElement element, string name) => element.Attribute("data-" + name)?.Value is { } value ? name is "id" ? Name(value) : value : null;

        private static double Attribute(XElement element, string name) => DiagramPaint.Number(element.Attribute(name)?.Value ?? "0");

        private static bool Has(XElement element, string name) => element.Attribute("class")?.Value.Split(' ').Contains(name) == true;
    }
}
