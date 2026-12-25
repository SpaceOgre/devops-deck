using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// The statements handed to the drawing library. It gives a part its label only where the part is named first, and Mermaid
/// anywhere: so a statement that only labels a part named before goes first.
/// </summary>
internal sealed class KeptStatements
{
    private readonly List<string> _lines = [];
    private readonly List<string> _first = [];
    private readonly HashSet<string> _bare = new(StringComparer.Ordinal);

    /// <summary>Adds a line that names no part, or the header (the first).</summary>
    public void Add(string line) => _lines.Add(line);

    /// <summary>Adds a statement.</summary>
    /// <param name="line">The statement as the library gets it.</param>
    /// <param name="statement">What was read in it.</param>
    /// <param name="isOutermost">Whether it stands in no other part.</param>
    public void Add(string line, Match statement, bool isOutermost)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (statement.Groups["says"].Success && isOutermost && _bare.Contains(statement.Groups["named"].Value))
        {
            _first.Add(line);
            return;
        }

        _bare.UnionWith(statement.Groups["id"].Captures.Select(i => i.Value));
        _lines.Add(line);
    }

    public string Text() => string.Concat(_lines.Take(1).Concat(_first).Concat(_lines.Skip(1)).Select(l => l + "\n"));
}
