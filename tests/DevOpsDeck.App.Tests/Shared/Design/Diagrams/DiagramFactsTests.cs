using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// That everything a text says is counted and found again in its drawing (<see cref="DiagramFacts"/>), or the text is shown.
/// The first tests ask what is drawn of a text, the last whether the count would notice when a piece were gone.
/// </summary>
public sealed partial class DiagramFactsTests
{
    private const string TheText = "(its text)";

    // One of each kind, with every sort of thing it can have.
    internal static readonly (string Diagram, string Part)[] Kinds =
    [
        ("flowchart TD\nA[One] -->|first| B{Two}\nA -.-> B\nsubgraph S [Three]\nC((Four)) <==> D\nend\nB --> S", "§[Some words] --> B"),
        ("sequenceDiagram\nautonumber\nactor A as Ada\nA->>+B: ask\nB--)A: later\nB-->>-A: tell\nNote over A,B: both\nalt yes\nA-xB: no\nelse maybe\nB->>B: think\nend", "A->>§: some words"),
        ("classDiagram\nclass A[\"One\"] {\n<<interface>>\n+List~List~int~~ all\n+go(int a) bool\n}\nA \"1\" --> \"many\" B : has\nA ..|> C\nnamespace N {\nclass D\n}\nnote \"words\"", "class E {\n§ Name\n}"),
        ("stateDiagram-v2\n[*] --> A : go\nA --> B\nB : Two\nstate C {\n[*] --> D\n}\nB --> C\nstate f <<fork>>\nD --> [*]\nnote right of A : words", "B --> § : some words"),
        ("erDiagram\nA ||--o{ B : has\nA }|..|| C : of\nA {\nint id PK\nstring name\n}\nB[Two] {\nint id\n}", "D {\n§ name\n}"),
        ("gantt\ntitle Plan\naxisFormat %d/%m\nsection First\nOne :done, a, 2026-01-05, 10d\nTwo :crit, after a, 5d\nFour :crit, done, 2026-01-08, 4d\nFive :crit, active, 2026-01-12, 5d\nsection Second\nThree :milestone, 2026-01-20, 0d\nSix :milestone, done, 2026-01-09, 0d", "§ time :2026-01-10, 5d"),
        ("pie title Fruit\n\"Apples\" : 60\n\"Pears\" : 40", "\"§\" : 20"),
        ("journey\ntitle Day\nsection Morning\nWake: 3: Me, You\nsection Evening\nSleep: 5: Me", "§ on: 4: Me"),
        ("requirementDiagram\nrequirement r {\nid: 1\ntext: some words\nrisk: high\nverifymethod: test\n}\nelement e {\ntype: sim\ndocref: x\n}\ne - satisfies -> r\nr <- traces - e", "element § {\ntype: sim\n}"),
        ("gitGraph\ncommit id: \"a\" tag: \"v1\"\nbranch dev\ncommit type: REVERSE\ncheckout main\ncommit id: \"m0\"\nmerge dev id: \"m\"\ncheckout dev\ncherry-pick id: \"m\" parent: \"m0\"", "commit id: \"§\""),
        ("timeline\ntitle Years\nsection Old\n2023 : One : Two\nsection New\n2024 : Three", "§ one : some words"),
    ];

    private static readonly string[] _marks = ["marker-start", "marker-end", "stroke-dasharray"];

    private static readonly string[] _keywords =
    [
        "style", "classDef", "linkStyle", "class", "cssClass", "click", "callback", "link", "links", "properties", "details", "title", "accTitle", "accDescr",
        "section", "note", "end", "direction", "state", "subgraph", "namespace", "loop", "option", "and", "else", "activate", "participant", "weekday", "todayMarker",
        "requirement", "element", "id", "type", "commit", "branch", "default", "call", "href",
    ];

