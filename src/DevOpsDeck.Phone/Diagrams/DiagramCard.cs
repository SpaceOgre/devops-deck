using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.Phone.Diagrams;

/// <summary>What the phone says about a diagram in a text.</summary>
public static class DiagramCard
{
    public const string Opens = "Tap to open it large";
    public const string TooWide = "Too wide to read here. Tap to open it large";

    /// <summary>The least size of words that are read on a phone, in dp.</summary>
    private const double Readable = 10;

    // The kinds Mermaid has and the app does not draw, by the word a text of one begins with.
    private static readonly (string Word, string Name)[] _others =
    [
        ("mindmap", "Mindmap"),
        ("C4", "C4 diagram"),
        ("quadrantChart", "Quadrant chart"),
        ("xychart", "XY chart"),
        ("block", "Block diagram"),
        ("sankey", "Sankey diagram"),
        ("kanban", "Kanban board"),
        ("packet", "Packet diagram"),
        ("architecture", "Architecture diagram"),
        ("radar", "Radar chart"),
        ("treemap", "Treemap"),
        ("zenuml", "ZenUML diagram"),
    ];

    /// <summary>The line under a drawing <paramref name="width"/> wide: whether it can be read there.</summary>
    public static string Hint(DiagramPicture picture, double width)
    {
        // By the size most letters have: a small label on a line does not make a drawing unreadable. Words that are small in
        // the drawing itself are not made small by the phone.
        var scale = width / picture.Width;
        return scale < 1 && WordSize(picture) * scale < Readable ? TooWide : Opens;
    }

    /// <summary>The size most letters of a drawing have.</summary>
    public static double WordSize(DiagramPicture picture) =>
        picture.Shapes.OfType<DiagramWords>().GroupBy(w => w.Size).OrderByDescending(g => g.Sum(w => w.Text.Length)).FirstOrDefault()?.Key ?? 13;

    /// <summary>What a text says it is, also when it is not drawn: "Mindmap".</summary>
    public static string KindOf(string written)
    {
        if (DiagramSource.KindOf(written) is { } kind)
        {
            return kind;
        }

        var header = DiagramSource.HeaderLine(written) ?? string.Empty;
        return _others.FirstOrDefault(o => header.StartsWith(o.Word, StringComparison.OrdinalIgnoreCase)).Name ?? "Diagram";
    }

    /// <summary>Why a diagram is not drawn, over its text.</summary>
    public static string AsText(string? whyNot) => $"{whyNot} This is its text.".TrimStart();
}
