namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>An opaque colour of a diagram.</summary>
public readonly record struct DiagramColour(byte R, byte G, byte B);

/// <summary>A point in a diagram's own pixels.</summary>
public readonly record struct DiagramPoint(double X, double Y);

/// <summary>A line's or an outline's look.</summary>
public sealed record DiagramPen(DiagramColour Colour, double Width, IReadOnlyList<double> Dashes, bool IsRound);

/// <summary>One thing to draw. They are drawn in order, a later one over those before.</summary>
public abstract record DiagramShape;

/// <summary>An outline, filled, drawn or both.</summary>
/// <param name="Data">Its path (<c>M L H V C Q A Z</c> and numbers only).</param>
/// <param name="Points">The same as straight pieces: where it is, and which way its ends point.</param>
/// <param name="Offset">Where its own zero is.</param>
/// <param name="Turn">How far it is turned around <paramref name="Offset"/>, in degrees: an arrow's head.</param>
public sealed record DiagramOutline(string Data, IReadOnlyList<DiagramPoint> Points, DiagramColour? Fill, DiagramPen? Pen, DiagramPoint Offset = default, double Turn = 0) : DiagramShape;

/// <summary>A line of text.</summary>
/// <param name="At">Its anchor on the baseline.</param>
/// <param name="Anchor">What of the text is at <paramref name="At"/>: 0 its start, 0.5 its middle, 1 its end.</param>
public sealed record DiagramWords(string Text, DiagramPoint At, double Anchor, double Size, int Weight, bool IsItalic, bool IsMono, bool IsUnderlined, DiagramColour Colour) : DiagramShape;

/// <summary>A diagram ready to be drawn.</summary>
/// <param name="Kind">What it is, for people: "Flowchart".</param>
/// <param name="Title">Its title, when the text gives one the drawing itself does not show.</param>
/// <param name="Lacks">What it lacks without showing it, in a sentence.</param>
public sealed record DiagramPicture(string Kind, string? Title, string? Lacks, double Width, double Height, IReadOnlyList<DiagramShape> Shapes)
{
    /// <summary>Where it begins: the middle of its first part, or its corner when it is read from there.</summary>
    public DiagramPoint Start { get; init; }
}

/// <summary>The app's colours a diagram is drawn in; one set for each theme.</summary>
public sealed record DiagramColours(DiagramColour Background, DiagramColour Text, DiagramColour Muted, DiagramColour Line, DiagramColour Accent);

/// <summary>A diagram that is not drawn; <see cref="Exception.Message"/> says why in a few words, for people, and holds nothing of the text.</summary>
public sealed class DiagramNotDrawnException : Exception
{
    public DiagramNotDrawnException()
    {
    }

    public DiagramNotDrawnException(string message)
        : base(message)
    {
    }

    public DiagramNotDrawnException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
