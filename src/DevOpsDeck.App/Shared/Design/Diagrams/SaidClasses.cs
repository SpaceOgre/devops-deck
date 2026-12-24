using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>A class diagram: the classes with their rows, and what is between them.</summary>
internal sealed partial class SaidClasses : DiagramSaid
{
    // The words of each class, and its type's: "Box" and "<T>".
    private readonly Dictionary<string, (string? Words, string Type)> _classes = new(StringComparer.Ordinal);
    private string _open = string.Empty;

    public override bool Takes(Match statement)
    {
        var ids = statement.Groups["id"].Captures.Concat(statement.Groups["named"].Captures).Select(c => Class(c.Value)).ToList();
        if (statement.Groups["remark"] is { Success: true } remark)
        {
            TakeNote(remark.Value);
        }
        else if (statement.Groups["space"] is { Success: true } space)
        {
            Facts.Add("subgraph");
            Facts.AddWords(space.Value);
        }
        else if (statement.Groups["kind"] is { Success: true } kind)
        {
            Facts.Add("row", _open, DiagramFacts.Row([$"\u00AB{DiagramText.Said(kind.Value)}\u00BB"]));
        }
        else if (statement.Groups["row"] is { Success: true } row)
        {
            return Row(ids.Count > 0 ? ids[0] : _open, row.Value);
        }
        else if (statement.Groups["link"] is { Success: true } link)
        {
            Relation(statement, ids[0], ids[1], link.Value);
        }
        else if (statement.Groups["named"].Success)
        {
            _classes[ids[0]] = (statement.Groups["t"].Value, _classes[ids[0]].Type);
        }

        _open = statement.Groups["body"].Success ? ids[0] : _open;
        return true;
    }

    // The library loses "Box-->Lid" without spaces.
    public override void Keep(KeptStatements kept, string line, Match statement, bool isOutermost) => kept.Add(
        statement.Groups["row"] is { Success: true } row ? line.Remove(row.Index, row.Length).Insert(row.Index, DiagramText.Generic(row.Value)!)
        : statement.Groups["link"] is { Success: true } link ? line.Remove(link.Index, link.Length).Insert(link.Index, $" {link.Value} ") : line);

    public override void End()
    {
        base.End();
        foreach (var (id, (words, type)) in _classes)
        {
            Facts.Add("row", id, DiagramFacts.Row([Plain(words ?? id) + type]));
        }
    }

    private string Class(string written)
    {
        var start = written.IndexOf('~', StringComparison.Ordinal);
        var id = start < 0 ? written : written[..start];
        var known = _classes.GetValueOrDefault(id, (null, string.Empty));
        _classes[id] = start < 0 ? known : (known.Item1, $"<{written[(start + 1)..^1]}>");
        return id;
    }

    private bool Row(string owner, string row)
    {
        if (DiagramText.Generic(row) is not { } written)
        {
            return false;
        }

        // Abstract is a "*" after it or after its brackets, and slanted in the drawing.
        written = Plain(Abstract().Replace(written, "$1"));
        var isSeen = written[0] is '+' or '-' or '#' or '~';
        Facts.Add("row", owner, DiagramFacts.Row(isSeen ? [written[..1], written[1..]] : [written]));
        return true;
    }

    private void Relation(Match statement, string from, string to, string link)
    {
        var isDashed = link.Contains("..", StringComparison.Ordinal);
        var ends = link.Split(isDashed ? ".." : "--");
        Facts.Add("class-relationship", from, to, isDashed ? "dashed" : string.Empty, Head(ends[0], "-s"), Head(ends[1], string.Empty));
        var words = statement.Groups["many"].Captures.Concat(statement.Groups["t"].Captures).Select(c => DiagramText.Said(c.Value)).Order(StringComparer.Ordinal).ToList();
        if (words.Count > 0)
        {
            Facts.Add("edge-label", [from, to, .. words]);
        }

        string Head(string end, string side) => end switch
        {
            "" => string.Empty,
            "*" => "diamond" + side,
            "o" => "diamondhollow" + side,
            "<" or ">" => (isDashed ? "open" : "arrow") + side,
            _ => "triangle" + side,
        };
    }

    // With its spaces, as a row's pieces are told apart by them.
    private static string Plain(string words)
    {
        _ = DiagramText.Said(words);
        return DiagramText.Shown(words);
    }

    [GeneratedRegex(@"(\)|^[^()]*[^()\s])\*(?=\s|$)", RegexOptions.CultureInvariant)]
    private static partial Regex Abstract();
}
