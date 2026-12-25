using DevOpsDeck.App.Shared.Design.Diagrams;
using DevOpsDeck.Phone.Diagrams;

namespace DevOpsDeck.Phone.Tests.Diagrams;

/// <summary>What the phone says about a diagram in a text, and that it draws the ones the desktop draws.</summary>
public sealed class DiagramCardTests
{
    private static readonly DiagramColours _colours = new(new(20, 24, 28), new(240, 240, 240), new(170, 170, 170), new(140, 140, 140), new(120, 210, 225));

    [Test]
    [Arguments(300, 12, 300, false)]
    [Arguments(360, 12, 300, false)]
    [Arguments(361, 12, 300, true)]
    [Arguments(1200, 13, 300, true)]
    // Small in the drawing itself, and not made smaller.
    [Arguments(300, 9, 300, false)]
    public async Task A_drawing_too_small_to_read_says_so(double wide, double size, double shown, bool isTooWide)
    {
        var picture = new DiagramPicture("Flowchart", null, null, wide, 100, [Words("A", 20), Words("Order placed", size), Words("yes", 6)]);
        await Assert.That(DiagramCard.Hint(picture, shown)).IsEqualTo(isTooWide ? "Too wide to read here. Tap to open it large" : "Tap to open it large");
    }

    [Test]
    public async Task The_size_of_its_words_is_the_one_most_of_them_have()
    {
        var picture = new DiagramPicture("Flowchart", null, null, 100, 100, [Words("A", 20), Words("Order placed", 13), Words("yes", 11)]);
        await Assert.That(DiagramCard.WordSize(picture)).IsEqualTo(13);
        await Assert.That(DiagramCard.WordSize(picture with { Shapes = [] })).IsGreaterThan(0);
    }

    [Test]
    [Arguments("mindmap\n  Winter", "Mindmap")]
    [Arguments("---\ntitle: A\n---\n%% a remark\nC4Context\n", "C4 diagram")]
    [Arguments("graph LR\n A --x B", "Flowchart")]
    [Arguments("somethingNew\n", "Diagram")]
    [Arguments("", "Diagram")]
    public async Task A_kind_has_its_name_also_when_it_is_not_drawn(string written, string name) =>
        await Assert.That(DiagramCard.KindOf(written)).IsEqualTo(name);

    [Test]
    public async Task What_is_not_drawn_says_why()
    {
        var drawn = await DiagramDrawing.DrawAsync("mindmap\n  Winter", _colours, CancellationToken.None);
        await Assert.That(drawn.Picture).IsNull();
        await Assert.That(DiagramCard.AsText(drawn.WhyNot)).IsEqualTo("The app does not draw this kind of diagram. This is its text.");
    }

    /// <summary>The first part, which stands in the middle of an edge, not in the empty corner.</summary>
    [Test]
    [Arguments("graph TD\n A[First] --> B[Second one]\n A --> C[Third one]\n A --> D[Fourth one]", "First")]
    [Arguments("graph LR\n A[First] --> B[Second one]\n A --> C[Third one]\n A --> D[Fourth one]", "First")]
    [Arguments("classDiagram\n class First\n class Second\n First --> Second", "First")]
    [Arguments("erDiagram\n FIRST ||--o{ SECOND : has", "FIRST")]
    public async Task A_drawing_begins_at_its_first_part(string written, string first)
    {
        var picture = (await DrawnAsync(written)).Picture!;
        var words = picture.Shapes.OfType<DiagramWords>().Single(w => w.Text == first);
        await Assert.That(Math.Abs(picture.Start.X - words.At.X)).IsLessThan(60);
        await Assert.That(Math.Abs(picture.Start.Y - words.At.Y)).IsLessThan(60);
    }

    [Test]
    [Arguments("sequenceDiagram\n A->>B: Hello")]
    [Arguments("gantt\n title Plan\n dateFormat YYYY-MM-DD\n section One\n Build :a1, 2026-01-05, 10d")]
    public async Task A_drawing_without_parts_begins_at_its_corner(string written) =>
        await Assert.That((await DrawnAsync(written)).Picture!.Start).IsEqualTo(default);

    private static DiagramWords Words(string text, double size) => new(text, default, 0, size, 400, false, false, false, default);

    // A line's reading has a limit on the clock, which a busy machine can pass: tried again, as the app does.
    private static async Task<Drawn> DrawnAsync(string written)
    {
        for (var turn = 1; ; turn++)
        {
            var drawn = await DiagramDrawing.DrawAsync(written, _colours, TimeSpan.FromSeconds(30), CancellationToken.None);
            if (drawn.IsKept || turn == 5)
            {
                return drawn;
            }
        }
    }
}
