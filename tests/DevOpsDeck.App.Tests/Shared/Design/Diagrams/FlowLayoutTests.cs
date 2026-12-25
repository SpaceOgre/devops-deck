using System.Xml.Linq;
using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// The app's own layout of flowcharts (<see cref="FlowLayout"/>): measured by <see cref="FlowMeasure"/> from what is drawn, with
/// nothing of <see cref="DiagramPlaces"/>, which looks at the same things while the app runs.
/// </summary>
public sealed class FlowLayoutTests
{
    // The two that started this, which the library put on each other.
    private const string Systems = "flowchart LR\n    subgraph EXT[Outside]\n        U[Customers]\n        O[Sign-in/OIDC/Federation]\n        S[Text message service]\n        N[Map geocoding]\n        G[Address validation service]\n"
        + "        LM[National place names]\n        X[Mail delivery reports service]\n        AI[Cloud application insights]\n        E[Receiver of an email]\n    end\n\n    subgraph INT[Inside]\n        F[Frontend]\n        A[Orders API]\n"
        + "        D[SQL Server]\n        W[Worker]\n        M[SMTP server in our net]\n        L[Internal log server]\n    end\n\n    U --> F\n    F --> A\n    A --> D\n    W --> D\n    A --> O\n    W --> M\n    M --> E\n    W --> S\n"
        + "    A --> N\n    A --> G\n    A --> LM\n    W --> X\n    A --> AI\n    W --> AI\n    A --> L\n    W --> L";

    private const string Import = "flowchart LR;\n WP[Shop plugin] -->|Starts CRON| CRON[CRON job]\n CRON -->|SIGN IN & TOKEN| API[Orders API]\n API -->|Reads JSON| PROCESS[Work on and save orders]\n"
        + " PROCESS -->|Saves one order at a time| STORAGE[Kept in Uploads]\n CRON -->|Imports 50 orders every 5 minutes| CHECK{MORE IN UPLOADS}\n CHECK -->|TRUE - GO ON| CRON\n CHECK -->|FALSE - READ ALL AGAIN| CRON";

    [Test]
    [Arguments("two groups with links both ways between them", Systems)]
    [Arguments("two links back between the same two", Import)]
    [Arguments("one part", "flowchart TD\nA")]
    [Arguments("parts without links", "flowchart LR\nA\nB\nC")]
    [Arguments("a circle of three", "flowchart TD\nA --> B --> C --> A")]
    [Arguments("two circles in each other", "flowchart TD\nA --> B --> C --> D --> A\nC --> B")]
    [Arguments("there and back with words", "flowchart TD\nA -->|there| B\nB -->|and back| A")]
    [Arguments("five links between the same two", "flowchart TD\nA --> B\nA -->|one| B\nA -.->|two| B\nA ==> B\nB --> A")]
    [Arguments("three links back to where they start", "flowchart TD\nA -->|one| A\nA --> A\nA -.->|three of them| A\nA --> B")]
    [Arguments("a link to itself on each shape", "flowchart LR\na((x)) --> a\nb{y} --> b\nc[(z)] --> c\nd>flag] --> d\ne{{six}} --> e\nf([round]) --> f\ng[/lean/] --> g")]
    [Arguments("a part with many links", "flowchart TD\nA --> B & C & D & E & F & G & H & I & J & K\nB & C & D & E & F & G & H & I & J & K --> A")]
    [Arguments("all to all", "flowchart TD\nA & B & C & D --> E & F & G & H")]
    [Arguments("a long way past many", "flowchart TD\nA --> B --> C --> D --> E --> F\nA --> F\nA -->|past them| E\nF --> B")]
    [Arguments("groups in groups", "flowchart TD\nsubgraph one\nsubgraph two\nsubgraph three\nA\nend\nB\nend\nC\nend\nA --> B --> C --> D --> A")]
    [Arguments("links to groups", "flowchart TD\nsubgraph one\nA --> B\nend\nsubgraph two\nC --> D\nend\none --> two\ntwo -->|back| one\nE --> two\none --> E")]
    [Arguments("an empty group", "flowchart TD\nA --> S\nsubgraph S [Nothing in it]\nend")]
    [Arguments("a group within the way of a link past it", "flowchart TD\nA --> D\nA --> B\nsubgraph S\nB --> C\nend\nC --> D")]
    [Arguments("a group whose parts are links apart", "flowchart LR\nsubgraph S\nA\nD\nend\nA --> B --> C --> D")]
    [Arguments("a part in one group and named in another", "flowchart TD\nsubgraph S\nA --> B\nend\nsubgraph T\nB --> C\nend")]
    [Arguments("a group with a heading wider than it", "flowchart TD\nsubgraph S [A heading that is a good deal wider than all that is in it]\nA\nend\nA --> B")]
    [Arguments("words in the middle of a chain", "graph TB;\nA --words--> B[x] --more words--> C;\nA-- some words ---C")]
    [Arguments("words with breaks", "flowchart TD\nA[\"one<br>two<br/>three\"] -->|\"four<br>five\"| B[one\\ntwo]")]
    [Arguments("long links", "flowchart TD\nA ----> B\nA --> C\nA -.....-> D\nA ===> E")]
    [Arguments("hidden links", "flowchart TD\nA ~~~ B\nB ~~~ C\nA --> C")]
    [Arguments("from the bottom up", "flowchart BT\nA -->|x| B{y}\nsubgraph S\nB\nend\nB --> A")]
    [Arguments("from the right", "flowchart RL\nA -->|x| B{y}\nsubgraph S\nB\nend\nB --> A")]
    [Arguments("heads at both ends of links of three kinds", "flowchart LR\nA <--> B\nB <-.->|x| C\nC <==> A")]
    [Arguments("one long word", "flowchart TD\nA[aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa] --> B")]
    [Arguments("no words", "flowchart TD\nA[\" \"] -->|\" \"| B((\" \"))")]
    public async Task Each_is_drawn_in_its_place(string what, string text)
    {
        var drawn = await Diagrams.DrawAsync(text);

        await Assert.That(drawn.WhyNot).IsNull().Because(what);
        await Assert.That(new FlowMeasure(await PlaceAsync(text)).Faults()).IsEmpty().Because(what);
    }

