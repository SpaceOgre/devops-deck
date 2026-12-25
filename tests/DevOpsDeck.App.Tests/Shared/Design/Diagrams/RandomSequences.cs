using System.Text;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// Writes sequence diagrams that Mermaid takes, with all of what the app draws in them: the same seed gives the same text. It
/// keeps what it wrote in the order it must be drawn in.
/// </summary>
internal sealed class RandomSequences
{
    private static readonly string[] _arrows = ["->", "-->", "->>", "-->>", "<<->>", "<<-->>", "-x", "--x", "-)", "--)"];
    private static readonly string[] _words = ["order", "a", "stock", "https://shop.example.test/api/orders?id=1&page=2", "för", "betalning", "wait", "Grüße", "確認する", "✅", "supercalifragilisticexpialidocious", "is", "R&amp;D", "#35;1", "x > y"];

    private readonly Random _random;
    private readonly StringBuilder _text = new("sequenceDiagram\n");
    private readonly List<string> _there = [];
    private readonly Dictionary<string, int> _active = [];
    private int _named;
    private int _left;

    private RandomSequences(int seed) => _random = new(seed);

    /// <summary>What follows what: "message 3", "note 1", "open", "part", "end".</summary>
    private List<string> Order { get; } = [];

    /// <summary>The text of a diagram, and the order of what is in it.</summary>
    public static (string Text, IReadOnlyList<string> Order) Make(int seed)
    {
        var made = new RandomSequences(seed);
        made.Write();
        return (made._text.ToString(), made.Order);
    }

    private bool Is(int percent) => _random.Next(100) < percent;

    private string Some(int most) => string.Join(Is(15) ? "<br/>" : " ", Enumerable.Range(0, _random.Next(1, most + 1)).Select(_ => _words[_random.Next(_words.Length)]));

    private string Who() => _there[_random.Next(_there.Count)];

    private void Line(string line) => _text.Append(line).Append('\n');

    private string Join(string how)
    {
        var name = $"P{++_named}";
        Line($"{how}{(Is(30) ? "actor" : "participant")} {name}{(Is(60) ? " as " + Some(4) : string.Empty)}");
        return name;
    }

    private void Write()
    {
        if (Is(40))
        {
            Line($"autonumber{(Is(40) ? $" {_random.Next(1, 200000)} {_random.Next(1, 50)}" : string.Empty)}");
        }

        for (var i = _random.Next(1, 7); i > 0; i--)
        {
            if (Is(20))
            {
                Line($"box {(Is(50) ? "rgb(200, 220, 255) " : string.Empty)}{Some(5)}");
                for (var n = _random.Next(1, 3); n > 0; n--)
                {
                    _there.Add(Join(string.Empty));
                }

                Line("end");
            }
            else
            {
                _there.Add(Join(string.Empty));
            }
        }

        _left = _random.Next(4, 30);
        while (_left > 0)
        {
            Steps(0);
        }
    }

    private void Steps(int depth)
    {
        for (var i = _random.Next(0, 6); i > 0 && _left-- > 0; i--)
        {
            switch (_random.Next(12))
            {
                case 0 or 1 when depth < 4:
                    Block(depth);
                    break;
                case 2 or 3:
                    var (first, last) = (Who(), Who());
                    var side = _random.Next(4);
                    Line($"Note {(side == 0 ? "left of " + first : side == 1 ? "right of " + first : side == 2 || first == last ? "over " + first : $"over {first},{last}")}: {Some(12)}");
                    Order.Add("note");
                    break;
                case 4:
                    var who = Who();
                    var isActive = _active.GetValueOrDefault(who) > 0 && Is(60);
                    _active[who] = _active.GetValueOrDefault(who) + (isActive ? -1 : 1);
                    Line($"{(isActive ? "deactivate" : "activate")} {who}");
                    break;
                case 5 when _there.Count < 9:
                    var maker = Who();
                    var made = Join("create ");
                    _there.Add(made);
                    Message(maker, made, string.Empty);
                    break;
                case 6 when _there.Count > 2 && depth == 0:
                    var gone = Who();
                    Line($"destroy {gone}");
                    _active.Remove(gone);
                    var other = _there.First(t => t != gone);
                    Message(Is(50) ? gone : other, Is(50) ? gone : other, string.Empty, gone);
                    _there.Remove(gone);
                    break;
                default:
                    var (from, to) = (Who(), Who());
                    var sign = Is(20) ? "+" : _active.GetValueOrDefault(from) > 0 && Is(50) ? "-" : string.Empty;
                    if (sign.Length > 0)
                    {
                        var turned = sign == "+" ? to : from;
                        _active[turned] = _active.GetValueOrDefault(turned) + (sign == "+" ? 1 : -1);
                    }

                    Message(from, to, sign);
                    break;
            }
        }
    }

    private void Message(string from, string to, string sign, string? gone = null)
    {
        // One who goes takes part in the message it goes with.
        if (gone is not null && from != gone && to != gone)
        {
            to = gone;
        }

        Line($"{from}{_arrows[_random.Next(_arrows.Length)]}{sign}{to}: {(Is(5) ? string.Empty : Some(9))}");
        Order.Add("message");
    }

    private void Block(int depth)
    {
        var (type, part) = _random.Next(7) switch { 0 => ("loop", null), 1 => ("alt", "else"), 2 => ("opt", null), 3 => ("par", "and"), 4 => ("critical", "option"), 5 => ("break", null), _ => ("rect", (string?)null) };
        Line(type == "rect" ? "rect rgb(240, 240, 255)" : $"{type} {(Is(80) ? Some(8) : string.Empty)}".Trim());
        Order.Add("open");
        Steps(depth + 1);
        for (var i = part is null ? 0 : _random.Next(3); i > 0; i--)
        {
            Line($"{part} {(Is(70) ? Some(8) : string.Empty)}".Trim());
            Order.Add("part");
            Steps(depth + 1);
        }

        Line("end");
        Order.Add("end");
    }
}
