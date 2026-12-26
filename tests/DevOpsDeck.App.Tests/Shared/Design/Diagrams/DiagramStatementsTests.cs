using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// That a drawing never lacks or changes something without saying so. The drawing library leaves out what it does not know,
/// so every kind of statement is added to a small diagram here: the drawing changes, or it is not drawn. After an upgrade of
/// the library a failure here says what it draws in another way.
/// </summary>
public sealed class DiagramStatementsTests
{
    private const string Flowchart = "flowchart TD\nA[One] --> B[Two]";
    private const string Sequence = "sequenceDiagram\nA->>B: Hello";
    private const string Class = "classDiagram\nclass A\nA : +int x";
    private const string State = "stateDiagram-v2\n[*] --> A\nA --> B";
    private const string Entities = "erDiagram\nA ||--o{ B : has";
    private const string Gantt = "gantt\ndateFormat YYYY-MM-DD\nsection S\nOne :a, 2026-01-05, 10d";
    private const string Pie = "pie\n\"A\" : 60\n\"B\" : 40";
    private const string Journey = "journey\nsection S\nOne: 3: Me";
    private const string Requirement = "requirementDiagram\nrequirement r {\nid: 1\ntext: words\nrisk: high\nverifymethod: test\n}";
    private const string Git = "gitGraph\ncommit\ncommit";
    private const string Timeline = "timeline\n2024 : One";

