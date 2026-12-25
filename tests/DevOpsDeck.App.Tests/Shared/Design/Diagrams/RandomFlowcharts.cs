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

    // How a link is written without words, how it starts and ends with words in its middle, and what it is: "<..>" is dotted
    // with a head at both ends.
    private static readonly (string Plain, string Start, string End, string Look)[] _links =
    [
        ("-->", "--", "-->", "-->"), ("-->", "--", "-->", "-->"), ("-->", "--", "-->", "-->"), ("--->", "--", "--->", "-->"), ("---->", "--", "---->", "-->"), ("---", "--", "---", "--"), ("----", "--", "----", "--"),
        ("<-->", "<--", "-->", "<-->"), ("-.->", "-.", ".->", "..>"), ("-.->", "-.", "-.->", "..>"), ("-..->", "-.", "..->", "..>"), ("-.-", "-.", ".-", ".."), ("<-.->", "<-.", ".->", "<..>"),
        ("==>", "==", "==>", "==>"), ("===>", "==", "===>", "==>"), ("===", "==", "===", "=="), ("<==>", "<==", "==>", "<==>"),
    ];
    private static readonly string[] _words = ["order", "a", "stock", "for", "betalning", "the next day", "Grüße", "確認する", "✅", "supercalifragilisticexpialidocious", "is", "R&amp;D", "#35;1", "to see; or not"];
    private static readonly string[] _plainWords = [.. _words.Where(w => !w.Contains("; ", StringComparison.Ordinal)), "a - b", "v1.2", "a = b"];

    private readonly Random _random;
    private readonly StringBuilder _text = new();
    private readonly List<string> _parts = [];
    private readonly List<string> _groups = [];
    private readonly Dictionary<string, List<string>> _around = [];
    private readonly List<string> _said = [];

    private RandomFlowcharts(int seed) => _random = new(seed);

    /// <summary>
    /// The text of a flowchart, the groups around each part and group, the innermost first, and its links as
    /// <see cref="FlowMeasure.Says"/> gives them, noted here as they are written and never read from the text.
    /// </summary>
    public static (string Text, IReadOnlyDictionary<string, List<string>> Around, IReadOnlyList<string> Links) Make(int seed)
    {
        var made = new RandomFlowcharts(seed);
        made.Write(seed);
        return (made._text.ToString(), made._around, made._said);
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

            (start, end) = Is(_groups.Contains(end) ? 50 : 3) ? (end, start) : (start, end);
            Link(Is(8) ? [start, Another()] : [start], Is(10) ? [end, Another()] : [end]);
            if (Is(4))
            {
                Link([start], [end]);
            }

            // Not one that a group on the other side holds.
            string Another() => _parts[_random.Next(_parts.Count)] is var part && _around[part].Exists(g => g == start || g == end) ? $"n{i}" : part;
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

    private void Link(string[] from, string[] to)
    {
        var (plain, start, end, look) = _links[_random.Next(_links.Length)];
        var isHidden = Is(6);
        var way = isHidden ? 0 : _random.Next(100);
        var words = way < 60 ? string.Empty : way < 85 ? Some(6) : string.Join(' ', Enumerable.Range(0, _random.Next(1, 5)).Select(_ => _plainWords[_random.Next(_plainWords.Length)]));
        var space = Is(10) ? "\t" : " ";
        var link = isHidden ? "~~~" : way switch
        {
            < 60 => plain,
            < 75 => $"{plain}|\"{words}\"|",
            < 85 => $"{start}{space}\"{words}\"{space}{end}",
            < 92 => $"{plain}{space}|{space}{words}{space}|",
            _ => $"{start}{space}{words}{space}{end}",
        };
        Line($"{string.Join(" & ", from)}{space}{link}{space}{string.Join(" & ", to)}");
        if (!isHidden)
        {
            var shown = words.Replace("<br/>", " ", StringComparison.Ordinal).Replace("R&amp;D", "R&D", StringComparison.Ordinal).Replace("#35;1", "#1", StringComparison.Ordinal);
            _said.AddRange(from.SelectMany(f => to.Select(t => FlowMeasure.Say(f, look, t, shown))));
        }
    }
}
