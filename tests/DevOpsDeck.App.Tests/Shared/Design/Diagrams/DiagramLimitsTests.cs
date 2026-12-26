using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// That a huge text costs next to nothing: it is refused while it is read (<see cref="DiagramSource.Read"/>), so the drawing
/// library, which does not stop in time for every kind, is never given it.
/// </summary>
public sealed class DiagramLimitsTests
{
    private const string TooLarge = "It is too large to draw.";

    // The made-up worst case: 80 entities with 240 relations between them, which kept the library busy for five seconds.
    [Test]
    [Arguments("erDiagram", "||--o{", " : r", 80, 240)]
    [Arguments("erDiagram", "||--o{", " : r", 20, 60)]
    [Arguments("erDiagram", "||--o{", " : r", 46, 60)]
    [Arguments("requirementDiagram", "- satisfies ->", "", 40, 160)]
    [Arguments("requirementDiagram", "- satisfies ->", "", 20, 60)]
    [Arguments("classDiagram", "-->", "", 40, 160)]
    [Arguments("classDiagram", "-->", "", 20, 80)]
    [Arguments("stateDiagram-v2", "-->", "", 40, 200)]
    [Arguments("flowchart TD", "-->", "", 30, 120)]
    [Arguments("flowchart TD", "-->", "", 200, 300)]
    public async Task Many_links_are_refused_before_the_library_is_called(string kind, string link, string words, int parts, int links)
    {
        var lines = Enumerable.Range(0, links).Select(i => $"n{i % parts} {link} n{((i * 7) + (i / parts) + 1) % parts}{words}");

        await RefusedAsync($"{kind}\n{string.Join('\n', lines)}");
    }

    [Test]
    public async Task Few_words_that_mean_many_links_are_counted_as_what_they_mean()
    {
        var many = string.Join(" & ", Enumerable.Range(0, 60).Select(i => $"a{i}"));

        await RefusedAsync($"flowchart TD\n{many} --> {many.Replace('a', 'b')}");
        await RefusedAsync($"flowchart TD\n{string.Concat(Enumerable.Repeat($"{string.Join(" & ", Enumerable.Repeat("a", 120))} --> {string.Join(" & ", Enumerable.Repeat("a", 120))}\n", 19))}");
        await RefusedAsync($"flowchart TD\n{string.Join(" --> ", Enumerable.Range(0, 20).Select(i => $"a{i} & b{i} & c{i}"))}");
    }

    [Test]
    public async Task A_long_text_many_lines_and_a_long_line_are_refused()
    {
        await RefusedAsync("sequenceDiagram\n" + string.Concat(Enumerable.Repeat("A->>B: words\n", 500)));
        await RefusedAsync("flowchart TD\nA[" + new string('x', 1_100) + "]");
        await RefusedAsync("pie\n%% " + new string('x', 30_000));
    }

    // Backtracking over a line that nearly fits: the work is bounded by a limit on the expression, and it is no diagram.
    [Test]
    [Arguments("flowchart TD\n", "a & ", "!")]
    [Arguments("flowchart TD\n", "a-->", "!")]
    [Arguments("sequenceDiagram\n", "a b ", "!")]
    [Arguments("sequenceDiagram\nparticipant ", "a b ", ":")]
    [Arguments("classDiagram\n", "a~b, ", "!")]
    [Arguments("journey\n", "a, ", "!")]
    [Arguments("timeline\n", "a: ", ":")]
    [Arguments("gantt\n", "x : after a a ", "!")]
    [Arguments("gitGraph\ncommit", " tag: 'a'", "!")]
    [Arguments("gitGraph\nbranch ", "a-", "!")]
    public async Task A_line_made_to_be_slow_to_read_is_refused(string kind, string piece, string end) =>
        await Assert.That(() => DiagramSource.Read(kind + string.Concat(Enumerable.Repeat(piece, 900 / piece.Length)) + end)).Throws<DiagramNotDrawnException>();

