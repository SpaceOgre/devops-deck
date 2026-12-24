using System.Globalization;
using System.Xml.Linq;
using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// The app's own layout of sequences (<see cref="SequenceLayout"/>): measured here from what is drawn, with nothing of
/// <see cref="DiagramPlaces"/>, which looks at the same things while the app runs.
/// </summary>
public sealed class SequenceLayoutTests
{
    private const double Near = 0.6;

    [Test]
    [Arguments("nobody says anything", "sequenceDiagram\nparticipant A\nactor B as Some one")]
    [Arguments("only a note", "sequenceDiagram\nNote over A,B: intro")]
    [Arguments("notes after each other", "sequenceDiagram\nA->>B: m1\nNote over A: n1\nNote over A: n2\nNote left of A: n3\nNote right of B: n4")]
    [Arguments("a note first and last in each part", "sequenceDiagram\nalt ok\nNote over B: first\nA->>B: m1\nNote over B: last\nelse no\nNote over B: n\nend\nNote over A: out")]
    [Arguments("a note of many lines", "sequenceDiagram\nA->>B: m1\nNote over A,B: one<br>two<br>three<br>four<br>five\nB->>A: m2")]
    [Arguments("a note of three lines after a block", "sequenceDiagram\nloop r\nA->>B: m1\nend\nNote right of B: one<br>two<br>three\nA->>B: m2")]
    [Arguments("a message to oneself at work in a block", "sequenceDiagram\nA->>+B: m1\nloop r\nB->>+B: think\nB->>-B: done\nend\nB-->>-A: m2")]
    [Arguments("blocks right in blocks", "sequenceDiagram\nloop r\nalt a\npar b\ncritical c\nA->>B: x\noption d\nend\nend\nelse e\nend\nend")]
    [Arguments("empty blocks", "sequenceDiagram\nA->>B: m1\nopt x\nend\nloop\nend\nalt\nelse\nelse y\nend\nrect rgb(1,2,3)\nend\nA->>B: m2")]
    [Arguments("lines without a head", "sequenceDiagram\nA->B: x\nB-->A: y")]
    [Arguments("at work without a message", "sequenceDiagram\nparticipant A\nactivate A\nA->>B: x\nactivate A\nNote over A: n\ndeactivate A\ndeactivate A\nactivate A")]
    [Arguments("work that ends at once", "sequenceDiagram\nA->>+B: x\ndeactivate B\nactivate B\ndeactivate B\nA->>B: y")]
    [Arguments("numbers that start, stop and go on", "sequenceDiagram\nA->>B: a\nautonumber 10 5\nA->>B: b\nautonumber off\nA->>B: c\nautonumber\nA->>B: d")]
    [Arguments("boxes", "sequenceDiagram\nbox rgb(3, 4, 5) One with a rather long title for a single one\nparticipant A\nend\nbox Two\nparticipant B\nactor C\nend\nA->>C: from one to the other\nB->>A: and back")]
    [Arguments("coming and going", "sequenceDiagram\nA->>B: x\ncreate participant C as Some<br>one\nB->>C: hello\nactivate C\nC->>C: work\ndestroy C\nC-xB: bye\ncreate actor D\nB->>D: next")]
    [Arguments("how to break words", "sequenceDiagram\nparticipant A as wrap: Alice\nA->>B:wrap: some words\nNote over A: nowrap: more")]
    [Arguments("a message without words", "sequenceDiagram\nA->>B:\nB-->>A: ")]
    [Arguments("names with spaces", "sequenceDiagram\nparticipant Web Shop as The shop\nparticipant Pay As\nWeb Shop->>Pay As: x")]
    [Arguments("work of one who is named after it starts", "sequenceDiagram\nactivate B\nNote over A: n\nA->>B: x\nB-->>-A: y")]
    [Arguments("work of one who goes with the message", "sequenceDiagram\nA->>B: x\ndestroy B\nA->>+B: bye\nA->>A: after")]
    [Arguments("capitals", "sequenceDiagram\nParticipant A As One\nACTOR B\nAutoNumber\nLoop often\nA->>B: x\nNOTE Right Of B: n\nEnd\nALT a\nA-Xb: y\nElse b\nActivate B\nB->>A: z\nDeactivate B\nEND\nCreate Participant C\nA->>C: c\nDestroy C\nA->>C: d")]
    [Arguments("a name said twice", "sequenceDiagram\nparticipant A as One\nparticipant A as Two\nparticipant A\nA->>B: x")]
    public async Task Each_is_drawn_in_its_place(string what, string text)
    {
        var drawn = await Diagrams.DrawAsync(text);

        await Assert.That(drawn.WhyNot).IsNull().Because(what);
        await Assert.That(new Drawing(await PlaceAsync(text)).Faults()).IsEmpty().Because(what);
    }