    private static IEnumerable<(string, string)> Shown =>
    [
        .. Add(Flowchart,
            "B --> C[Three]", "B --- C", "B -.-> C", "B ==> C", "B ~~~ C", "B -->|words| C", "B -- words --> C", "B == words ==> C",
            "B -. words .-> C", "B ----> C", "A <--> C", "C(Round)", "C([Stadium])", "C[[Sub]]", "C[(Base)]", "C((Circle))", "C(((Double)))",
            "C{Choice}", "C{{Hex}}", "C[/Lean/]", "C[\\Lean\\]", "C[/Trap\\]", "C[\\Trap/]", "C>Flag]", "C & D --> A", "B --> C & D",
            "subgraph S\nC\nend", "subgraph s1 [Title]\nC\nend", "subgraph \"Quoted title\"\nC\nend", "subgraph S\ndirection LR\nC --> D\nend",
            "C[\"line<br>two\"]", "C:::red", "A --> A", "B --> A", "C-D[Dash]", "C.x[Dot]", "C[one\\ntwo]", "B --words--> C[x] --words--> D", "a/b --> B", "C[\"Quoted #35; text\"]", "B --> C --> D", "B-->C-->D & E",
            "subgraph one\nsubgraph two\nC\nend\nend\nA --> two"),
        .. Add(Sequence,
            "B-->>A: Reply", "B-xA: x3", "B--xA: x4", "B-)A: x5", "B--)A: x6", "B<<->>A: x7", "B<<-->>A: x8", "A->>A: self", "participant C",
            "participant C as Cee", "actor D", "actor D as Dee", "activate B\nB->>A: y\ndeactivate B", "A->>+B: up\nB-->>-A: down",
            "Note left of A: n1", "Note right of A: n2", "Note over A: n3", "Note over A,B: n4", "note over A,B: n5", "loop Often\nA->>B: z\nend",
            "alt Yes\nA->>B: z\nelse No\nA->>B: w\nend", "opt Maybe\nA->>B: z\nend", "par One\nA->>B: z\nand Two\nA->>B: w\nend",
            "critical Need\nA->>B: z\noption Else\nA->>B: w\nend", "break Stop\nA->>B: z\nend", "create participant C\nA->>C: make",
            "destroy B\nA->>B: gone", "activate B", "activate B\nB->>A: y\nB->>A: z\ndeactivate B", "A->>B: #35; sign", "A->>B: line<br>two", "A->>B: Hello", "loop\nA->>B: z\nend",
            "B->A: x1", "B-->A: x2", "autonumber\nA->>B: z", "autonumber 10 5\nA->>B: z", "A->>B:", "activate A", "A->>+B: x\nactivate B",
            "participant A as Alice", "box Team\nparticipant C\nend", "rect rgb(1,2,3)\nA->>B: z\nend"),
        .. Add(Class,
            "class B", "class B[\"Label\"]", "class B {\n+int y\n+go() bool\n}", "class B {\n}", "A <|-- B", "A *-- B", "A o-- B", "A --> B",
            "A <-- B", "A -- B", "A ..> B", "A ..|> B", "A .. B", "A <.. B", "A <|.. B", "A --|> B", "A --* B", "A --o B",
            "A \"1\" --> \"many\" B : has", "A --> B : has", "A : +go()", "A : +go()*", "class B {\n<<enumeration>>\nRED\n}", "class B~T~",
            "namespace N {\nclass B\n}", "note \"free\"", "note for A \"to A\"", "A : string name", "A : List~int~ list",
            "A : +go(int a, string b) Task~int~", "A : -secret", "A : #prot", "A : ~pack", "A --> A : self"),
        .. Add(State,
            "B --> [*]", "B --> A : back", "state \"Long name\" as C", "C : described", "state C {\n[*] --> D\nD --> [*]\n}",
            "state \"Comp\" as C {\n[*] --> D\n}", "state c1 <<choice>>\nB --> c1", "state f1 <<fork>>\nB --> f1", "state j1 <<join>>\nB --> j1",
            "note right of A : words", "note left of A : words", "note right of A\nmore words\nand more\nend note", "direction LR", "A --> A",
            "B --> C:::red", "A --> B : label", "state C {\ndirection LR\nD --> E\n}"),
        .. Add(Entities,
            "A ||--|| C : one", "A |o--o| C : zero", "A }|--|{ C : many", "A }o..o{ C : dotted", "A ||--o{ C : \"quoted words\"", "A ||--o{ C",
            "A {\nstring name\n}", "A {\nstring name PK\n}", "C {\nint id\n}", "A[\"Label\"] {\nint id\n}", "C[Label] {\nint id\n}", "direction LR",
            "C {\n}", "A ||--o{ A : self", "A {\nstring[] names\n}", "A {\nvarchar(20) name\n}", "B ||--o{ A : back",
            "A {\nint a\nint b\n}\nB {\nint a\n}"),
        .. Add(Gantt,
            "Two :b, after a, 5d", "Two :done, b, after a, 5d", "Two :active, 2026-01-09, 5d", "Two :crit, 2026-01-09, 5d",
            "Two :milestone, 2026-01-09, 0d", "Two :crit, done, 2026-01-09, 5d", "Two :crit, active, 2026-01-09, 5d",
            "Two :milestone, done, 2026-01-09, 0d", "Two :milestone, crit, b, 2026-01-09, 0d", "Two :2026-01-09, 2026-01-20", "Two :5d", "Two :2w", "Two :1M",
            "section T\nTwo :5d", "title The plan"),
        .. Add(Pie,
            "\"C\" : 20", "\"C\" : 0.5", "title A title", "\"C\" : 1000000", "\"C\" : 0.001", "\"C\" : 20.55"),
        .. Add(Journey,
            "Two: 5: Me, You", "Two: 1: You", "Two: 3", "title T", "section T\nTwo: 2: Me"),
        .. Add(Requirement,
            "element e {\ntype: sim\n}", "element e {\ntype: sim\ndocref: ref/x\n}\ne - satisfies -> r",
            "element e {\ntype: sim\n}\nr <- traces - e", "functionalRequirement f {\nid: 2\ntext: more\nrisk: low\nverifymethod: analysis\n}",
            "interfaceRequirement f {\nid: 2\n}", "performanceRequirement f {\nid: 2\n}", "physicalRequirement f {\nid: 2\n}",
            "designConstraint f {\nid: 2\n}", "requirement \"two words\" {\nid: 2\n}", "requirement q {\nid: 2\ntext: \"quoted here\"\n}",
            "element e {\n}\ne - contains -> r", "element e {\n}\ne - copies -> r"),
        .. Add(Git,
            "commit id: \"x1\"", "commit tag: \"v1\"", "commit id: \"x1\" tag: \"v1\" type: HIGHLIGHT", "commit type: REVERSE",
            "commit type: HIGHLIGHT", "branch dev", "branch dev\ncommit", "branch dev order: 3\ncommit",
            "branch dev\ncommit\ncheckout main\nmerge dev", "branch dev\ncommit\nswitch main\nmerge dev id: \"m\" tag: \"t\" type: REVERSE",
            "commit msg: \"words\"", "commit \"words\"", "commit tag: \"v1\" tag: \"v2\"", "branch dev\ncommit id: \"c\"\ncheckout main\ncommit\ncherry-pick id: \"c\"",
            "branch a\ncommit\nbranch b order: 1\ncommit\nbranch c order: 0\ncommit"),
        .. Add(Timeline,
            "2025 : Two", "2025 : Two : Three", "2025 : Two\n: Three", "title T", "section S\n2025 : Two", "2025 : Two, and more"),
    ];

