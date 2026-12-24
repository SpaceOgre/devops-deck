using System.Text;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// The statements handed to the drawing library. It gives a part its label only where the part is named first, and Mermaid
/// anywhere, the last one counting: "A[One] --> B" and then "B[Two]" and "A[Three]" are Three and Two. So the label that
/// counts is moved to the first mention.
/// </summary>
internal sealed class KeptStatements
{
    private readonly List<string> _lines = [];
    private readonly List<string> _first = [];
    private readonly HashSet<string> _bare = new(StringComparer.Ordinal);

    // Each place a part is named, in their order, and how the last one with a label is written.
    private readonly List<(int Line, int Index, int Length, string Name)> _mentions = [];
    private readonly Dictionary<string, string> _nodes = new(StringComparer.Ordinal);

    /// <summary>The place of the next line.</summary>
    public int Count => _lines.Count;

    /// <summary>Writes something into a line that is there.</summary>
    public void Insert(int line, int index, string text) => _lines[line] = _lines[line].Insert(index, text);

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

        var named = statement.Groups["named"].Captures;
        var nodes = statement.Groups["node"].Captures.Select(n => (n.Index, n.Length, Name: named.First(c => c.Index == n.Index).Value, n.Value)).ToList();
        nodes.ForEach(n => _nodes[n.Name] = n.Value);
        var bare = statement.Groups["id"].Captures.Select(i => (i.Index, i.Length, Name: i.Value, i.Value)).ToList();
        _bare.UnionWith(bare.Select(b => b.Name));
        _mentions.AddRange(nodes.Concat(bare).OrderBy(m => m.Index).Select(m => (_lines.Count, m.Index, m.Length, m.Name)));
        _lines.Add(line);
    }

    public string Text()
    {
        // From the back, so the places before stay right.
        var firsts = _mentions.DistinctBy(m => m.Name).ToHashSet();
        foreach (var mention in _mentions.Where(m => _nodes.ContainsKey(m.Name)).Reverse())
        {
            _lines[mention.Line] = _lines[mention.Line].Remove(mention.Index, mention.Length).Insert(mention.Index, firsts.Contains(mention) ? _nodes[mention.Name] : mention.Name);
        }

        return string.Concat(_lines.Take(1).Concat(_first).Concat(_lines.Skip(1)).Select(l => l + "\n"));
    }
}
