using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// That a flowchart is read as Mermaid reads it (flow.jison and flowDb.ts of 11.4.0). What the app reads is also what it draws, so
/// <see cref="DiagramFacts"/> finds no mistake of the reader: here everything expected is written by hand, and compared with what
/// the drawing looks like.
/// </summary>
public sealed class FlowReadingTests
{
    // Expected: "--" solid, ".." dotted, "==" thick, "<" and ">" the heads, and the words after a colon.
    [Test]
    [Arguments("A --> B", "A --> B")]
    [Arguments("A-->B", "A --> B")]
    [Arguments("A --- B", "A -- B")]
    [Arguments("A <--> B", "A <--> B")]
    [Arguments("A -.-> B", "A ..> B")]
    [Arguments("A -.- B", "A .. B")]
    [Arguments("A <-.-> B", "A <..> B")]
    [Arguments("A ==> B", "A ==> B")]
    [Arguments("A === B", "A == B")]
    [Arguments("A <==> B", "A <==> B")]
    [Arguments("A ~~~ B", "")]
    [Arguments("A ---->B", "A --> B")]
    [Arguments("A -...-> B", "A ..> B")]
    [Arguments("A ====> B", "A ==> B")]

    // A head at the start alone is none.
    [Arguments("A <--- B", "A -- B")]
    [Arguments("A<---B", "A -- B")]
    [Arguments("A <-.- B", "A .. B")]
    [Arguments("A <---|x| B", "A -- B: x")]

    // Words after a link.
    [Arguments("A -->|yes| B", "A --> B: yes")]
    [Arguments("A --> |yes| B", "A --> B: yes")]
    [Arguments("A -->| yes |B", "A --> B: yes")]
    [Arguments("A ---|yes| B", "A -- B: yes")]
    [Arguments("A <-->|\"a > b\"| B", "A <--> B: a > b")]
    [Arguments("A -.->|yes| B", "A ..> B: yes")]
    [Arguments("A ==>|\"yes (no)\"| B", "A ==> B: yes (no)")]
    [Arguments("A -->|ends in -->| B", "A --> B: ends in -->")]
    [Arguments("A -->|a --- b| B", "A --> B: a --- b")]
    [Arguments("A -->|foo| B", "A --> B: foo")]
    [Arguments("A -->|a<br>b| B", "A --> B: a b")]
    [Arguments("A -->|#lt; &amp; #35;1| B", "A --> B: < & #1")]

    // Words in a link.
    [Arguments("A -- yes --> B", "A --> B: yes")]
    [Arguments("A --yes--> B", "A --> B: yes")]
    [Arguments("A -- yes --- B", "A -- B: yes")]
    [Arguments("A <-- yes --> B", "A <--> B: yes")]
    [Arguments("A -. yes .-> B", "A ..> B: yes")]
    [Arguments("A -. yes -.-> B", "A ..> B: yes")]
    [Arguments("A -.yes.-> B", "A ..> B: yes")]
    [Arguments("A -. yes .- B", "A .. B: yes")]
    [Arguments("A <-. yes ..-> B", "A <..> B: yes")]
    [Arguments("A == yes ==> B", "A ==> B: yes")]
    [Arguments("A == yes === B", "A == B: yes")]
    [Arguments("A <== yes ===> B", "A <==> B: yes")]
    [Arguments("A -- \"yes --> no\" --> B", "A --> B: yes --> no")]
    [Arguments("A -. \"foo\".-> B", "A ..> B: foo")]
    [Arguments("A == \"a == b\" ==> B", "A ==> B: a == b")]

    // The end of another family does not end it.
    [Arguments("A -- status === ok --> B", "A --> B: status === ok")]
    [Arguments("A -- read file.-name --> B", "A --> B: read file.-name")]
    [Arguments("A -- one-way.- --> B", "A --> B: one-way.-")]
    [Arguments("A == a -- b ==> B", "A ==> B: a -- b")]
    [Arguments("A == a = b .- c ==> B", "A ==> B: a = b .- c")]
    [Arguments("A -. a --- b == c v1.2 .-> B", "A ..> B: a --- b == c v1.2")]
    [Arguments("A -- foo --> B", "A --> B: foo")]

