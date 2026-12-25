using System.Globalization;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// How far apart those who take part in a sequence stand. Each stands on a line that goes down, and nothing with words may lie
/// on the line of another. So whatever stands between two lines, or reaches over to the next one, says how much room it needs,
/// and the gaps are made wider until all have it.
/// </summary>
internal sealed class SequenceColumns
{
    /// <summary>Half as wide as the bar of who is at work.</summary>
    public const double HalfBar = 5;

    /// <summary>The least there is between a line and words.</summary>
    public const double Room = 8;

    /// <summary>How far a message to oneself goes out.</summary>
    public const double Loop = 36;

    /// <summary>How long the head of a message is.</summary>
    public const double Head = 12;

    public const double Small = 12;
    public const double Normal = 14;
    public const double HeadHeight = 40;

    // Words are broken at these, unless there is more room anyway.
    private const double Wide = 280;
    private const double Narrow = 190;
    private const double NameWidth = 180;

    private const double BetweenHeads = 24;
    private const double Shortest = 60;
    private const double Margin = 16;
    private const double PersonWidth = 26;

    private readonly Sequence _sequence;
    private readonly double[] _gaps;
    private readonly double[] _at;
    private readonly double[] _left;
    private readonly double[] _right;

    public SequenceColumns(Sequence sequence, SequenceBars bars)
    {
        _sequence = sequence;
        Names = [.. sequence.Actors.Select(a => SequenceWords.Of(a.Words, NameWidth, Normal, isBold: false))];
        Halves = [.. sequence.Actors.Zip(Names, (a, n) => Math.Max(80, n.Width + 28 + (a.IsPerson ? PersonWidth : 0)) / 2)];
        _at = new double[sequence.Actors.Count];
        _gaps = new double[Math.Max(0, _at.Length - 1)];
        _left = [.. _at.Select((_, i) => bars.Highest(i) < 0 ? 0 : HalfBar)];
        _right = [.. _at.Select((_, i) => bars.Highest(i) < 0 ? 0 : HalfBar * (1 + bars.Highest(i)))];
        Frames = SequenceFrame.In(sequence.Steps);
        Titles = [.. sequence.Boxes.Select(b => SequenceWords.Of(b.Words, Wide, Normal, isBold: true))];
        Make();
    }

    public IReadOnlyList<SequenceWords> Names { get; }

    public IReadOnlyList<SequenceWords> Titles { get; }

    /// <summary>Half as wide as each head.</summary>
    public IReadOnlyList<double> Halves { get; }

    /// <summary>The blocks by the step they start with.</summary>
    public IReadOnlyDictionary<int, SequenceFrame> Frames { get; }

    /// <summary>How wide the whole is.</summary>
    public double Width { get; private set; }

    /// <summary>Where a line is.</summary>
    public double this[int column] => _at[column];

    /// <summary>What a message says, and where the middle of it is; one to oneself starts there.</summary>
    public (SequenceWords Words, double X) WordsOf(SequenceStep.Message message)
    {
        if (message.From == message.To)
        {
            return (SequenceWords.Of(message.Words, Narrow, Small, isBold: false), _at[message.From] + _right[message.From] + Room);
        }

        var (first, last) = Ends(message);
        var middle = (_at[first] + _at[last]) / 2;
        return Enumerable.Range(first, last - first)
            .Select(g => (From: _at[g] + After(message, g), To: _at[g + 1] - Before(message, g + 1)))
            .Select(g => (Words: SequenceWords.Of(message.Words, g.To - g.From, Small, isBold: false), X: (g.From + g.To) / 2))
            .OrderBy(g => g.Words.Lines.Count).ThenBy(g => Math.Round(Math.Abs(g.X - middle))).ThenBy(g => Math.Abs(g.X - _at[message.From])).First();
    }

    /// <summary>What a note says, and its sides.</summary>
    public (SequenceWords Words, double Left, double Right) BoxOf(SequenceStep.Note note)
    {
        var span = _at[note.Last] - _at[note.First];
        var words = SequenceWords.Of(note.Words, Math.Max(Narrow, span), Small, isBold: false);
        var width = Math.Max(words.Width + (2 * Room), 50);
        if (note.Side == SequenceSide.Over)
        {
            var middle = (_at[note.First] + _at[note.Last]) / 2;
            var half = Math.Max(width, note.First == note.Last ? 0 : span + 40) / 2;
            return (words, middle - half, middle + half);
        }

        var side = note.Side == SequenceSide.Left ? _at[note.First] - _left[note.First] - Room - width : _at[note.Last] + _right[note.Last] + Room;
        return (words, side, side + width);
    }

