using System.Globalization;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>A shape of a drawing and the element it was read from, which says what it is a part of.</summary>
internal readonly record struct PlacedShape(DiagramShape Shape, XElement From);

/// <summary>
/// Where things are in a drawing. <see cref="DiagramFacts"/> says that everything is there; this says that it can be read:
/// nothing lies on something else, and what a place means (inside a group, before a message, at a part) is what the text says.
/// That is made into facts of its own, <see cref="DiagramSaid.Places"/> on the text's side.
/// </summary>
internal sealed class DiagramPlaces
{
    // How far things may reach into each other, and how near is at the same place.
    private const double Slack = 2;
    private const double Shared = 8;

    // What must have its place for itself, by its class. A shape belongs to the innermost of them it stands in.
    private static readonly string[] _owners =
        ["edge-label", "note", "journey-task", "timeline-period", "timeline-event", "class-node", "req-node", "entity", "node", "actor", "commit", "gitgraph-branch", "gantt-task", "diagram-title", "message", "block"];

    private static readonly string[] _parts = ["node", "class-node", "entity", "req-node"];
    private static readonly string[] _starts = [.. _parts, "gitgraph-branch", "commit"];
    private static readonly string[] _lines = ["edge", "class-relationship", "er-relationship", "req-relation"];

    private readonly List<Item> _items = [];
    private readonly List<Line> _edges = [];
    private readonly List<(string Name, Box Box)> _groups = [];
    private readonly List<PlacedTask> _tasks = [];
    private readonly Dictionary<XElement, List<double>> _splits = [];
    private readonly Dictionary<XElement, List<(double Y, string Words)>> _headings = [];
    private readonly List<(XElement Owner, List<DiagramPoint> Points)> _messages = [];
    private readonly List<(string? Actor, Box Box)> _lives = [];
    private readonly List<(string? Actor, Box Box)> _bars = [];
    private readonly List<(string Title, Box Box)> _around = [];
    private readonly DiagramFacts _facts = new();
    private bool _isWrong;
    private string? _axisFormat;

    // How wide each letter from the space to "~" is in Inter, weight 500, in hundredths of the size.
    private static ReadOnlySpan<byte> Widths =>
        [
            26, 29, 40, 64, 64, 83, 65, 22, 38, 38, 52, 67, 29, 46, 28, 37, 65, 47, 61, 64, 65, 62, 64, 58,
            63, 64, 28, 29, 67, 67, 67, 53, 97, 70, 65, 74, 72, 60, 59, 75, 74, 27, 55, 66, 56, 90, 75, 77,
            64, 77, 64, 64, 65, 74, 70, 98, 67, 68, 64, 38, 37, 38, 48, 46, 50, 57, 63, 57, 63, 59, 37, 62,
            60, 25, 25, 56, 25, 88, 60, 60, 62, 62, 38, 54, 37, 59, 57, 82, 55, 57, 55, 38, 34, 38, 67,
        ];

    private DiagramPlaces(IReadOnlyList<PlacedShape> shapes)
    {
        foreach (var owned in shapes.Where(s => !Is(s.From, "drop-line")).GroupBy(s => Owner(s.From)))
        {
            Take(owned.Key, [.. owned]);
        }
    }

    /// <summary>What the places in a drawing mean, or null when something in it lies on something else.</summary>
    /// <param name="axisFormat">How the text asks for the days of a Gantt chart's axis, or null.</param>
    public static DiagramFacts? Of(IReadOnlyList<PlacedShape> shapes, string? axisFormat = null)
    {
        var places = new DiagramPlaces(shapes) { _axisFormat = axisFormat };
        places.Overlaps();
        places.Edges();
        places.Members();
        places.Order();
        places.Reaches();
        places.Standing();
        places.Lanes();
        places.Columns();
        places.Dates();
        return places._isWrong ? null : places._facts;
    }