    // Tabs.
    [Arguments("A\t-->\tB", "A --> B")]
    [Arguments("A -->\t|yes| B", "A --> B: yes")]
    [Arguments("A <-->\t|\tyes\t|\tB", "A <--> B: yes")]
    [Arguments("A ==>\t|\t\"yes\"\t|\tB", "A ==> B: yes")]
    [Arguments("A\t--\tyes\t-->\tB", "A --> B: yes")]
    [Arguments("A\t-.\t\"yes\"\t.->\tB", "A ..> B: yes")]

    // Several.
    [Arguments("A & B --> C", "A --> C;B --> C")]
    [Arguments("A & B --> C & D", "A --> C;A --> D;B --> C;B --> D")]
    [Arguments("A\t&\tB -. x .-> C & D", "A ..> C: x;A ..> D: x;B ..> C: x;B ..> D: x")]
    [Arguments("A --> B --> C", "A --> B;B --> C")]
    [Arguments("A --> B & C ==> D", "A --> B;A --> C;B ==> D;C ==> D")]
    [Arguments("A -- one --> B -->|two| C -.- D", "A --> B: one;B --> C: two;C .. D")]
    [Arguments("A[x] --first--> B(y) --second--- C{z}", "A --> B: first;B -- C: second")]
    [Arguments("A --> B; B --- C", "A --> B;B -- C")]
    [Arguments("A --> A", "A --> A")]
    [Arguments("A <-.->|again| A", "A <..> A: again")]

    // Groups at either end.
    [Arguments("subgraph S\nB\nend\nA --> S", "A --> S")]
    [Arguments("subgraph S\nB\nend\nS -. x .-> A", "S ..> A: x")]
    [Arguments("subgraph S\nB\nend\nsubgraph T\nC\nend\nS & A <==> T", "S <==> T;A <==> T")]
    [Arguments("A --> S\nsubgraph S [Later]\nB\nend\nS --- C", "A --> S;S -- C")]

    // Names that end or begin as a line does, where Mermaid keeps the letter in the name.
    [Arguments("box-->foo", "box --> foo")]
    [Arguments("A1x--> oB", "A1x --> oB")]
    [Arguments("1x --> 2o", "1x --> 2o")]
    [Arguments("a-b-->c.d/e", "a-b --> c.d/e")]
    public async Task Each_link_is_drawn_as_it_is_written(string text, string links)
    {
        var drawing = new FlowMeasure(await PlaceAsync($"flowchart TD\n{text}"));

        await Assert.That((await Diagrams.DrawAsync($"flowchart TD\n{text}")).WhyNot).IsNull();
        await Assert.That(drawing.Faults()).IsEmpty();
        await Assert.That(drawing.Says().Order(StringComparer.Ordinal)).IsEquivalentTo(links.Split(';', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal));
    }