    [Test]
    [Arguments("work of nobody ends", "sequenceDiagram\nA->>B: x\ndeactivate B")]
    [Arguments("work of one who is never named", "sequenceDiagram\nactivate C\nA->>B: x")]
    [Arguments("work of one who comes later", "sequenceDiagram\nactivate C\nA->>B: x\ncreate participant C\nA->>C: y")]
    [Arguments("work of nobody ends before it starts", "sequenceDiagram\ndeactivate B\nactivate B\nA->>B: x")]
    [Arguments("one who is gone", "sequenceDiagram\nA->>B: x\ndestroy B\nA-xB: y\nA->>B: z")]
    [Arguments("one who goes without a message", "sequenceDiagram\nA->>B: x\ndestroy B")]
    [Arguments("one who goes with a message of others", "sequenceDiagram\nA->>B: x\ndestroy B\nA->>C: y")]
    [Arguments("one who comes without a message", "sequenceDiagram\nA->>B: x\ncreate participant C\nA->>B: y")]
    [Arguments("one who comes twice", "sequenceDiagram\nA->>B: x\ncreate participant B\nA->>B: y")]
    [Arguments("a box with others between", "sequenceDiagram\nparticipant A\nparticipant B\nparticipant C\nbox X\nparticipant A\nparticipant C\nend\nA->>B: y")]
    [Arguments("an empty box", "sequenceDiagram\nbox X\nend\nA->>B: y")]
    [Arguments("a message in a box", "sequenceDiagram\nbox X\nA->>B: y\nend")]
    [Arguments("one in two boxes", "sequenceDiagram\nbox X\nparticipant A\nend\nbox Y\nparticipant A\nend\nA->>B: y")]
    [Arguments("a number of zero", "sequenceDiagram\nautonumber 0\nA->>B: y")]
    [Arguments("other shapes of those who take part", "sequenceDiagram\nparticipant A@{ \"type\": \"database\" }\nA->>B: y")]
    [Arguments("a half head", "sequenceDiagram\nA-|\\B: y")]
    public async Task What_is_not_clear_or_not_covered_shows_as_text(string what, string text)
    {
        var drawn = await Diagrams.DrawAsync(text);

        await Assert.That(drawn.Picture).IsNull().Because(what);
        await Assert.That(drawn.WhyNot).IsNotEmpty();
    }

    // The same seeds each time: with a failure, the number gives the text.
    [Test]
    public async Task Any_sequence_is_drawn_in_its_place()
    {
        var failures = new List<string>();
        for (var seed = 0; seed < 400; seed++)
        {
            var (text, order) = RandomSequences.Make(seed);
            var drawn = await Diagrams.DrawAsync(text);
            var drawing = new Drawing(await PlaceAsync(text));
            failures.AddRange(drawing.Faults().Prepend(drawn.WhyNot).OfType<string>().Select(f => $"{seed}: {f}"));
            if (!drawing.Order().SequenceEqual(order))
            {
                failures.Add($"{seed}: another order");
            }
        }

        await Assert.That(failures).IsEmpty();
    }

