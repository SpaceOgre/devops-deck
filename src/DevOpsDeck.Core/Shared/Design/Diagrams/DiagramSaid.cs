using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Reads what the statements of a text say into <see cref="Facts"/>, one class for each kind. It follows Mermaid's own rules:
/// which of two labels counts, what a name means in a group.
/// </summary>
internal abstract class DiagramSaid
{
    private string? _title;

    public DiagramFacts Facts { get; } = new();

    /// <summary>What <see cref="DiagramPlaces"/> must find in the drawing.</summary>
    public DiagramFacts Places { get; } = new();

    /// <summary>What of the text is not drawn as it asks, by its names in <see cref="DiagramSource"/>.</summary>
    public virtual IEnumerable<string> NotFollowed => [];

    /// <summary>What is wrong with the last statement that was not taken, after "Line 3 has", or null when it is only unknown.</summary>
    public string? Refusal { get; private set; }

    /// <summary>How the text asks for the days of an axis, or null when it does not, or not in a way the app follows.</summary>
    public virtual string? AxisFormat => null;

    /// <summary>Takes one statement; false for one that cannot stand here, or that Mermaid reads in a way the app does not draw.</summary>
    public abstract bool Takes(Match statement);

    /// <summary>Takes a line of settings that say what is drawn, and not only how it looks; false when the app does not have them.</summary>
    public virtual bool TakesSettings(string line) => false;

    /// <summary>The header: a pie chart may have its title there. Later ones take its place.</summary>
    public virtual void TakeHeader(Match line) => _title = line.Groups["title"] is { Success: true } title ? DiagramText.Said(title.Value) : _title;

    /// <summary>The words of a note over several lines, once they have ended.</summary>
    public void TakeNote(string words)
    {
        Facts.Add("note", DiagramText.Said(words));
        Places.Add("note", DiagramText.Said(words), About);
    }

    /// <summary>The part the note that is read now is about.</summary>
    protected string? About { get; set; }

    /// <summary>Hands the statement on, in the form the drawing library takes.</summary>
    public virtual void Keep(KeptStatements kept, string line, Match statement, bool isOutermost) => kept.Add(line, statement, isOutermost);

    /// <summary>The drawing of a kind the app places itself, in the form the library writes, or null for one the library places.</summary>
    public virtual XElement? Draw(DiagramColours colours, CancellationToken cancellationToken) => null;

    /// <summary>Adds what is known only when all is read.</summary>
    public virtual void End()
    {
        if (_title is not null)
        {
            Facts.Add("diagram-title", _title);
        }
    }

    /// <summary>Notes why a statement is not taken.</summary>
    protected bool Refuse(string why)
    {
        Refusal = why;
        return false;
    }

    /// <summary>The words of the group's first capture, or null.</summary>
    protected static string? Words(Match statement, string group) => statement.Groups[group] is { Success: true } words ? DiagramText.Said(words.Captures[0].Value) : null;
}