    // Each has another meaning in Mermaid, one it does not draw, or one the app does not: never a guess.
    [Test]
    [Arguments("A -- go--over --> B", "\"--o\" ends the link")]
    [Arguments("A -- a--b --> B", "no words of Mermaid's")]
    [Arguments("A -- a --> b --> c -- d", "a link without an end")]
    [Arguments("A --over --> B", "\"--o\" is a link of its own")]
    [Arguments("A --one--> B", "the same")]
    [Arguments("A ==xy==> B", "\"==x\" is a link of its own")]
    [Arguments("A -- foo--> B", "\"o-->\" is the end, and the words \"fo\"")]
    [Arguments("A -- no--> B", "the same")]
    [Arguments("A -. fax.-> B", "the same, dotted")]
    [Arguments("A == foo==> B", "the same, thick")]
    [Arguments("A -. read file.-name .-> B", "\".-\" ends a dotted link")]
    [Arguments("A == a ==> b ==x C", "a cross")]
    [Arguments("A -- x ==> B", "the ends are of two families")]
    [Arguments("A == x --> B", "the ends are of two families")]
    [Arguments("A -. x --> B", "the ends are of two families")]
    [Arguments("A <-- x --- B", "a head at the start alone, with words")]
    [Arguments("A <-. x .- B", "a head at the start alone, with words")]
    [Arguments("A <=== B", "Mermaid draws it thin")]
    [Arguments("A ~~~|x| B", "words on nothing")]
    [Arguments("A <~~~ B", "no link of Mermaid's")]
    [Arguments("A&B --> C", "one part named \"A&B\"")]
    [Arguments("A &B --> C", "an error in Mermaid")]
    [Arguments("1x--> B", "\"x-->\" is the link")]
    [Arguments("åo--> B", "\"o-->\" is the link")]
    [Arguments("A ---oB", "a circle")]
    [Arguments("A --> B --x C", "a cross")]
    [Arguments("A o--o B", "circles")]
    [Arguments("subgraph S\nA\nend\nS ~~~ A", "a link from a group to what is in it")]
    [Arguments("subgraph S\nA\nend\nA ~~~ S", "a link from a group to what is in it")]
    [Arguments("subgraph S\nA\nend\nS ~~~ S", "a group linked with itself")]
    public async Task What_Mermaid_reads_otherwise_shows_as_text(string text, string because)
    {
        var drawn = await Diagrams.DrawAsync($"flowchart TD\n{text}");

        await Assert.That(drawn.Picture).IsNull().Because(because);
        await Assert.That(drawn.WhyNot).IsNotEqualTo("The app cannot draw it.");
    }

    // Beside a chain with one part in each row: over how many rows a link goes.
    [Test]
    [Arguments("-->", 1)]
    [Arguments("--->", 2)]
    [Arguments("---->", 3)]
    [Arguments("---", 1)]
    [Arguments("----", 2)]
    [Arguments("<-->", 1)]
    [Arguments("<--->", 2)]
    [Arguments("<---", 2)]
    [Arguments("-.->", 1)]
    [Arguments("-..->", 2)]
    [Arguments("-...-", 3)]
    [Arguments("==>", 1)]
    [Arguments("===>", 2)]
    [Arguments("====", 2)]
    [Arguments("~~~", 1)]
    [Arguments("~~~~", 2)]
    [Arguments("-- x -->", 1)]
    [Arguments("-- x ---->", 3)]
    [Arguments("-. x .->", 1)]
    [Arguments("-. x -..->", 2)]
    [Arguments("== x ===>", 2)]
    [Arguments("--->|x|", 2)]
    public async Task A_link_goes_over_as_many_rows_as_it_is_long(string link, int rows)
    {
        var parts = new FlowMeasure(await PlaceAsync($"flowchart TD\nA --> R1 --> R2 --> R3 --> R4\nA {link} B")).Parts;

        await Assert.That(parts["B"].Box.MiddleY).IsEqualTo(parts[$"R{rows}"].Box.MiddleY).Within(1);
    }