    private static IEnumerable<(string, string)> LooksAndLinks =>
    [
        .. Add(Flowchart,
            "style A fill:#f00", "linkStyle 0 stroke:red", "click A \"https://example.com\"", "classDef red fill:#f00"),
        .. Add(Sequence,
            "link A: Docs @ https://example.com", "links A: {\"a\":\"b\"}", "properties A: {\"a\": \"b\"}"),
        .. Add(Class,
            "direction LR", "click A href \"https://example.com\"", "style A fill:#f00", "cssClass \"A\" red", "callback A \"f\"",
            "link A \"https://example.com\""),
        .. Add(State,
            "hide empty description", "classDef red fill:#f00", "class A red"),
        .. Add(Entities,
            "style A fill:#f00", "classDef x fill:#f00"),
        .. Add(Gantt,
            "axisFormat %-d/%m", "tickInterval 1week", "todayMarker off", "todayMarker stroke:red", "weekday monday",
            "click a href \"https://example.com\""),
        .. Add(Pie,
            "accTitle: x"),
        .. Add(Requirement,
            "direction LR", "style r fill:#f00"),
        .. Add(Git,
            "checkout main"),
    ];

    private static IEnumerable<(string, string)> NotDrawn =>
    [
        .. Add(Flowchart,
            "B --o C", "B --x C", "C[\"`**bold** md`\"]", "C[**bold**]", "C[~~gone~~ text]", "C@{ shape: cyl }", "e1@--> C", "B e1@--> C",
            "C[fa:fa-car Car]", "C[\"$$x^2$$\"]", "direction LR", "unknown words here", "end"),
        .. Add(Sequence,
            "unknown words", "deactivate B", "end", "autonumber 0", "autonumber on", "box Blue Team\nend", "destroy C", "create participant C", "rect rgb(1,2,3)\nA->>B: z", "else No", "A-|\\B: half",
            "participant C@{ \"type\" : \"queue\" }"),
        .. Add(Class,
            "A <|--|> B", "A : +count$", "A : +go()$", "<<interface>> A", "class `B b`", "A ()-- B", "unknown words here", "class B:::red",
            "class B {\n+int y$\n}", "class B { +int z }", "A <--> B", "A *--* B"),
        .. Add(State,
            "B : first\nB : second", "state C {\nD --> E\n--\nF --> G\n}", "unknown words", "state C", "C", "state C {\nD\n}\nC --> A",
            "state h <<history>>", "state C {\n}\nB --> C", "B --> C-D"),
        .. Add(Entities,
            "A {\nstring name PK, FK\n}",
            "A {\nstring name UK, FK \"comment\"\n}", "\"Quoted name\" ||--o{ A : q", "A one to many C : words",
            "A only one to zero or more C : words", "unknown words here now ok", "A {\nstring *id\n}", "C:::red"),
        .. Add(Gantt,
            "Two :until a", "Two :b, 2026-01-02, until a", "Two :36h", "Two :b, after a c, 5d", "excludes weekends", "excludes weekends\nTwo :5d",
            "excludes 2026-01-07", "includes 2026-01-10", "weekend friday", "inclusiveEndDates", "inclusiveEndDates\nTwo :2026-01-09, 2026-01-20",
            "unknown words here", "Two :nonsense", "Two :b, after nobody, 5d", "Two :2026-13-45, 5d", "topAxis", "Two :b, 2026-01-09, 5", "Two :done, active, 2026-01-09, 5d", "Two :crit, crit, 2026-01-09, 5d", "Two :vert, 2026-01-09, 0d"),
        .. Add(Pie,
            "\"C\" : 0", "\"C\" : -3", "showData", "unknown words", "C : 5", "'C' : 5"),
        .. Add(Journey,
            "Two: 7: Me", "Two: 0: Me", "unknown words", "Two: 3: ", "section Empty"),
        .. Add(Requirement,
            "unknown words here", "element e {\n}\ne - unknown -> r", "e - traces -> r"),
        .. Add(Git,
            "commit id: \"x1\"\ncommit id: \"x1\"", "checkout nobody", "merge nobody", "unknown words", "branch dev\ncheckout main\nmerge dev",
            "cherry-pick id: \"none\""),
        .. Add(Timeline,
            "2025", "unknown words", "2025 : a<br>b", "section Empty"),
    ];

