using System.Globalization;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Lists;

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

/// <summary>The table under the calendar: what a tap on a row shows.</summary>
/// <param name="Title">The sprint's version line, else its name; or the environment.</param>
/// <param name="Subtitle">The sprint's name after its version line.</param>
/// <param name="Lead">A sentence over the rows, or null.</param>
/// <param name="Rows">The sprint's parts, or what ran on the environment, newest first.</param>
/// <param name="Facts">Under a line: freeze, Prod and tags, or the failures.</param>
public sealed record CalendarTable(
    string Title, string? Subtitle, string? Lead, IReadOnlyList<CalendarTableRow> Rows, IReadOnlyList<CalendarFact> Facts);

/// <summary>A row with a colour.</summary>
/// <param name="Colour">The brush of its square.</param>
/// <param name="Name">The part's name, or the version or branch.</param>
/// <param name="Dates">When.</param>
/// <param name="Right">The weeks, or "now".</param>
/// <param name="Under">What is said under the name, or null.</param>
/// <param name="IsNow">Whether it is the one that is now.</param>
public sealed record CalendarTableRow(string Colour, string Name, string Dates, string Right, string? Under, bool IsNow)
{
    /// <summary>The whole row as one sentence.</summary>
    public string Said => string.Join(", ", new[] { Name, Under?.Replace('\n', ','), Dates, Right.Length > 0 ? Spoken : null, IsNow && Right != "now" ? "now" : null }.OfType<string>());

    // "w49–53" is read as a range of weeks.
    private string Spoken => Right.StartsWith('w') ? $"{(Right.Contains('–') ? "weeks" : "week")} {Right[1..].Replace("–", " to ", StringComparison.Ordinal)}" : Right;
}

/// <summary>A row without a colour: a name and its value.</summary>
public sealed record CalendarFact(string Name, string Value, string Right)
{
    public string Said => Right.Length > 0 ? $"{Name}, {Value}, week {Right.TrimStart('w')}" : $"{Name}, {Value}";
}

/// <summary>The rows of the tables, from the calendar's data.</summary>
public static class CalendarTables
{
    /// <summary>A sprint's parts with their dates and weeks, then the freeze, the expected Prod day and the tags.</summary>
    public static CalendarTable Of(CalendarSprint sprint)
    {
        ArgumentNullException.ThrowIfNull(sprint);
        var rows = sprint.Parts.Select(p => new CalendarTableRow(
            $"Phase.{p.Phase}.Foreground",
            NameOf(p.Phase),
            Range(p.First, p.Last),
            Weeks(p.First, p.Last),
            p.Phase == CalendarPhase.Running ? sprint.DaysLeft : null,
            p.IsNow)).ToList();
        var facts = new List<CalendarFact>();
        if (sprint.FreezeDay is { } freeze)
        {
            facts.Add(new CalendarFact("Code freeze", ReleaseGroups.Day(freeze), Weeks(freeze, freeze)));
        }

        if (sprint.ProdDay is { } prod)
        {
            facts.Add(new CalendarFact("Prod expected", ReleaseGroups.Day(prod), Weeks(prod, prod)));
        }

        facts.AddRange(sprint.Tags.Select(t => new CalendarFact($"{t.Name} tagged", ReleaseGroups.Day(t.Day), Weeks(t.Day, t.Day))));
        return new CalendarTable(
            sprint.Line ?? sprint.Sprint,
            sprint.Line is null ? null : sprint.Sprint,
            sprint.Note is { } note ? WordText.Capital(note) : null,
            rows,
            facts);
    }

    /// <summary>What runs on an environment and what ran there before, the newest first, and the failed attempts.</summary>
    /// <param name="environment">The row.</param>
    /// <param name="colour">The environment's colour, of which the squares are.</param>
    public static CalendarTable Of(CalendarEnvironment environment, string colour)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var rows = environment.Spans.Reverse().Select(s =>
        {
            var (name, under) = s.Running switch
            {
                RunningAlike alike => (alike.Run.Label, alike.Run.OnlyText),
                RunningApart apart => (
                    apart.IsOfParts ? apart.Apps[0].Label : apart.Name ?? "Different versions",
                    string.Join('\n', apart.Apps.Select(a => $"{a.App}: {a.Label}{(a.OnlyParts.Count > 0 ? $", only {WordText.Join(a.OnlyParts)}" : string.Empty)}"))),
                RunningUnknown => throw new System.Diagnostics.UnreachableException("A bar is drawn only where it is known what ran."),
            };
            var dates = s.IsNow ? $"{(s.IsSinceKnown ? "since" : "at least from")} {Short(s.Since)}"
                : s.IsSinceKnown ? Range(s.Since, s.Until)
                : $"until {Short(s.Until)}";
            return new CalendarTableRow($"{(s.IsVersion ? colour : "Status.Neutral")}.Foreground", name, dates, s.IsNow ? "now" : string.Empty, under, s.IsNow);
        }).ToList();
        return new CalendarTable(
            environment.Environment,
            null,
            environment.Running is RunningUnknown ? "What runs there now is not known." : null,
            rows,
            [.. environment.Failures.OrderByDescending(f => f.At).Select(f => new CalendarFact(f.What, f.When, string.Empty))]);
    }

    /// <summary>
    /// What a row's line says after the environment's name: the version or branch every target has, and a short word on its
    /// parts or on how they differ. Null for what there is nothing to say of.
    /// </summary>
    public static (string? Version, string? Note) Words(CalendarRunning running) => running switch
    {
        RunningAlike { Run: { OnlyParts.Count: 0 } run } => (run.Name, null),
        RunningAlike { Run: var run } => (run.Name, run.OnlyParts.Count == 1 ? $"{run.OnlyParts[0]} only" : $"{run.OnlyParts.Count} parts only"),
        RunningApart apart => (apart.Name, apart.IsOfParts ? "parts differ" : apart.Name is null ? "different versions" : "different builds"),
        RunningUnknown => (null, "not known"),
    };

    private static string NameOf(CalendarPhase phase) => phase switch
    {
        CalendarPhase.Development => "Development",
        CalendarPhase.Test => "Test",
        CalendarPhase.Release => "Release",
        CalendarPhase.Running => "Sprint",
    };

    private static string Short(DateOnly day) => day.ToString("d MMM", CultureInfo.InvariantCulture);

    /// <summary><c>9 Dec</c>, <c>2 to 9 Dec</c> or <c>30 Nov to 3 Jan</c>.</summary>
    private static string Range(DateOnly from, DateOnly to) =>
        from == to ? Short(from)
        : (from.Year, from.Month) == (to.Year, to.Month) ? $"{from.Day.ToString(CultureInfo.InvariantCulture)} to {Short(to)}"
        : $"{Short(from)} to {Short(to)}";

    /// <summary><c>w51</c> or <c>w49–53</c>: the ISO 8601 weeks.</summary>
    private static string Weeks(DateOnly from, DateOnly to)
    {
        var (first, last) = (Week(from), Week(to));
        return first == last ? $"w{first}" : $"w{first}–{last}";

        static int Week(DateOnly day) => ISOWeek.GetWeekOfYear(day.ToDateTime(TimeOnly.MinValue));
    }
}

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
