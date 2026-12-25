namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// Which sprints matter today and in which phase, worked out from the iterations' dates alone (Azure DevOps's
/// <c>$timeframe=current</c> returns only one sprint even when two overlap). Plain functions; nothing about sprint
/// length or overlap is assumed. The rules and where they come from are in <c>docs/agents/work-items-sprints.md</c> ("Sprints").
/// </summary>
public static class SprintPhaseRules
{
    /// <summary>
    /// The sprints that matter on <paramref name="today"/>. Without phases (<see cref="SprintRhythm.None"/>): the active
    /// ones by start date, each with the days left until its own last day. With them, ordered releasing, test, development
    /// (each by start date):
    /// <list type="bullet">
    /// <item>active (its range holds today): in test once the next sprint by start date has started, else in development;</item>
    /// <item>ended no more than <see cref="SprintRhythm.ReleasingDays"/> days ago: releasing.</item>
    /// </list>
    /// Iterations without both dates are ignored; future sprints and older ones are left out.
    /// </summary>
    public static IReadOnlyList<SprintInPhase> Relevant(IEnumerable<Sprint> sprints, DateOnly today, SprintRhythm rhythm)
    {
        ArgumentNullException.ThrowIfNull(sprints);
        ArgumentNullException.ThrowIfNull(rhythm);
        var dated = sprints
            .Where(s => s.Start is not null && s.Finish is not null)
            .Select(s => (Sprint: s, Start: Day(s.Start!.Value), Finish: Day(s.Finish!.Value)))
            .Where(s => s.Finish >= s.Start)
            .OrderBy(s => s.Start)
            .ThenBy(s => s.Finish)
            .ToList();

        var result = new List<SprintInPhase>();
        foreach (var (sprint, start, finish) in dated)
        {
            if (start <= today && today <= finish)
            {
                if (!rhythm.HasPhases)
                {
                    result.Add(new SprintInPhase(sprint, null, start, finish, finish, Left(today, finish)));
                    continue;
                }

                // The next sprint is the first that starts after this one; it decides when development ends.
                var next = dated.Where(o => o.Start > start).Select(o => (DateOnly?)o.Start).FirstOrDefault();
                result.Add(next is { } nextStart && nextStart <= today
                    ? new SprintInPhase(sprint, SprintPhase.Test, start, finish, finish, Left(today, finish))
                    : DevelopmentPhase(sprint, start, finish, next, today));
            }
            else if (rhythm.ReleasingDays is { } days && finish < today && today <= finish.AddDays(days))
            {
                var ends = finish.AddDays(days);
                result.Add(new SprintInPhase(sprint, SprintPhase.Releasing, start, finish, ends, Left(today, ends)));
            }
        }

        return [.. result.OrderBy(s => Order(s.Phase)).ThenBy(s => s.Start).ThenBy(s => s.Sprint.Name, StringComparer.Ordinal)];
    }

    /// <summary>The calendar day of a date Azure DevOps sends at midnight UTC.</summary>
    public static DateOnly Day(DateTimeOffset value) => DateOnly.FromDateTime(value.UtcDateTime);

    /// <summary>
    /// A sprint by name, with the days left until its last day while it runs (<c>Sprint 22, 2 days left</c>): its own dates,
    /// no phase. The name alone before it starts, after it, and without dates.
    /// </summary>
    public static string WithDaysLeft(Sprint sprint, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(sprint);
        if (sprint is not { Start: { } start, Finish: { } finish } || Day(start) > today || Day(finish) < today)
        {
            return sprint.Name;
        }

        var days = Day(finish).DayNumber - today.DayNumber + 1;
        return days == 1 ? $"{sprint.Name}, last day" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{sprint.Name}, {days} days left");
    }

    /// <summary>Today in the user's time zone, from <paramref name="time"/>.</summary>
    public static DateOnly Today(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return DateOnly.FromDateTime(time.GetLocalNow().DateTime);
    }

    // Development lasts until the day before the next sprint starts, or to the sprint's own end when none starts sooner.
    private static SprintInPhase DevelopmentPhase(Sprint sprint, DateOnly start, DateOnly finish, DateOnly? nextStart, DateOnly today)
    {
        var ends = nextStart is { } next && next.AddDays(-1) < finish ? next.AddDays(-1) : finish;
        return new SprintInPhase(sprint, SprintPhase.Development, start, finish, ends, Left(today, ends));
    }

    private static int Left(DateOnly today, DateOnly lastDay) => lastDay.DayNumber - today.DayNumber + 1;

    private static int Order(SprintPhase? phase) => phase switch
    {
        SprintPhase.Releasing => 0,
        SprintPhase.Test => 1,
        SprintPhase.Development or null => 2,
    };
}