    [Test]
    public async Task A_statement_that_is_let_through_shows_in_the_drawing()
    {
        var failures = new List<string>();
        foreach (var (diagram, statement) in Shown)
        {
            var drawn = await Diagrams.DrawAsync($"{diagram}\n{statement}");
            if (drawn.Picture is null || Diagrams.Text(drawn) == Diagrams.Text(await Diagrams.DrawAsync(diagram)))
            {
                failures.Add($"{statement}: {drawn.WhyNot ?? "nothing of it is in the drawing"}");
            }
        }

        await Assert.That(failures).IsEmpty();
        await Assert.That(Shown.Count()).IsGreaterThan(180);
    }

    [Test]
    public async Task A_look_or_a_link_changes_nothing_and_own_colours_left_out_are_mentioned()
    {
        var failures = new List<string>();
        foreach (var (diagram, statement) in LooksAndLinks)
        {
            var drawn = await Diagrams.DrawAsync($"{diagram}\n{statement}");
            var hasColours = statement.StartsWith("style", StringComparison.Ordinal) || statement.StartsWith("classDef", StringComparison.Ordinal) || statement.StartsWith("linkStyle", StringComparison.Ordinal);
            if (Diagrams.Text(drawn) != Diagrams.Text(await Diagrams.DrawAsync(diagram)) || hasColours != (drawn.Picture!.Lacks == "Its own colours are not used."))
            {
                failures.Add(statement);
            }
        }

        await Assert.That(failures).IsEmpty();
    }

    [Test]
    public async Task What_would_be_left_out_or_drawn_in_another_way_is_shown_as_its_text_with_a_reason()
    {
        var failures = new List<string>();
        foreach (var (diagram, statement) in NotDrawn)
        {
            var drawn = await Diagrams.DrawAsync($"{diagram}\n{statement}");
            if (drawn.Picture is not null || string.IsNullOrEmpty(drawn.WhyNot))
            {
                failures.Add(statement);
            }
        }

        await Assert.That(failures).IsEmpty();
    }

