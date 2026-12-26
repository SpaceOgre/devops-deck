using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// A git graph: each commit with its branch, name and tags, and which it comes from. What Mermaid refuses is refused here too
/// (<c>gitGraphAst.ts</c> of 11.4.0), and so is what it draws as something that no history is.
/// </summary>
internal sealed partial class SaidCommits : DiagramSaid
{
    private readonly GitSettings _settings = new();

    // The branches in the order they are made in, with the last commit of each; none yet is null.
    private readonly List<(string Name, double Order)> _branches = [];
    private readonly Dictionary<string, int?> _heads = new(StringComparer.Ordinal);
    private readonly List<Commit> _commits = [];
    private readonly Dictionary<string, int> _named = new(StringComparer.Ordinal);
    private GitWay _way;
    private int _current;
    private bool _losesMessage;

    public override IEnumerable<string> NotFollowed => [.. _settings.NotFollowed, .. _losesMessage ? ["unsaid"] : Array.Empty<string>()];

    public override void TakeHeader(Match line)
    {
        if (line.Groups["unread"].Success)
        {
            throw new DiagramNotDrawnException("Its first line has something the app does not draw.");
        }

        _way = line.Groups["way"].Value switch
        {
            "TB" => GitWay.Down,
            "BT" => GitWay.Up,
            _ => GitWay.Right,
        };
    }

    // They say what the first branch is, so they count only before the first statement.
    public override bool TakesSettings(string line) => _branches.Count == 0 && _settings.Take(line) && IsPlain(_settings.MainName);

    public override bool Takes(Match statement)
    {
        if (_branches.Count == 0)
        {
            Make(_settings.MainName, _settings.MainOrder);
        }

        if (!statement.Groups.Values.Skip(1).SelectMany(g => g.Captures).All(c => IsPlain(c.Value))
            || statement.Groups["id"].Captures.Count > 1 || statement.Groups["message"].Captures.Count > 1 || statement.Groups["type"].Captures.Count > 1 || statement.Groups["parent"].Captures.Count > 1)
        {
            return false;
        }

        return statement.Groups["commit"].Success ? TakesCommit(statement)
            : statement.Groups["branch"] is { Success: true } branch ? TakesBranch(branch.Value, statement.Groups["order"])
            : statement.Groups["to"] is { Success: true } to ? TakesCheckout(to.Value)
            : statement.Groups["merge"] is { Success: true } merge ? TakesMerge(merge.Value, statement)
            : statement.Groups["pick"].Success && TakesPick(statement);
    }

    public override void End()
    {
        base.End();
        if (_branches.Count == 0)
        {
            Make(_settings.MainName, _settings.MainOrder);
        }

        var graph = Read();
        var isUnderWay = graph.Way switch { GitWay.Right => "right", GitWay.Down => "down", GitWay.Up => "up" };
        foreach (var lane in graph.ShowsLanes ? graph.Lanes : [])
        {
            Facts.Add("gitgraph-branch", DiagramText.Drawn(lane));
        }

        foreach (var (i, commit) in graph.Commits.Index())
        {
            IEnumerable<string?> words = [commit.Name, .. commit.Tags];
            Facts.Add("commit", [$"{i}", graph.Lanes[commit.Lane], GitDrawing.NameOf(commit.Mark), .. words.OfType<string>().Select(DiagramText.Drawn)]);
            foreach (var link in commit.Links)
            {
                Facts.Add("gitgraph-link", $"{link.From}", $"{i}", GitDrawing.NameOf(link.Tie));
            }

            if (graph.ShowsLanes)
            {
                Places.Add("on", $"{i}", DiagramText.Drawn(graph.Lanes[commit.Lane]), isUnderWay);
            }
        }
    }

    public override XElement Draw(DiagramColours colours, CancellationToken cancellationToken) => GitLayout.Draw(Read(), colours, cancellationToken);

    /// <summary>What was read. The branches stand by their order, those of the same one as they are made.</summary>
    public GitGraph Read()
    {
        var order = Enumerable.Range(0, _branches.Count).OrderBy(b => _branches[b].Order).ToList();
        return new(_way, [.. order.Select(b => _branches[b].Name)], [.. _commits.Select(c => new GitCommit(order.IndexOf(c.Branch), c.Mark, _settings.ShowsNames ? c.Name : null, c.Tags, c.Links))], _settings.ShowsLanes);
    }

    // Mermaid cleans HTML out of a name, and a backslash starts a character's name there.
    private static bool IsPlain(string word) => !word.Contains('\\', StringComparison.Ordinal) && !Html().IsMatch(word);

    private static IReadOnlyList<string> Tags(Match statement) => [.. statement.Groups["tag"].Captures.Select(t => t.Value).Where(IsWritten)];

