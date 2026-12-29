using DevOpsDeck.App.Features.Releases;

namespace DevOpsDeck.Phone.Team;

/// <summary>
/// How the desktop's calendar (<see cref="ReleaseCalendar"/>) goes on a narrow screen, in numbers: the labels' column,
/// what of a label is left out, how many days are drawn and what a tap says. What does not fit is left out in this order:
/// a sprint's name before its version line. What an environment runs goes under its name when it does not fit beside it,
/// and is left out only when it does not fit there either; its name is cut only when it alone is wider than the column.
/// A word of a bar or after today's line that does not fit is not drawn; every fact is in the row's sentence.
/// </summary>
public static class CalendarFit
{
    /// <summary>The most of the width the labels' column takes.</summary>
    public const double ColumnShare = 0.38;

    /// <summary>The most room kept after today for what an environment waits for.</summary>
    private const double MostAfterToday = 120;

    private const double ShareAfterToday = 0.3;

    /// <summary>The labels' column: as wide as the widest label, at most <see cref="ColumnShare"/> of the calendar.</summary>
    public static double LabelColumn(IEnumerable<double> labels, double width) => Math.Min(labels.DefaultIfEmpty().Max(), width * ColumnShare);

    /// <summary>Whether the second part of a label is written after the first: only when it fits whole.</summary>
    public static bool ShowsSecond(double first, double gap, double second, double column) => first + gap + second <= column;

    /// <summary>The days the bars' width stands for: with environments, today is not at the right edge, as on the desktop.</summary>
    public static double Days(ReleaseCalendar calendar, double width)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        if (calendar.Environments.Count == 0 || width <= 0)
        {
            return calendar.Days;
        }

        var room = Math.Min(MostAfterToday, width * ShareAfterToday);
        return Math.Max(calendar.Days, calendar.Today * width / (width - room));
    }

    /// <summary>What a tap on a sprint's row at <paramref name="day"/> says: the tag or phase there, else all of the row.</summary>
    /// <param name="sprint">The row.</param>
    /// <param name="day">Where it was tapped, in days.</param>
    /// <param name="near">How many days from a tag still count as on it.</param>
    public static string Tip(CalendarSprint sprint, double day, double near)
    {
        ArgumentNullException.ThrowIfNull(sprint);
        return sprint.Tags.Where(t => Math.Abs(t.At - day) <= near).MinBy(t => Math.Abs(t.At - day))?.Tip
            ?? sprint.Parts.FirstOrDefault(p => p.From <= day && day < p.To)?.Tip
            ?? sprint.Said;
    }

    /// <summary>The same on an environment's row: a failed attempt or what ran there, else all of the row.</summary>
    public static string Tip(CalendarEnvironment environment, double day, double near)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return environment.Failures.Where(f => Math.Abs(f.At - day) <= near).MinBy(f => Math.Abs(f.At - day))?.Tip
            ?? environment.Spans.FirstOrDefault(s => s.From <= day && day < s.To)?.Tip
            ?? environment.Said;
    }
}
