using System.Drawing;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// A sequence diagram: who takes part, the messages in their order with their numbers, and the blocks around them. The app
/// places it itself (<see cref="SequenceLayout"/>).
/// </summary>
internal sealed partial class SaidMessages : DiagramSaid
{
    private const int MaxActors = 60;
    private const int MaxSteps = 600;
    private const int MaxDepth = 16;

    private readonly List<Actor> _actors = [];
    private readonly Dictionary<string, int> _places = new(StringComparer.Ordinal);
    private readonly List<SequenceBox> _boxes = [];
    private readonly List<SequenceStep> _steps = [];
    private readonly Stack<Block> _blocks = [];

    // What comes after what, from the top.
    private readonly List<string> _order = [];
    private (string Words, List<int> Holds)? _box;
    private (int Next, int Step, bool IsShown) _number = (1, 1, false);
    private bool _hasOwnColour;
    private int _messages;

    // Turns of those nobody has named otherwise yet, by their steps: who is at work has a place only where they are named.
    private readonly Dictionary<string, List<int>> _early = new(StringComparer.Ordinal);

    // Who comes or goes with the next message.
    private int? _created;
    private string? _destroyed;

    public override IEnumerable<string> NotFollowed => _hasOwnColour ? ["look"] : [];

    private sealed class Actor(string id)
    {
        public string Id { get; } = id;

        public string Words { get; set; } = id;

        public bool IsPerson { get; set; }

        public bool IsCreated { get; init; }

        public bool IsGone { get; set; }

        /// <summary>How many times it is at work now.</summary>
        public int Active { get; set; }
    }

    private sealed record Block(string Type)
    {
        public string Words { get; set; } = Type;

        public int Parts { get; set; }
    }

    public override bool Takes(Match statement)
    {
        if (_steps.Count >= MaxSteps || _actors.Count > MaxActors || _blocks.Count > MaxDepth)
        {
            throw new DiagramNotDrawnException("It is too large to draw.");
        }

        if (statement.Groups["who"].Success)
        {
            return Joins(statement);
        }

        if (_box is { } box)
        {
            // Only those in it stand in a box, and only beside each other can they have one around them.
            var held = box.Holds.Order().ToList();
            _box = null;
            if (!statement.Groups["close"].Success || held.Count == 0 || held[^1] - held[0] != held.Count - 1)
            {
                return false;
            }

            _boxes.Add(new(held[0], held[^1], box.Words));
            return true;
        }

        if (statement.Groups["numbers"].Success)
        {
            return Numbers(statement);
        }

        if (statement.Groups["on"] is { Success: true } on)
        {
            var turn = Word(statement, "turn");
            var isKnown = _places.TryGetValue(on.Value, out var who);
            if (turn != "destroy")
            {
                return isKnown ? !_actors[who].IsGone && Turn(who, turn == "activate") : TurnEarly(on.Value, turn == "activate");
            }

            // One nobody has named yet joins with the message.
            (var before, _destroyed) = (_destroyed, on.Value);
            return before is null && _created is null && !(isKnown && _actors[who].IsGone);
        }

        if (statement.Groups["box"].Success)
        {
            _box = (Title(Written(statement, "t")), []);
            return _blocks.Count == 0;
        }

        return statement.Groups["open"].Success || statement.Groups["part"].Success || statement.Groups["close"].Success ? Frame(statement)
            : statement.Groups["side"].Success ? Note(statement)
            : Message(statement);
    }

    // The library gets nothing of it.
    public override void Keep(KeptStatements kept, string line, Match statement, bool isOutermost)
    {
    }

    public override void End()
    {
        base.End();
        if (_actors.Count == 0)
        {
            throw new DiagramNotDrawnException("It is empty.");
        }

        if (_created is not null || _destroyed is not null || _early.Count > 0)
        {
            throw new DiagramNotDrawnException("A part of it does not end.");
        }

        Places.Add("order", DiagramPlaces.InOrder(_order));
        Places.Add("columns", _actors.Select(a => a.Id));
        foreach (var box in _boxes)
        {
            Facts.Add("actor-box", Ids(box.First, box.Last), DiagramText.Said(box.Words));
        }

        foreach (var (i, actor) in _actors.Index())
        {
            // One that does not end goes on to the last message.
            for (var n = 0; n < actor.Active; n++)
            {
                Facts.Add("activation", actor.Id);
            }

            Facts.Add("actor", actor.Id, actor.IsPerson ? "actor" : "participant", DiagramText.Said(actor.Words));
            if (_boxes.Find(b => i >= b.First && i <= b.Last) is { } around)
            {
                Places.Add("in", actor.Id, DiagramText.Said(around.Words));
            }
        }
    }

