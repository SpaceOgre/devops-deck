using System.Globalization;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Writes the parts of a sequence diagram as the drawing library would: the same classes, notes and names of colours, which
/// <see cref="DiagramSvg"/> knows. Each kind of part has a layer, so a later one lies on those before.
/// </summary>
internal sealed class SequenceDrawing(DiagramColours colours)
{
    private const string Text = "var(--fg)";
    private const string LineColour = "var(--line)";
    private const string Strong = "color-mix(in srgb, var(--fg) 68%, var(--bg))";
    private const string Soft = "color-mix(in srgb, var(--fg) 26%, var(--bg))";
    private const string Accent = "var(--accent)";
    private const string BlockColour = "#4e79a7";

    private static readonly XNamespace _svg = "http://www.w3.org/2000/svg";

    private readonly XElement _boxes = new(_svg + "g");
    private readonly XElement _blocks = new(_svg + "g");
    private readonly XElement _lines = new(_svg + "g");
    private readonly XElement _bars = new(_svg + "g");
    private readonly XElement _messages = new(_svg + "g");
    private readonly XElement _notes = new(_svg + "g");
    private readonly XElement _heads = new(_svg + "g");

    /// <summary>The name of a message's end, as the library names it.</summary>
#pragma warning disable CS8524 // Only a name of its own is a head: a new one must be named here.
    public static string NameOf(SequenceHead head) => head switch
    {
        SequenceHead.None => string.Empty,
        SequenceHead.Arrow => "arrow",
        SequenceHead.Open => "open",
        SequenceHead.Cross => "cross",
    };

    private static string NameOf(SequenceSide side) => side switch
    {
        SequenceSide.Left => "left",
        SequenceSide.Right => "right",
        SequenceSide.Over => "over",
    };
#pragma warning restore CS8524

    /// <summary>Who takes part: at the top, where it comes in, or once more at the end.</summary>
    public void Head(SequenceActor actor, SequenceWords name, double x, double half, double top, double height, bool isFoot)
    {
        var middle = top + (height / 2);
        var head = Element("g", ("class", isFoot ? "actor actor-bottom" : "actor"), ("data-id", actor.Id), ("data-type", actor.IsPerson ? "actor" : "participant"));
        head.Add(Rectangle(x - half, top, x + half, top + height, 8, Mix("#646464", 11, "--bg"), Mix("#646464", 74, "--fg"), 1.25));
        if (actor.IsPerson)
        {
            var person = Element("g", ("transform", $"translate({Number(x - half + 21)} {Number(middle)})"), ("fill", "none"), ("stroke", Mix("#646464", 44, "--fg")), ("stroke-width", "1.6"), ("stroke-linecap", "round"), ("stroke-linejoin", "round"));
            person.Add(Element("circle", ("cx", "0"), ("cy", "-4.5"), ("r", "3.6")), Element("path", ("d", "M-7 8 C-7 1.5 7 1.5 7 8")));
            head.Add(person);
        }

        Words(head, name, x + (actor.IsPerson ? 13 : 0), middle - (name.Lines.Count * 9), 0.5, SequenceColumns.Normal, 18, 500, Text);
        _heads.Add(head);
    }

    /// <summary>The line down from one, as long as it is there.</summary>
    public void Line(string actor, double x, double top, double bottom) =>
        _lines.Add(Element("line", ("class", "lifeline"), ("data-actor", actor), ("x1", Number(x)), ("y1", Number(top)), ("x2", Number(x)), ("y2", Number(bottom)), ("stroke", Soft), ("stroke-width", "1.25"), ("stroke-dasharray", "4 4")));

    /// <summary>The end of one that is gone.</summary>
    public void Destroy(string actor, double x, double y) =>
        _bars.Add(Element("path", ("class", "destroy"), ("data-actor", actor), ("d", string.Create(CultureInfo.InvariantCulture, $"M{x - 7:0.##},{y - 7:0.##} L{x + 7:0.##},{y + 7:0.##} M{x + 7:0.##},{y - 7:0.##} L{x - 7:0.##},{y + 7:0.##}")), ("fill", "none"), ("stroke", Strong), ("stroke-width", "2"), ("stroke-linecap", "round")));

    /// <summary>The bar of one at work.</summary>
    public void Bar(string actor, double left, int level, double top, double bottom)
    {
        var bar = Rectangle(left, top, left + (2 * SequenceColumns.HalfBar), bottom, 3, Mix(Accent, 15, "--bg"), Mix(Accent, 74, "--fg"), 1.25);
        bar.Add(new XAttribute("class", "activation"), new XAttribute("data-actor", actor), new XAttribute("data-level", level));

        // One that started in another lies on it, whichever ends first.
        var above = _bars.Elements().FirstOrDefault(b => int.TryParse(b.Attribute("data-level")?.Value, CultureInfo.InvariantCulture, out var other) && other > level);
        if (above is null)
        {
            _bars.Add(bar);
        }
        else
        {
            above.AddBeforeSelf(bar);
        }
    }