    // Its name, its shape and its words; and the groups it stands in.
    [Test]
    [Arguments("A[One] --> B", "A rectangle One;B rectangle B", "")]
    [Arguments("A[One] --> B\nA{Two}", "A diamond Two;B rectangle B", "")]
    [Arguments("A[One] --> A(Two) --> A", "A rounded Two", "")]
    [Arguments("A[\"one<br>two\"] --> B[one\\ntwo]", "A rectangle one/two;B rectangle one/two", "")]
    [Arguments("A[#35;1 #lt; &amp;] & B([x; y]) --> C", "A rectangle #1 < &;B stadium x; y;C rectangle C", "")]
    [Arguments("A[\"a [b] (c) {d} | e --> f\"]", "A rectangle a [b] (c) {d} | e --> f", "")]
    [Arguments("A:::red --> B[x]:::blue", "A rectangle A;B rectangle x", "")]
    [Arguments("A[[a]] --> B[(b)] --> C((c)) --> D(((d))) --> E{{e}} --> F>f]", "A subroutine a;B cylinder b;C circle c;D doublecircle d;E hexagon e;F asymmetric f", "")]
    [Arguments("A[/a/] --> B[\\b\\] --> C[/c\\] --> D[\\d/]", "A parallelogram a;B parallelogramalt b;C trapezoid c;D trapezoidalt d", "")]
    [Arguments("subgraph S\nA\nend\nsubgraph T\nA --> B\nend", "A rectangle A;B rectangle B", "A in S;B in T")]
    [Arguments("subgraph S\nsubgraph T\nA\nend\nA --> B\nend", "A rectangle A;B rectangle B", "A in T;A in S;B in S")]
    [Arguments("A --> B\nsubgraph S\nB\nend", "A rectangle A;B rectangle B", "B in S")]
    [Arguments("subgraph S\nA -- x --> T\nend\nsubgraph T\nB\nend", "A rectangle A;B rectangle B", "A in S;B in T;B in S")]
    public async Task Each_part_is_drawn_as_it_is_written(string text, string parts, string groups)
    {
        var drawing = new FlowMeasure(await PlaceAsync($"flowchart TD\n{text}"));

        await Assert.That((await Diagrams.DrawAsync($"flowchart TD\n{text}")).WhyNot).IsNull();
        await Assert.That(drawing.Named().Order(StringComparer.Ordinal)).IsEquivalentTo(Split(parts));
        await Assert.That(drawing.Parts.Keys.SelectMany(p => drawing.Around(p).Select(g => $"{p} in {g}"))).IsEquivalentTo(Split(groups));

        // "; " is inside of words.
        static IEnumerable<string> Split(string all) => System.Text.RegularExpressions.Regex.Split(all, ";(?! )").Where(p => p.Length > 0).Order(StringComparer.Ordinal);
    }

    // Another reader of the same text: what the drawing library draws consists of what the app reads. It loses things in many
    // charts and does not say so, so of those made at random only enough must agree.
    [Test]
    public async Task What_the_library_draws_is_what_the_app_reads()
    {
        string[] plain =
        [
            "flowchart TD\nA[Order placed] --> B{Paid?}\nB -->|Yes| C(Pack the order)\nB -->|No| D([Send a reminder])\nD -.-> B\nsubgraph S [Warehouse]\nC ==> E[(Stock)]\nend\nC --> F((Sent))\nF --- G>Note]\nF --> H{{Follow up}}",
            "flowchart LR\nsubgraph Front\nWeb --> Proxy\nend\nsubgraph Back\nAPI --> Database[(Database)]\nend\nProxy -->|calls| API",
            "flowchart TD\nA & B --> C & D\nC -- words --> E\nD == thick ==> E\nE -. dotted .-> A\nA <--> E",
            "flowchart TD\nA[One] --> B[Two] --> C\nA ---> C\nC ----> D[[Three]]",
        ];
        foreach (var text in plain)
        {
            await Assert.That(await AgreesAsync(text)).IsTrue().Because(text);
        }

        var agreed = 0;
        for (var seed = 0; seed < 100; seed++)
        {
            agreed += await AgreesAsync(RandomFlowcharts.Make(seed).Text) ? 1 : 0;
        }

        await Assert.That(agreed).IsGreaterThanOrEqualTo(10);

        static async Task<bool> AgreesAsync(string text)
        {
            try
            {
                return Diagrams.Read(text).Facts.AreIn(DiagramFacts.Of(await DiagramDrawing.PlaceByLibraryAsync(text, "Flowchart", Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None)));
            }
            catch (Exception e) when (e is Mermaider.MermaidParseException or DiagramNotDrawnException)
            {
                return false;
            }
        }
    }

    private static Task<System.Xml.Linq.XElement> PlaceAsync(string text) => DiagramDrawing.PlaceAsync(Diagrams.Read(text), Diagrams.Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
}
