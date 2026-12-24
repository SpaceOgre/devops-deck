using System.Globalization;
using System.Xml.Linq;
using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// That everything in a drawing stands where the text means it to (<see cref="DiagramPlaces"/>), or the text is shown; and
/// what the app does another way than the text asks is said under the drawing.
/// </summary>
public sealed class DiagramPlacesTests
{
    private static readonly string[] _things =
        ["node", "class-node", "entity", "req-node", "note", "edge-label", "message", "actor", "commit", "gitgraph-branch", "gantt-task", "journey-task", "timeline-period", "timeline-event"];

    [Test]
    [Arguments("notes on states", "stateDiagram-v2\nA --> B\nA --> C\nnote left of C : about C\nnote right of B : about B")]
    [Arguments("a line there and back", "flowchart TD\nA --> B --> C\nC --> A\nC <--> B")]
    [Arguments("words on each other", "flowchart LR\nA -->|x| C\nB -->|x| C")]
    [Arguments("two lines back", "flowchart LR\nA -->|x| A\nA -->|y| A")]
    [Arguments("long names of commits", "gitGraph\ncommit id: \"a rather long name of a commit\"\ncommit id: \"another rather long name\"")]
    [Arguments("long tags", "gitGraph\ncommit tag: \"a-rather-long-tag-for-1.0\"\ncommit tag: \"a-rather-long-tag-for-1.1\"")]
    [Arguments("a state in two groups", "stateDiagram-v2\nstate X {\na --> b\n}\nstate Y {\na --> c\n}")]
    [Arguments("a line back over the next part", "flowchart LR\nA -->|try again| A\nA --> B")]
    [Arguments("nine people", "journey\nsection S\nOne: 3: A, B, C, D, E\nTwo: 3: F, G, H, I")]
    public async Task What_the_library_puts_in_a_wrong_place_shows_as_text(string what, string text)
    {
        var drawn = await Diagrams.DrawAsync(text);

        await Assert.That(drawn.Picture).IsNull().Because(what);
        await Assert.That(drawn.WhyNot).IsNotEmpty();
    }

    [Test]
    [Arguments("sequenceDiagram\nA->>B: m1\nNote over A,B: n1\nB-->>A: m2\nalt ok\nA->>B: m3\nNote right of B: a note at the side\nelse no\nB->>B: a rather long thought of its own\nend\nA->>B: m4")]
    [Arguments("sequenceDiagram\nloop r\nA->>B: m1\nopt x\nB->>A: m2\nend\nend")]
    [Arguments("sequenceDiagram\nA->>A: t\nNote left of A: one side\nNote right of A: the other")]
    [Arguments("stateDiagram-v2\n[*] --> A\nstate G {\n[*] --> B\nB --> [*]\n}\nA --> G\nG --> [*]\nnote right of A : words")]
    [Arguments("flowchart TD\nsubgraph One\nA --> B\nsubgraph Two\nC\nend\nend\nB --> C\nC --> D")]
    [Arguments("flowchart LR\nA -->|x| A\nA --> B\nA --> C\nB --> D\nC --> D")]
    [Arguments("classDiagram\nnamespace N {\nclass A\nclass B\n}\nA --> B : has\nB --> C")]
    [Arguments("flowchart LR\nA --> |yes| B\nB -->  |no|C")]
    [Arguments("erDiagram\nCUSTOMER||--o{ORDER : places\nLONE\na[\"Some words\"]")]
    [Arguments("classDiagram\nclass A {\n+name : string\n}\nnote for A \"one<br/>two\"")]
    [Arguments("sequenceDiagram\nA->>B: m1\nNote right of B: one<br/>two<br/>three\nB->>A: m2")]
    [Arguments("stateDiagram-v2\n[*] --> A\nnote right of A\none\ntwo\nthree\nfour\nfive\nend note")]
    [Arguments("sequenceDiagram\nA->>B: m1\nloop until an answer comes or thirty seconds have gone by without one\nB->>A: m2\nend")]
    [Arguments("sequenceDiagram\nalt the thing is there and the person may read it\nA->>B: m1\nelse the thing is not there, or the person may not read it at all\nB->>A: m2\nend")]
    [Arguments("sequenceDiagram\nA->>+B: m1\nB->>+C: m2\ncritical write all of it down\nC-->>-B: m3\nend\nB-->>-A: m4")]
    [Arguments("sequenceDiagram\nA->>B: m1\nloop r\nA->>B: m2\nend\nNote right of B: after it")]
    [Arguments("sequenceDiagram\nalt a\nA->>B: m1\nend\nNote over A,B: after it\nA->>B: m2")]
    [Arguments("journey\ntitle The way of a customer from the first visit to a purchase that is paid\nsection S\nLook: 4: Customer, Seller, Support")]
    [Arguments("pie showData\ntitle Time\n\"Meetings and planning, with each day's round of all the teams\" : 12.25\n\"Work\" : 22.5")]
    [Arguments("classDiagram\nnamespace N {\nclass Order\nclass Person\n}\nOrder --> Person\nnote for Order \"the first of all\"")]
    [Arguments("requirementDiagram\nrequirement r {\nid: 1\n}\nelement e {\ntype: test\n}\ne - verifies -> r\ne - traces -> r")]
    public async Task What_is_in_its_place_is_drawn(string text)
    {
        var drawn = await Diagrams.DrawAsync(text);

        await Assert.That(drawn.WhyNot).IsNull();
        await Assert.That(drawn.Picture!.Lacks).IsNull();
    }