    // What this looks for it can find: each fault made on purpose is one, and the app shows the text.
    [Test]
    [Arguments("a message beside its line", "message", 14, 0)]
    [Arguments("a note on a message", "sequence-note", 0, -30)]
    [Arguments("a bar beside its line", "activation", 25, 0)]
    [Arguments("a head beside its line", "actor", 12, 0)]
    [Arguments("a block above what it holds", "block", 0, -70)]
    [Arguments("a block beside what it holds", "block", 60, 0)]
    public async Task A_thing_moved_from_its_place_is_noticed(string what, string kind, int right, int down)
    {
        const string Text = "sequenceDiagram\nparticipant A\nparticipant B\nA->>+B: m1\nNote over A,B: n\nalt a\nB->>A: m2\nelse b\nB->>B: m3\nend\nB-->>-A: m4";
        var drawing = await PlaceAsync(Text);
        await Assert.That(new Drawing(drawing).Faults()).IsEmpty();

        var thing = drawing.Descendants().First(e => e.Attribute("class")?.Value == kind);
        thing.ReplaceWith(new XElement(drawing.Name.Namespace + "g", new XAttribute("transform", $"translate({right},{down})"), new XElement(thing)));

        await Assert.That(DiagramDrawing.Read(Diagrams.Read(Text), drawing, Diagrams.Colours).Picture).IsNull().Because(what);
        await Assert.That(new Drawing(drawing).Faults()).IsNotEmpty().Because(what);
    }

    [Test]
    public async Task A_message_leaves_and_reaches_the_edge_of_the_innermost_bar()
    {
        var drawing = new Drawing(await PlaceAsync("sequenceDiagram\nparticipant A\nparticipant B\nparticipant C\nA->>+B: a\nA->>+B: b\nC->>B: c\nB->>-A: d\nB->>-C: e"));
        var (b, c) = (drawing.Lines["B"].Left, drawing.Messages.Select(m => m.Points).ToList());

        await Assert.That(c[0][^1].X).IsEqualTo(b - 5).Within(Near);
        await Assert.That(c[1][^1].X).IsEqualTo(b - 5).Within(Near);
        await Assert.That(c[2][^1].X).IsEqualTo(b + 10).Within(Near);
        await Assert.That(c[3][0].X).IsEqualTo(b - 5).Within(Near);
        await Assert.That(c[4][0].X).IsEqualTo(b + 5).Within(Near);
    }

    [Test]
    public async Task Work_that_starts_as_the_line_ends_has_no_bar()
    {
        var drawing = await PlaceAsync("sequenceDiagram\nA->>B: x\ndestroy B\nA->>+B: bye\nA->>A: after");

        await Assert.That(drawing.Descendants().Any(e => e.Attribute("class")?.Value == "activation")).IsFalse();
    }

    // Mermaid gives one a place where it is named otherwise, and its bar starts where the work does.
    [Test]
    public async Task Work_starts_before_its_participant_is_named_and_gives_it_no_place()
    {
        var place = await PlaceAsync("sequenceDiagram\nactivate B\nNote over A: n\nA->>B: x\nB-->>-A: y");
        var drawing = new Drawing(place);
        var bar = place.Descendants().Single(e => e.Attribute("class")?.Value == "activation");
        var note = place.Descendants().First(e => e.Attribute("class")?.Value == "note");

        await Assert.That(drawing.Lines["A"].Left).IsLessThan(drawing.Lines["B"].Left);
        await Assert.That(double.Parse(bar.Attribute("y")!.Value, CultureInfo.InvariantCulture)).IsLessThan(double.Parse(note.Elements().First().Attribute("y")!.Value, CultureInfo.InvariantCulture));
    }

