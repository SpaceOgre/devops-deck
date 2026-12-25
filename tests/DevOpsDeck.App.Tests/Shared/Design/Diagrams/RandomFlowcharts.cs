using System.Text;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// Writes flowcharts that Mermaid takes, with all of what the app draws in them: the same seed gives the same text. Up to 40
/// parts, in groups that may be in each other, with links in circles, back to where they start, side by side and to groups.
/// </summary>
internal sealed class RandomFlowcharts
{
    private static readonly string[] _ways = ["TD", "TB", "LR", "BT", "RL"];
    private static readonly string[] _shapes = ["[§]", "[§]", "[§]", "(§)", "([§])", "[[§]]", "[(§)]", "((§))", "(((§)))", "{§}", "{§}", "{{§}}", "[/§/]", "[\\§\\]", "[/§\\]", "[\\§/]", ">§]"];
    private static readonly string[] _links = ["-->", "-->", "-->", "-->", "---", "-.->", "-.-", "==>", "===", "<-->", "<-.->", "~~~", "--->", "---->"];
    private static readonly string[] _words = ["order", "a", "stock", "for", "betalning", "the next day", "Grüße", "確認する", "✅", "supercalifragilisticexpialidocious", "is", "R&amp;D", "#35;1", "to see; or not"];

    private readonly Random _random;
    private readonly StringBuilder _text = new();
    private readonly List<string> _parts = [];
    private readonly List<string> _groups = [];
    private readonly Dictionary<string, List<string>> _around = [];

    private RandomFlowcharts(int seed) => _random = new(seed);

    /// <summary>The text of a flowchart, and the groups around each part and group, the innermost first.</summary>
    public static (string Text, IReadOnlyDictionary<string, List<string>> Around) Make(int seed)
    {
        var made = new RandomFlowcharts(seed);
        made.Write(seed);
        return (made._text.ToString(), made._around);
    }

    private bool Is(int percent) => _random.Next(100) < percent;

    private string Some(int most) => string.Join(Is(15) ? "<br/>" : " ", Enumerable.Range(0, _random.Next(1, most + 1)).Select(_ => _words[_random.Next(_words.Length)]));

    private void Line(string line) => _text.Append(line).Append('\n');

    private void Write(int seed)
    {
        Line($"{(Is(50) ? "flowchart" : "graph")} {_ways[seed % _ways.Length]}");
        var left = _random.Next(4) switch { 0 => _random.Next(2, 6), 1 or 2 => _random.Next(5, 16), _ => _random.Next(15, 41) };
        var groups = _random.Next(4);
        while (left > 0)
        {
            if (groups > 0 && Is(40))
            {
                Group([]);
            }
            else
            {
                Part([]);
            }
        }

        // Mostly on to a later part, as people write them; some anywhere, and some to a group.
        var links = (int)(_parts.Count * (0.6 + (_random.NextDouble() * 0.9)));
        for (var i = 0; i < links; i++)
        {
            var from = _random.Next(_parts.Count);
            var to = Is(75) ? Math.Min(_parts.Count - 1, from + _random.Next(1, 6)) : _random.Next(_parts.Count);
            var (start, end) = (_parts[from], _parts[to]);
            if (_groups.Count > 0 && Is(8) && _groups[_random.Next(_groups.Count)] is var group && !_around[start].Contains(group))
            {
                end = group;
            }

            (start, end) = Is(3) ? (end, start) : (start, end);
            Line($"{start} {Link()} {end}{(Is(10) ? $" & {_parts[_random.Next(_parts.Count)]}" : string.Empty)}");
            if (Is(4))
            {
                Line($"{start} {Link()} {end}");
            }
        }

        void Part(List<string> around)
        {
            var name = $"p{_parts.Count}";
            _around[name] = [.. around];
            _parts.Add(name);
            left--;
            Line(Is(10) ? name : $"{name}{_shapes[_random.Next(_shapes.Length)].Replace("§", $"\"{Some(5)}\"", StringComparison.Ordinal)}");
        }

        void Group(List<string> around)
        {
            var name = $"g{_groups.Count}";
            _around[name] = [.. around];
            _groups.Add(name);
            groups--;
            Line($"subgraph {name} [\"{Some(5).Replace("<br/>", " ", StringComparison.Ordinal)}\"]");
            for (var i = _random.Next(1, 8); i > 0 && left > 0; i--)
            {
                if (groups > 0 && Is(25))
                {
                    Group([name, .. around]);
                }
                else
                {
                    Part([name, .. around]);
                }
            }

            Line("end");
        }
    }

    private string Link()
    {
        var link = _links[_random.Next(_links.Length)];
        return link != "~~~" && Is(35) ? $"{link}|\"{Some(6)}\"|" : link;
    }
}