    // Each thing of each kind put on each other one, and beside the whole drawing's other things if there is a group.
    [Test]
    public async Task A_thing_moved_onto_another_is_noticed()
    {
        var failures = new List<string>();
        foreach (var (diagram, _) in DiagramFactsTests.Kinds)
        {
            var source = DiagramSource.Read(diagram);
            var drawing = await DiagramDrawing.PlaceAsync(source, Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
            if (DiagramDrawing.Read(source, drawing, Diagrams.Colours).WhyNot is { } reason)
            {
                failures.Add($"{diagram[..12]}: {reason}");
                continue;
            }

            // Moved as a whole it says the same.
            var whole = new XElement(drawing);
            var all = whole.Elements().Where(e => e.Name.LocalName is not ("style" or "defs")).ToList();
            all.ForEach(e => e.Remove());
            whole.Add(new XElement(drawing.Name.Namespace + "g", new XAttribute("transform", "translate(-300,-300)"), all));
            if (DiagramDrawing.Read(source, whole, Diagrams.Colours).Picture is null)
            {
                failures.Add($"{diagram[..12]}: moved as a whole");
            }

            var things = Things(drawing);
            foreach (var (one, other) in things.SelectMany(_ => things, (a, b) => (a, b)).Where(t => t.a.Index != t.b.Index))
            {
                if (DiagramDrawing.Read(source, Moved(drawing, one.Index, other.X - one.X, other.Y - one.Y), Diagrams.Colours).Picture is not null)
                {
                    failures.Add($"{diagram[..12]}: {one} on {other}");
                }
            }

            if (things.Count < 2)
            {
                failures.Add($"{diagram[..12]}: {things.Count} things");
            }
        }

        await Assert.That(failures).IsEmpty();
    }

    [Test]
    [Arguments("flowchart TD\nsubgraph One\nA\nend\nB", "A", 300)]
    [Arguments("stateDiagram-v2\nstate One {\nA --> B\n}\nC : see", "C", 0)]
    [Arguments("classDiagram\nnamespace N {\nclass A\n}\nclass B", "A", 300)]
    [Arguments("journey\nsection One\nA: 3: Me\nsection Two\nB: 3: Me", "A", 400)]
    [Arguments("gitGraph\ncommit\nbranch b\ncommit", "0", 300)]
    public async Task A_thing_moved_out_of_its_group_or_order_is_noticed(string text, string thing, int by)
    {
        var source = DiagramSource.Read(text);
        var drawing = await DiagramDrawing.PlaceAsync(source, Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
        var (index, _, x, _) = Things(drawing).First(t => drawing.Descendants().ElementAt(t.Index).Attributes().Any(a => a.Name.LocalName is "data-id" or "data-label" && a.Value == thing));
        var group = Things(drawing, "subgraph").FirstOrDefault();

        await Assert.That(DiagramDrawing.Read(source, drawing, Diagrams.Colours).WhyNot).IsNull();
        var moved = by == 0 ? Moved(drawing, index, group.X - x, group.Y + 60) : Moved(drawing, index, by, by);
        await Assert.That(DiagramDrawing.Read(source, moved, Diagrams.Colours).Picture).IsNull();
    }

    // A dot, a line or another word on a word, wherever it is; one behind a thing with words does no harm.
    [Test]
    public async Task What_lies_on_a_word_is_noticed_whatever_it_is_a_part_of()
    {
        var failures = new List<string>();
        foreach (var (diagram, _) in DiagramFactsTests.Kinds)
        {
            var drawing = await DiagramDrawing.PlaceAsync(DiagramSource.Read(diagram), Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
            var words = DiagramSvg.Read(drawing, Diagrams.Colours).Shapes.Select(s => s.Shape).OfType<DiagramWords>().ToList();
            var isRead = DiagramLegible.IsAll(DiagramSvg.Read(drawing, Diagrams.Colours).Shapes);
            if (!isRead || words.Count == 0)
            {
                failures.Add($"{diagram[..12]}: as it is");
            }

            foreach (var word in words)
            {
                var (left, top, right, bottom) = DiagramPlaces.BoundsOf(word);
                var (x, y) = ((left + right) / 2, (top + bottom) / 2);
                Check(word, $"<circle cx='{x}' cy='{y}' r='2' fill='#f28e2b'/>");
                Check(word, $"<rect x='{left - 5}' y='{top - 5}' width='{right - left + 10}' height='{bottom - top + 10}' fill='#f28e2b'/>");
                Check(word, $"<line x1='{left - 9}' y1='{y}' x2='{right + 9}' y2='{y}' stroke='#000000'/>");
                Check(word, $"<text x='{x}' y='{word.At.Y}' text-anchor='middle' font-size='12' fill='#000000'>on it</text>");
            }

            void Check(DiagramWords word, FormattableString more)
            {
                var changed = new XElement(drawing);
                var added = XElement.Parse(more.ToString(CultureInfo.InvariantCulture));
                added.Name = drawing.Name.Namespace + added.Name.LocalName;
                changed.Add(added);
                if (DiagramLegible.IsAll(DiagramSvg.Read(changed, Diagrams.Colours).Shapes))
                {
                    failures.Add($"{diagram[..12]}: {added.Name.LocalName} on {word.Text}");
                }
            }
        }

        await Assert.That(failures).IsEmpty();
    }

    [Test]
    public async Task A_line_behind_a_thing_with_words_does_no_harm()
    {
        var drawing = await DiagramDrawing.PlaceAsync(DiagramSource.Read("flowchart TD\nA[words]"), Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
        var line = new XElement(drawing.Name.Namespace + "line", new XAttribute("x1", 0), new XAttribute("y1", 0), new XAttribute("x2", 200), new XAttribute("y2", 100), new XAttribute("stroke", "#000000"));
        var before = new XElement(drawing);
        before.AddFirst(line);
        var after = new XElement(drawing);
        after.Add(line);

        await Assert.That(DiagramLegible.IsAll(DiagramSvg.Read(before, Diagrams.Colours).Shapes)).IsTrue();
        await Assert.That(DiagramLegible.IsAll(DiagramSvg.Read(after, Diagrams.Colours).Shapes)).IsFalse();
    }

    [Test]
    public async Task A_long_name_stands_before_the_first_day()
    {
        var drawn = await Diagrams.DrawAsync("gantt\nsection Team\nWrite down how each and every one of the public addresses is used :a, 2026-03-02, 5d\nTry it :crit, 2026-03-07, 3d");
        var name = DiagramPlaces.BoundsOf(drawn.Picture!.Shapes.OfType<DiagramWords>().Single(w => w.Text.StartsWith("Write", StringComparison.Ordinal)));
        var bars = drawn.Picture.Shapes.OfType<DiagramOutline>().Select(o => DiagramPlaces.BoundsOf(o)).Where(b => b.Top < name.Bottom && b.Bottom > name.Top && b.Bottom - b.Top is > 15 and < 30).ToList();

        await Assert.That(bars).IsNotEmpty();
        await Assert.That(bars.TrueForAll(b => b.Left > name.Right)).IsTrue();
    }

    // The first section of the library's own is grey, and so were the marks of what is planned.
    [Test]
    [Arguments("gantt\nsection One\na :2026-01-05, 5d\nsection Two\nb :2026-01-05, 5d\nc :active, 2026-01-07, 5d\nd :done, 2026-01-05, 5d\ne :crit, 2026-01-05, 5d", 2)]
    [Arguments("gantt\nsection One\nd :done, 2026-01-05, 5d\nsection Two\nb :2026-01-05, 5d", 1)]
    public async Task What_a_colour_means_is_said_with_the_colours_of_the_bars(string text, int planned)
    {
        var drawing = await DiagramDrawing.PlaceAsync(DiagramSource.Read(text), Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
        var bars = Of("gantt-task").Where(t => t.Attribute("data-state")?.Value == "planned").Select(t => t.Elements().First(e => e.Name.LocalName == "rect")).Select(b => b.Attribute("fill")!.Value).Distinct().ToList();
        var legend = Of("legend").Elements().ToList();
        var word = legend.FindIndex(e => e.Value == "Planned");
        var marks = legend.Take(word).Reverse().TakeWhile(e => e.Name.LocalName == "rect").Reverse().ToList();

        await Assert.That(bars.Count).IsEqualTo(planned);
        await Assert.That(marks.Select(m => m.Attribute("fill")!.Value)).IsEquivalentTo(bars);
        await Assert.That(marks.Sum(m => double.Parse(m.Attribute("width")!.Value, CultureInfo.InvariantCulture))).IsEqualTo(12).Within(0.1);

        IEnumerable<XElement> Of(string name) => drawing.Descendants().Where(e => e.Attribute("class")?.Value == name);
    }

    [Test]
    public async Task People_have_colours_that_can_be_told_apart()
    {
        var drawing = await DiagramDrawing.PlaceAsync(DiagramSource.Read("journey\nsection S\nOne: 3: A, B, C, D\nTwo: 3: E, F, G, H"), Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
        var colours = drawing.Descendants().Where(e => e.Attribute("class")?.Value == "actor-dot").Select(e => Convert.ToInt32(e.Attribute("fill")!.Value[1..], 16)).ToList();

        await Assert.That(colours.Count).IsEqualTo(8);
        await Assert.That(colours.Index().Any(a => colours.Take(a.Index).Any(b => Math.Abs((a.Item >> 16) - (b >> 16)) + Math.Abs(((a.Item >> 8) & 255) - ((b >> 8) & 255)) + Math.Abs((a.Item & 255) - (b & 255)) < 60))).IsFalse();
    }

    [Test]
    public async Task Two_messages_that_change_places_are_noticed()
    {
        var source = DiagramSource.Read("sequenceDiagram\nautonumber\nA->>B: m1\nA->>B: m2");
        var drawing = await DiagramDrawing.PlaceAsync(source, Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
        var (first, second) = Things(drawing).Where(t => t.Kind == "message").ToList() is [var a, var b] ? (a, b) : default;
        await Assert.That(DiagramDrawing.Read(source, drawing, Diagrams.Colours).WhyNot).IsNull();

        // The second first: what is moved gets a group around it, and the places after it change.
        var changed = Moved(Moved(drawing, second.Index, 0, first.Y - second.Y), first.Index, 0, second.Y - first.Y);
        await Assert.That(DiagramDrawing.Read(source, changed, Diagrams.Colours).Picture).IsNull();
    }

    [Test]
    public async Task Long_words_make_the_picture_wider()
    {
        var words = string.Join(' ', Enumerable.Repeat("words", 20));
        var drawn = await Diagrams.DrawAsync($"sequenceDiagram\nA->>B: {words}");

        await Assert.That(drawn.Picture!.Shapes.Select(DiagramPlaces.BoundsOf).All(b => b.Left >= 0 && b.Top >= 0 && b.Right <= drawn.Picture.Width && b.Bottom <= drawn.Picture.Height)).IsTrue();
        await Assert.That(drawn.Picture.Width).IsGreaterThan(DiagramPlaces.WidthOf(words, 12) / 3);
    }

    [Test]
    [Arguments("gantt\naxisFormat %d/%m\nA :2026-01-05, 10d", "The line for today is not drawn. The axis is not written the way the text asks for.")]
    [Arguments("gantt\ntodayMarker off\ntickInterval 1week\nweekday monday\nA :2026-01-05, 10d", "The axis is not written the way the text asks for.")]
    [Arguments("gitGraph TB:\ncommit\ncommit", "It goes to the right.")]
    [Arguments("gitGraph\ncommit id: \"1\"\ncommit id: \"2\"\ncommit\ncommit", "Commits without a name have a number.")]
    [Arguments("gitGraph\ncommit id: \"one\"\ncommit", null)]
    [Arguments("gitGraph\ncommit\nbranch b order: 2\ncommit", "The branches are in the order they are made in.")]
    [Arguments("stateDiagram-v2\nstate A {\ndirection LR\nb --> c\n}", "A direction inside a group is not followed.")]
    [Arguments("flowchart TD\nsubgraph A\ndirection LR\nb --> c\nend", "A direction inside a group is not followed.")]
    [Arguments("stateDiagram-v2\ndirection LR\nb --> c", null)]
    [Arguments("erDiagram\nA {\nint id PK \"a comment\"\n}", "The comments on its columns are left out.")]
    [Arguments("%%{init: {'theme': 'forest'}}%%\nflowchart TD\nA --> B\nstyle A fill:#f00", "Its own colours are not used.")]
    [Arguments("---\nconfig:\n  theme: forest\n---\nflowchart TD\nA --> B", "Its own colours are not used.")]
    public async Task What_the_text_asks_for_and_does_not_get_is_said(string text, string? sentence)
    {
        var drawn = await Diagrams.DrawAsync(text);

        await Assert.That(drawn.WhyNot).IsNull();
        await Assert.That(drawn.Picture!.Lacks).IsEqualTo(sentence);
    }

    [Test]
    public async Task The_axis_of_a_long_plan_says_each_date_once()
    {
        var drawn = await Diagrams.DrawAsync("gantt\nOne :2026-01-01, 400d\nTwo :2026-06-01, 30d");
        var dates = Diagrams.Words(drawn).Where(w => DateTime.TryParseExact(w, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)).ToList();

        await Assert.That(dates.Count).IsGreaterThan(3);
        await Assert.That(dates).IsInOrder();
        await Assert.That(dates.Distinct().Count()).IsEqualTo(dates.Count);
        await Assert.That(dates[0]).IsEqualTo("2026-01-01");
    }

    // The library rounds places, and a mark a hair before a day is not the day before it.
    [Test]
    public async Task Each_date_on_an_axis_is_the_day_at_its_mark()
    {
        var random = new Random(57);
        var (failures, months, dates) = (new List<string>(), 0, 0);
        for (var i = 0; i < 150; i++)
        {
            var (first, length, gap) = (new DateTime(2026, 1, 1).AddDays(random.Next(700)), random.Next(1, i % 3 == 0 ? 20 : 700), random.Next(-20, 200));
            var text = $"gantt\n{new string('w', random.Next(1, 40))} :{first:yyyy-MM-dd}, {length}d\nTwo :{first.AddDays(Math.Max(0, length + gap)):yyyy-MM-dd}, {random.Next(1, 60)}d";
            var drawing = await DiagramDrawing.PlaceAsync(DiagramSource.Read(text), Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
            var bars = drawing.Descendants().Where(e => e.Attribute("class")?.Value == "gantt-task").Select(t => (From: Day(t, "start"), Days: (Day(t, "end") - Day(t, "start")).TotalDays, Bar: t.Elements().First(e => e.Name.LocalName == "rect"))).ToList();
            var (from, days, bar) = bars.MaxBy(b => b.Days);
            foreach (var mark in drawing.Descendants().Where(e => e.Name.LocalName == "text" && e.Parent!.Attribute("class")?.Value == "gantt-axis" && e.Value.Length > 0))
            {
                // Where the mark is, to a fiftieth of a pixel.
                var at = (Number(mark, "x") - Number(bar, "x")) * days / Number(bar, "width");
                var near = 0.02 * days / Number(bar, "width");
                var isDate = mark.Value.Length == 10;
                (dates, months) = isDate ? (dates + 1, months) : (dates, months + 1);
                var format = isDate ? "yyyy-MM-dd" : "MMM d";
                if (mark.Value != from.AddDays(Math.Floor(at + near)).ToString(format, CultureInfo.InvariantCulture))
                {
                    failures.Add($"{mark.Value} at {at:0.0000} days from {from:yyyy-MM-dd}: {text}");
                }
            }
        }

        await Assert.That(failures).IsEmpty();
        await Assert.That(dates).IsGreaterThan(300);
        await Assert.That(months).IsGreaterThan(100);

        static DateTime Day(XElement task, string name) => DateTime.Parse(task.Attribute("data-" + name)!.Value, CultureInfo.InvariantCulture);
        static double Number(XElement element, string name) => double.Parse(element.Attribute(name)!.Value, CultureInfo.InvariantCulture);
    }

    // Milestones have no length to tell how wide a day is, and a short bar is wider than its day.
    [Test]
    [Arguments("A :milestone, 2027-01-15, 0d\nB :milestone, 2027-06-01, 0d\nC :milestone, 2027-12-15, 0d", "2027-01-15 2027-03-16 2027-05-15 2027-07-14 2027-09-12 2027-11-11 2028-01-10")]
    [Arguments("A :milestone, 2027-01-15, 0d", "Jan 15 Jan 16")]
    [Arguments("A :2027-01-15, 1d\nB :milestone, 2028-06-01, 0d", "2027-01-15 2027-03-16 2027-05-15 2027-07-14 2027-09-12 2027-11-11 2028-01-10 2028-03-10 2028-05-09 2028-07-08")]
    [Arguments("A :2027-01-01, 1d\nB :2029-01-01, 1d", "2027-01-01 2027-05-01 2027-08-29 2027-12-27 2028-04-25 2028-08-23 2028-12-21")]
    public async Task The_days_of_an_axis_are_known_without_a_long_bar(string tasks, string days)
    {
        var drawn = await Diagrams.DrawAsync("gantt\n" + tasks);

        await Assert.That(drawn.WhyNot).IsNull();
        await Assert.That(string.Join(' ', drawn.Picture!.Shapes.OfType<DiagramWords>().Where(w => w.Text.Length > 1).Select(w => w.Text))).IsEqualTo(days);
    }

    [Test]
    public async Task An_axis_of_months_without_a_known_scale_shows_as_text()
    {
        // The library puts a milestone with a length where it starts, and it belongs in the middle.
        await Assert.That((await Diagrams.DrawAsync("gantt\nA :milestone, 2027-01-15, 3d\nB :milestone, 2028-06-01, 0d")).WhyNot).IsEqualTo("The app would draw a part of it in the wrong place.");
    }

    [Test]
    [Arguments("gantt\nA :milestone, 2027-01-15, 0d\nB :milestone, 2027-06-01, 0d\nC :milestone, 2027-12-15, 0d")]
    [Arguments("gantt\nA :2027-01-15, 5d\nB :2027-01-20, 9d")]
    public async Task A_wrong_date_and_a_moved_milestone_are_noticed(string diagram)
    {
        var source = DiagramSource.Read(diagram);
        var drawing = await DiagramDrawing.PlaceAsync(source, Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
        await Assert.That(IsRight(drawing)).IsTrue();

        var dated = new XElement(drawing);
        dated.Descendants().Where(e => e.Name.LocalName == "text" && e.Parent!.Attribute("class")?.Value == "gantt-axis" && e.Value.Length > 0).ElementAt(1).Value = "Jun 2027";
        await Assert.That(IsRight(dated)).IsFalse();

        var moved = new XElement(drawing);
        var second = moved.Descendants().Where(e => e.Attribute("class")?.Value == "gantt-task").ElementAt(1);
        foreach (var part in second.Elements())
        {
            if (part.Attribute("points") is { } points)
            {
                points.Value = string.Join(' ', points.Value.Split(' ').Select(p => p.Split(',')).Select(p => FormattableString.Invariant($"{double.Parse(p[0], CultureInfo.InvariantCulture) + 30},{p[1]}")));
            }
            else if (part.Name.LocalName == "rect")
            {
                part.SetAttributeValue("x", double.Parse(part.Attribute("x")!.Value, CultureInfo.InvariantCulture) + 30);
            }
        }

        await Assert.That(IsRight(moved)).IsFalse();

        bool IsRight(XElement changed) => DiagramPlaces.Of(DiagramSvg.Read(changed, Diagrams.Colours).Shapes) is { } places && source.Places.AreIn(places);
    }

    [Test]
    [Arguments("title: C# and \"more\" # a remark", "C# and \"more\"")]
    [Arguments("title: 'it''s # one'", "it's # one")]
    [Arguments("title: \"a # b\"", "a # b")]
    [Arguments("  title: further in", "further in")]
    [Arguments("title: >\n  folded", null)]
    [Arguments("title: |\n  kept", null)]
    [Arguments("title: \"a \\\"b\\\"\"", null)]
    [Arguments("title: one\n  and more", null)]
    [Arguments("title: a: b", null)]
    public async Task A_title_in_the_header_is_read_as_yaml_or_not_at_all(string header, string? title)
    {
        var text = $"---\n{header}\n---\nflowchart TD\nA --> B";
        var drawn = await Diagrams.DrawAsync(text);

        await Assert.That(drawn.Picture?.Title).IsEqualTo(title);
        await Assert.That(drawn.Picture is null).IsEqualTo(title is null);
        await Assert.That(DiagramSource.KindOf(text)).IsEqualTo("Flowchart");
    }

    // Where each thing's middle is. A pie has only loose words.
    private static List<(int Index, string Kind, double X, double Y)> Things(XElement drawing, string? kind = null)
    {
        var shapes = DiagramSvg.Read(drawing, Diagrams.Colours).Shapes;
        return [.. drawing.Descendants().Index().Select(e => (e.Index, Kind: KindOf(e.Item), e.Item)).Where(e => e.Kind is not null).Select(e =>
        {
            var bounds = shapes.Where(s => s.From.AncestorsAndSelf().Contains(e.Item)).Select(s => DiagramPlaces.BoundsOf(s.Shape)).ToList();
            return (e.Index, e.Kind!, (bounds.Min(b => b.Left) + bounds.Max(b => b.Right)) / 2, (bounds.Min(b => b.Top) + bounds.Max(b => b.Bottom)) / 2);
        })];

        string? KindOf(XElement element)
        {
            var names = (element.Attribute("class")?.Value ?? string.Empty).Split(' ');
            return kind is not null ? names.FirstOrDefault(n => n == kind)
                : names.FirstOrDefault(_things.Contains) ?? (element.Name.LocalName == "text" && element.Value.EndsWith('%') && element.Parent == drawing ? "text" : null);
        }
    }

    private static XElement Moved(XElement drawing, int index, double x, double y)
    {
        var moved = new XElement(drawing);
        var thing = moved.Descendants().ElementAt(index);
        thing.ReplaceWith(new XElement(thing.Name.Namespace + "g", new XAttribute("transform", string.Create(CultureInfo.InvariantCulture, $"translate({x},{y})")), thing));
        return moved;
    }
}
