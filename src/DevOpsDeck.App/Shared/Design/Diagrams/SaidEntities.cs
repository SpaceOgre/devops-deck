using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>An entity diagram: each entity with its columns in their order, and the relations with both their ends.</summary>
internal sealed class SaidEntities : DiagramSaid
{
    private readonly Dictionary<string, (string? Words, List<string> Columns)> _entities = new(StringComparer.Ordinal);
    private string _open = string.Empty;

    public override bool Takes(Match statement)
    {
        if (statement.Groups["column"].Success)
        {
            _entities[_open].Columns.AddRange(statement.Groups["column"].Captures.Select(c => DiagramText.Said(c.Value)));
            return true;
        }

        foreach (Capture id in statement.Groups["id"].Captures)
        {
            _entities.TryAdd(id.Value, (null, []));
        }

        if (statement.Groups["link"] is { Success: true } link)
        {
            var ids = statement.Groups["id"].Captures;
            Facts.Add("er-relationship", ids[0].Value, ids[1].Value, Many(link.Value[..2]), Many(link.Value[^2..]), link.Value.Contains("..", StringComparison.Ordinal) ? "dashed" : string.Empty, string.Empty, string.Empty);
            if (Words(statement, "t") is { Length: > 0 } words)
            {
                Facts.Add("edge-label", null, null, words);
            }
        }
        else if (statement.Groups["named"] is { Success: true } named)
        {
            // Of two labels the first counts.
            var known = _entities.GetValueOrDefault(named.Value, (null, []));
            _entities[named.Value] = (known.Item1 ?? Words(statement, "t"), known.Item2);
            _open = named.Value;
        }
        else if (statement.Groups["body"].Success)
        {
            _open = statement.Groups["id"].Value;
        }

        return true;
    }

    // The library loses "A||--o{B" without spaces, and an entity that stands alone.
    public override void Keep(KeptStatements kept, string line, Match statement, bool isOutermost)
    {
        if (statement.Groups["bare"].Success)
        {
            kept.Add(line + " {");
            kept.Add("}");
            return;
        }

        kept.Add(statement.Groups["comment"] is { Success: true } comment ? line[..comment.Index]
            : statement.Groups["link"] is { Success: true } link ? line.Remove(link.Index, link.Length).Insert(link.Index, $" {link.Value} ") : line);
    }

    public override void End()
    {
        base.End();
        foreach (var (id, (words, columns)) in _entities)
        {
            Facts.Add("entity", [id, words ?? id, .. columns]);
        }
    }

    private static string Many(string end) => end switch { "||" => "one", "|o" or "o|" => "zeroone", "}|" or "|{" => "many", _ => "zeromany" };
}

/// <summary>A requirement diagram: each with its kind and fields, of which the last of a name counts. Capitals are the drawing's.</summary>
internal sealed class SaidRequirements : DiagramSaid
{
    private readonly HashSet<string> _named = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _fields = new(StringComparer.Ordinal);
    private string _open = string.Empty;

    public override bool Takes(Match statement)
    {
        if (statement.Groups["field"] is { Success: true } field)
        {
            var name = field.Value.ToUpperInvariant();
            _fields[name == "VERIFYMETHOD" ? "VERIFICATION" : name] = Words(statement, "t")!.ToUpperInvariant();
        }
        else if (statement.Groups["kind"] is { Success: true } kind)
        {
            _open = Name(statement.Groups["named"].Value);
            Facts.Add("req-node", _open, $"\u00AB{kind.Value.ToUpperInvariant()}\u00BB", DiagramText.Said(_open).ToUpperInvariant());
            return _named.Add(_open);
        }
        else if (statement.Groups["close"].Success)
        {
            foreach (var (name, words) in _fields)
            {
                Facts.Add("field", _open, name, words);
            }

            _fields.Clear();
        }
        else if (statement.Groups["link"] is { Success: true } link)
        {
            var (first, second) = (Name(statement.Groups["id"].Captures[0].Value), Name(statement.Groups["id"].Captures[1].Value));
            var how = statement.Groups["how"].Value.ToLowerInvariant();
            Facts.Add("req-relation", [how, .. link.Value == "-" ? [first, second] : new[] { second, first }]);
            Facts.Add("edge-label", null, null, how);
        }

        return true;
    }

    private static string Name(string written) => written.Trim().Trim('"');
}
