using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>A sequence diagram: who takes part, the messages in their order with their numbers, and the blocks around them.</summary>
internal sealed class SaidMessages : DiagramSaid
{
    private readonly Dictionary<string, (string Type, string Words)> _actors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _active = new(StringComparer.Ordinal);
    private readonly Stack<Block> _blocks = [];
    private (int Next, int Step)? _number;
    private int _messages;
    private Sent? _last;

    // What comes after what, from the top.
    private readonly List<string> _order = [];

    /// <summary>The message before: its line and where in it a sign goes, null once it has one.</summary>
    private sealed record Sent(string From, string To, int Line, int? Sign);

    private sealed record Block(string Type)
    {
        public string Words { get; set; } = Type;

        public int Parts { get; set; }
    }

    public override bool Takes(Match statement)
    {
        if (statement.Groups["numbers"].Success)
        {
            // A number shows from the first message on, or not at all.
            var numbers = statement.Groups["number"].Captures.Select(c => int.Parse(c.Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
            _number = (numbers.ElementAtOrDefault(0) is var first && numbers.Count > 0 ? first : 1, numbers.Count > 1 ? numbers[1] : 1);
            return _messages == 0;
        }

        if (statement.Groups["who"] is { Success: true } who)
        {
            var name = (statement.Groups["named"] is { Success: true } named ? named : statement.Groups["id"]).Value;
            _actors[name] = (who.Value, Words(statement, "t") ?? DiagramText.Said(name));
            return true;
        }

        if (statement.Groups["on"] is { Success: true } on)
        {
            var turn = statement.Groups["turn"].Value;

            // The library knows only the sign of a message: "+" for whom it reaches, "-" for who sends it.
            return (turn == "destroy" || (_last?.Sign is not null && on.Value == (turn == "activate" ? _last.To : _last.From))) && Turn(turn, on.Value);
        }

        if (statement.Groups["open"] is { Success: true } open)
        {
            _blocks.Push(new(open.Value) { Words = open.Value + Words(statement, "t") });
            _order.Add($"{open.Value} {Words(statement, "t")}");
            return true;
        }

        if (statement.Groups["part"] is { Success: true } part)
        {
            if (!_blocks.TryPeek(out var block) || block.Type != (part.Value switch { "else" => "alt", "and" => "par", _ => "critical" }))
            {
                return false;
            }

            block.Words += Words(statement, "t");
            block.Parts++;
            _order.Add($"part {Words(statement, "t")}");
            return true;
        }

        if (statement.Groups["close"].Success)
        {
            if (_blocks.TryPop(out var ended))
            {
                _order.Add("end");
                Facts.Add("block", ended.Type, ended.Words, $"{ended.Parts}");
            }

            return true;
        }

        var ids = statement.Groups["id"].Captures.Select(c => c.Value).ToList();
        ids.ForEach(i => _actors.TryAdd(i, ("participant", DiagramText.Said(i))));
        if (statement.Groups["side"] is { Success: true } side)
        {
            Facts.Add("sequence-note", side.Value, string.Join(',', ids), Words(statement, "t"));
            _order.Add($"note {Words(statement, "t")}");
            return true;
        }

        return Message(statement, ids[0], ids[1]);
    }

    public override void Keep(KeptStatements kept, string line, Match statement, bool isOutermost)
    {
        if (statement.Groups["on"].Success && statement.Groups["turn"].Value is var turn and not "destroy")
        {
            kept.Insert(_last!.Line, _last.Sign!.Value, turn == "activate" ? "+" : "-");
            _last = _last with { Sign = null };
            return;
        }

        if (statement.Groups["message"] is { Success: true } arrow)
        {
            var ids = statement.Groups["id"].Captures;
            _last = new(ids[0].Value, ids[1].Value, kept.Count, statement.Groups["turn"].Success ? null : arrow.Index + arrow.Length);
        }

        base.Keep(kept, line, statement, isOutermost);
    }

    public override void End()
    {
        base.End();

        Places.Add("order", DiagramPlaces.InOrder(_order));

        // One that does not end goes on to the last message.
        foreach (var actor in _active.SelectMany(a => Enumerable.Repeat(a.Key, a.Value)))
        {
            Facts.Add("activation", actor);
        }

        foreach (var (name, (type, words)) in _actors)
        {
            Facts.Add("actor", name, type, words);
        }
    }

    private bool Message(Match statement, string from, string to)
    {
        _order.Add($"message {Words(statement, "t")}");
        var arrow = statement.Groups["message"].Value;
        var isDashed = arrow.Contains("--", StringComparison.Ordinal);
        var head = arrow[^1] switch { 'x' => "cross", ')' => "open", _ => "filled" };
        IEnumerable<string?> number = _number is { } n ? [$"{n.Next}"] : [];
        _number = _number is { } last ? (last.Next + last.Step, last.Step) : null;
        Facts.Add("message",
            [$"{++_messages}", from, to, isDashed ? "dashed" : "solid", head, .. number, Words(statement, "t"),
            isDashed ? "dashed" : string.Empty, arrow.StartsWith('<') ? "arrow-s" : string.Empty, head switch { "cross" => string.Empty, "open" => "open", _ => "arrow" }]);
        return statement.Groups["turn"] is not { Success: true } turn || (turn.Value == "+" ? Turn("activate", to) : Turn("deactivate", from));
    }

    // One bar from the message it starts at to the one it ends at.
    private bool Turn(string turn, string actor)
    {
        if (turn == "destroy")
        {
            Facts.Add("destroy");
            return true;
        }

        var active = _active.GetValueOrDefault(actor);
        if (turn != "activate" && active == 0)
        {
            return false;
        }

        _active[actor] = active + (turn == "activate" ? 1 : -1);
        if (turn != "activate")
        {
            Facts.Add("activation", actor);
        }

        return true;
    }
}
