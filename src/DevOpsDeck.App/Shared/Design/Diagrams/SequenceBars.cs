namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>When someone is at work: from one step to another, or to the last.</summary>
/// <param name="Level">How many others of the same one it started within: each stands a little to the right.</param>
internal sealed record SequenceBar(int Actor, int Level, int From, int To);

/// <summary>The bars on the lines of a sequence.</summary>
internal sealed class SequenceBars
{
    private readonly List<SequenceBar> _bars = [];

    public SequenceBars(IReadOnlyList<SequenceStep> steps)
    {
        var active = new Dictionary<int, Stack<int>>();
        foreach (var (i, step) in steps.Index())
        {
            if (step is not SequenceStep.Turn turn)
            {
                continue;
            }

            if (!active.TryGetValue(turn.Actor, out var starts))
            {
                active[turn.Actor] = starts = new();
            }

            if (turn.IsStart)
            {
                starts.Push(PlaceOf(steps, i));
            }
            else
            {
                _bars.Add(new(turn.Actor, starts.Count - 1, starts.Pop(), PlaceOf(steps, i)));
            }
        }

        foreach (var (actor, starts) in active)
        {
            _bars.AddRange(starts.Reverse().Index().Select(s => new SequenceBar(actor, s.Index, s.Item, int.MaxValue)));
        }
    }

    public IReadOnlyList<SequenceBar> All => _bars;

    /// <summary>The step at whose height a turn is: the message right before it, or itself.</summary>
    public static int PlaceOf(IReadOnlyList<SequenceStep> steps, int turn)
    {
        var before = turn - 1;
        while (before >= 0 && steps[before] is SequenceStep.Turn)
        {
            before--;
        }

        return before >= 0 && steps[before] is SequenceStep.Message ? before : turn;
    }

    /// <summary>The most bars one has on its line at the same time, less one.</summary>
    public int Highest(int actor) => _bars.Where(b => b.Actor == actor).Select(b => b.Level).DefaultIfEmpty(-1).Max();

    /// <summary>The same at a message, with those that start or end there; a message to oneself leaves before they start.</summary>
    public int HighestAt(int actor, int step, bool isBeforeStart = false) =>
        _bars.Where(b => b.Actor == actor && b.To >= step && (isBeforeStart ? b.From < step : b.From <= step)).Select(b => b.Level).DefaultIfEmpty(-1).Max();
}