    /// <summary>A message along <paramref name="points"/>.</summary>
    /// <param name="at">Where its words start from the top, and what of them is there.</param>
    public void Message(string from, string to, SequenceStep.Message message, DiagramPoint[] points, SequenceWords words, DiagramPoint at, double anchor)
    {
        var part = Element("g", ("class", "message"), ("data-from", from), ("data-to", to), ("data-line-style", message.IsDashed ? "dashed" : "solid"));
        var line = Element("polyline", ("points", string.Join(' ', points.Select(p => $"{Number(p.X)},{Number(p.Y)}"))), ("fill", "none"), ("stroke", LineColour), ("stroke-width", "1.5"));
        if (message.IsDashed)
        {
            line.Add(new XAttribute("stroke-dasharray", "5 4"));
        }

        if (message.IsBoth)
        {
            line.Add(new XAttribute("marker-start", "url(#sequence-mk-arrow-s)"));
        }

        if (message.Head != SequenceHead.None)
        {
            line.Add(new XAttribute("marker-end", $"url(#sequence-mk-{NameOf(message.Head)})"));
        }

        part.Add(line);
        if (message.Number is { } number)
        {
            // On the start of the line, or after the head that is there.
            var said = number.ToString(CultureInfo.InvariantCulture);
            var half = SequenceColumns.HalfNumber(message);
            var x = points[0].X + (message.IsBoth ? (points[1].X > points[0].X ? 1 : -1) * (half + SequenceColumns.Head) : 0);
            var badge = Element("g", ("class", "autonumber"));
            badge.Add(Rectangle(x - half, points[0].Y - 9, x + half, points[0].Y + 9, 9, Accent, "var(--bg)", 1.5));
            Words(badge, new([said], 0), x, points[0].Y - 8, 0.5, SequenceColumns.Small, 16, 600, "var(--bg)");
            part.Add(badge);
        }

        Words(part, words, at.X, at.Y, anchor, SequenceColumns.Small, 16, 500, Text);
        _messages.Add(part);
    }

    public void Note(SequenceStep.Note note, SequenceWords words, double left, double right, double top, double height)
    {
        var part = Element("g", ("class", "sequence-note"), ("data-position", NameOf(note.Side)), ("data-actors", note.About));
        var box = Element("g", ("class", "note"));
        box.Add(Rectangle(left, top, right, top + height, 4, Mix(Accent, 9, "--bg"), Mix(Accent, 42, "--bg"), 1), Rectangle(left, top, left + 3, top + height, 0, Accent, null, 0));
        Words(box, words, (left + right) / 2, top + 6, 0.5, SequenceColumns.Small, 16, 500, Mix(Accent, 44, "--fg"));
        part.Add(box);
        _notes.Add(part);
    }

    /// <summary>A box around some of those who take part.</summary>
    public void Box(IReadOnlyList<string> actors, SequenceWords title, double left, double right, double top, double bottom)
    {
        var box = Element("g", ("class", "actor-box"), ("data-actors", string.Join(',', actors)));
        box.Add(Rectangle(left, top, right, bottom, 8, "color-mix(in srgb, var(--fg) 6%, var(--bg))", null, 0));
        Words(box, title, (left + right) / 2, top + 5, 0.5, SequenceColumns.Normal, 18, 600, Text);
        _boxes.Add(box);
    }

    /// <summary>Starts a block; how high it is is known at its end.</summary>
    public Block Open(string type, double left, double right, double top)
    {
        var part = Element("g", ("class", "block"), ("data-type", type));
        _blocks.Add(part);
        return new(part, type, left, right, top);
    }