    /// <summary>About how wide words are in the app's typeface: it is only known on the UI thread.</summary>
    public static double WidthOf(string words, double size, bool isBold = false, bool isMono = false)
    {
        var width = 0d;
        foreach (var rune in words.EnumerateRunes())
        {
            width += isMono ? 0.6
                : rune.Value is >= ' ' and <= '~' ? Widths[rune.Value - ' '] / 100d
                : rune.Value == 0xA0 ? Widths[0] / 100d
                : rune.Value is > 0x2E80 or (>= 0x2600 and <= 0x27BF) ? 1.2
                : rune.Value is 0x2001 or 0x2003 ? 1
                : System.Text.Rune.IsUpper(rune) ? 0.75 : 0.6;
        }

        return width * size * (isBold ? 1.05 : 1);
    }

    /// <summary>The middle of the first part, or of a git graph's first branch: it may stand anywhere along the edge it begins at. A drawing without parts begins at its corner.</summary>
    public static DiagramPoint StartOf(IReadOnlyList<PlacedShape> shapes)
    {
        var first = shapes.Select(PartOf).FirstOrDefault(p => p is not null);
        if (first is null)
        {
            return default;
        }

        var all = shapes.Where(s => PartOf(s) == first).Select(s => BoundsOf(s.Shape)).ToList();
        return new((all.Min(b => b.Left) + all.Max(b => b.Right)) / 2, (all.Min(b => b.Top) + all.Max(b => b.Bottom)) / 2);

        static XElement? PartOf(PlacedShape shape) => shape.From.AncestorsAndSelf().FirstOrDefault(e => _starts.Any(p => Is(e, p)));
    }

    /// <summary>The space a shape takes.</summary>
    public static (double Left, double Top, double Right, double Bottom) BoundsOf(DiagramShape shape)
    {
        return shape switch
        {
            DiagramOutline outline => OfOutline(outline),
            DiagramWords words => OfWords(words),
        };

        static (double Left, double Top, double Right, double Bottom) OfOutline(DiagramOutline outline)
        {
            var (dx, dy) = (outline.Offset.X, outline.Offset.Y);
            return (outline.Points.Min(p => p.X) + dx, outline.Points.Min(p => p.Y) + dy, outline.Points.Max(p => p.X) + dx, outline.Points.Max(p => p.Y) + dy);
        }

        static (double Left, double Top, double Right, double Bottom) OfWords(DiagramWords words)
        {
            var width = WidthOf(words.Text, words.Size, words.Weight >= 600, words.IsMono);
            var left = words.At.X - (width * words.Anchor);
            return (left, words.At.Y - (words.Size * 0.75), left + width, words.At.Y + (words.Size * 0.2));
        }
    }

    private void Refuse(bool isWrong) => _isWrong |= isWrong;

    private static XElement? Owner(XElement from) => from.AncestorsAndSelf().FirstOrDefault(e => Is(e, "marker") || _owners.Any(o => Is(e, o)));

    // Words stand in their frame, also those of a line.
    private static bool IsOut(Box words, Box frame) => words.Left < frame.Left - Slack || words.Right > frame.Right + Slack || words.Top < frame.Top - Slack || words.Bottom > frame.Bottom + Slack;