    [Test]
    public async Task Words_of_the_language_may_be_in_capitals_but_names_differ_by_them()
    {
        const string Text = "sequenceDiagram\nparticipant A as One\nactor B\nautonumber\nalt yes\nA-xB: Loop\nelse no\nnote over A,B: End\nend\nactivate B\nB->>A: x\ndeactivate B";
        var capitals = Text;
        foreach (var word in (string[])["participant", " as ", "actor", "autonumber", "alt", "-x", "else", "note over", "end\n", "deactivate", "\nactivate"])
        {
            capitals = capitals.Replace(word, word.ToUpperInvariant(), StringComparison.Ordinal);
        }

        await Assert.That(capitals).Contains("\nDEACTIVATE B");
        await Assert.That(Diagrams.Text(await Diagrams.DrawAsync(capitals))).IsEqualTo(Diagrams.Text(await Diagrams.DrawAsync(Text)));
        await Assert.That(new Drawing(await PlaceAsync("sequenceDiagram\na->>A: x")).Lines.Count).IsEqualTo(2);
        await Assert.That((await Diagrams.DrawAsync("SEQUENCEDIAGRAM\nA->>B: x")).Picture).IsNull();
    }

    [Test]
    public async Task Numbers_count_every_message_and_show_only_when_they_are_on()
    {
        var drawing = await PlaceAsync("sequenceDiagram\nA->>B: a\nautonumber\nA->>B: b\nautonumber off\nA->>B: c\nautonumber\nA->>B: d\nautonumber 10 5\nA->>B: e\nA->>B: f\nautonumber 3\nA->>B: g\nA->>B: h");

        await Assert.That(drawing.Descendants().Where(e => e.Attribute("class")?.Value == "autonumber").Select(e => e.Value)).IsEquivalentTo(["2", "4", "10", "15", "3", "4"]);
    }

    [Test]
    [Arguments("box Aqua The group", "The group", true)]
    [Arguments("box rgb(1, 2, 3) The group", "The group", true)]
    [Arguments("box lightgrey The group", "The group", true)]
    [Arguments("box transparent Aqua", "Aqua", false)]
    [Arguments("box The group", "The group", false)]
    [Arguments("box Control plane", "Control plane", false)]
    [Arguments("box", "", false)]
    public async Task A_box_has_its_title_without_its_colour(string box, string title, bool hasOwnColour)
    {
        var drawn = await Diagrams.DrawAsync($"sequenceDiagram\n{box}\nparticipant A\nend\nA->>B: x");
        var words = Diagrams.Words(drawn);

        await Assert.That(words.Contains(title)).IsEqualTo(title.Length > 0);
        await Assert.That(words.Count).IsEqualTo(title.Length > 0 ? 6 : 5);
        await Assert.That(drawn.Picture!.Lacks).IsEqualTo(hasOwnColour ? "Its own colours are not used." : null);
    }

    [Test]
    [Arguments("one two three", 40, "one|two|three")]
    [Arguments("one two three", 500, "one two three")]
    [Arguments("one<br/>two  three<br>", 500, "one|two three")]
    [Arguments("one<br><br>two", 500, "one||two")]
    [Arguments("abcdefghij kl", 30, "abcd|efghi|j kl")]
    [Arguments("a &lt;b&gt; #35;1 &amp;lt;", 500, "a <b> #1 &lt;")]
    [Arguments("e\u0301e\u0301e\u0301e\u0301", 16, "e\u0301|e\u0301|e\u0301|e\u0301")]
    public async Task Words_break_where_a_line_is_full(string words, double most, string lines)
    {
        await Assert.That(string.Join('|', SequenceWords.Of(words, most, 12, isBold: false).Lines)).IsEqualTo(lines);
    }

