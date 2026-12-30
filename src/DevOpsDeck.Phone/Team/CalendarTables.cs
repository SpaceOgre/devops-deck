using DevOpsDeck.App.Features.Releases;

namespace DevOpsDeck.Phone.Team;

/// <summary>A row of the calendar that a table can be opened for.</summary>
public closed record CalendarRowKey;

/// <summary>A sprint's row, by its name and first day.</summary>
public sealed record SprintRowKey(string Sprint, DateOnly First) : CalendarRowKey
{
    public static SprintRowKey Of(CalendarSprint sprint)
    {
        ArgumentNullException.ThrowIfNull(sprint);
        return new SprintRowKey(sprint.Sprint, sprint.Parts.Count > 0 ? sprint.Parts[0].First : default);
    }
}

/// <summary>An environment's row.</summary>
public sealed record EnvironmentRowKey(string Environment) : CalendarRowKey;

/// <summary>Which row's table is open. It stays through a calendar read again, and closes when its row is gone.</summary>
public sealed class CalendarChoice
{
    public CalendarRowKey? Open { get; private set; }

    /// <summary>A tap on a row opens its table, closes it when it is open, and else shows it in place of the other.</summary>
    public void Tap(CalendarRowKey row) => Open = row == Open ? null : row;

    public void Close() => Open = null;

    /// <summary>The open table of <paramref name="calendar"/>; null when none is open or its row is gone.</summary>
    /// <param name="calendar">What is drawn.</param>
    /// <param name="colourOf">The colour of the environment at a place in the calendar.</param>
    public CalendarTable? TableOf(ReleaseCalendar calendar, Func<int, string> colourOf)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentNullException.ThrowIfNull(colourOf);
        var table = Open switch
        {
            null => null,
            SprintRowKey key => calendar.Sprints.FirstOrDefault(s => SprintRowKey.Of(s) == key) is { } sprint ? CalendarTables.Of(sprint) : null,
            EnvironmentRowKey key => calendar.Environments
                .Select((e, i) => (e, i))
                .Where(x => x.e.Environment == key.Environment)
                .Select(x => CalendarTables.Of(x.e, colourOf(x.i)))
                .FirstOrDefault(),
        };
        if (table is null)
        {
            Open = null;
        }

        return table;
    }
}
