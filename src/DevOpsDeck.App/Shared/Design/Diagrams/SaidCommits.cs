using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>A git graph: each commit with its branch, name and tag, and which it comes from.</summary>
internal sealed class SaidCommits : DiagramSaid
{
    // The last commit of each branch, with the branch it was made on; none yet is 0.
    private readonly Dictionary<string, (int Commit, string Of)> _branches = new(StringComparer.Ordinal) { ["main"] = (0, "main") };
    private string _current = "main";
    private int _count;
    private bool _hasNumber;
    private bool _isNumbered;

    // A number that the text gives looks the same as one that the library counts.
    public override string? NotFollowed => _hasNumber && _isNumbered ? "counted" : null;

    public SaidCommits() => Facts.Add("gitgraph-branch", "main");

    public override bool Takes(Match statement)
    {
        if (statement.Groups["branch"] is { Success: true } branch)
        {
            Facts.Add("gitgraph-branch", DiagramText.Said(branch.Value));
            var isNew = _branches.TryAdd(branch.Value, _branches[_current]);
            _current = branch.Value;
            return isNew;
        }

        if (statement.Groups["to"] is { Success: true } to)
        {
            _current = to.Value;
            return _branches.ContainsKey(_current);
        }

        var merged = statement.Groups["merge"] is { Success: true } merge ? merge.Value : null;
        var (id, tag, type) = (statement.Groups["id"], statement.Groups["tag"], statement.Groups["type"]);
        if (id.Captures.Count > 1 || tag.Captures.Count > 1 || type.Captures.Count > 1 || (merged is not null && !_branches.ContainsKey(merged)))
        {
            return false;
        }

        var before = _branches[_current];
        _count++;
        Places.Add("on", $"{_count}", DiagramText.Said(_current));
        if (before.Commit > 0)
        {
            Facts.Add("gitgraph-link", $"{before.Commit}", $"{_count}", before.Of == _current ? "lane" : "fork");
        }

        if (merged is not null)
        {
            Facts.Add("gitgraph-link", $"{_branches[merged].Commit}", $"{_count}", "merge");
        }

        _branches[_current] = (_count, _current);

        _hasNumber |= int.TryParse(id.Value, out _);
        _isNumbered |= !id.Success && merged is null;

        // Mermaid makes up a name for a commit without one, the library counts them. A merge has none.
        IEnumerable<string?> words = [Words(statement, "id") ?? (merged is null ? $"{_count - 1}" : null), Words(statement, "tag")];
        Facts.Add("commit", [$"{_count}", _current, type.Success ? type.Value.ToLowerInvariant() : "normal", merged is null ? null : "true", .. words.Where(w => w is not null)]);
        return true;
    }
}