    // What people write is far below the limits.
    [Test]
    public async Task A_diagram_of_an_ordinary_size_is_drawn()
    {
        var flow = string.Join('\n', Enumerable.Range(0, 60).Select(i => $"n{i}[Step {i}] --> n{i + 1}{(i % 6 == 0 ? $"\nn{i} -->|skip| n{i + 3}" : string.Empty)}"));
        var entities = string.Join('\n', Enumerable.Range(0, 24).Select(i => $"E{i} ||--o{{ E{(i * 5 + 3) % 20} : has\nE{i} {{\nint id PK\nstring name\n}}"));

        await Assert.That((await Diagrams.DrawAsync($"flowchart TD\n{flow}")).WhyNot).IsNull();
        await Assert.That((await Diagrams.DrawAsync($"erDiagram\n{entities}")).WhyNot).IsNull();
    }

    [Test]
    public async Task A_drawing_taken_away_stops_and_is_not_kept()
    {
        using var gone = new CancellationTokenSource();
        await gone.CancelAsync();
        const string Text = "flowchart TD\nTaken --> Away";

        await Assert.That(async () => await DiagramDrawing.DrawAsync(Text, Diagrams.Colours, gone.Token)).Throws<OperationCanceledException>();
        await Assert.That(DiagramDrawing.Known(Text, Diagrams.Colours)).IsNull();

        var drawn = await DiagramDrawing.DrawAsync(Text, Diagrams.Colours, CancellationToken.None);
        await Assert.That(DiagramDrawing.Known(Text, Diagrams.Colours)).IsSameReferenceAs(drawn);
    }

    // What is decided by how busy the computer is, not by the text, must not stay until the next start.
    [Test]
    public async Task A_drawing_that_took_too_long_is_not_kept()
    {
        var drawn = await DiagramDrawing.DrawAsync("stateDiagram-v2\nToo --> Long", Diagrams.Colours, TimeSpan.Zero, CancellationToken.None);

        await Assert.That(drawn.WhyNot).IsEqualTo("It takes too long to draw.");
        await Assert.That(drawn.IsKept).IsFalse();
        await Assert.That((await Diagrams.DrawAsync("stateDiagram-v2\nToo --x Long")).IsKept).IsTrue();
    }

    // The app's own placing looks at the same limit: here nothing is left of it from the start.
    [Test]
    public async Task A_flowchart_whose_time_is_up_is_not_placed() =>
        await Assert.That(() => Diagrams.Read("flowchart TD\nToo --> Long").Draw(Diagrams.Colours, new CancellationToken(canceled: true))).Throws<OperationCanceledException>();

    // One that fails each time must not be tried for each time it is shown.
    [Test]
    public async Task A_drawing_that_fails_for_no_reason_in_its_text_is_tried_once_more()
    {
        const string Text = "stateDiagram-v2\nA : half \ud800 of one";

        await Assert.That((await DiagramDrawing.DrawAsync(Text, Diagrams.Colours, CancellationToken.None)).IsKept).IsFalse();
        await Assert.That(DiagramDrawing.Known(Text, Diagrams.Colours)).IsNull();

        await DiagramDrawing.DrawAsync(Text, Diagrams.Colours, CancellationToken.None);
        await Assert.That(DiagramDrawing.Known(Text, Diagrams.Colours)?.Picture is null).IsTrue();
        await Assert.That(DiagramDrawing.Known(Text, Diagrams.Colours)).IsNotNull();
    }

    // The app writes a flowchart itself and never as a file, so half a character is no reason not to draw it: its text would show the same.
    [Test]
    public async Task Half_a_character_does_not_keep_a_flowchart_from_being_drawn()
    {
        var drawn = await Diagrams.DrawAsync("flowchart TD\nA[half \ud800 of one] -->|\udc00| B");

        await Assert.That(drawn.WhyNot).IsNull();
        await Assert.That(drawn.IsKept).IsTrue();
    }

    private static async Task RefusedAsync(string text) =>
        await Assert.That(() => DiagramSource.Read(text)).Throws<DiagramNotDrawnException>().WithMessage(TooLarge);
}
