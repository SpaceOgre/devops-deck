using System.Globalization;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.Phone.Sprints;

/// <summary>
/// Where a sprint is, in words that are true for every team. What a team calls the weeks of a sprint (test, releasing) is
/// in the desktop app's profile, which the phone does not have, so it says no more than the dates do.
/// </summary>
public static class SprintWords
{
    /// <summary>The sprints that hold <paramref name="today"/>, by their start.</summary>
    public static IReadOnlyList<SprintInPhase> Current(IReadOnlyList<Sprint> sprints, DateOnly today) =>
        [.. SprintPhaseRules.Relevant(sprints, today, releasingDays: 0)
            .Select(s => s with { PhaseEnds = s.Finish, DaysLeft = s.Finish.DayNumber - today.DayNumber + 1 })
            .OrderBy(s => s.Start)
            .ThenBy(s => s.Sprint.Name, StringComparer.Ordinal)];

    /// <summary>The sprints that have not begun, the next one first; those without dates are last.</summary>
    public static IReadOnlyList<Sprint> Coming(IReadOnlyList<Sprint> sprints, DateOnly today) =>
        [.. BacklogRules.Shown(sprints, today).Where(s => SprintPhaseRules.Day(s.Start!.Value) > today),
            .. sprints.Where(s => s.Start is null || s.Finish is null).OrderBy(s => s.Name, StringComparer.Ordinal)];

    /// <summary>The sprints that are over, the last one first.</summary>
    public static IReadOnlyList<Sprint> Earlier(IReadOnlyList<Sprint> sprints, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(sprints);
        return [.. sprints
            .Where(s => s.Start is not null && s.Finish is { } finish && SprintPhaseRules.Day(finish) < today)
            .OrderByDescending(s => s.Finish)
            .ThenByDescending(s => s.Start)];
    }

    /// <summary>What is shown first: the current sprint that began last, else the next one, else the last one.</summary>
    public static Sprint? First(IReadOnlyList<Sprint> sprints, DateOnly today) =>
        Current(sprints, today) is [.., var current] ? current.Sprint
        : Coming(sprints, today).FirstOrDefault(s => s.Start is not null && s.Finish is not null) ?? (Earlier(sprints, today) is [var last, ..] ? last : null);

    /// <summary><c>14 days left, to 1 Jan</c> of one that is current, <c>Ended 11 Dec</c>, <c>Starts 4 Jan, to 22 Jan</c>, <c>No dates</c>.</summary>
    public static string Line(Sprint sprint, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(sprint);
        return Current([sprint], today) is [var current] ? $"{WordText.Capital(current.DaysLeftText)}{(current.DaysLeft > 1 ? $", to {Date(current.Finish)}" : null)}"
            : sprint is not { Start: { } start, Finish: { } finish } ? "No dates"
            : SprintPhaseRules.Day(finish) < today ? $"Ended {Date(SprintPhaseRules.Day(finish))}"
            : $"Starts {Date(SprintPhaseRules.Day(start))}, to {Date(SprintPhaseRules.Day(finish))}";
    }

    /// <summary>The same beside a sprint's name in a list: <c>current, 14 days left</c>, <c>starts 4 Jan</c>, <c>ended 11 Dec</c>.</summary>
    public static string Beside(Sprint sprint, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(sprint);
        return Current([sprint], today) is [var current] ? $"current, {current.DaysLeftText}"
            : sprint is not { Start: { } start, Finish: { } finish } ? "no dates"
            : SprintPhaseRules.Day(finish) < today ? $"ended {Date(SprintPhaseRules.Day(finish))}"
            : $"starts {Date(SprintPhaseRules.Day(start))}";
    }

    private static string Date(DateOnly day) => day.ToString("d MMM", CultureInfo.InvariantCulture);
}