    /// <summary>What the drawing says, in any order, or that it is not drawn.</summary>
    [Test]
    [Arguments("flowchart TD\nlink --> done", "link|done")]
    [Arguments("flowchart TD\ncallback --> b", "callback|b")]
    [Arguments("flowchart TD\nstyle --> b\nstyle b fill:#f00", "style|b")]
    [Arguments("flowchart TD\nclick --> b\nclick b \"https://example.com\" \"tip\" _blank", "click|b")]
    [Arguments("classDiagram\nclass A {\nlink Uri\ncallback Action\nstyle Kind\nclass Sort\n}", "A|link|Uri|callback|Action|style|Kind|class|Sort")]
    [Arguments("erDiagram\nA {\nlink url\nstyle name\ndirection LR\n}", "A|link|url|style|name|direction|LR")]
    [Arguments("erDiagram\nclass ||--o{ style : has", "class|style|has")]
    [Arguments("stateDiagram-v2\nclick --> done", "click|done")]
    [Arguments("gantt\nclick tracking :2026-01-10, 5d", TheText)]
    [Arguments("gantt\nweekday report :2026-01-10, 5d", TheText)]
    [Arguments("sequenceDiagram\ndetails ->> API: fetch: all", "details|API|details|API|fetch: all")]
    [Arguments("sequenceDiagram\nlink API->>Web: back", TheText)]
    [Arguments("sequenceDiagram\nA->>B: hi; B->>A: yo", "A|B|A|B|hi|yo")]
    [Arguments("sequenceDiagram\nA->>B: hi; and more", TheText)]
    [Arguments("sequenceDiagram\nweb-app->>api: x", "web-app|api|web-app|api|x")]
    [Arguments("requirementDiagram\nrequirement r {\ntext: text\nid: id\n}", "\u00ABRequirement\u00BB|r|Text|text|Id|id")]
    [Arguments("sequenceDiagram\nalt a\nA->>B: x\nand A ->> B: y\nend", TheText)]
    [Arguments("classDiagram\nA --> B : x; y", TheText)]
    [Arguments("stateDiagram-v2\nA --> B; B --> C", TheText)]
    [Arguments("erDiagram\nA ||--|| B : x; C ||--|| D : y", TheText)]
    [Arguments("erDiagram\nA ||--|| B : \"x; y\"", "A|B|x; y")]
    [Arguments("journey\nOne; Two: 3: Me", TheText)]
    [Arguments("timeline\n2024 : one; two", "2024|one; two")]
    [Arguments("timeline\n10:30 start : one", TheText)]
    [Arguments("flowchart TD\nA[x; y] --> B; B -->|a &lt; b| C", "x; y|B|C|a < b")]
    [Arguments("classDiagram\nclass A\nnote \"takes ~5s, at most ~10s\"", "A|takes ~5s, at most ~10s")]
    [Arguments("classDiagram\nclass A {\n+List~List~int~~ all\n+Map~K, V~ map\n+get(List~int~ x) Task~bool~\n}", "A|+|List<List<int>>|all|+|Map<K,V>|map|+|get(List<int> x)|Task<bool>")]
    [Arguments("classDiagram\nclass A {\nabout ~5 of ~6\n}", TheText)]
    [Arguments("classDiagram\nclass A {\nList~int all\n}", TheText)]
    [Arguments("classDiagram\nBox~T~ --> A", "Box<T>|A")]
    [Arguments("classDiagram\nclass Box~T~[\"Label\"]", TheText)]
    [Arguments("classDiagram\nFoo-->Bar\nFoo--Lids", "Foo|Bar|Lids")]
    [Arguments("classDiagram\nA *.. B", TheText)]
    [Arguments("flowchart TD\nA[a &amp; b] --> B[\"&lt;b&gt; #quot;q#quot; &nbsp;x &amp;lt;\"]", "a & b|<b> \"q\" \u00A0x &lt;")]
    [Arguments("sequenceDiagram\nA->>B: a &amp; b", "A|B|A|B|a & b")]
    [Arguments("classDiagram\nclass A[\"a &gt; b\"]", "a > b")]
    [Arguments("erDiagram\nA ||--|| B : \"a &amp; b\"", "A|B|a & b")]
    [Arguments("pie\n\"a &amp; b\" : 1", "a & b|100%")]
    [Arguments("flowchart TD\nA[x <img src=y> z]", TheText)]
    [Arguments("flowchart TD\nA[Check] --> B\nA{Check}", "Check|B")]
    [Arguments("flowchart TD\nA[Order new] --> B\nA[Order]", "Order|B")]
    [Arguments("flowchart TD\nA[Order] --> B\nA[Order new] --> A", "Order new|B")]
    [Arguments("classDiagram\nclass A[\"Order new\"]\nclass A[\"Order\"]", "Order")]
    [Arguments("erDiagram\nA[One] {\nint id\n}\nA[Two] {\nint id\n}", TheText)]
    [Arguments("requirementDiagram\nrequirement r {\nid: 12\nid: 1\n}", "\u00ABRequirement\u00BB|r|Id|1")]
    [Arguments("pie\n\"A\" : 1\n\"A\" : 2", TheText)]
    [Arguments("flowchart TD\ndev---ops", TheText)]
    [Arguments("flowchart TD\nA---xray", TheText)]
    [Arguments("flowchart TD\nA===over", TheText)]
    [Arguments("flowchart TD\nA -.-over", TheText)]
    [Arguments("flowchart TD\nA --- ops\nA-->xray", "A|ops|xray")]
    public async Task A_text_is_drawn_with_all_it_says_or_shown(string diagram, string words)
    {
        var drawn = await Diagrams.DrawAsync(diagram);

        await Assert.That(drawn.Picture is null ? TheText : string.Join('|', Diagrams.Words(drawn).Where(w => !w.StartsWith("Jan ", StringComparison.Ordinal)).Order(StringComparer.Ordinal)))
            .IsEqualTo(string.Join('|', words.Split('|').Order(StringComparer.Ordinal)));
    }