    /// <summary>§ is the place the forms take turns in; what means something else looks different.</summary>
    [Test]
    [Arguments("flowchart TD\nA § B", "-->|---|-.->|-.-|==>|===|<-->|~~~|<-.->|<==>")]
    [Arguments("flowchart TD\nA --> B§", "[x]|(x)|([x])|[[x]]|[(x)]|((x))|(((x)))|{x}|{{x}}|[/x/]|[\\x\\]|[/x\\]|[\\x/]|>x]")]
    [Arguments("flowchart §\nA-->B", "TD|LR|RL|BT")]
    [Arguments("sequenceDiagram\nA§B: x", "->>|-->>|->|-->|-x|--x|-)|--)|<<->>|<<-->>|->>+")]
    [Arguments("sequenceDiagram\n§\nA->>B: x\nB->>A: y", "|autonumber|autonumber 10|autonumber 10 5")]
    [Arguments("sequenceDiagram\nA->>B: x\n§\nA->>C: y", "|create participant C|create actor C|destroy C|destroy A")]
    [Arguments("sequenceDiagram\n§\nA->>B: x", "participant A|actor A")]
    [Arguments("classDiagram\nA § B", "<|--;*--;o--;-->;--;..>;..|>;..;<--;<..;<|..;--|>;--*;--o")]
    [Arguments("classDiagram\nclass A {\n§\n}", "int x|+int x|-int x|#int x|~int x|+x()|+x()*|+x() int|<<abstract>>")]
    [Arguments("classDiagram§\nA --> B", "|\ndirection LR|\ndirection RL|\ndirection BT")]
    [Arguments("erDiagram\nA § B : x", "||--||;|o--o|;}|--|{;}o--o{;||--o{;||--|{;||--o|;||..||;}o..o{;|o--||;}|--||;}o--||")]
    [Arguments("erDiagram§\nA ||--|| B : x", "|\ndirection LR|\ndirection RL|\ndirection BT")]
    [Arguments("stateDiagram-v2\n§\nA --> c", "state c <<choice>>|state c <<fork>>|c : c|state c {\nx --> y\n}")]
    [Arguments("stateDiagram-v2\n§", "[*] --> A|A --> [*]|B --> A|[*] --> A\nA --> [*]")]
    [Arguments("stateDiagram-v2§\nA --> B", "|\ndirection LR|\ndirection RL|\ndirection BT")]
    [Arguments("gantt\nx :§2026-01-05, 5d", "|done, |active, |crit, |milestone, |crit, done, |crit, active, ")]
    [Arguments("gantt\nx :§2026-01-05, 0d\ny :2026-01-05, 9d", "milestone, |milestone, done, |milestone, crit, |milestone, active, |milestone, crit, done, |milestone, crit, active, ")]
    [Arguments("gantt\na :a, 2026-01-05, 10d\nb :b, 2026-02-05, 40d\nc :§, 5d", "after a|after b|2026-01-05")]
    [Arguments("gantt\na :a, 2026-01-05, 10d\nc :c, 2026-01-06, §", "1d|2d|1.5d|1w|1M|1y|2026-01-20")]
    [Arguments("gitGraph\ncommit\ncommit§", "| type: REVERSE| type: HIGHLIGHT| id: \"x\"| tag: \"x\"")]
    [Arguments("gitGraph§\ncommit\ncommit", "| TB:| BT:")]
    [Arguments("gitGraph\ncommit\nbranch d\ncommit\ncheckout main\nmerge d§", "| type: REVERSE| type: HIGHLIGHT| tag: \"x\"")]
    [Arguments("journey\nsection S\nx: §: Me", "1|2|3|4|5")]
    [Arguments("requirementDiagram§\nrequirement r {\nid: 1\n}\nelement e {\ntype: x\n}\ne - satisfies -> r", "|\ndirection LR|\ndirection RL|\ndirection BT")]
    [Arguments("requirementDiagram\nrequirement r {\nid: 1\n}\nelement e {\ntype: x\n}\n§", "e - satisfies -> r|r - satisfies -> e|e - traces -> r")]
    public async Task What_means_something_else_looks_different(string diagram, string forms)
    {
        var drawn = new Dictionary<string, string>();
        var failures = new List<string>();
        foreach (var form in forms.Split(forms.Contains(';', StringComparison.Ordinal) ? ';' : '|'))
        {
            var text = Diagrams.Text(await Diagrams.DrawAsync(diagram.Replace("§", form, StringComparison.Ordinal)));
            if (text.Length == 0 || !drawn.TryAdd(text, form))
            {
                failures.Add($"{form}: {(text.Length == 0 ? "not drawn" : $"as {drawn[text]}")}");
            }
        }

        await Assert.That(failures).IsEmpty();
    }

    // The library knows a label only where the part is named first; Mermaid takes it from anywhere.
    [Test]
    [Arguments("flowchart TD\nA --> B\nB[Two] --> C\nC{Three}", "A|Two|Three")]
    [Arguments("flowchart TD\nA & B --> C\nB((Two))\nA[One]", "One|Two|C")]
    [Arguments("stateDiagram-v2\nA --> B\nB : Two\nstate \"One\" as A", "One|Two")]
    [Arguments("classDiagram\nA --> B\nclass B[\"Two\"]", "A|Two")]
    [Arguments("erDiagram\nA ||--|| B : x\nB[Two] {\nint id\n}", "A|Two|int|id|x")]
    public async Task A_label_that_comes_after_the_first_mention_is_shown(string diagram, string words)
    {
        var drawn = await Diagrams.DrawAsync(diagram);

        await Assert.That(drawn.WhyNot).IsNull();
        await Assert.That(Diagrams.Words(drawn)).IsEquivalentTo(words.Split('|'));
    }