    public override XElement Draw(DiagramColours colours, CancellationToken cancellationToken) =>
        SequenceLayout.Draw(new([.. _actors.Select(a => new SequenceActor(a.Id, a.Words, a.IsPerson, a.IsCreated))], _boxes, _steps), colours);

    // The words as they are written, without Mermaid's sign for how to break them: the app breaks them where they need it.
    private static string Written(Match statement, string group) => statement.Groups[group] is { Success: true } words ? WrapSign().Replace(words.Value.Trim(), string.Empty) : string.Empty;

    private static string Said(Match statement) => DiagramText.Said(Written(statement, "t"));

    private string Ids(int first, int last) => string.Join(',', _actors[first..(last + 1)].Select(a => a.Id));

    // The place of one who may be named here for the first time, or null for one who is gone or not here yet.
    private int? PlaceOf(string id)
    {
        if (!_places.TryGetValue(id, out var place))
        {
            place = Add(new(id));
        }

        return _actors[place].IsGone || _created == place ? null : place;
    }

    private int Add(Actor actor)
    {
        var place = _places[actor.Id] = _actors.Count;
        _actors.Add(actor);
        if (_early.Remove(actor.Id, out var turns))
        {
            foreach (var step in turns)
            {
                var isStart = _steps[step] is SequenceStep.Turn { IsStart: true };
                _steps[step] = new SequenceStep.Turn(place, isStart);
                actor.Active += isStart ? 1 : -1;
            }
        }

        return place;
    }

    // Mermaid's own words may be in capitals.
    private static string Word(Match statement, string group) => statement.Groups[group].Value.ToLowerInvariant();

    private bool Joins(Match statement)
    {
        var id = (statement.Groups["named"] is { Success: true } named ? named : statement.Groups["id"]).Value;
        var isCreated = statement.Groups["create"].Success;
        if (isCreated && (_places.ContainsKey(id) || _early.ContainsKey(id) || _created is not null || _destroyed is not null))
        {
            return false;
        }

        if (!_places.TryGetValue(id, out var place))
        {
            place = Add(new(id) { IsCreated = isCreated, IsPerson = Word(statement, "who") == "actor" });
            _created = isCreated ? place : _created;
        }
        else if (statement.Groups["named"].Success)
        {
            // Named again it is another; without words that says nothing new.
            _actors[place].IsPerson = Word(statement, "who") == "actor";
        }

        if (statement.Groups["named"].Success)
        {
            _actors[place].Words = Written(statement, "t");
        }

        if (_box is { } box)
        {
            if (_boxes.Exists(b => place >= b.First && place <= b.Last) || box.Holds.Contains(place))
            {
                return false;
            }

            box.Holds.Add(place);
        }

        return true;
    }

    // Mermaid counts every message, also while no number shows. "autonumber 0" is not clear.
    private bool Numbers(Match statement)
    {
        var said = statement.Groups["number"].Captures.Select(c => int.Parse(c.Value, CultureInfo.InvariantCulture)).ToList();
        _number = (said is [var first, ..] ? first : _number.Next, said is [_, var step] ? step : said.Count == 1 ? 1 : _number.Step, !statement.Groups["stop"].Success);
        return !said.Contains(0);
    }

    private bool Frame(Match statement)
    {
        var words = Said(statement);
        if (statement.Groups["open"].Success)
        {
            var open = Word(statement, "open");
            _blocks.Push(new(open) { Words = open == "rect" ? string.Empty : open + words });
            _order.Add($"{open} {words}");
            _steps.Add(new SequenceStep.Open(open, Written(statement, "t")));
            return true;
        }

        if (statement.Groups["part"].Success)
        {
            if (!_blocks.TryPeek(out var block) || block.Type != (Word(statement, "part") switch { "else" => "alt", "and" => "par", _ => "critical" }))
            {
                return false;
            }

            block.Words += words;
            block.Parts++;
            _order.Add($"part {words}");
            _steps.Add(new SequenceStep.Part(Written(statement, "t")));
            return true;
        }

        if (!_blocks.TryPop(out var ended))
        {
            return false;
        }

        _order.Add("end");
        _steps.Add(new SequenceStep.Close());
        Facts.Add("block", ended.Type, ended.Words, $"{ended.Parts}");
        return true;
    }