    private void Take(XElement? owner, List<PlacedShape> shapes)
    {
        if (owner is null)
        {
            foreach (var (shape, from) in shapes)
            {
                Loose(shape, from);
            }

            return;
        }

        if (Is(owner, "marker"))
        {
            return;
        }

        var kind = _owners.First(o => Is(owner, o));

        // What is drawn in the dot of a commit is no thing of its own.
        var boxes = shapes.Where(s => s.From.Name.LocalName is not ("line" or "polyline") && (kind != "commit" || s.Shape is not DiagramOutline { Fill: null })).Select(s => (s.From, Box: Box.Of(s.Shape))).ToList();

        // A message's number is no word of it.
        var words = string.Concat(shapes.Where(s => s.From.Parent is not { } parent || !Is(parent, "autonumber")).Select(s => s.Shape).OfType<DiagramWords>().Select(w => DiagramText.Drawn(w.Text)));
        if (kind == "gantt-task")
        {
            var bar = Box.Of(shapes.Select(s => s.Shape).First(s => s is DiagramOutline));
            _tasks.Add(new(Day(owner, "start"), Day(owner, "end"), bar.Left, bar.Right, Data(owner, "milestone") == "true"));
        }

        switch (kind)
        {
            case "message":
                // Its line, and its words above it.
                var line = shapes.Where(s => s.From.Name.LocalName is "line" or "polyline" or "path").Select(s => Box.Of(s.Shape)).Aggregate(Box.With);
                _items.Add(new(kind, owner, line, words, false));
                _items.AddRange(boxes.Where(b => b.From.Name.LocalName == "text" && b.From.Parent == owner).Select(b => new Item(kind, owner, b.Box, words, true)));
                _messages.Add((owner, [.. shapes.Where(s => s.From.Name.LocalName == "polyline").SelectMany(s => ((DiagramOutline)s.Shape).Points.Select(p => new DiagramPoint(p.X + ((DiagramOutline)s.Shape).Offset.X, p.Y + ((DiagramOutline)s.Shape).Offset.Y)))]));
                break;
            case "edge-label" or "commit" or "gantt-task" or "gitgraph-branch" or "diagram-title":
                // Things beside each other: words are in their frame, if they have one.
                var frames = boxes.Where(b => b.From.Name.LocalName != "text").Select(b => b.Box).ToList();
                foreach (var (from, box) in boxes.Where(b => b.From.Name.LocalName != "text" || !frames.Exists(f => f.HasCentreOf(b.Box))))
                {
                    var own = string.Concat(shapes.Where(s => s.Shape is DiagramWords && box.HasCentreOf(Box.Of(s.Shape))).Select(s => DiagramText.Drawn(((DiagramWords)s.Shape).Text)));
                    _items.Add(new(kind, owner, box, own, true));
                }

                break;
            default:
                // The dots of who takes part sit on a task's edge, and its words may be a little wider than its frame.
                var whole = boxes.Where(b => b.From.Name.LocalName != "text" || kind == "block").Select(b => b.Box).DefaultIfEmpty(Box.Of(shapes[0].Shape)).Aggregate(Box.With);
                _items.Add(new(kind, owner, whole, words, true));
                Refuse(boxes.Exists(b => b.From.Name.LocalName == "text" && IsOut(b.Box, whole)));
                if (kind == "block")
                {
                    _splits[owner] = [.. shapes.Where(s => s.From.Name.LocalName == "line").Select(s => Box.Of(s.Shape).Top)];
                    _headings[owner] = [.. shapes.Where(s => s.Shape is DiagramWords).Select(s => (Box.Of(s.Shape).Middle.Y, DiagramText.Drawn(((DiagramWords)s.Shape).Text)))];
                }

                if (kind == "note" && shapes.FirstOrDefault(s => s.From.Name.LocalName == "line").Shape is DiagramOutline { Points: [.., var end] } tie)
                {
                    _edges.Add(new("tie", owner, [.. tie.Points.Select(p => new DiagramPoint(p.X + tie.Offset.X, p.Y + tie.Offset.Y))], true));
                }

                break;
        }
    }

    private void Loose(DiagramShape shape, XElement from)
    {
        var box = Box.Of(shape);
        if (shape is DiagramWords words)
        {
            _items.Add(new("words", from, box, DiagramText.Drawn(words.Text), true));
        }
        else if (shape is DiagramOutline outline)
        {
            if (_lines.Any(l => Is(from, l)) || Is(from, "gitgraph-link"))
            {
                _edges.Add(new(_lines.FirstOrDefault(l => Is(from, l)) ?? "gitgraph-link", from, [.. outline.Points.Select(p => new DiagramPoint(p.X + outline.Offset.X, p.Y + outline.Offset.Y))], outline.Pen?.Dashes.Count > 0));
            }
            else if (Is(from, "lifeline") || Is(from, "activation"))
            {
                (Is(from, "lifeline") ? _lives : _bars).Add((Data(from, "actor"), box));
            }
            else if (from.Parent is { } around && Is(around, "actor-box"))
            {
                _around.Add((string.Concat(around.Elements().Where(e => e.Name.LocalName == "text").Select(t => DiagramText.Drawn(t.Value))), box));
            }
            else if (from.Name.LocalName == "rect" && from.Parent is { } group && Is(group, "subgraph"))
            {
                _groups.Add((DiagramText.Drawn(Data(group, "label") ?? Data(group, "id") ?? Data(group, "section") ?? string.Empty), box));
            }
        }
    }

