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
    public static ReleaseHead? Of(
        IReadOnlyList<ReleaseSection> sections, VersioningSettings versioning, DateOnly today, Func<string, bool> isProduction)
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

        string? ThenOf(IReadOnlyList<ReleaseSection> all, ReleaseSection headline)
        {
            var other = all.FirstOrDefault(s => s != headline && s.Sprint.Phase == ReleasePhase.Test)
                ?? all.FirstOrDefault(s => s != headline && s.Sprint.Phase == ReleasePhase.Releasing);
            if (other is null)
            {
                return null;
            }

            // A version is in test or releasing only once it is tagged and until it is on production; else only its sprint is.
            var onProduction = IsOnProduction(other);
            var inTest = other.Sprint.Phase == ReleasePhase.Test;
            var said = !onProduction && Newest(other) is not null
                ? $"{VersionOf(other)} is {(inTest ? "in test" : "releasing")}."
                : $"{other.Sprint.Sprint.Name} is {(inTest ? "in its test phase" : "releasing")}.";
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
