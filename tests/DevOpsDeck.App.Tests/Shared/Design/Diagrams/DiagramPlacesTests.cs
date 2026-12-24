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
    [Arguments("two notes in a row", "sequenceDiagram\nA->>B: m1\nNote over A: n1\nNote over A: n2")]
    [Arguments("a note before the first message", "sequenceDiagram\nNote over A,B: intro\nA->>B: m1")]
    [Arguments("a note in the wrong part", "sequenceDiagram\nalt ok\nA->>B: m1\nelse no\nNote over B: n\nB->>A: m2\nend")]
    [Arguments("a message in the block before it", "sequenceDiagram\nS->>Q: first\nopt x\nNote right of Q: n\nend\nS->>Q: second")]
    [Arguments("a block right in a block", "sequenceDiagram\nloop r\nalt ok\nA->>B: x\nelse no\nB->>A: y\nend\nend")]
    [Arguments("an empty part", "sequenceDiagram\nalt a\nA->>B: m1\nelse b\nelse c\nA->>B: m2\nend")]
    [Arguments("an empty block", "sequenceDiagram\nA->>B: m1\nopt x\nend\nA->>B: m2")]
    [Arguments("notes on states", "stateDiagram-v2\nA --> B\nA --> C\nnote left of C : about C\nnote right of B : about B")]
    [Arguments("a line there and back", "flowchart TD\nA --> B --> C\nC --> A\nC <--> B")]
    [Arguments("words on each other", "flowchart LR\nA -->|x| C\nB -->|x| C")]
    [Arguments("two lines back", "flowchart LR\nA -->|x| A\nA -->|y| A")]
    [Arguments("long names of commits", "gitGraph\ncommit id: \"a rather long name of a commit\"\ncommit id: \"another rather long name\"")]
    [Arguments("long tags", "gitGraph\ncommit tag: \"a-rather-long-tag-for-1.0\"\ncommit tag: \"a-rather-long-tag-for-1.1\"")]
    [Arguments("a state in two groups", "stateDiagram-v2\nstate X {\na --> b\n}\nstate Y {\na --> c\n}")]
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
    [Arguments("sequenceDiagram\nA->>B: m1\nopt x\nA->>B: m2\nend", "m1", 300)]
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
        await Assert.That(drawn.Picture.Width).IsGreaterThan(DiagramPlaces.WidthOf(words, 12));
    }

    [Test]
    [Arguments("gantt\naxisFormat %d/%m\nA :2026-01-05, 10d", "The line for today is not drawn. The axis is not written the way the text asks for.")]
    [Arguments("gantt\ntodayMarker off\ntickInterval 1week\nweekday monday\nA :2026-01-05, 10d", "The axis is not written the way the text asks for.")]
    [Arguments("gitGraph TB:\ncommit\ncommit", "It goes to the right.")]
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
