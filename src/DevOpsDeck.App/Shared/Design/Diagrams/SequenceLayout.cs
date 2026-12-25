using System.Diagnostics;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Places a sequence diagram and draws it, in the form the drawing library writes, so that it goes through the same reader and
/// the same checks (<see cref="DiagramFacts"/>, <see cref="DiagramPlaces"/>). <see cref="SequenceColumns"/> says where everyone
/// stands; this goes through the steps from the top, and each starts below the one before.
/// </summary>
internal sealed class SequenceLayout
{
    private const double Margin = 16;
    private const double SmallLine = 16;
    private const double NormalLine = 18;

    /// <summary>The least there is of a bar.</summary>
    private const double ShortestBar = 16;

    private readonly Sequence _sequence;
    private readonly SequenceBars _bars;
    private readonly SequenceColumns _columns;
    private readonly SequenceDrawing _drawing;

    // Where each message and turn is, by its step; and where the line of each starts and ends.
    private readonly Dictionary<int, double> _rows = [];
    private readonly double[] _starts;
    private readonly double?[] _ends;

    // The last bar that ended on a line, so that the next one can be told from it.
    private readonly Dictionary<(int Actor, int Level), double> _last = [];
    private readonly HashSet<SequenceBar> _drawn = [with(ReferenceEqualityComparer.Instance)];
    private double _y;

    private SequenceLayout(Sequence sequence, DiagramColours colours)
    {
        _sequence = sequence;
        _bars = new(sequence.Steps);
        _columns = new(sequence, _bars);
        _drawing = new(colours);
        _starts = new double[sequence.Actors.Count];
        _ends = new double?[sequence.Actors.Count];
    }

    /// <summary>The drawing of <paramref name="sequence"/>.</summary>
    public static XElement Draw(Sequence sequence, DiagramColours colours)
    {
        var layout = new SequenceLayout(sequence, colours);
        layout.Heads();
        layout.Steps();
        return layout.Feet();
    }

    private double HeightOf(int actor) => Math.Max(SequenceColumns.HeadHeight, (_columns.Names[actor].Lines.Count * NormalLine) + 14);

    private void Heads()
    {
        var titles = _columns.Titles.Select(t => t.Lines.Count).DefaultIfEmpty(0).Max();
        _y = Margin + (_sequence.Boxes.Count == 0 ? 0 : (titles * NormalLine) + 12);
        var height = Enumerable.Range(0, _starts.Length).Max(HeightOf);
        foreach (var (i, actor) in _sequence.Actors.Index().Where(a => !a.Item.IsCreated))
        {
            _drawing.Head(actor, _columns.Names[i], _columns[i], _columns.Halves[i], _y, height, isFoot: false);
            _starts[i] = _y + height;
        }

        _y += height + 6;
    }

    private void Steps()
    {
        var blocks = new Stack<(SequenceFrame Frame, SequenceDrawing.Block Drawn)>();
        foreach (var (i, step) in _sequence.Steps.Index())
        {
            switch (step)
            {
                case SequenceStep.Message message:
                    Message(i, message);
                    break;
                case SequenceStep.Note note:
                    var (words, left, right) = _columns.BoxOf(note);
                    var height = (Math.Max(1, words.Lines.Count) * SmallLine) + 12;
                    _drawing.Note(note, words, left, right, _y + 8, height);
                    _y += height + 10;
                    break;
                case SequenceStep.Open open:
                    var frame = _columns.Frames[i];
                    var (from, to) = _columns.SidesOf(frame, out _);
                    blocks.Push((frame, _drawing.Open(open.Type, from, to, _y + 10)));
                    _y += 10;
                    Heading(blocks.Peek(), open.Words, open.Type == "rect");
                    break;
                case SequenceStep.Part part:
                    _y += 8;
                    blocks.Peek().Drawn.Split(_y);
                    Heading(blocks.Peek(), part.Words, isRect: false);
                    break;
                case SequenceStep.Close:
                    _y += 10;
                    blocks.Pop().Drawn.End(_y);
                    break;
                case SequenceStep.Turn turn:
                    Turn(i, turn);
                    break;
                default:
                    throw new UnreachableException();
            }
        }
    }

    // A heading stands beside its block's type, after the first line in it.
    private void Heading((SequenceFrame Frame, SequenceDrawing.Block Drawn) block, string said, bool isRect)
    {
        if (isRect)
        {
            _y += 10;
            return;
        }

        _columns.SidesOf(block.Frame, out var x);
        var words = _columns.HeadingOf(block.Frame, said);
        block.Drawn.Heading(words, x, _y + 3);
        _y += Math.Max(24, (words.Lines.Count * NormalLine) + 8);
    }

