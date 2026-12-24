using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// A sprint's code freeze and expected Prod day, from the iterations' dates and the profile's <c>release</c> section:
/// plain functions over calendar days (as "Sprints" reads them: <see cref="SprintPhaseRules.Day"/>).
/// <list type="bullet">
/// <item><b>Freeze</b>: the day the next sprint (by start date) starts, when it starts inside this sprint (after its first
/// day, on or before its last): the same moment <see cref="SprintPhaseRules"/> puts it in test. Otherwise the
/// <c>release.freezeFallback</c> weekday of its last week (the seven days ending on its last day), but never before its
/// first day: a sprint shorter than a week whose weekday falls before it freezes on its first day.</item>
/// <item><b>Expected Prod</b>: the first <c>release.prodDay</c> after its last day.</item>
/// </list>
/// With the section but without its values: Monday of the last week, and Monday (<see cref="DefaultFreezeWeekday"/>,
/// <see cref="DefaultProdDay"/>). Without the section the team has not said: the days are then only what the versions are
/// matched with, and nothing shows them (<see cref="SprintDates.KnownFreeze"/>, <see cref="SprintDates.KnownProd"/>).
/// </summary>
public static class ReleaseDates
{
    /// <summary>The freeze weekday of a sprint's last week when <c>release.freezeFallback</c> is left out.</summary>
    public const DayOfWeek DefaultFreezeWeekday = DayOfWeek.Monday;

    /// <summary>The Prod weekday when <c>release.prodDay</c> is left out.</summary>
    public const DayOfWeek DefaultProdDay = DayOfWeek.Monday;

    private const string FallbackSuffix = "-of-last-week";

    /// <summary>The freeze weekday <paramref name="release"/> names (<c>monday-of-last-week</c>), or <see cref="DefaultFreezeWeekday"/>.</summary>
    public static DayOfWeek FreezeWeekday(ReleaseRhythm? release) =>
        release?.FreezeFallback is { } fallback
        && fallback.EndsWith(FallbackSuffix, StringComparison.OrdinalIgnoreCase)
        && TryWeekday(fallback[..^FallbackSuffix.Length], out var day)
            ? day
            : DefaultFreezeWeekday;

    /// <summary>The Prod weekday <paramref name="release"/> names (<c>monday</c>), or <see cref="DefaultProdDay"/>.</summary>
    public static DayOfWeek ProdWeekday(ReleaseRhythm? release) =>
        release?.ProdDay is { } name && TryWeekday(name, out var day) ? day : DefaultProdDay;

    /// <summary>
    /// The freeze of a sprint from <paramref name="start"/> to <paramref name="finish"/>: <paramref name="nextStart"/> (the
    /// next sprint's first day) when it falls after <paramref name="start"/> and on or before <paramref name="finish"/>,
    /// else <paramref name="fallback"/> in the last week, never before <paramref name="start"/>.
    /// </summary>
    public static DateOnly Freeze(DateOnly start, DateOnly finish, DateOnly? nextStart, DayOfWeek fallback)
    {
        if (nextStart is { } next && next > start && next <= finish)
        {
            return next;
        }

        var day = WeekdayOfLastWeek(finish, fallback);
        return day < start ? start : day;
    }

    /// <summary>The <paramref name="day"/> in the seven days ending on <paramref name="finish"/>.</summary>
    public static DateOnly WeekdayOfLastWeek(DateOnly finish, DayOfWeek day) =>
        finish.AddDays(-(((int)finish.DayOfWeek - (int)day + 7) % 7));

    /// <summary>The first <paramref name="day"/> after <paramref name="finish"/> (never <paramref name="finish"/> itself).</summary>
    public static DateOnly ExpectedProd(DateOnly finish, DayOfWeek day)
    {
        var ahead = ((int)day - (int)finish.DayOfWeek + 7) % 7;
        return finish.AddDays(ahead == 0 ? 7 : ahead);
    }

    /// <summary>
    /// Every dated sprint of <paramref name="sprints"/> with its freeze and expected Prod day, in freeze order (then start).
    /// Sprints without both dates, or ending before they start, are left out, as <see cref="SprintPhaseRules"/> does.
    /// </summary>
    public static IReadOnlyList<SprintDates> Of(IEnumerable<Sprint> sprints, ReleaseRhythm? release)
    {
        ArgumentNullException.ThrowIfNull(sprints);
        var dated = sprints
            .Where(s => s.Start is not null && s.Finish is not null)
            .Select(s => (Sprint: s, Start: SprintPhaseRules.Day(s.Start!.Value), Finish: SprintPhaseRules.Day(s.Finish!.Value)))
            .Where(s => s.Finish >= s.Start)
            .OrderBy(s => s.Start)
            .ThenBy(s => s.Finish)
            .ToList();
        var freeze = FreezeWeekday(release);
        var prod = ProdWeekday(release);
        return [.. dated
            .Select(s =>
            {
                var next = dated.Where(o => o.Start > s.Start).Select(o => (DateOnly?)o.Start).FirstOrDefault();
                return new SprintDates(s.Sprint, s.Start, s.Finish, Freeze(s.Start, s.Finish, next, freeze), ExpectedProd(s.Finish, prod), release is not null);
            })
            .OrderBy(s => s.Freeze)
            .ThenBy(s => s.Start)];
    }

    private static bool TryWeekday(string name, out DayOfWeek day) =>
        Enum.TryParse(name.Trim(), ignoreCase: true, out day) && Enum.IsDefined(day) && !name.Trim().All(char.IsAsciiDigit);
}

/// <summary>A dated sprint with its freeze and expected Prod day. Part of the slice's public contract.</summary>
/// <param name="Sprint">The sprint.</param>
/// <param name="Start">Its first day.</param>
/// <param name="Finish">Its last day.</param>
/// <param name="Freeze">Its code freeze, to match versions with; what is shown is <see cref="KnownFreeze"/>.</param>
/// <param name="ExpectedProd">When it is expected in production; what is shown is <see cref="KnownProd"/>.</param>
/// <param name="HasRhythm">Whether the profile has a <c>release</c> section, so that the two days are the team's and no guess.</param>
public sealed record SprintDates(Sprint Sprint, DateOnly Start, DateOnly Finish, DateOnly Freeze, DateOnly ExpectedProd, bool HasRhythm = true)
{
    /// <summary>Its code freeze; null when the profile has no release rhythm.</summary>
    public DateOnly? KnownFreeze => HasRhythm ? Freeze : null;

    /// <summary>When it is expected in production; null when the profile has no release rhythm.</summary>
    public DateOnly? KnownProd => HasRhythm ? ExpectedProd : null;
}