    // The work grows with the text, and the text has a limit: the largest of each kind is drawn, or refused before it is placed.
    [Test]
    public async Task The_largest_texts_are_drawn_or_refused()
    {
        var many = string.Concat(Enumerable.Range(0, 60).Select(i => $"participant P{i}\n"));
        var deep = string.Concat(Enumerable.Repeat("loop words\n", 15)) + "A->>B: x\n" + string.Concat(Enumerable.Repeat("end\n", 15));

        await Assert.That((await Diagrams.DrawAsync("sequenceDiagram\n" + deep)).WhyNot).IsNull();
        await Assert.That((await Diagrams.DrawAsync("sequenceDiagram\n" + many + string.Concat(Enumerable.Range(0, 100).Select(i => $"P{i % 60}->>P{i * 7 % 60}: some words {i}\n")))).WhyNot).IsNull();
        await Assert.That((await Diagrams.DrawAsync("sequenceDiagram\n" + many + "A->>B: x\nC->>D: y")).WhyNot).IsEqualTo("It is too large to draw.");
        await Assert.That((await Diagrams.DrawAsync("sequenceDiagram\n" + string.Concat(Enumerable.Repeat("loop x\n", 30)) + string.Concat(Enumerable.Repeat("end\n", 30)))).WhyNot).IsEqualTo("It is too large to draw.");
        await Assert.That((await Diagrams.DrawAsync("sequenceDiagram\n" + string.Concat(Enumerable.Repeat("A->>B:x;A->>B:x;A->>B:x\n", 300)))).WhyNot).IsEqualTo("It is too large to draw.");
    }

    private static Task<XElement> PlaceAsync(string text) => DiagramDrawing.PlaceAsync(Diagrams.Read(text), Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);

    private readonly record struct Area(double Left, double Top, double Right, double Bottom)
    {
        public bool Meets(Area other) => Left < other.Right - Near && other.Left < Right - Near && Top < other.Bottom - Near && other.Top < Bottom - Near;

        public bool Holds(Area other) => other.Left >= Left - Near && other.Right <= Right + Near && other.Top >= Top - Near && other.Bottom <= Bottom + Near;
    }

    private sealed record Message(string From, string To, List<DiagramPoint> Points, Area Area);

    /// <summary>Where everything of a drawing is.</summary>
    private sealed class Drawing
    {
        private readonly XElement _drawing;
        private readonly List<(string What, Area Area)> _words = [];
        private readonly List<(string Actor, Area Area)> _bars;
        private readonly List<(string Actor, Area Area)> _heads;
        private readonly List<Area> _notes;
        private readonly List<(XElement Block, Area Area)> _blocks;
        private readonly Area _whole;

        public Drawing(XElement drawing)
        {
            _drawing = drawing;
            var size = drawing.Attribute("viewBox")!.Value.Split(' ').Select(Read).ToList();
            _whole = new(0, 0, size[2], size[3]);
            foreach (var text in drawing.Descendants().Where(e => e.Name.LocalName == "tspan"))
            {
                var parent = text.Parent!;
                var y = Number(parent, "y") + text.ElementsBeforeSelf().Append(text).Sum(s => Number(s, "dy"));
                var size1 = parent.Attribute("font-size")!.Value.Contains("xs", StringComparison.Ordinal) ? 12 : 14;
                var width = DiagramPlaces.WidthOf(DiagramText.Shown(text.Value), size1, parent.Attribute("font-weight")!.Value == "600");
                var left = Number(text, "x") - (parent.Attribute("text-anchor")!.Value == "middle" ? width / 2 : 0);
                _words.Add((text.Value, Moved(text, new(left, y - (size1 * 0.75), left + width, y + (size1 * 0.2)))));
            }

            Lines = Of("lifeline").ToDictionary(l => Data(l, "actor"), l => Moved(l, new(Number(l, "x1"), Number(l, "y1"), Number(l, "x2"), Number(l, "y2"))), StringComparer.Ordinal);
            _bars = [.. Of("activation").Select(b => (Data(b, "actor"), Box(b)))];
            _heads = [.. Of("actor").Select(h => (Data(h, "id"), Box(h.Elements().First())))];
            _notes = [.. Of("note").Select(n => Box(n.Elements().First()))];
            _blocks = [.. Of("block").Select(b => (b, Box(b.Elements().First())))];
            Messages = [.. Of("message").Select(MessageOf)];
        }

