using System.Text;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// The statements handed to the drawing library. It gives a part its label only where the part is named first, and Mermaid
/// anywhere: "A --> B" and then "B[Two] --> C" has a B called Two. So a label that comes later is moved to the first mention.
/// </summary>
internal sealed class KeptStatements
{
    private readonly List<string> _lines = [];
    private readonly HashSet<string> _labelled = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Line, int Index)> _bare = new(StringComparer.Ordinal);
    private readonly List<(int Line, int Index, int Length, string Node)> _changes = [];
    private readonly List<string> _first = [];

    /// <summary>Adds a line that names no part, or the header (the first).</summary>
    public void Add(string line) => _lines.Add(line);

    /// <summary>Adds a statement.</summary>
    /// <param name="line">The statement as written.</param>
    /// <param name="statement">What was read in it.</param>
    /// <param name="isOutermost">Whether it stands in no other part.</param>
    public void Add(string line, Match statement, bool isOutermost)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var says = statement.Groups["says"].Success && isOutermost;
        if (says && _bare.ContainsKey(statement.Groups["named"].Value))
        {
            _first.Add(line);
            return;
        }

        foreach (Capture node in statement.Groups["node"].Captures)
        {
            var name = statement.Groups["named"].Captures.First(n => n.Index == node.Index).Value;
            if (_labelled.Add(name) && _bare.TryGetValue(name, out var at))
            {
                _changes.Add((at.Line, at.Index, name.Length, node.Value));
            }
        }

        foreach (Capture name in statement.Groups["id"].Captures)
        {
            if (!_labelled.Contains(name.Value))
            {
                _bare.TryAdd(name.Value, (_lines.Count, name.Index));
            }
        }

        _lines.Add(line);
    }

    public string Text()
    {
        // From the back, so the places before stay right.
        foreach (var (line, index, length, node) in _changes.OrderByDescending(c => c.Line).ThenByDescending(c => c.Index))
        {
            _lines[line] = _lines[line].Remove(index, length).Insert(index, node);
        }

        var text = new StringBuilder();
        foreach (var line in _lines.Take(1).Concat(_first).Concat(_lines.Skip(1)))
        {
            text.Append(line).Append('\n');
        }

        return text.ToString();
    }
}