    // No two things on each other. A block and a group hold others, and are looked at for themselves.
    private void Overlaps()
    {
        var items = _items.Where(i => i.IsAlone && i.Kind != "block").ToList();
        for (var i = 0; i < items.Count; i++)
        {
            for (var j = i + 1; j < items.Count; j++)
            {
                // The frames of two lines' words may touch: there is room beside the words.
                Refuse(items[i].Box.Overlaps(items[i].Kind == "edge-label" && items[j].Kind == "edge-label" ? items[j].Box.Words : items[j].Box) && (items[i].Owner != items[j].Owner || items[i].Kind == "commit"));
            }
        }

        for (var i = 0; i < _groups.Count; i++)
        {
            var group = _groups[i].Box;
            Refuse(_groups.Skip(i + 1).Any(g => g.Box.Overlaps(group) && !g.Box.Holds(group) && !group.Holds(g.Box))
                || items.Exists(n => n.Kind != "edge-label" && (n.Kind == "note" ? n.Box.Words : n.Box).Overlaps(group) && !group.Holds(n.Box)));
        }
    }

    private void Edges()
    {
        foreach (var edge in _edges)
        {
            var (from, to) = (Data(edge.From, "from") ?? Data(edge.From, "entity1"), Data(edge.From, "to") ?? Data(edge.From, "entity2"));
            var isTie = edge.Kind == "tie";
            foreach (var item in _items.Where(i => i.Owner != edge.From && i.Kind != "words"))
            {
                var name = Data(item.Owner, item.Kind == "commit" ? "index" : "id");
                var isOwn = item.Kind == "edge-label" ? !isTie && IsLabelOf(item, edge, from, to) : !isTie && name is not null && (name == from || name == to);
                Refuse(!isOwn && item.Kind != "gitgraph-branch" && edge.Crosses(item.Kind == "edge-label" ? item.Box.Words : item.Box));
            }

            if (isTie)
            {
                continue;
            }

            // It must end at what it is said to end at; a line to a group at that group's edge.
            Refuse(!Ends(edge.Points[0], from) || !Ends(edge.Points[^1], to));
        }

        foreach (var label in _items.Where(i => i.Kind == "edge-label").GroupBy(i => i.Owner))
        {
            Label(label.Key, [.. label]);
        }

        var lines = _edges.Where(e => e.Kind is not ("tie" or "gitgraph-link")).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            Refuse(lines.Skip(i + 1).Any(lines[i].Hides));
        }
    }

    // At the part, or at the edge of the group it stands in; a name that is no part's is a group's.
    private bool Ends(DiagramPoint end, string? name)
    {
        var part = _items.Find(i => (_parts.Contains(i.Kind) || i.Kind == "commit") && Data(i.Owner, i.Kind == "commit" ? "index" : "id") == name)?.Box;
        return part?.Distance(end) <= 2 * Slack || _groups.Exists(g => g.Box.IsAtEdge(end) && (part is null || g.Box.Holds(part)));
    }

    private static string? LabelOf(Line line) => Data(line.From, line.Kind == "req-relation" ? "type" : "label");

    private static bool IsLabelOf(Item label, Line edge, string? from, string? to)
    {
        var says = DiagramText.Drawn(LabelOf(edge) ?? string.Empty);
        return (Data(label.Owner, "from") is not { } start || (start == from && Data(label.Owner, "to") == to)) && (label.Words == says || IsMany(label));
    }

    // How many there are, at a class relation's ends: after its words, if it has some.
    private static bool IsMany(Item label) => Data(label.Owner, "from") is not null && Data(label.Owner, "label") is null;

    // Words are on their own line. Of two numbers the first is nearer to where the line starts.
    private void Label(XElement owner, List<Item> items)
    {
        var own = _edges.Where(e => e.Kind != "tie" && (Data(owner, "from") is not { } from || (Data(e.From, "from") == from && Data(e.From, "to") == Data(owner, "to")))).ToList();
        var line = own.Find(e => items.Exists(i => i.Words == DiagramText.Drawn(LabelOf(e) ?? string.Empty) && e.Reaches(i.Box)));
        var many = line is null ? items : items.Skip(1).ToList();
        if (line is null && (own.Count == 0 || !IsMany(items[0]) || own.TrueForAll(e => LabelOf(e) is not null)))
        {
            Refuse(true);
        }
        else if (many.Count == 2)
        {
            line ??= own[0];
            Refuse(many[0].Box.Distance(line.Points[0]) > many[0].Box.Distance(line.Points[^1]) || many[1].Box.Distance(line.Points[^1]) > many[1].Box.Distance(line.Points[0]));
        }
    }

    // What is in which group, and whom a note is about.
    private void Members()
    {
        foreach (var item in _items.Where(i => _parts.Contains(i.Kind) || i.Kind is "journey-task" or "timeline-period" or "timeline-event" or "words"))
        {
            var group = Inner(item.Box);
            if (item.Kind == "words")
            {
                // A group's heading stands in it, at its top.
                if (group is { } headed && item.Box.Bottom < headed.Box.Top + 30)
                {
                    _facts.Add("heading", headed.Name, item.Words);
                }
            }
            else if (_groups.Count > 0)
            {
                _facts.Add("in", item.Kind is "journey-task" or "timeline-period" or "timeline-event" ? item.Words : DiagramFacts.Name(Data(item.Owner, "id")), group?.Name);
            }
        }

        foreach (var (name, box) in _groups)
        {
            _facts.Add("group", name, _groups.Where(g => g.Box != box && g.Box.Holds(box)).OrderBy(g => g.Box.Height).Select(g => g.Name).FirstOrDefault());
        }

        foreach (var note in _items.Where(i => i.Kind == "note" && i.Owner.Parent is { } parent && !Is(parent, "sequence-note")))
        {
            var tie = _edges.Find(e => e.Kind == "tie" && e.From == note.Owner);
            var part = tie is null ? null : _items.Find(i => _parts.Contains(i.Kind) && i.Box.IsNear(tie.Points[^1]));
            _facts.Add("note", note.Words, part is null ? null : Data(part.Owner, "id"));
        }
    }

    private (string Name, Box Box)? Inner(Box box) => _groups.Where(g => g.Box.Holds(box)).OrderBy(g => g.Box.Height).Select(g => ((string, Box)?)g).FirstOrDefault();

    // A sequence is read from the top: each message, note, and start, part and end of a block after the one before.
    private void Order()
    {
        var steps = new List<(double Top, double Bottom, string What)>();
        foreach (var message in _items.Where(i => i.Kind == "message").GroupBy(i => i.Owner))
        {
            var box = message.Select(i => i.Box).Aggregate(Box.With);
            steps.Add((box.Top, box.Bottom, "message " + message.First().Words));
        }

        if (_lives.Count == 0)
        {
            return;
        }

        steps.AddRange(_items.Where(i => i.Kind == "note").Select(i => (i.Box.Top, i.Box.Bottom, "note " + i.Words)));
        foreach (var block in _items.Where(i => i.Kind == "block"))
        {
            // After its type, a heading is that of the part it stands in.
            var parts = _splits[block.Owner];
            var type = Data(block.Owner, "type");
            var heads = _headings[block.Owner].Skip(type == "rect" ? 0 : 1).ToList();
            steps.Add((block.Box.Top, block.Box.Top + 20, $"{type} {Heading(double.MinValue, parts.FirstOrDefault(double.MaxValue))}"));
            steps.AddRange(parts.Select((y, i) => (y, y + 20, $"part {Heading(y, parts.ElementAtOrDefault(i + 1) is > 0 and var next ? next : double.MaxValue)}")));
            steps.Add((block.Box.Bottom, block.Box.Bottom, "end"));

            string Heading(double top, double bottom) => string.Concat(heads.Where(h => h.Y > top && h.Y < bottom).Select(h => h.Words));
        }

        steps = [.. steps.OrderBy(s => s.Top).ThenBy(s => s.Bottom)];
        for (var i = 1; i < steps.Count; i++)
        {
            // Notes may stand beside each other.
            Refuse(steps[i].Top < steps[i - 1].Bottom - Slack && !(IsNote(steps[i].What) && IsNote(steps[i - 1].What)));
        }

        // Inside a block is also between its sides.
        foreach (var block in _items.Where(i => i.Kind == "block").Select(i => i.Box))
        {
            Refuse(_items.Exists(i => i.Kind is "note" or "message" && i.Box.Top > block.Top && i.Box.Bottom < block.Bottom + Slack && !block.Holds(i.Box)));
        }

        _facts.Add("order", InOrder(steps.Select(s => s.What)));
    }

    // A message starts and ends at the line of whom it names, where that line is: at its edge if there is a bar on it, or at the
    // head of one that comes in with it. One that does not is a fact that the text does not say.
    private void Reaches()
    {
        foreach (var (owner, points) in _messages)
        {
            foreach (var (point, actor) in ((DiagramPoint, string?)[])[(points[0], Data(owner, "from")), (points[^1], Data(owner, "to"))])
            {
                if (!_items.Exists(i => i.Kind == "actor" && Data(i.Owner, "id") == actor && i.Box.IsAtEdge(point)) && !IsOnLine(actor, point))
                {
                    _facts.Add("a message beside its line", actor);
                }
            }
        }

        bool IsOnLine(string? actor, DiagramPoint point)
        {
            var bars = _bars.Where(b => b.Actor == actor && point.Y >= b.Box.Top - Slack && point.Y <= b.Box.Bottom + Slack).Select(b => b.Box).ToList();
            return _lives.Exists(l => l.Actor == actor && point.Y >= l.Box.Top - Slack && point.Y <= l.Box.Bottom + Slack
                && (Math.Abs(l.Box.Left - point.X) <= Slack ? bars.Count == 0 : bars.Exists(b => Math.Min(Math.Abs(b.Left - point.X), Math.Abs(b.Right - point.X)) <= Slack)));
        }
    }

    // Who takes part stands from the left in the order of the text, over their own line, and in the box the text puts them in.
    private void Standing()
    {
        if (_lives.Count == 0)
        {
            return;
        }

        var heads = _items.Where(i => i.Kind == "actor").ToList();
        _facts.Add("columns", heads.OrderBy(h => h.Box.Middle.X).Select(h => Data(h.Owner, "id")).Distinct());
        foreach (var head in heads)
        {
            var id = Data(head.Owner, "id");
            Refuse(!_lives.Exists(l => l.Actor == id && Math.Abs(l.Box.Left - head.Box.Middle.X) <= Slack && (Math.Abs(l.Box.Top - head.Box.Bottom) <= Slack || Math.Abs(l.Box.Bottom - head.Box.Top) <= Slack)));
            if (!Is(head.Owner, "actor-bottom") && _around.Find(a => a.Box.Overlaps(head.Box)) is { Box: { } box, Title: var title })
            {
                _facts.Add("in", id, title);
                Refuse(!box.Holds(head.Box));
            }
        }

        // The bars of one stand on its line.
        foreach (var (actor, bar) in _bars)
        {
            Refuse(!_lives.Exists(l => l.Actor == actor && l.Box.Left >= bar.Left - Slack - (SequenceColumns.HalfBar * _bars.Count) && l.Box.Left <= bar.Right + Slack && l.Box.Top <= bar.Top + Slack && l.Box.Bottom >= bar.Bottom - Slack));
        }
    }

    /// <summary>The steps of a sequence to compare: of notes that follow each other, none is before the other.</summary>
    public static IEnumerable<string> InOrder(IEnumerable<string> steps)
    {
        var notes = new List<string>();
        foreach (var step in steps.Append(string.Empty))
        {
            if (IsNote(step))
            {
                notes.Add(step);
                continue;
            }

            foreach (var note in notes.Order(StringComparer.Ordinal))
            {
                yield return note;
            }

            notes.Clear();
            yield return step;
        }
    }

    private static bool IsNote(string step) => step.StartsWith("note ", StringComparison.Ordinal);

    // A git graph's branch is a line from its name on, and its commits go away from that. Without the names there is nothing to compare.
    private void Lanes()
    {
        var names = _items.Where(i => i.Kind == "gitgraph-branch").ToList();
        var last = double.MinValue;
        foreach (var commit in _items.Where(i => names.Count > 0 && i.Kind == "commit" && i.Words.Length == 0).OrderBy(c => int.Parse(Data(c.Owner, "index") ?? "0", CultureInfo.InvariantCulture)))
        {
            var (x, y) = commit.Box.Middle;
            var beside = names.Find(n => Math.Abs(n.Box.Middle.Y - y) <= Slack);
            var branch = beside ?? names.Find(n => Math.Abs(n.Box.Middle.X - x) <= Slack);
            var (way, far) = branch is null ? (null, 0) : beside is not null ? (x > branch.Box.Right ? "right" : "left", x) : y > branch.Box.Bottom ? ("down", y) : ("up", -y);
            _facts.Add("on", Data(commit.Owner, "index"), branch?.Words, way);
            Refuse(far <= last);
            last = far;
        }
    }

    // What happens in a period stands under it, in its order.
    private void Columns()
    {
        var bottoms = new Dictionary<string, Box>(StringComparer.Ordinal);
        foreach (var item in _items.Where(i => i.Kind is "timeline-period" or "timeline-event"))
        {
            var period = Data(item.Owner, item.Kind == "timeline-period" ? "index" : "period") ?? string.Empty;
            Refuse(bottoms.TryGetValue(period, out var before) && (Math.Abs(before.Middle.X - item.Box.Middle.X) > Slack || item.Box.Top < before.Bottom));
            bottoms[period] = item.Box;
        }
    }

    // Every task is at its days, and every date of the axis at its own. A fact that the text does not say is one too many.
    private void Dates()
    {
        var scale = DayScale.Of(_tasks);
        foreach (var task in _tasks)
        {
            if (scale is { } days && !IsAtItsDays(task, days))
            {
                _facts.Add("not at its day", $"{task.From:yyyy-MM-dd}");
            }
        }

        foreach (var mark in _items.Where(i => i.Kind == "words" && i.Owner.Parent is { } parent && Is(parent, "gantt-axis")))
        {
            // Without a scale, a mark that names no day may be wrong.
            if (scale is { } days ? !Says(mark.Words, days.DayAt(mark.Box.Middle.X))
                : DateTime.TryParseExact(mark.Owner.Value, "MMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                _facts.Add("not at its day", mark.Words);
            }
        }
    }

    // The day as the text asks for it, or without that as the library or DiagramRepairs writes it.
    private bool Says(string words, DateTime day) => _axisFormat is { } format
        ? words == DiagramText.Drawn(GanttAxis.Written(day, format))
        : words == DiagramText.Drawn(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            || words == DiagramText.Drawn(day.ToString("MMM d", CultureInfo.InvariantCulture));

    // A bar is as long as its days, or as the narrowest there is.
    private static bool IsAtItsDays(PlacedTask task, DayScale days)
    {
        var length = (task.To - task.From).TotalDays * days.Day;
        return task.IsMilestone ? Math.Abs(task.At - days.Of(task.From) - (length / 2)) <= Slack
            : Math.Abs(task.Left - days.Of(task.From)) <= Slack && Math.Abs(task.Right - task.Left - Math.Max(length, PlacedTask.Narrowest)) <= 2 * Slack;
    }

    private static DateTime Day(XElement task, string name) => DateTime.Parse(Data(task, name)!, CultureInfo.InvariantCulture);

    private static string? Data(XElement element, string name) => element.Attribute("data-" + name)?.Value;

    private static bool Is(XElement element, string name) => element.Attribute("class")?.Value.Split(' ').Contains(name) == true || (name == "marker" && element.Name.LocalName == name);

    /// <param name="IsAlone">Whether nothing else may lie on it.</param>
    private sealed record Item(string Kind, XElement Owner, Box Box, string Words, bool IsAlone);

    private sealed record Box(double Left, double Top, double Right, double Bottom)
    {
        public double Width => Right - Left;

        public double Height => Bottom - Top;

        /// <summary>Without the room beside the words of a line or a note: another thing may touch that.</summary>
        public Box Words => new(Left + 6, Top, Right - 6, Bottom);

        public DiagramPoint Middle => new((Left + Right) / 2, (Top + Bottom) / 2);

        public static Box Of(DiagramShape shape)
        {
            var (left, top, right, bottom) = BoundsOf(shape);
            return new(left, top, right, bottom);
        }

        public static Box With(Box a, Box b) => new(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));

        public bool Overlaps(Box other) => Left < other.Right - Slack && other.Left < Right - Slack && Top < other.Bottom - Slack && other.Top < Bottom - Slack;

        public bool Holds(Box other) => other.Left >= Left - Slack && other.Right <= Right + Slack && other.Top >= Top - Slack && other.Bottom <= Bottom + Slack;

        public bool HasCentreOf(Box other) => other.Middle is var (x, y) && x > Left && x < Right && y > Top && y < Bottom;

        public double Distance(DiagramPoint p) => Math.Max(0, Math.Max(Left - p.X, p.X - Right)) + Math.Max(0, Math.Max(Top - p.Y, p.Y - Bottom));

        public bool IsNear(DiagramPoint p) => Distance(p) <= Slack;

        public bool IsAtEdge(DiagramPoint p) => IsNear(p) && Math.Min(Math.Min(Math.Abs(p.X - Left), Math.Abs(p.X - Right)), Math.Min(Math.Abs(p.Y - Top), Math.Abs(p.Y - Bottom))) <= Slack;
    }

    private sealed record Line(string Kind, XElement From, DiagramPoint[] Points, bool IsDashed)
    {
        private readonly Box _box = new(Points.Min(p => p.X), Points.Min(p => p.Y), Points.Max(p => p.X), Points.Max(p => p.Y));

        private string Look => $"{IsDashed} {Data(From, "style")}";

        public bool Crosses(Box box)
        {
            if (_box.Right < box.Left || _box.Left > box.Right || _box.Bottom < box.Top || _box.Top > box.Bottom)
            {
                return false;
            }

            // In steps: a box is never as small as one.
            for (var i = 1; i < Points.Length; i++)
            {
                var (a, b) = (Points[i - 1], Points[i]);
                var steps = Math.Max(1, (int)((Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y)) / 3));
                for (var n = 0; n <= steps; n++)
                {
                    var (x, y) = (a.X + ((b.X - a.X) * n / steps), a.Y + ((b.Y - a.Y) * n / steps));
                    if (x > box.Left + Slack && x < box.Right - Slack && y > box.Top + Slack && y < box.Bottom - Slack)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // The words of a line back to its own part stand beside it.
        public bool Reaches(Box box) => Crosses(box) || Array.Exists(Points, p => box.Distance(p) <= 10);

        // Two lines on each other are one to the eye. They may part from one end that looks the same for both, or meet there.
        public bool Hides(Line other)
        {
            if (_box.Right < other._box.Left - Slack || _box.Left > other._box.Right + Slack || _box.Bottom < other._box.Top - Slack || _box.Top > other._box.Bottom + Slack)
            {
                return false;
            }

            var shared = 0d;
            for (var i = 1; i < Points.Length; i++)
            {
                for (var j = 1; j < other.Points.Length; j++)
                {
                    shared += Common(Points[i - 1], Points[i], other.Points[j - 1], other.Points[j]);
                }
            }

            return shared > Shared && !(Look == other.Look && Forks(other, shared));
        }

        private bool Forks(Line other, double shared)
        {
            var (isStart, isEnd) = (IsSame(Points[0], other.Points[0]) && Head("start") == other.Head("start"), IsSame(Points[^1], other.Points[^1]) && Head("end") == other.Head("end"));
            return isStart != isEnd && shared < Length() - Shared && shared < other.Length() - Shared;
        }

        private static bool IsSame(DiagramPoint a, DiagramPoint b) => Math.Abs(a.X - b.X) <= Slack && Math.Abs(a.Y - b.Y) <= Slack;

        private bool Head(string end) => From.Attribute("marker-" + end) is not null;

        private double Length() => Points.Skip(1).Zip(Points, (a, b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y)).Sum();

        // How long two pieces run on each other; the library's lines go straight up, down or to a side.
        private static double Common(DiagramPoint a, DiagramPoint b, DiagramPoint c, DiagramPoint d)
        {
            if (Math.Abs(a.X - b.X) < 0.1 && Math.Abs(c.X - d.X) < 0.1 && Math.Abs(a.X - c.X) <= Slack)
            {
                return Math.Max(0, Math.Min(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)) - Math.Max(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)));
            }

            return Math.Abs(a.Y - b.Y) < 0.1 && Math.Abs(c.Y - d.Y) < 0.1 && Math.Abs(a.Y - c.Y) <= Slack
                ? Math.Max(0, Math.Min(Math.Max(a.X, b.X), Math.Max(c.X, d.X)) - Math.Max(Math.Min(a.X, b.X), Math.Min(c.X, d.X)))
                : 0;
        }
    }
}
