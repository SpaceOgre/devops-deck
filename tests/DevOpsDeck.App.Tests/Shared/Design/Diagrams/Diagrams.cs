using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>Draws diagrams for tests, in the light theme's kind of colours.</summary>
internal static class Diagrams
{
    public static DiagramColours Colours { get; } = new(new(255, 255, 255), new(20, 20, 20), new(70, 70, 70), new(100, 100, 100), new(0, 100, 120));

    /// <summary>
    /// Draws a text. Reading a line has a limit on the clock, which a machine full of other tests can pass: as in the app, such an
    /// answer is not kept, and it is tried again.
    /// </summary>
    public static async Task<Drawn> DrawAsync(string text)
    {
        for (var turn = 1; ; turn++)
        {
            var drawn = await DiagramDrawing.DrawAsync(text, Colours, TimeSpan.FromSeconds(30), CancellationToken.None);
            if (drawn.IsKept || turn == 5)
            {
                return drawn;
            }
        }
    }

    /// <summary>Reads a text that can be read, tried again as above.</summary>
    public static DiagramSource Read(string text)
    {
        for (var turn = 1; ; turn++)
        {
            try
            {
                return DiagramSource.Read(text);
            }
            catch (DiagramNotDrawnException e) when (e.InnerException is RegexMatchTimeoutException && turn < 5)
            {
                // The next turn.
            }
        }
    }

    public static List<string> Words(Drawn drawn) => [.. drawn.Picture!.Shapes.OfType<DiagramWords>().Select(w => w.Text)];

    /// <summary>Everything the drawing shows, to compare two; empty when it is not drawn.</summary>
    public static string Text(Drawn drawn) => drawn.Picture is not { } picture ? string.Empty : $"{picture.Width} x {picture.Height}\n" + string.Join('\n', picture.Shapes.Select(s =>
        s is DiagramOutline o ? $"{o.Data} {o.Offset} {o.Turn} {o.Fill} {o.Pen?.Colour} {o.Pen?.Width} {string.Join(' ', o.Pen?.Dashes ?? [])}" : s.ToString()));
}