    private void Message(int step, SequenceStep.Message message)
    {
        var (words, x) = _columns.WordsOf(message);

        // The number stands on the line, and the words above it.
        var top = _y + 10;
        var half = message.Creates ? HeightOf(message.To) / 2 : 0;
        var y = Math.Max(top + (Math.Max(words.Lines.Count, 0.5) * SmallLine) + (message.Number is null ? 5 : 11), _y + half + 6);
        top = y - (message.Number is null ? 5 : 11) - (words.Lines.Count * SmallLine);
        var after = message.Number is null ? 6 : 10;
        var isSelf = message.From == message.To;
        var isRight = message.To > message.From || isSelf;
        var start = _columns[message.From] + EdgeOf(message.From, step, isRight, isSelf);
        if (isSelf)
        {
            var end = _columns[message.To] + EdgeOf(message.To, step, isRight: true);
            var last = y + 20;
            _drawing.Message(NameOf(message.From), NameOf(message.To), message, [new(start, y), new(Math.Max(start, end) + SequenceColumns.Loop - 6, y), new(Math.Max(start, end) + SequenceColumns.Loop - 6, last), new(end, last)], words, new(x, top), 0);
            y = last;
        }
        else
        {
            var end = _columns[message.To] + (message.Creates ? (isRight ? -1 : 1) * _columns.Halves[message.To] : EdgeOf(message.To, step, !isRight));
            _drawing.Message(NameOf(message.From), NameOf(message.To), message, [new(start, y), new(end, y)], words, new(x, top), 0.5);
        }

        _rows[step] = y;
        _y = y + after;
        if (message.Creates)
        {
            _drawing.Head(_sequence.Actors[message.To], _columns.Names[message.To], _columns[message.To], _columns.Halves[message.To], y - half, 2 * half, isFoot: false);
            _starts[message.To] = y + half;
            _y = y + half + 4;
        }

        if (message.Destroys is { } gone)
        {
            _ends[gone] = y + 16;
            _drawing.Destroy(NameOf(gone), _columns[gone], y + 16);
            _y = y + 24;
        }
    }

    private string NameOf(int actor) => _sequence.Actors[actor].Id;

    // From a line to the edge of what is on it at a message.
    private double EdgeOf(int actor, int step, bool isRight, bool isBeforeStart = false)
    {
        var level = _bars.HighestAt(actor, step, isBeforeStart);
        return level < 0 ? 0 : isRight ? SequenceColumns.HalfBar * (level + 1) : -SequenceColumns.HalfBar;
    }

    private void Turn(int step, SequenceStep.Turn turn)
    {
        var place = SequenceBars.PlaceOf(_sequence.Steps, step);
        if (place == step)
        {
            _y += 6;
            _rows[step] = _y;
        }

        // Its end is what says how high it is.
        if (!turn.IsStart && _bars.All.First(b => b.Actor == turn.Actor && b.To == place && !_drawn.Contains(b)) is var bar)
        {
            Bar(bar, _rows[place]);
        }
    }

    private void Bar(SequenceBar bar, double bottom)
    {
        _drawn.Add(bar);

        // Below the head of one that comes in with the message its bar starts at.
        var top = Math.Max(_rows[bar.From], _starts[bar.Actor]);
        if (_last.TryGetValue((bar.Actor, bar.Level), out var before) && top < before + 3)
        {
            top = before + 3;
        }

        bottom = Math.Max(bottom, top + ShortestBar);
        _last[(bar.Actor, bar.Level)] = bottom;
        _drawing.Bar(NameOf(bar.Actor), _columns[bar.Actor] + ((bar.Level - 1) * SequenceColumns.HalfBar), bar.Level, top, bottom);
        _y = Math.Max(_y, bottom + 2);
    }

    private XElement Feet()
    {
        foreach (var bar in _bars.All.Where(b => b.To == int.MaxValue))
        {
            Bar(bar, _y);
        }

        _y += 14;
        var height = Enumerable.Range(0, _starts.Length).Max(HeightOf);
        foreach (var (i, actor) in _sequence.Actors.Index())
        {
            _drawing.Line(actor.Id, _columns[i], _starts[i], _ends[i] ?? _y);
            if (_ends[i] is null)
            {
                _drawing.Head(actor, _columns.Names[i], _columns[i], _columns.Halves[i], _y, height, isFoot: true);
            }
        }

        _y += height;
        foreach (var (box, title) in _sequence.Boxes.Zip(_columns.Titles))
        {
            var (left, right) = _columns.SidesOf(box);
            _drawing.Box([.. _sequence.Actors.Take(box.Last + 1).Skip(box.First).Select(a => a.Id)], title, left, right, Margin, _y + 10);
        }

        return _drawing.Whole(_columns.Width, _y + Margin + (_sequence.Boxes.Count == 0 ? 0 : 10));
    }
}
