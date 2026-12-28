using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// The words over the calendar: the version of what comes next, large, with what happens to it and when; and a line on the
/// version in test (or releasing) with when production is expected. From the sprints the page shows by itself, so opening
/// an earlier or later one changes nothing. No Avalonia types.
/// </summary>
/// <param name="Version"><c>v2.9.0</c>, or the sprint's name where the profile does not version per sprint.</param>
/// <param name="Event"><c>code freeze in 14 days</c>.</param>
/// <param name="Date"><c>Mon 28 Dec · w53</c>, or null.</param>
/// <param name="Then"><c>v2.8.0 is in test. Prod expected in 7 days, Mon 21 Dec · w52</c>, or null.</param>
public sealed record ReleaseHead(string Version, string Event, string? Date, string? Then)
{
    /// <summary>The head of <paramref name="sections"/>, or null without any.</summary>
    /// <param name="sections">The sprints shown by themselves.</param>
    /// <param name="versioning">The profile's versioning.</param>
    /// <param name="today">Today.</param>
    /// <param name="isProduction">Whether an environment is a production one.</param>
    /// <param name="marksProduction">Whether the profile marks any: without one, which environments test is not known.</param>
    public static ReleaseHead? Of(
        IReadOnlyList<ReleaseSection> sections, VersioningSettings versioning, DateOnly today, Func<string, bool> isProduction, bool marksProduction)
    {
        ArgumentNullException.ThrowIfNull(isProduction);
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(versioning);
        if (sections.Count == 0)
        {
            return null;
        }

        string VersionOf(ReleaseSection section) =>
            section.Entries.FirstOrDefault(e => e.Tag is not null)?.Tag!.Name
            ?? (section.Entries.FirstOrDefault(e => e.Next is not null) is { Next: { } next } ? VersionNames.TagName(versioning.Tag, next.Version) : null)
            ?? (section.Version?.Line is { } line ? ReleaseGroups.LineName(versioning, line) : section.Sprint.Sprint.Name);

        ReleaseEntry? Newest(ReleaseSection section) => section.Entries.FirstOrDefault(e => e.Tag is not null);
        bool IsOnProduction(ReleaseSection section) => Newest(section) is { } newest && ReleaseRowMarks.IsOnProduction(newest, isProduction);

        var freeze = sections
            .Where(s => s.Sprint.Phase == ReleasePhase.Development && s.Dates.KnownFreeze > today)
            .MinBy(s => s.Dates.KnownFreeze);
        if (freeze?.Dates.KnownFreeze is { } day)
        {
            return new ReleaseHead(VersionOf(freeze), $"code freeze {In(day, today)}", ReleaseGroups.DayWithWeek(day), ThenOf(sections, freeze));
        }

        var coming = sections
            .Where(s => s.Sprint.Phase is ReleasePhase.Test or ReleasePhase.Releasing && s.Dates.KnownProd >= today && !IsOnProduction(s))
            .MinBy(s => s.Dates.KnownProd);
        if (coming?.Dates.KnownProd is { } prod)
        {
            return new ReleaseHead(VersionOf(coming), $"Prod expected {In(prod, today)}", ReleaseGroups.DayWithWeek(prod), null);
        }

        var running = sections.FirstOrDefault(s => s.Sprint is { Phase: ReleasePhase.Running, DaysLeft: not null });
        if (running is not null)
        {
            return new ReleaseHead(VersionOf(running), running.Sprint.DaysLeftText!, $"last day {ReleaseGroups.DayWithWeek(running.Dates.Finish)}", null);
        }

        // Nothing ahead: the newest sprint shown, by what is known of it.
        var last = sections[^1];
        return new ReleaseHead(VersionOf(last), last.Sprint.PhaseName ?? last.Sprint.Sprint.Name, null, null);

        // What is true of the version of a sprint in test or releasing; else only the sprint's phase is said.
        string WhereItIs(ReleaseSection section, bool onProduction)
        {
            var inTest = section.Sprint.Phase == ReleasePhase.Test;
            var phase = $"{section.Sprint.Sprint.Name} is {(inTest ? "in its test phase" : "releasing")}.";
            if (!marksProduction || onProduction || Newest(section) is not { } newest)
            {
                return phase;
            }

            bool Has(ReleaseEntry entry, Func<string, bool> where) =>
                entry.Cells.Any(c => where(c.Environment) && c.State is ReleaseCellState.Succeeded or ReleaseCellState.Skipped);
            bool IsComing(Func<string, bool> where) => newest.Cells.Any(c =>
                where(c.Environment) && c.State is ReleaseCellState.Waiting or ReleaseCellState.Queued or ReleaseCellState.Running);
            bool Tests(string environment) => !isProduction(environment);
            if (inTest)
            {
                return Has(newest, Tests) ? $"{VersionOf(section)} is in test."
                    : IsComing(Tests) ? $"{VersionOf(section)} is on its way to test."
                    : phase;
            }

            return Has(newest, _ => true) || IsComing(_ => true) ? $"{VersionOf(section)} is releasing." : phase;
        }

        string? ThenOf(IReadOnlyList<ReleaseSection> all, ReleaseSection headline)
        {
            var other = all.FirstOrDefault(s => s != headline && s.Sprint.Phase == ReleasePhase.Test)
                ?? all.FirstOrDefault(s => s != headline && s.Sprint.Phase == ReleasePhase.Releasing);
            if (other is null)
            {
                return null;
            }

            var onProduction = IsOnProduction(other);
            var said = WhereItIs(other, onProduction);
            return !onProduction && other.Dates.KnownProd is { } expected && expected >= today
                ? $"{said} Prod expected {In(expected, today)}, {ReleaseGroups.DayWithWeek(expected)}"
                : said;
        }
    }

    // "today", "tomorrow", "in 14 days".
    private static string In(DateOnly day, DateOnly today) => (day.DayNumber - today.DayNumber) switch
    {
        <= 0 => "today",
        1 => "tomorrow",
        var days => $"in {days} days",
    };
}
