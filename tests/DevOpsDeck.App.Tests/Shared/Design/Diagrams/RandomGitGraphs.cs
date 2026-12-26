using System.Text;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// Writes git graphs that Mermaid takes, with all of what the app draws in them: the same seed gives the same text. Up to 8
/// branches and 60 commits, with merges, cherry-picks and tags. Beside the text it keeps its own list of what it wrote, in the
/// form of <see cref="GitMeasure.Says"/>.
/// </summary>
internal sealed class RandomGitGraphs
{
    private static readonly string[] _words = ["Fix", "order", "a", "stock", "betalning", "the next day", "Grüße", "確認する", "✅", "supercalifragilisticexpialidocious", "to see; or not", "100 %", "x-1"];
    private static readonly string[] _names = ["develop", "release/1.0", "release/2.0", "hotfix-1", "a", "feature/a-rather-long-name-of-a-branch", "\"with a space\"", "'søk'", "v2.x", "commits", "Main"];

    private readonly Random _random;
    private readonly StringBuilder _text = new();
    private readonly List<(string Branch, string Id, bool IsMerge, List<int> From)> _commits = [];
    private readonly List<(string Name, int Order, int? Head)> _branches = [("main", 0, null)];
    private readonly List<string> _says = [];
    private int _current;

    private RandomGitGraphs(int seed) => _random = new Random(seed);

    public static (string Text, string Way, List<string> Lanes, List<string> Says) Make(int seed)
    {
        var made = new RandomGitGraphs(seed);
        var way = made.Pick(["LR", "LR", "TB", "BT"]);
        made.Line(way == "LR" && made.Often(2) ? "gitGraph\n" : $"gitGraph {way}:\n");
        made.Write(made._random.Next(1, 61), made._random.Next(1, 9));
        return (made._text.ToString(), way, [.. made._branches.OrderBy(b => b.Order).Select(b => GitMeasure.Close(b.Name.Trim('"', '\'')))], made._says);
    }

    private void Write(int commits, int branches)
    {
        while (_commits.Count < commits)
        {
            switch (_random.Next(10))
            {
                case 0 when _branches.Count < branches:
                    var (name, order) = (Pick([.. _names.Where(n => !_branches.Exists(b => b.Name == n))]), Often(3) ? _random.Next(0, 6) : 0);
                    Line($"branch {name}{(order > 0 ? $" order: {order}" : string.Empty)}\n");
                    _branches.Add((name, order, _branches[_current].Head));
                    _current = _branches.Count - 1;
                    break;
                case 1 or 2:
                    _current = _random.Next(_branches.Count);
                    Line($"{Pick(["checkout", "switch"])} {_branches[_current].Name}\n");
                    break;
                case 3 or 4:
                    Merge();
                    break;
                case 5:
                    CherryPick();
                    break;
                default:
                    var (id, tags, type) = (Id(), Tags(), Type());
                    var message = Often(5) ? Pick(_words) : string.Empty;
                    Line("commit" + Told(id, tags, type, message) + "\n");
                    Add(type.Length == 0 ? "normal" : type.ToLowerInvariant(), id, id.Length > 0 ? id : message, tags, null, isMerge: false);
                    break;
            }
        }
    }

    private void Line(string line) => _text.Append(line);

    private void Merge()
    {
        var here = _branches[_current];
        var others = _branches.Where(b => b.Head is { } head && here.Head is { } own && head != own && b.Name != here.Name && _commits[own].Branch != b.Name && _commits[head].Branch != here.Name).ToList();
        if (others.Count > 0)
        {
            var (other, id, tags, type) = (others[_random.Next(others.Count)], Id(), Tags(), Type());
            Line($"merge {other.Name}{Told(id, tags, type, string.Empty)}\n");
            Add(type.Length == 0 ? "merge" : type.ToLowerInvariant(), id, id, tags, (other.Head!.Value, "merge"), isMerge: true);
        }
    }

    private void CherryPick()
    {
        var here = _branches[_current];
        var others = _commits.Index().Where(c => here.Head is not null && c.Item.Id.Length > 0 && c.Item.Branch != here.Name && (!c.Item.IsMerge || c.Item.From.Exists(f => _commits[f].Id.Length > 0))).ToList();
        if (others.Count > 0)
        {
            var (from, other) = others[_random.Next(others.Count)];
            var parent = other.IsMerge ? _commits[other.From.First(f => _commits[f].Id.Length > 0)].Id : string.Empty;
            var tags = Tags();
            Line($"cherry-pick id: \"{other.Id}\"{(other.IsMerge ? $" parent: \"{parent}\"" : string.Empty)}{string.Concat(tags.Select(t => $" tag: \"{t}\""))}\n");
            Add("cherry-pick", string.Empty, string.Empty, tags.Count > 0 ? tags : [other.IsMerge ? $"cherry-pick:{other.Id}|parent:{parent}" : $"cherry-pick:{other.Id}"], (from, "cherry-pick"), isMerge: false);
        }
    }

    private void Add(string look, string id, string name, List<string> tags, (int From, string Kind)? other, bool isMerge)
    {
        var (branch, order, head) = _branches[_current];
        List<string> lines = [.. head is { } own ? [$"{own}{(_commits[own].Branch == branch ? "lane" : "fork")}"] : Array.Empty<string>(), .. other is { } more ? [$"{more.From}{more.Kind}"] : Array.Empty<string>()];
        _says.Add(GitMeasure.Close($"{branch.Trim('"', '\'')}|{look}|{name}|{string.Join(',', tags)}|{string.Join(',', lines.Order(StringComparer.Ordinal))}"));
        _branches[_current] = (branch, order, _commits.Count);
        _commits.Add((branch, id, isMerge, [.. ((int?[])[head, other?.From]).OfType<int>()]));
    }

    // In any order, in either quotes, with spaces or not.
    private string Told(string id, List<string> tags, string type, string message)
    {
        List<string> told = [.. tags.Select(t => $"tag:{Quoted(t)}")];
        told.InsertRange(_random.Next(tags.Count + 1), [.. id.Length > 0 ? [$"id:{Quoted(id)}"] : Array.Empty<string>(), .. type.Length > 0 ? [$"type: {type}"] : Array.Empty<string>()]);
        if (message.Length > 0)
        {
            told.Insert(0, Often(2) ? $"msg:{Quoted(message)}" : Quoted(message).Trim());
        }

        return string.Concat(told.Select(t => " " + t));
    }

    private string Quoted(string words) => Pick([$" \"{words}\"", $"\"{words}\"", $" '{words}'"]);

    private string Id() => Often(3) ? string.Empty : $"{string.Join(' ', Enumerable.Range(0, _random.Next(1, 5)).Select(_ => Pick(_words)))} {_commits.Count}";

    private List<string> Tags() => [.. Enumerable.Range(0, Often(4) ? _random.Next(1, 4) : 0).Select(i => Often(3) ? $"{Pick(_words)} {i}" : $"v1.{_commits.Count}.{i}")];

    private string Type() => Often(4) ? Pick(["NORMAL", "REVERSE", "HIGHLIGHT"]) : string.Empty;

    private bool Often(int oneIn) => _random.Next(oneIn) == 0;

    private T Pick<T>(T[] all) => all[_random.Next(all.Length)];
}