    private static string? Written(Group words) => words.Success && IsWritten(words.Value) ? words.Value : null;

    private static bool IsWritten(string words) => DiagramText.Drawn(words).Length > 0;

    private static GitMark? MarkOf(Match statement) => statement.Groups["type"].Value switch
    {
        "NORMAL" => GitMark.Normal,
        "REVERSE" => GitMark.Reverse,
        "HIGHLIGHT" => GitMark.Highlight,
        _ => null,
    };

    private void Make(string name, double order)
    {
        _heads[name] = _branches.Count == 0 ? null : _heads[_branches[_current].Name];
        _branches.Add((name, order));
        _current = _branches.Count - 1;
    }

    private bool TakesBranch(string name, Group order)
    {
        if (_heads.ContainsKey(name))
        {
            return Refuse("a branch that is there already");
        }

        Make(name, order.Success ? DiagramPaint.Number(order.Value) : 0);
        return DiagramText.Drawn(name).Length > 0;
    }

    private bool TakesCheckout(string name)
    {
        _current = _branches.FindIndex(b => b.Name == name);
        return _current >= 0 || Refuse("a branch that is not there");
    }

    private bool TakesCommit(Match statement)
    {
        var (id, message) = (Written(statement.Groups["id"]), Written(statement.Groups["message"]));
        _losesMessage |= id is not null && message is not null && _settings.ShowsNames;
        return Adds(MarkOf(statement) ?? GitMark.Normal, id, id ?? message, Tags(statement), null);
    }

    private bool TakesMerge(string name, Match statement)
    {
        if (!_heads.TryGetValue(name, out var other))
        {
            return Refuse("a branch that is not there");
        }

        if (Head is not { } head || other is not { } from)
        {
            return Refuse("a merge of or into a branch without commits");
        }

        if (_branches[_current].Name == name || _branches[_commits[head].Branch].Name == name)
        {
            return Refuse("a merge of a branch into itself");
        }

        // Mermaid draws the second one, as a line that nobody can see.
        if (from == head || _commits[from].Branch == _current)
        {
            return Refuse("a merge that brings nothing new");
        }

        var id = Written(statement.Groups["id"]);
        return Adds(MarkOf(statement) ?? GitMark.Merge, id, id, Tags(statement), new(from, GitTie.Merge), isMerge: true);
    }

    private bool TakesPick(Match statement)
    {
        if (Written(statement.Groups["id"]) is not { } id || !_named.TryGetValue(id, out var from))
        {
            return Refuse("a cherry-pick of a commit that is not there");
        }

        var (source, parent) = (_commits[from], Written(statement.Groups["parent"]));
        if (parent is not null && !source.Links.Any(l => _commits[l.From].Id == parent))
        {
            return Refuse("a parent that is not one of the commit's");
        }

        if (source.IsMerge && parent is null)
        {
            return Refuse("a cherry-pick of a merge without its parent");
        }

        if (source.Branch == _current)
        {
            return Refuse("a cherry-pick of a commit of the same branch");
        }

        if (Head is null)
        {
            return Refuse("a cherry-pick into a branch without commits");
        }

        // An empty tag is how a text asks for none.
        IReadOnlyList<string> tags = statement.Groups["tag"].Success ? Tags(statement) : [source.IsMerge ? $"cherry-pick:{id}|parent:{parent}" : $"cherry-pick:{id}"];
        return Adds(GitMark.CherryPick, null, null, tags, new(from, GitTie.CherryPick));
    }

    private int? Head => _heads[_branches[_current].Name];

    private bool Adds(GitMark mark, string? id, string? name, IReadOnlyList<string> tags, GitLink? other, bool isMerge = false)
    {
        // Mermaid lets the later commit take the place of the first, which is then its own parent.
        if (id is not null && !_named.TryAdd(id, _commits.Count))
        {
            return Refuse("the name of another commit");
        }

        var links = new List<GitLink>();
        if (Head is { } head)
        {
            links.Add(new(head, _commits[head].Branch == _current ? GitTie.Lane : GitTie.Fork));
        }

        if (other is { } more)
        {
            links.Add(more);
        }

        _heads[_branches[_current].Name] = _commits.Count;
        _commits.Add(new(_current, id, name, mark, isMerge, tags, links));
        return true;
    }

    private sealed record Commit(int Branch, string? Id, string? Name, GitMark Mark, bool IsMerge, IReadOnlyList<string> Tags, IReadOnlyList<GitLink> Links);

    [GeneratedRegex(@"<[A-Za-z/!]", RegexOptions.CultureInvariant)]
    private static partial Regex Html();
}
