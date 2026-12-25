namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>A task of a Gantt chart: its days, and where it is drawn. A milestone stands around its place, a bar begins there.</summary>
internal readonly record struct PlacedTask(DateTime From, DateTime To, double Left, double Right, bool IsMilestone)
{
    /// <summary>The library makes no bar narrower, however short it is.</summary>
    public const double Narrowest = 4;

    /// <summary>Where it says its first day is; a milestone with a length stands in the middle of it.</summary>
    public double At => IsMilestone ? (Left + Right) / 2 : Left;
}

/// <summary>Which day is where in a Gantt chart, read from its tasks.</summary>
internal readonly record struct DayScale(DateTime From, double At, double Day)
{
    // The library rounds places, so a mark at a day's start may be a hair before it.
    private const double Rounded = 0.02;

    /// <summary>
    /// The scale between the two days farthest apart whose places are known: where the tasks begin, and where a bar ends
    /// that is as long as its days. Null when there is only one such day.
    /// </summary>
    public static DayScale? Of(IReadOnlyList<PlacedTask> tasks)
    {
        var known = tasks.Where(t => !t.IsMilestone || t.To == t.From).Select(t => (Day: t.From, t.At))
            .Concat(tasks.Where(t => !t.IsMilestone && t.To > t.From && t.Right - t.Left > PlacedTask.Narrowest).Select(t => (Day: t.To, At: t.Right))).ToList();
        if (known.Count == 0)
        {
            return null;
        }

        var (first, last) = (known.MinBy(k => k.Day), known.MaxBy(k => k.Day));
        return last.Day > first.Day && last.At > first.At ? new(first.Day, first.At, (last.At - first.At) / (last.Day - first.Day).TotalDays) : null;
    }

    /// <summary>Where a day begins.</summary>
    public double Of(DateTime day) => At + ((day - From).TotalDays * Day);

    /// <summary>The day at a place.</summary>
    public DateTime DayAt(double x) => From.AddDays(((x - At) / Day) + Math.Min(Rounded / Day, 0.5));
}