    [Test]
    [Arguments("flowchart TD\nA --> B\nsubgraph S\nB\nend")]
    [Arguments("stateDiagram-v2\nA --> B\nstate S {\nB --> D\n}")]
    [Arguments("classDiagram\nA --> B\nnamespace S {\nclass B\n}")]
    public async Task A_part_named_before_its_group_is_drawn_in_the_group(string diagram)
    {
        var shapes = (await Diagrams.DrawAsync(diagram)).Picture!.Shapes;
        var words = shapes.OfType<DiagramWords>().ToDictionary(w => w.Text, w => w.At);
        var group = shapes.OfType<DiagramOutline>().Where(o => o.Fill is not null && Holds(o, "S")).MaxBy(o => o.Points.Max(p => p.Y) - o.Points.Min(p => p.Y))!;

        await Assert.That(Holds(group, "B")).IsTrue();
        await Assert.That(Holds(group, "A")).IsFalse();

        bool Holds(DiagramOutline outline, string word) => DiagramPath.Holds(outline.Points, new(words[word].X - outline.Offset.X, words[word].Y - outline.Offset.Y));
    }

    [Test]
    [Arguments("sequenceDiagram\ntitle Buying\nA->>B: x", "Buying")]
    [Arguments("---\ntitle: Buying\n---\nflowchart TD\nA --> B", "Buying")]
    [Arguments("---\ntitle: \"Buying\"\nconfig:\n  theme: dark\n---\nflowchart\nA --> B", "Buying")]
    [Arguments("pie title Buying\n\"A\" : 1", null)]
    public async Task A_title_the_library_leaves_out_is_shown_by_the_app(string diagram, string? title)
    {
        var drawn = await Diagrams.DrawAsync(diagram);

        await Assert.That(drawn.WhyNot).IsNull();
        await Assert.That(drawn.Picture!.Title).IsEqualTo(title);
        await Assert.That(title is not null || Diagrams.Words(drawn).Contains("Buying")).IsTrue();
    }

    [Test]
    public async Task A_gantt_chart_says_that_it_has_no_line_for_today_unless_the_text_turns_it_off()
    {
        await Assert.That((await Diagrams.DrawAsync("gantt\nx :2026-01-05, 5d")).Picture!.Lacks).IsEqualTo("The line for today is not drawn.");
        await Assert.That((await Diagrams.DrawAsync("gantt\ntodayMarker off\nx :2026-01-05, 5d")).Picture!.Lacks).IsNull();
    }

    [Test]
    [Arguments("DD-MM-YYYY", "05-01-2026")]
    [Arguments("MM/DD/YYYY", "01/05/2026")]
    [Arguments("YYYYMMDD", "20260105")]
    [Arguments("D.M.YYYY", "5.1.2026")]
    public async Task A_gantt_charts_dates_are_read_as_it_says(string format, string date)
    {
        var drawn = await Diagrams.DrawAsync($"gantt\ndateFormat {format}\nx :{date}, 5d");

        await Assert.That(Diagrams.Text(drawn)).IsEqualTo(Diagrams.Text(await Diagrams.DrawAsync("gantt\nx :2026-01-05, 5d")));
        await Assert.That(Diagrams.Words(drawn)).Contains("Jan 5");
    }

    [Test]
    public async Task Members_of_a_generic_type_have_its_name_as_code_writes_it()
    {
        var drawn = await Diagrams.DrawAsync("classDiagram\nclass Box~T~ {\n+List~int~ all\n}");

        await Assert.That(Diagrams.Words(drawn)).Contains("List<int>");
        await Assert.That(Diagrams.Words(drawn)).Contains("Box<T>");
    }

    [Test]
    [Arguments("mindmap\nroot", "The app does not draw this kind of diagram.")]
    [Arguments("", "It is empty.")]
    [Arguments("%% only a remark", "It is empty.")]
    [Arguments("classDiagram\nclass A {\nint x", "A part of it does not end.")]
    [Arguments("%%{init: {\"sequence\": {\"mirrorActors\": false}}}%%\nsequenceDiagram\nA->>B: x", "Line 1 has a setting the app does not have.")]
    [Arguments("flowchart TD\nA --> B\nB --x C", "Line 3 has something the app does not draw.")]
    public async Task The_reason_says_what_and_where(string diagram, string reason) =>
        await Assert.That((await Diagrams.DrawAsync(diagram)).WhyNot).IsEqualTo(reason);

    private static IEnumerable<(string, string)> Add(string diagram, params string[] statements) => statements.Select(s => (diagram, s));
}