    [Test]
    [Arguments("page-25.json", 15, true)]
    [Arguments("page-26.json", 5, false)]
    public async Task The_fixtures_pages_show_what_they_are_for(string page, int count, bool isDrawn)
    {
        using var file = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "default", "wiki", "own", "wikiMain", page)));
        var drawn = new List<bool>();
        foreach (Match diagram in Fixture().Matches(file.RootElement.GetProperty("content").GetString()!))
        {
            drawn.Add((await Diagrams.DrawAsync(diagram.Groups[1].Value)).Picture is not null);
        }

        await Assert.That(drawn).IsEquivalentTo(Enumerable.Repeat(isDrawn, count));
    }

    [GeneratedRegex(@"^(?:::: |```)mermaid\n(.*?)^(?::::|```)$", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Fixture();

    // The library breaks long words into lines, each kind in its own way.
    [Test]
    public async Task Long_words_are_found_again_in_their_lines()
    {
        const string Long = "an order is kept for ten years and then for some more until nobody asks for it";

        // Where the library breaks no line, longer words would reach out of their frame.
        const string Some = "kept for ten years";
        string[] diagrams =
        [
            $"flowchart TD\nA[{Long}] -->|{Long}| B\nsubgraph S [{Long}]\nB\nend",
            $"sequenceDiagram\nparticipant A as {Some}\nA->>B: {Long}\nNote over A,B: {Long}\nloop {Long}\nA->>B: x\nend",
            $"classDiagram\nclass A[\"{Long}\"] {{\n+{Long.Replace(' ', '_')}(int a, string b) bool\n}}\nA --> B : {Long}\nnote \"{Long}\"",
            $"stateDiagram-v2\nA --> B : {Long}\nB : {Long}\nnote right of A : {Some}",
            $"erDiagram\nA ||--|| B : \"{Long}\"\nA[\"{Long}\"] {{\n{Long.Replace(' ', '_')} {Long.Replace(' ', '_')} PK\n}}",
            $"gantt\ntitle {Long}\nsection {Long}\n{Long} :2026-01-05, 5d",
            $"pie title {Long}\n\"{Some}\" : 60",
            $"journey\ntitle {Some}\nsection {Some}\n{Long}: 3: {Some}",
            $"requirementDiagram\nrequirement {Long} {{\nid: 1\ntext: {Long}\nrisk: high\n}}",
            $"gitGraph\ncommit id: \"{Some}\" tag: \"{Long}\"\nbranch {Long.Replace(' ', '_')}\ncommit",
            $"timeline\ntitle {Long}\nsection {Some}\n{Long} : {Long}",
        ];
        var failures = new List<string>();
        foreach (var diagram in diagrams)
        {
            if ((await Diagrams.DrawAsync(diagram)).WhyNot is { } why)
            {
                failures.Add($"{diagram[..12]}: {why}");
            }
        }

        await Assert.That(failures).IsEmpty();
        await Assert.That(diagrams.Length).IsEqualTo(Kinds.Length);
    }

    // Of two shapes the last counts, wherever each is written.
    [Test]
    public async Task The_last_shape_and_label_of_a_part_count_as_if_they_were_the_only_ones()
    {
        var once = Diagrams.Text(await Diagrams.DrawAsync("flowchart TD\nA{Check} --> B"));

        await Assert.That(once).IsNotEmpty();
        await Assert.That(Diagrams.Text(await Diagrams.DrawAsync("flowchart TD\nA[Check] --> B\nA{Check}"))).IsEqualTo(once);
        await Assert.That(Diagrams.Text(await Diagrams.DrawAsync("flowchart TD\nA --> B\nA(Old)\nA{Check}"))).IsEqualTo(once);
    }

    [Test]
    public async Task A_separate_activation_is_drawn_as_the_sign_of_the_message_before_it()
    {
        var signs = Diagrams.Text(await Diagrams.DrawAsync("sequenceDiagram\nA->>+B: x\nB-->>-A: y\nA->>B: z"));

        await Assert.That(signs).IsNotEmpty();
        await Assert.That(Diagrams.Text(await Diagrams.DrawAsync("sequenceDiagram\nA->>B: x\nactivate B\nB-->>A: y\ndeactivate B\nA->>B: z"))).IsEqualTo(signs);
    }

    /// <summary>The words for screen readers, in every form and in every kind: they are not drawn, and nothing after them is lost.</summary>
    [Test]
    [Arguments("accTitle: words")]
    [Arguments("accDescr: words; and more")]
    [Arguments("accDescr { words }")]
    [Arguments("accDescr {\nwords\nmore words\n}")]
    [Arguments("accDescr { words\nmore words }")]
    public async Task A_description_takes_nothing_with_it(string description)
    {
        var failures = new List<string>();
        foreach (var (diagram, _) in Kinds)
        {
            var (header, rest) = (diagram[..diagram.IndexOf('\n', StringComparison.Ordinal)], diagram[diagram.IndexOf('\n', StringComparison.Ordinal)..]);
            var plain = Diagrams.Text(await Diagrams.DrawAsync(diagram));
            if (plain.Length == 0 || Diagrams.Text(await Diagrams.DrawAsync($"{header}\n{description}{rest}")) != plain)
            {
                failures.Add(header);
            }
        }

        await Assert.That(failures).IsEmpty();
    }

    [Test]
    public async Task Words_after_a_description_on_its_last_line_are_not_lost() =>
        await Assert.That((await Diagrams.DrawAsync("flowchart TD\naccDescr { words } A --> B\nB --> C")).Picture).IsNull();

    // Each kind with a part named like each word that means something in one of them.
    [Test]
    public async Task A_part_named_like_a_keyword_is_drawn_or_the_text_is_shown()
    {
        var failures = new List<string>();
        foreach (var (diagram, part) in Kinds)
        {
            var count = 0;
            foreach (var keyword in _keywords)
            {
                var drawn = await Diagrams.DrawAsync($"{diagram}\n{part.Replace("§", keyword, StringComparison.Ordinal)}");
                count += drawn.Picture is null ? 0 : 1;

                // A line that starts with "title" is one, and shows without that word.
                var said = part.Contains("[Some words]", StringComparison.Ordinal) ? "Some words" : keyword == "title" && part.StartsWith('§') ? part[2..] : keyword;
                if (drawn.Picture is not null && !string.Join(' ', Diagrams.Words(drawn)).Contains(said, StringComparison.Ordinal))
                {
                    failures.Add($"{keyword} in {diagram[..12]}");
                }
            }

            // Refusing them all would be no reading of them.
            if (count < 25)
            {
                failures.Add($"{diagram[..12]}: only {count} are drawn");
            }
        }

        await Assert.That(failures).IsEmpty();
    }

    [Test]
    public async Task A_piece_taken_out_of_a_drawing_is_noticed()
    {
        var failures = new List<string>();
        foreach (var (diagram, _) in Kinds)
        {
            var source = Diagrams.Read(diagram);
            var drawing = await DiagramDrawing.PlaceAsync(source, Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
            var pieces = drawing.Descendants().Count();
            var tried = 0;
            for (var i = 0; i < pieces; i++)
            {
                foreach (var change in Changes(drawing.Descendants().ElementAt(i)))
                {
                    var changed = new XElement(drawing);
                    change(changed.Descendants().ElementAt(i));
                    tried++;
                    if (source.Facts.AreIn(DiagramFacts.Of(changed)))
                    {
                        failures.Add($"{diagram[..12]}: {drawing.Descendants().ElementAt(i)}");
                    }
                }
            }

            if (!source.Facts.AreIn(DiagramFacts.Of(drawing)) || tried < 6)
            {
                failures.Add($"{diagram[..12]}: {tried} pieces");
            }
        }

        await Assert.That(failures).IsEmpty();
    }

    // Words changed or gone, a line gone or without its dashes or head. Not looked at: the axis, the legend, the names at the
    // foot of a sequence and a pie's percentages, which are the library's own.
    private static IEnumerable<Action<XElement>> Changes(XElement piece)
    {
        string[] own = ["actor-bottom", "legend", "gantt-axis"];
        if (piece.AncestorsAndSelf().Any(a => a.Name.LocalName == "defs" || own.Intersect((a.Attribute("class")?.Value ?? string.Empty).Split(' ')).Any()))
        {
            yield break;
        }

        if (piece.Name.LocalName == "text" && !piece.Value.EndsWith('%') && piece.Value.Length > 0)
        {
            yield return p => p.Remove();
            yield return p => p.Value += "x";
        }

        if (piece.Attribute("class")?.Value is "edge" or "message" or "class-relationship" or "er-relationship" or "req-relation" or "gitgraph-link" or "activation" or "gantt-task" or "pie-slice" or "commit" or "actor-dot")
        {
            yield return p => p.Remove();
        }

        if (piece.Attribute("class")?.Value is "edge" or "class-relationship" or "er-relationship" || piece.Parent?.Attribute("class")?.Value == "message")
        {
            foreach (var mark in _marks.Where(m => piece.Attribute(m) is not null))
            {
                yield return p => p.Attribute(mark)!.Remove();
            }
        }
    }
}