    /// <summary>The sides of a block; its headings start at <paramref name="heading"/>.</summary>
    public (double Left, double Right) SidesOf(SequenceFrame frame, out double heading)
    {
        heading = _at[frame.First] + _right[frame.First] + Room;
        var (left, right) = Reach(frame);
        return (left, right);
    }

    /// <summary>A heading of a block, broken to the room there is before the next line.</summary>
    public SequenceWords HeadingOf(SequenceFrame frame, string words) =>
        SequenceWords.Of(words, frame.First == frame.Last ? Narrow : RoomFor(frame), Normal, isBold: true);

    /// <summary>How wide the name of a block's type is, in its corner.</summary>
    public static double TypeWidth(string type) => type == "rect" ? 0 : DiagramPlaces.WidthOf(type, Small, isBold: true) + 14;

    /// <summary>Half as wide as the number of a message, or nothing.</summary>
    public static double HalfNumber(SequenceStep.Message message) =>
        message.Number is { } number ? Math.Max(9, (DiagramPlaces.WidthOf(number.ToString(CultureInfo.InvariantCulture), Small, isBold: true) / 2) + 4) : 0;

    /// <summary>The sides of a box around some.</summary>
    public (double Left, double Right) SidesOf(SequenceBox box)
    {
        var (left, right) = (_at[box.First] - Halves[box.First] - 10, _at[box.Last] + Halves[box.Last] + 10);
        var more = Math.Max(0, Titles[_sequence.Boxes.Index().First(b => b.Item == box).Index].Width + (2 * Room) - (right - left)) / 2;
        return (left - more, right + more);
    }

    private static (int First, int Last) Ends(SequenceStep.Message message) => (Math.Min(message.From, message.To), Math.Max(message.From, message.To));

    private double RoomFor(SequenceFrame frame) => _at[frame.First + 1] - _left[frame.First + 1] - _right[frame.First] - _at[frame.First] - (2 * Room);

    // How far from a line the words of a message start or end: beside a head that comes in with it, or beside its bars.
    private double After(SequenceStep.Message message, int column) => Room + (message.Creates && column == message.To ? Halves[column] : _right[column]);

    private double Before(SequenceStep.Message message, int column) => Room + (message.Creates && column == message.To ? Halves[column] : _left[column]);

    private void Make()
    {
        for (var i = 0; i < _gaps.Length; i++)
        {
            _gaps[i] = Halves[i] + Halves[i + 1] + BetweenHeads;
        }

        // What is wide decides how far others reach, so again until nothing moves. Gaps only grow, and each time the most a thing
        // can need is less than the time before.
        double before;
        var turns = 0;
        do
        {
            Place();
            before = _gaps.Sum();
            foreach (var message in _sequence.Steps.OfType<SequenceStep.Message>().Where(m => m.From != m.To).OrderBy(m => Math.Abs(m.From - m.To)))
            {
                Widen(message);
            }

            foreach (var box in _sequence.Boxes)
            {
                var (left, right) = SidesOf(box);
                Clear(box.First, box.Last, left, right, HeadOf);
            }

            foreach (var note in _sequence.Steps.OfType<SequenceStep.Note>())
            {
                var (_, left, right) = BoxOf(note);
                Clear(note.First, note.Last, left, right);
            }

            foreach (var self in _sequence.Steps.OfType<SequenceStep.Message>().Where(m => m.From == m.To))
            {
                Clear(self.From, self.From, _at[self.From] - Math.Max(_left[self.From], HalfNumber(self)), EndOf(self));
            }

            foreach (var frame in Frames.Values)
            {
                if (frame.First < frame.Last)
                {
                    var need = frame.Headings.Select(h => SequenceWords.Of(h, Narrow, Normal, isBold: true).Width).DefaultIfEmpty(0).Max();
                    Grow(frame.First, need - RoomFor(frame));
                }

                var (left, right) = Reach(frame);
                Clear(frame.First, frame.Last, left, right);
            }
        }
        while (_gaps.Sum() > before + 0.01 && ++turns < 20);

        Place();
        List<(double Left, double Right)> sides =
        [
            .. _at.Zip(Halves, (x, half) => (x - half, x + half)),
            .. _sequence.Boxes.Select(SidesOf),
            .. _sequence.Steps.OfType<SequenceStep.Note>().Select(n => BoxOf(n) is var (_, left, right) ? (left, right) : default),
            .. _sequence.Steps.OfType<SequenceStep.Message>().Where(m => m.From == m.To).Select(m => (_at[m.From], EndOf(m))),
            .. _sequence.Steps.OfType<SequenceStep.Message>().Select(m => (_at[m.From] - HalfNumber(m), _at[m.From] + _right[m.From] + HalfNumber(m))),
            .. Frames.Values.Select(Reach),
        ];
        var first = Margin - sides.Min(s => s.Left);
        Width = sides.Max(s => s.Right) + first + Margin;
        for (var i = 0; i < _at.Length; i++)
        {
            _at[i] += first;
        }
    }