    /// <summary>The whole drawing.</summary>
    public XElement Whole(double width, double height)
    {
        var drawing = Element("svg", ("viewBox", $"0 0 {Number(width)} {Number(height)}"), ("width", Number(width)), ("height", Number(height)),
            ("style", $"--bg:{Hex(colours.Background)};--fg:{Hex(colours.Text)};--line:{Hex(colours.Line)};--accent:{Hex(colours.Accent)};--fs-xs:0.75rem;--fs-s:0.875rem"));
        drawing.Add(
            Element("defs",
                Marker("arrow", 10, Element("polygon", ("points", "0,1.5 10,6 0,10.5"), ("fill", LineColour), ("stroke", LineColour), ("stroke-width", "1"))),
                Marker("arrow-s", 0, Element("polygon", ("points", "10,1.5 0,6 10,10.5"), ("fill", LineColour), ("stroke", LineColour), ("stroke-width", "1"))),
                Marker("open", 10, Element("path", ("d", "M0,1.5 L10,6 L0,10.5"), ("fill", "none"), ("stroke", LineColour), ("stroke-width", "1.5"), ("stroke-linecap", "round"))),
                Marker("cross", 14, Element("path", ("d", "M0,1 L10,11 M10,1 L0,11"), ("fill", "none"), ("stroke", Strong), ("stroke-width", "2"), ("stroke-linecap", "round")))),
            _boxes, _blocks, _lines, _bars, _messages, _notes, _heads);
        return drawing;

        static XElement Marker(string name, int reference, XElement shape) => new(_svg + "marker", new XAttribute("id", $"sequence-mk-{name}"), new XAttribute("refX", reference), new XAttribute("refY", 6), new XAttribute("orient", "auto"), shape);
    }

    private static void Words(XElement parent, SequenceWords words, double x, double top, double anchor, double size, double height, int weight, string colour)
    {
        // Without words it is there too: a message that says nothing says so. The middle of a small letter is in the middle of its line.
        var y = top + (height / 2) + (size * 0.35);
        var text = Element("text", ("x", Number(x)), ("y", Number(y)), ("text-anchor", anchor > 0 ? "middle" : "start"), ("font-size", size > SequenceColumns.Small ? "var(--fs-s)" : "var(--fs-xs)"), ("font-weight", Number(weight)), ("fill", colour));
        foreach (var (i, line) in words.Lines.Index())
        {
            text.Add(Element("tspan", ("x", Number(x)), ("dy", i == 0 ? "0" : Number(height))));
            text.Elements().Last().Value = DiagramText.Written(line);
        }

        parent.Add(text);
    }

    private static XElement Rectangle(double left, double top, double right, double bottom, double round, string fill, string? stroke, double width)
    {
        var box = Element("rect", ("x", Number(left)), ("y", Number(top)), ("width", Number(right - left)), ("height", Number(bottom - top)), ("rx", Number(round)), ("ry", Number(round)), ("fill", fill));
        if (stroke is not null)
        {
            box.Add(new XAttribute("stroke", stroke), new XAttribute("stroke-width", Number(width)));
        }

        return box;
    }

    private static XElement Element(string name, params (string Name, string Value)[] attributes) => new(_svg + name, attributes.Select(a => new XAttribute(a.Name, a.Value)));

    private static XElement Element(string name, params XElement[] parts) => new(_svg + name, parts);

    private static string Mix(string colour, int part, string with) => $"color-mix(in srgb, {colour} {part}%, var({with}))";

    private static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Hex(DiagramColour colour) => $"#{colour.R:x2}{colour.G:x2}{colour.B:x2}";

    /// <summary>A block that is being drawn.</summary>
    internal sealed class Block(XElement part, string type, double left, double right, double top)
    {
        private readonly string _edge = Mix(BlockColour, 42, "--bg");

        /// <summary>The line above its next part.</summary>
        public void Split(double y) =>
            part.Add(Element("line", ("x1", Number(left)), ("y1", Number(y)), ("x2", Number(right)), ("y2", Number(y)), ("stroke", _edge), ("stroke-width", "1.25"), ("stroke-dasharray", "5 4")));

        public void Heading(SequenceWords words, double x, double y) => Words(part, words, x, y, 0, SequenceColumns.Normal, 18, 600, Mix(BlockColour, 44, "--fg"));

        public void End(double bottom)
        {
            if (type == "rect")
            {
                part.AddFirst(Rectangle(left, top, right, bottom, 4, Mix(Accent, 10, "--bg"), Mix(Accent, 24, "--bg"), 1));
                return;
            }

            var width = SequenceColumns.TypeWidth(type);
            var corner = Rectangle(left, top, left + width, top + 21, 6, Mix(BlockColour, 22, "--bg"), _edge, 1.25);
            part.AddFirst(Rectangle(left, top, right, bottom, 6, Mix(BlockColour, 6, "--bg"), _edge, 1.25), corner);
            var name = new XElement(_svg + "g");
            Words(name, new([type], 0), left + (width / 2), top + 2.5, 0.5, SequenceColumns.Small, 16, 600, Mix(BlockColour, 44, "--fg"));
            corner.AddAfterSelf(name.Elements());
        }
    }
}
