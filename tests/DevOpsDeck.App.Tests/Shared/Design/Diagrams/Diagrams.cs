using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>Draws diagrams for tests, in the light theme's kind of colours.</summary>
internal static class Diagrams
{
    public static DiagramColours Colours { get; } = new(new(255, 255, 255), new(20, 20, 20), new(70, 70, 70), new(100, 100, 100), new(0, 100, 120));

    public static Task<Drawn> DrawAsync(string text) => DiagramDrawing.DrawAsync(text, Colours, TimeSpan.FromSeconds(30), CancellationToken.None);

    public static List<string> Words(Drawn drawn) => [.. drawn.Picture!.Shapes.OfType<DiagramWords>().Select(w => w.Text)];

    /// <summary>Everything the drawing shows, to compare two; empty when it is not drawn.</summary>
    public static string Text(Drawn drawn) => drawn.Picture is not { } picture ? string.Empty : $"{picture.Width} x {picture.Height}\n" + string.Join('\n', picture.Shapes.Select(s =>
        s is DiagramOutline o ? $"{o.Data} {o.Offset} {o.Turn} {o.Fill} {o.Pen?.Colour} {o.Pen?.Width} {string.Join(' ', o.Pen?.Dashes ?? [])}" : s.ToString()));
}