        public Dictionary<string, Area> Lines { get; }

        public List<Message> Messages { get; }

        /// <summary>What is wrong with it, in words.</summary>
        public IEnumerable<string> Faults()
        {
            foreach (var (i, (what, area)) in _words.Index())
            {
                if (!_whole.Holds(area))
                {
                    yield return $"outside the picture: {what}";
                }

                if (_words.Skip(i + 1).Any(w => w.Area.Meets(area)))
                {
                    yield return $"words on words: {what}";
                }

                // A line or a bar behind words is hidden only by a head, a note or a number, which are around them.
                var isInBox = _heads.Exists(h => h.Area.Holds(area)) || _notes.Exists(n => n.Holds(area)) || _drawing.Descendants().Where(e => Is(e, "autonumber")).Any(n => Box(n.Elements().First()).Holds(area));
                if (!isInBox && (Lines.Values.Any(l => l.Left > area.Left && l.Left < area.Right && l.Top < area.Bottom && l.Bottom > area.Top) || _bars.Exists(b => b.Area.Meets(area)) || _notes.Exists(n => n.Meets(area)) || _heads.Exists(h => h.Area.Meets(area))))
                {
                    yield return $"words on a line, a bar or a box: {what}";
                }

                if (_blocks.Exists(b => b.Area.Meets(area) && !b.Area.Holds(area)))
                {
                    yield return $"words on the edge of a block: {what}";
                }

                if (Messages.Exists(m => m.Points.Zip(m.Points.Skip(1)).Any(p => new Area(Math.Min(p.First.X, p.Second.X), Math.Min(p.First.Y, p.Second.Y) - 1, Math.Max(p.First.X, p.Second.X), Math.Max(p.First.Y, p.Second.Y) + 1).Meets(area)) && !isInBox))
                {
                    yield return $"a message through words: {what}";
                }
            }

            foreach (var (actor, area) in _heads)
            {
                if (Math.Abs(((area.Left + area.Right) / 2) - Lines[actor].Left) > Near || (Math.Abs(area.Bottom - Lines[actor].Top) > Near && Math.Abs(area.Top - Lines[actor].Bottom) > Near))
                {
                    yield return $"a head beside its line: {actor}";
                }
            }

            foreach (var (actor, area) in _bars)
            {
                if (area.Left > Lines[actor].Left + 100 || !IsAt(area.Left + 5 - Lines[actor].Left) || area.Top < Lines[actor].Top - Near || area.Bottom > Lines[actor].Bottom + Near)
                {
                    yield return $"a bar beside its line: {actor}";
                }
            }

            foreach (var message in Messages)
            {
                if (!Reaches(message.From, message.Points[0]) || !Reaches(message.To, message.Points[^1]))
                {
                    yield return $"a message beside its line: {message.From} to {message.To}";
                }
            }

            var things = Messages.Select(m => m.Area).Concat(_notes).ToList();
            if (things.Index().Any(t => things.Skip(t.Index + 1).Any(o => o.Meets(t.Item))))
            {
                yield return "a message or a note on another";
            }

            // Each thing is in a block or outside it, never on its edge; a block is around no line of one it has nothing of.
            foreach (var (block, area) in _blocks)
            {
                var held = Messages.Select(m => m.Area).Concat(_notes).Concat(_heads.Select(h => h.Area)).Concat(_blocks.Where(b => b.Block != block).Select(b => b.Area)).ToList();
                if (held.Exists(h => h.Meets(area) && !area.Holds(h) && !h.Holds(area)))
                {
                    yield return $"something on the edge of a block: {Data(block, "type")}";
                }

                var inside = held.Where(area.Holds).ToList();
                var own = Lines.Values.Select(l => l.Left).Where(x => inside.Exists(h => h.Left <= x + 40 && h.Right >= x - 40)).ToList();
                if (inside.Count > 0 && Lines.Values.Any(l => l.Left > area.Left && l.Left < area.Right && (l.Left < own.Min() || l.Left > own.Max())))
                {
                    yield return $"a block around the line of one beside it: {Data(block, "type")}";
                }
            }
        }