    [Test]
    [Arguments("a link from a group to what is in it", "flowchart TD\nsubgraph S\nA\nend\nS --> A")]
    [Arguments("a group linked with itself", "flowchart TD\nsubgraph S\nA\nend\nS --> S")]
    [Arguments("two groups in each other", "flowchart TD\nsubgraph S\nT\nend\nsubgraph T\nS\nend")]
    [Arguments("a group and a part of one name", "flowchart TD\nsubgraph S\nA\nend\nS[Words] --> B")]
    [Arguments("two groups of one name", "flowchart TD\nsubgraph S\nA\nend\nsubgraph S\nB\nend")]
    [Arguments("a direction of the whole in a line of its own", "flowchart TD\ndirection LR\nA --> B")]
    [Arguments("bold words", "flowchart TD\nA[some *words*]")]
    [Arguments("code", "flowchart TD\nA -->|`x`| B")]
    [Arguments("nothing", "flowchart TD")]
    public async Task What_is_not_clear_or_not_covered_shows_as_text(string what, string text)
    {
        var drawn = await Diagrams.DrawAsync(text);

        await Assert.That(drawn.Picture).IsNull().Because(what);
        await Assert.That(drawn.WhyNot).IsNotEmpty();
    }

    // The same seeds each time: with a failure, the number gives the text. Up to 40 parts each, so a hundred take some seconds.
    [Test]
    [Arguments(0)]
    [Arguments(100)]
    [Arguments(200)]
    [Arguments(300)]
    public async Task Any_flowchart_is_drawn_in_its_place(int first)
    {
        var failures = new List<string>();
        for (var seed = first; seed < first + 100; seed++)
        {
            var (text, around, links) = RandomFlowcharts.Make(seed);
            var source = Diagrams.Read(text);
            var place = await DiagramDrawing.PlaceAsync(source, Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
            var drawing = new FlowMeasure(place);
            failures.AddRange(drawing.Faults().Concat(drawing.Misplaced(around)).Prepend(DiagramDrawing.Read(source, place, Diagrams.Colours).WhyNot).OfType<string>().Select(f => $"{seed}: {f}"));

            // What is drawn is what was written, by the writer's own list: nothing of the app has read it.
            var drawn = drawing.Says().Order(StringComparer.Ordinal).ToList();
            failures.AddRange(links.Order(StringComparer.Ordinal).SequenceEqual(drawn, StringComparer.Ordinal) ? [] : [$"{seed}: {string.Join(" | ", links.Except(drawn).Take(3))} is drawn as {string.Join(" | ", drawn.Except(links).Take(3))}"]);
        }

        await Assert.That(failures).IsEmpty();
    }

    // What this looks for it can find: each fault made on purpose is one, and the app shows the text.
    [Test]
    [Arguments("a part away from its links", "node", "B", 40, 0)]
    [Arguments("a part on another", "node", "B", 0, -70)]
    [Arguments("a part out of its group", "node", "C", 0, 400)]
    [Arguments("words beside their link", "edge-label", null, 70, 0)]
    [Arguments("a link beside its part", "edge", null, 60, 0)]
    [Arguments("a link above its part", "edge", null, 0, -12)]
    [Arguments("a group beside what it holds", "subgraph", "S", 60, 0)]
    public async Task A_thing_moved_from_its_place_is_noticed(string what, string kind, string? id, int right, int down)
    {
        const string Text = "flowchart TD\nA[One] -->|some words| B[Two]\nA --> C\nsubgraph S\nC[Three] --> D[Four]\nend";
        var drawing = await PlaceAsync(Text);
        await Assert.That(new FlowMeasure(drawing).Faults()).IsEmpty();

        var thing = drawing.Descendants().First(e => e.Attribute("class")?.Value == kind && (id is null || e.Attribute("data-id")?.Value == id));
        thing.ReplaceWith(new XElement(drawing.Name.Namespace + "g", new XAttribute("transform", $"translate({right},{down})"), new XElement(thing)));

        await Assert.That(DiagramDrawing.Read(Diagrams.Read(Text), drawing, Diagrams.Colours).Picture).IsNull().Because(what);
        await Assert.That(new FlowMeasure(drawing).Faults().Concat(new FlowMeasure(drawing).Misplaced(new Dictionary<string, List<string>> { ["C"] = ["S"], ["D"] = ["S"], ["A"] = [], ["B"] = [] }))).IsNotEmpty().Because(what);
    }

    [Test]
    [Arguments("TD", 0, 1)]
    [Arguments("TB", 0, 1)]
    [Arguments("BT", 0, -1)]
    [Arguments("LR", 1, 0)]
    [Arguments("RL", -1, 0)]
    public async Task A_chart_goes_where_it_says(string way, int right, int down)
    {
        var parts = new FlowMeasure(await PlaceAsync($"flowchart {way}\nA --> B --> C")).Parts;

        foreach (var (one, next) in ((string, string)[])[("A", "B"), ("B", "C")])
        {
            var (x, y) = (parts[next].Box.MiddleX - parts[one].Box.MiddleX, parts[next].Box.MiddleY - parts[one].Box.MiddleY);
            await Assert.That((Math.Sign(Math.Round(x)), Math.Sign(Math.Round(y)))).IsEqualTo((right, down));
        }
    }

    [Test]
    public async Task A_plain_chain_is_straight_and_a_choice_is_even()
    {
        var drawing = new FlowMeasure(await PlaceAsync("flowchart TD\nA --> B{Which}\nB -->|yes| C[Go on]\nB -->|no| D[Stop]\nC --> E\nD --> E"));

        await Assert.That(drawing.Links[0].Points.Count).IsEqualTo(2);
        await Assert.That(drawing.Parts["B"].Box.MiddleX).IsEqualTo((drawing.Parts["C"].Box.MiddleX + drawing.Parts["D"].Box.MiddleX) / 2).Within(12);
        await Assert.That(drawing.Crossings()).IsEqualTo(0);
    }

    [Test]
    public async Task A_longer_link_goes_over_more_rows()
    {
        var parts = new FlowMeasure(await PlaceAsync("flowchart TD\nA --> B --> C --> D\nA ----> E")).Parts;

        await Assert.That(parts["E"].Box.MiddleY).IsEqualTo(parts["D"].Box.MiddleY).Within(1);
    }

    [Test]
    public async Task The_same_text_gives_the_same_drawing()
    {
        var text = RandomFlowcharts.Make(12).Text;

        await Assert.That((await PlaceAsync(text)).ToString()).IsEqualTo((await PlaceAsync(text)).ToString());
    }

    // The work grows with the text, and both have a limit: the largest of each kind is drawn, or refused before it is placed.
    [Test]
    public async Task The_largest_texts_are_drawn_or_refused()
    {
        var links = string.Concat(Enumerable.Range(0, 160).Select(i => $"P{i * 7 % 100} -->|words {i}| P{((i * 13) + 5) % 100}\n"));
        await Assert.That((await Diagrams.DrawAsync("flowchart TD\n" + links)).WhyNot).IsNull();
        await Assert.That((await Diagrams.DrawAsync("flowchart TD\n" + Nested(16))).WhyNot).IsNull();
        await Assert.That(() => Diagrams.Read("flowchart TD\n" + Nested(17)).Draw(Diagrams.Colours, CancellationToken.None)).Throws<DiagramNotDrawnException>();
        await Assert.That(() => Diagrams.Read("flowchart TD\n" + string.Concat(Enumerable.Range(0, 251).Select(i => $"P{i}\n"))).Draw(Diagrams.Colours, CancellationToken.None)).Throws<DiagramNotDrawnException>().WithMessage("It is too large to draw.");

        static string Nested(int deep) => string.Concat(Enumerable.Range(0, deep).Select(i => $"subgraph s{i}\nx{i}\n")) + string.Concat(Enumerable.Repeat("end\n", deep)) + "x0 --> x9\nx3 --> x12";
    }

    private static Task<XElement> PlaceAsync(string text) => DiagramDrawing.PlaceAsync(Diagrams.Read(text), Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
}