    private bool Note(Match statement)
    {
        var ids = statement.Groups["id"].Captures.Select(c => c.Value).ToList();
        var places = ids.Select(PlaceOf).ToList();
        if (places.Contains(null))
        {
            return false;
        }

        var side = Word(statement, "side");
        Facts.Add("sequence-note", side, string.Join(',', ids), Said(statement));
        _order.Add($"note {Said(statement)}");
        _steps.Add(new SequenceStep.Note(side switch { "left" => SequenceSide.Left, "right" => SequenceSide.Right, _ => SequenceSide.Over }, places.Min()!.Value, places.Max()!.Value, string.Join(',', ids), Written(statement, "t")));
        return true;
    }

    private bool Message(Match statement)
    {
        var ids = statement.Groups["id"].Captures;
        var created = _created;
        if (PlaceOf(ids[0].Value) is not { } from)
        {
            return false;
        }

        // Who is created is there from this message on, and the one it reaches.
        _created = null;
        if (PlaceOf(ids[1].Value) is not { } to || (created is not null && (created != to || from == to)) || (_destroyed is { } gone && gone != ids[0].Value && gone != ids[1].Value))
        {
            return false;
        }

        var arrow = Word(statement, "message");
        var isDashed = arrow.Contains("--", StringComparison.Ordinal);
        var head = arrow[^1] switch
        {
            'x' => SequenceHead.Cross,
            ')' => SequenceHead.Open,
            '>' when arrow.EndsWith(">>", StringComparison.Ordinal) => SequenceHead.Arrow,

            // "->" and "-->".
            _ => SequenceHead.None,
        };
        int? number = _number.IsShown ? _number.Next : null;
        _number.Next += _number.Step;
        _order.Add($"message {Said(statement)}");
        _steps.Add(new SequenceStep.Message(from, to, isDashed, head, arrow.StartsWith('<'), number, Written(statement, "t"), created is not null, _destroyed is null ? null : _places[_destroyed]));
        IEnumerable<string?> shown = number is { } n ? [$"{n}"] : [];
        Facts.Add("message",
            [$"{++_messages}", ids[0].Value, ids[1].Value, isDashed ? "dashed" : "solid", .. shown, Said(statement),
            isDashed ? "dashed" : string.Empty, arrow.StartsWith('<') ? "arrow-s" : string.Empty, SequenceDrawing.NameOf(head)]);

        // Work that starts with the message its line ends with lasts no time, and has no bar.
        var isRight = statement.Groups["turn"] is not { Success: true } turn || (turn.Value == "+" ? ids[1].Value == _destroyed || Turn(to, isStart: true) : Turn(from, isStart: false));
        if (_destroyed is not null)
        {
            var ended = _places[_destroyed];

            // Who is gone is no longer at work.
            Facts.Add("destroy", _actors[ended].Id);
            while (_actors[ended].Active > 0)
            {
                Turn(ended, isStart: false);
            }

            _actors[ended].IsGone = true;
            _destroyed = null;
        }

        return isRight;
    }

    private bool TurnEarly(string id, bool isStart)
    {
        if (!_early.TryGetValue(id, out var turns))
        {
            _early[id] = turns = [];
        }

        if (!isStart)
        {
            Facts.Add("activation", id);
        }

        turns.Add(_steps.Count);
        _steps.Add(new SequenceStep.Turn(-1, isStart));
        return turns.Sum(t => _steps[t] is SequenceStep.Turn { IsStart: true } ? 1 : -1) >= 0;
    }

    private bool Turn(int who, bool isStart)
    {
        var actor = _actors[who];
        if ((!isStart && actor.Active == 0) || _created == who)
        {
            return false;
        }

        actor.Active += isStart ? 1 : -1;
        _steps.Add(new SequenceStep.Turn(who, isStart));
        if (!isStart)
        {
            Facts.Add("activation", actor.Id);
        }

        return true;
    }

    // A box may start with a colour, which is no word of its title.
    private string Title(string written)
    {
        var colour = BoxColour().Match(written);
        if (!colour.Success || (colour.Groups["name"] is { Success: true } name && !IsColour(name.Value)))
        {
            return written;
        }

        _hasOwnColour |= !colour.Value.Equals("transparent", StringComparison.OrdinalIgnoreCase);
        return written[colour.Length..].Trim();
    }

    // A browser knows the same names, and "grey" beside "gray".
    private static bool IsColour(string name) =>
        Color.FromName(name.Replace("grey", "gray", StringComparison.OrdinalIgnoreCase)) is { IsKnownColor: true, IsSystemColor: false };

    [GeneratedRegex(@"^(?:(?:rgb|hsl)a?\s*\([^()]*\)|(?<name>[A-Za-z]+)(?=\s|$))", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex BoxColour();

    [GeneratedRegex(@"^:?(?:no)?wrap:\s*", RegexOptions.CultureInvariant)]
    private static partial Regex WrapSign();
}
