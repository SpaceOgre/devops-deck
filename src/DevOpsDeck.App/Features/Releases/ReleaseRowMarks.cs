namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// What a version row says beside its cells: the coloured edge of a version on its way, in its sprint's phase colour, and
/// the line after the name. Plain functions.
/// </summary>
public static class ReleaseRowMarks
{
    /// <summary>
    /// The phase whose colour marks the row's edge, or null for none. A version is on its way when it is the coming
    /// <c>x.y.0</c> of the sprint in development, when a deployment of it waits, is queued or runs, or when it is the newest
    /// tag of a line in test or releasing that some production environment does not have yet.
    /// </summary>
    /// <param name="entry">The row.</param>
    /// <param name="section">Its sprint.</param>
    /// <param name="isNewest">Whether it is the newest tag of the sprint's line.</param>
    /// <param name="isProduction">Whether an environment is a production one.</param>
    public static CalendarPhase? Edge(ReleaseEntry entry, ReleaseSection section, bool isNewest, Func<string, bool> isProduction)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(isProduction);
        var phase = section.Sprint.Phase;
        CalendarPhase? colour = phase switch
        {
            ReleasePhase.Development or ReleasePhase.Planned => CalendarPhase.Development,
            ReleasePhase.Test or ReleasePhase.NotOnProduction => CalendarPhase.Test,
            ReleasePhase.Releasing => CalendarPhase.Release,
            ReleasePhase.Running => CalendarPhase.Running,
            ReleasePhase.Ended => null,
        };
        if (entry.Next is { } next)
        {
            return next.Range is { IsMain: true } && phase is ReleasePhase.Development or ReleasePhase.Running ? colour : null;
        }

        if (entry.Cells.Any(c => c.State is ReleaseCellState.Waiting or ReleaseCellState.Queued or ReleaseCellState.Running))
        {
            return colour;
        }

        if (!isNewest || phase is not (ReleasePhase.Test or ReleasePhase.Releasing))
        {
            return null;
        }

        return IsOnProduction(entry, isProduction) ? null : colour;
    }

    /// <summary>Whether every production environment has <paramref name="entry"/>'s version, or went past it.</summary>
    public static bool IsOnProduction(ReleaseEntry entry, Func<string, bool> isProduction)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(isProduction);
        var production = entry.Cells.Where(c => isProduction(c.Environment)).ToList();
        return production.Count > 0 && production.All(c => c.State is ReleaseCellState.Succeeded or ReleaseCellState.Skipped);
    }

    /// <summary>
    /// The line after the name: <c>tagged Mon 14 Dec</c> (<c>tagged today</c>), for a version in test or releasing that is
    /// on its way with when production is expected; for the next version <see cref="ReleaseWords.NextText"/>, naming the
    /// freeze of the sprint in development.
    /// </summary>
    public static string Metadata(ReleaseEntry entry, CalendarPhase? edge, ReleaseSection section, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(section);
        if (entry.Tag is { } tag)
        {
            var tagged = tag.Day is not { } day ? "tagged" : day == today ? "tagged today" : $"tagged {ReleaseGroups.Day(day)}";
            var coming = edge is not null && section.Sprint.Phase is ReleasePhase.Test or ReleasePhase.Releasing
                && section.Dates.KnownProd is { } prod && prod >= today
                    ? $" · Prod expected {ReleaseGroups.Day(prod)}"
                    : string.Empty;
            return tagged + ReleaseWords.RunNewsText(entry.RunNews) + coming;
        }

        return entry.Next! is { Range: { IsMain: true } range, ExpectedOn: { } freeze } next && section.Sprint.Phase == ReleasePhase.Development
            ? $"next · {next.Branch} since {range.From.Name} · freeze {ReleaseGroups.DayWithWeek(freeze)}"
            : ReleaseWords.NextText(entry.Next!);
    }
}

/// <summary>What a row shows beside what its entry says.</summary>
/// <param name="Edge">Its edge's colour (<see cref="ReleaseRowMarks.Edge"/>).</param>
/// <param name="Metadata">The line after its name.</param>
/// <param name="Headers">The environments, for the tone of "now".</param>
/// <param name="NowUnknown">The environments where "now" is not said (<see cref="EnvironmentHistory.IsNowUnknown"/>).</param>
public sealed record ReleaseRowContext(
    CalendarPhase? Edge, string Metadata, IReadOnlyList<EnvironmentHeader> Headers, IReadOnlySet<string> NowUnknown);