        /// <summary>Everything from the top, as <see cref="RandomSequences"/> names it.</summary>
        public IEnumerable<string> Order() =>
            Messages.Select(m => (m.Area.Top, What: "message"))
                .Concat(_notes.Select(n => (n.Top, "note")))
                .Concat(_blocks.SelectMany(b => b.Block.Elements().Where(e => e.Name.LocalName == "line").Select(l => (Number(l, "y1"), "part")).Prepend((b.Area.Top, "open")).Append((b.Area.Bottom, "end"))))
                .OrderBy(s => s.Item1).Select(s => s.Item2);

        // The bars of one stand a half of their width after each other.
        private static bool IsAt(double shift) => shift >= -Near && Math.Abs((shift / 5) - Math.Round(shift / 5)) < 0.1;

        private bool Reaches(string actor, DiagramPoint point)
        {
            if (_heads.Exists(h => h.Actor == actor && point.Y > h.Area.Top && point.Y < h.Area.Bottom))
            {
                return _heads.Exists(h => h.Actor == actor && (Math.Abs(h.Area.Left - point.X) < Near || Math.Abs(h.Area.Right - point.X) < Near));
            }

            var line = Lines[actor];
            var bars = _bars.Where(b => b.Actor == actor && point.Y >= b.Area.Top - Near && point.Y <= b.Area.Bottom + Near).Select(b => b.Area).ToList();
            return point.Y >= line.Top - Near && point.Y <= line.Bottom + Near
                && (Math.Abs(point.X - line.Left) < Near || bars.Exists(b => Math.Abs(b.Left - point.X) < Near || Math.Abs(b.Right - point.X) < Near));
        }

        private Message MessageOf(XElement message)
        {
            var line = message.Elements().First();
            var by = Shift(line);
            var points = line.Attribute("points")!.Value.Split(' ').Select(p => p.Split(',')).Select(p => new DiagramPoint(Read(p[0]) + by.X, Read(p[1]) + by.Y)).ToList();
            var words = message.Elements().Where(e => e.Name.LocalName == "text").SelectMany(t => t.Elements()).Select(s => Number(s.Parent!, "y") + by.Y - 9).DefaultIfEmpty(points[0].Y).Min();
            return new(Data(message, "from"), Data(message, "to"), points, new(points.Min(p => p.X), Math.Min(words, points[0].Y - 1), points.Max(p => p.X), points.Max(p => p.Y) + 1));
        }

        private IEnumerable<XElement> Of(string name) => _drawing.Descendants().Where(e => Is(e, name));

        private static Area Box(XElement box) => Moved(box, new(Number(box, "x"), Number(box, "y"), Number(box, "x") + Number(box, "width"), Number(box, "y") + Number(box, "height")));

        private static Area Moved(XElement part, Area area) => Shift(part) is var (x, y) ? new(area.Left + x, area.Top + y, area.Right + x, area.Bottom + y) : area;

        private static DiagramPoint Shift(XElement part) => part.Ancestors().Select(a => a.Attribute("transform")?.Value).OfType<string>().Select(t => t[10..^1].Split(',', ' ')).Aggregate(new DiagramPoint(0, 0), (sum, t) => new(sum.X + Read(t[0]), sum.Y + Read(t[1])));

        private static bool Is(XElement element, string name) => element.Attribute("class")?.Value.Split(' ').Contains(name) == true;

        private static string Data(XElement element, string name) => element.Attribute("data-" + name)!.Value;

        private static double Number(XElement element, string name) => element.Attribute(name)?.Value is { } value ? Read(value) : 0;

        private static double Read(string number) => double.Parse(number, CultureInfo.InvariantCulture);
    }
}