    private void Place()
    {
        for (var i = 0; i < _gaps.Length; i++)
        {
            _at[i + 1] = _at[i] + _gaps[i];
        }
    }

    private void Grow(int gap, double by)
    {
        if (by > 0)
        {
            _gaps[gap] += by;
            Place();
        }
    }

    // The words of a message stand between two lines; of a long one between the two that have most room.
    private void Widen(SequenceStep.Message message)
    {
        var (first, last) = Ends(message);
        var gap = Enumerable.Range(first, last - first).MaxBy(RoomAt);
        var shortest = message.Number is null ? Shortest : Math.Max(Shortest, (2 * HalfNumber(message)) + (3 * Head));
        var need = Math.Max(shortest, SequenceWords.Of(message.Words, last - first == 1 ? Wide : Narrow, Small, isBold: false).Width);
        Grow(gap, need + 0.5 - RoomAt(gap));

        double RoomAt(int g) => _gaps[g] - After(message, g) - Before(message, g + 1);
    }

    // What goes from one line to another and a little further does not reach the ones beside them.
    private void Clear(int first, int last, double left, double right, Func<int, bool, double>? reach = null)
    {
        if (first > 0)
        {
            Grow(first - 1, _at[first - 1] + (reach?.Invoke(first - 1, true) ?? _right[first - 1]) + Room - left);
        }

        if (last < _gaps.Length)
        {
            Grow(last, right + Room + (reach?.Invoke(last + 1, false) ?? _left[last + 1]) - _at[last + 1]);
        }
    }

    // How far the head of one beside a box reaches to it, or the box that one is in.
    private double HeadOf(int column, bool isBefore) =>
        _sequence.Boxes.FirstOrDefault(b => (isBefore ? b.Last : b.First) == column) is { } box
            ? isBefore ? SidesOf(box).Right - _at[column] : _at[column] - SidesOf(box).Left
            : Halves[column];

    private double EndOf(SequenceStep.Message self) => WordsOf(self) is var (words, x) ? Math.Max(x + words.Width, _at[self.From] + _right[self.From] + Math.Max(Loop, SideOf(self))) : 0;

    // How far the number of a message goes out on one side of its line: it is on the start of it, or after the head there.
    private static double SideOf(SequenceStep.Message message) => HalfNumber(message) * (message.IsBoth ? 2 : 1) + (message.IsBoth ? Head : 0);

    // A block's sides: around all that is in it, with its type before the first line and its headings after it.
    private (double Left, double Right) Reach(SequenceFrame frame)
    {
        const double Around = 8;
        var (first, last) = (frame.First, frame.Last);
        var left = _at[first] - _left[first] - Math.Max(12, TypeWidth(frame.Type) + 5);
        var right = _at[last] + _right[last] + 12;
        if (first == last)
        {
            right = frame.Headings.Select(h => _at[first] + _right[first] + (2 * Room) + HeadingOf(frame, h).Width).Append(right).Max();
        }

        foreach (var step in frame.Steps)
        {
            var (from, to) = step switch
            {
                SequenceStep.Note note => BoxOf(note) is var (_, l, r) ? (l, r) : default,
                SequenceStep.Message message when message.From == message.To => (left, EndOf(message)),
                SequenceStep.Message { Creates: true } message => (_at[message.To] - Halves[message.To], _at[message.To] + Halves[message.To]),
                SequenceStep.Message => (left + Around, right - Around),

                // Not in the list, and nothing that takes room.
                SequenceStep.Open or SequenceStep.Part or SequenceStep.Close or SequenceStep.Turn => (left + Around, right - Around),
            };
            if (step is SequenceStep.Message { Number: not null } numbered)
            {
                (from, to) = (Math.Min(from, _at[numbered.From] - HalfNumber(numbered)), Math.Max(to, _at[numbered.From] + _right[numbered.From] + HalfNumber(numbered)));
            }

            (left, right) = (Math.Min(left, from - Around), Math.Max(right, to + Around));
        }

        foreach (var inner in frame.Frames)
        {
            var (l, r) = Reach(inner);
            (left, right) = (Math.Min(left, l - Around), Math.Max(right, r + Around));
        }

        return (left, right);
    }
}
