using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// Which sprints the Releases page shows and in which phase. Plain functions over the sprints' dates
/// (<see cref="ReleaseDates"/>), the Sprints slice's relevant sprints (<see cref="SprintPhaseRules.Relevant"/>) and the
/// deployments' attempts.
/// <list type="bullet">
/// <item><b>The relevant sprints</b> (releasing, test, development), but a sprint in development whose freeze day has come
/// is in <b>test</b>: with no next sprint starting inside it, the freeze is <c>release.freezeFallback</c>'s weekday, and the
/// Sprints contract would keep it in development to its last day.</item>
/// <item><b>A release whose production deploy slipped</b>: a sprint that ended more than <c>releasingDays</c> ago, whose
/// line has a tag, stays (<see cref="ReleasePhase.NotOnProduction"/>) until its <c>x.y.0</c> or a later version has
/// succeeded on <b>every</b> production environment the runs read show anything for (<see cref="ProductionAttempts"/>).
/// When that cannot be told (no environment the cells show is marked production, or none has a deployment read) no
/// sprint is kept, and <see cref="ProductionAttempts.Why"/> says so on the page.</item>
/// <item><b>Opened on demand</b>, by sprint id: "Show an earlier sprint" opens the nearest sprint not shown that starts
/// before the first relevant one (so sprints between a slipped one and the current ones are reachable), "Show a later
/// sprint" the nearest not shown after the last; from the data already read. Ended ones are
/// <see cref="ReleasePhase.Ended"/>, the others <see cref="ReleasePhase.Planned"/>. Kept by id, so a slipped group coming
/// or going never moves or closes what was opened.</item>
/// </list>
/// Without a release rhythm in the profile a relevant sprint has no phase (<see cref="ReleasePhase.Running"/>), and one that is
/// over counts as slipped from the day after its last.
/// Ordered ended, not on production, releasing, test, development (or running), planned, each by start.
/// </summary>
public static class ReleaseSprints
{
    /// <summary>The sprints to show (see the class).</summary>
    /// <param name="dates">Every dated sprint (<see cref="ReleaseLists.SprintDates"/>).</param>
    /// <param name="relevant">The relevant sprints (<see cref="SprintPhaseRules.Relevant"/>).</param>
    /// <param name="versions">Each sprint's line (empty unless <c>perSprint</c>).</param>
    /// <param name="tags">The version tags.</param>
    /// <param name="production">What is known of the production environments, or null when it cannot be told.</param>
    /// <param name="today">Today.</param>
    /// <param name="releasingDays">How long a sprint stays releasing after its last day.</param>
    /// <param name="opened">The sprints opened on demand, by id.</param>
    public static ShownSprints Shown(
        IReadOnlyList<SprintDates> dates,
        IReadOnlyList<SprintInPhase> relevant,
        IReadOnlyList<SprintVersion> versions,
        IReadOnlyCollection<VersionTag> tags,
        ProductionAttempts? production,
        DateOnly today,
        int releasingDays,
        IReadOnlyCollection<Guid>? opened = null)
    {
        ArgumentNullException.ThrowIfNull(dates);
        ArgumentNullException.ThrowIfNull(relevant);
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(tags);
        var ordered = dates.OrderBy(d => d.Start).ThenBy(d => d.Finish).ToList();
        var shown = new Dictionary<Guid, ReleaseSprint>();
        foreach (var sprint in relevant)
        {
            if (ordered.FirstOrDefault(d => d.Sprint.Id == sprint.Sprint.Id) is { } day)
            {
                shown[day.Sprint.Id] = PhaseOf(sprint, day, today);
            }
        }

        // The anchor: the relevant sprints (not a slipped one, not an opened one).
        int first, last;
        if (shown.Count > 0)
        {
            first = ordered.FindIndex(d => shown.ContainsKey(d.Sprint.Id));
            last = ordered.FindLastIndex(d => shown.ContainsKey(d.Sprint.Id));
        }
        else
        {
            // Nothing relevant: around today, the first sprint starting after it on the later side.
            first = ordered.FindIndex(d => d.Start > today);
            first = first < 0 ? ordered.Count : first;
            last = first - 1;
        }

        if (production is { IsKnown: true })
        {
            foreach (var day in ordered.Where(d => !shown.ContainsKey(d.Sprint.Id) && d.Finish.AddDays(Math.Max(0, releasingDays)) < today))
            {
                if (versions.FirstOrDefault(v => v.Dates.Sprint.Id == day.Sprint.Id) is { Line: { } line }
                    && tags.Any(t => t.Version.Line == line)
                    && production.Missing(line).Count > 0)
                {
                    shown[day.Sprint.Id] = new ReleaseSprint(day, ReleasePhase.NotOnProduction, null, IsOpened: false);
                }
            }
        }

        foreach (var id in opened ?? [])
        {
            if (ordered.FirstOrDefault(d => d.Sprint.Id == id) is { } day)
            {
                shown.TryAdd(id, Opened(day, today));
            }
        }

        var before = Enumerable.Range(0, Math.Min(first, ordered.Count)).Where(i => !shown.ContainsKey(ordered[i].Sprint.Id)).ToList();
        var after = Enumerable.Range(last + 1, Math.Max(0, ordered.Count - last - 1)).Where(i => !shown.ContainsKey(ordered[i].Sprint.Id)).ToList();
        var (openedEarlier, openedLater) = OpenedAt();
        return new ShownSprints(
            [.. shown.Values.OrderBy(s => Order(s.Phase)).ThenBy(s => s.Dates.Start).ThenBy(s => s.Dates.Sprint.Name, StringComparer.Ordinal)],
            MoreEarlier: before.Count,
            MoreLater: after.Count,
            NextEarlier: before.Count > 0 ? ordered[before[^1]].Sprint.Id : null,
            NextLater: after.Count > 0 ? ordered[after[0]].Sprint.Id : null)
        {
            OpenedEarlier = openedEarlier,
            OpenedLater = openedLater,
        };

        // What was opened on each side of the relevant sprints. One that is relevant by now is none of them; one that lies
        // between them (they need not follow each other) is on the side where the page has it: the ended ones first.
        (OpenedSprints Earlier, OpenedSprints Later) OpenedAt()
        {
            var isRelevant = relevant.Select(s => s.Sprint.Id).ToHashSet();
            var sides = ordered
                .Select((d, i) => (d.Sprint.Id, IsEarlier: i < first || (i <= last && d.Finish < today)))
                .Where(d => opened?.Contains(d.Id) == true && !isRelevant.Contains(d.Id))
                .ToLookup(d => d.IsEarlier, d => d.Id);
            return (Side(true), Side(false));

            OpenedSprints Side(bool isEarlier) => new([.. sides[isEarlier]], sides[isEarlier].Count(id => shown[id].IsOpened));
        }
    }

    /// <summary>
    /// A relevant sprint's phase on the Releases page: the Sprints contract's, except that development ends on the freeze
    /// day (<see cref="SprintDates.Freeze"/>), also when no next sprint starts inside it. Days left: development's up to the
    /// day before the freeze, test's to the sprint's last day, releasing's as the contract counts them; today included.
    /// </summary>
    public static ReleaseSprint PhaseOf(SprintInPhase sprint, SprintDates dates, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(sprint);
        ArgumentNullException.ThrowIfNull(dates);
        return sprint.Phase switch
        {
            SprintPhase.Releasing => new ReleaseSprint(dates, ReleasePhase.Releasing, sprint.DaysLeft, IsOpened: false),
            SprintPhase.Test => new ReleaseSprint(dates, ReleasePhase.Test, Left(today, dates.Finish), IsOpened: false),
            SprintPhase.Development => today >= dates.Freeze
                ? new ReleaseSprint(dates, ReleasePhase.Test, Left(today, dates.Finish), IsOpened: false)
                : new ReleaseSprint(dates, ReleasePhase.Development, Left(today, dates.Freeze.AddDays(-1)), IsOpened: false),
            null => new ReleaseSprint(dates, ReleasePhase.Running, sprint.DaysLeft, IsOpened: false),
        };
    }

    private static ReleaseSprint Opened(SprintDates dates, DateOnly today) =>
        new(dates, dates.Finish < today ? ReleasePhase.Ended : ReleasePhase.Planned, null, IsOpened: true);

    private static int Left(DateOnly today, DateOnly lastDay) => Math.Max(1, lastDay.DayNumber - today.DayNumber + 1);

    private static int Order(ReleasePhase phase) => phase switch
    {
        ReleasePhase.Ended => 0,
        ReleasePhase.NotOnProduction => 1,
        ReleasePhase.Releasing => 2,
        ReleasePhase.Test => 3,
        ReleasePhase.Development or ReleasePhase.Running => 4,
        ReleasePhase.Planned => 5,
    };
}

/// <summary>A sprint's phase as the Releases page shows it.</summary>
public enum ReleasePhase
{
    /// <summary>Ended, opened on demand.</summary>
    Ended,

    /// <summary>Ended past its releasing days, and no version of its line (or a later one) reached production.</summary>
    NotOnProduction,

    /// <summary>Ended, within its releasing days.</summary>
    Releasing,

    /// <summary>Active, from its freeze day.</summary>
    Test,

    /// <summary>Active, before its freeze day.</summary>
    Development,

    /// <summary>Not started, opened on demand.</summary>
    Planned,

    /// <summary>Active, for a team whose profile has no release rhythm: no phase.</summary>
    Running,
}

/// <summary>A sprint the Releases page shows.</summary>
/// <param name="Dates">The sprint with its freeze and expected Prod day.</param>
/// <param name="Phase">Its phase today.</param>
/// <param name="DaysLeft">The days left in an active or releasing phase, today included; null otherwise.</param>
/// <param name="IsOpened">Whether it was opened on demand (Show an earlier / later sprint).</param>
public sealed record ReleaseSprint(SprintDates Dates, ReleasePhase Phase, int? DaysLeft, bool IsOpened)
{
    public Sprint Sprint => Dates.Sprint;

    /// <summary><c>development</c>, <c>test</c>, <c>releasing</c>, <c>not on production yet</c>, <c>ended</c>, <c>planned</c>; null for a running sprint of a team without phases.</summary>
    public string? PhaseName => Phase switch
    {
        ReleasePhase.Ended => "ended",
        ReleasePhase.NotOnProduction => "not on production yet",
        ReleasePhase.Releasing => "releasing",
        ReleasePhase.Test => "test",
        ReleasePhase.Development => "development",
        ReleasePhase.Running => null,
        ReleasePhase.Planned => "planned",
    };

    /// <summary><c>3 days left</c>, <c>last day</c>, or null without days left.</summary>
    public string? DaysLeftText => DaysLeft switch
    {
        null => null,
        <= 1 => "last day",
        { } days => $"{days} days left",
    };
}

/// <summary>The sprints shown, and how many more could be opened on each side.</summary>
/// <param name="Sprints">The sprints, in the page's order.</param>
/// <param name="MoreEarlier">How many dated sprints not shown start before the first relevant one.</param>
/// <param name="MoreLater">How many dated sprints not shown start after the last relevant one.</param>
/// <param name="NextEarlier">The one "Show an earlier sprint" opens (the nearest of them), or null.</param>
/// <param name="NextLater">The one "Show a later sprint" opens, or null.</param>
public sealed record ShownSprints(IReadOnlyList<ReleaseSprint> Sprints, int MoreEarlier, int MoreLater, Guid? NextEarlier = null, Guid? NextLater = null)
{
    /// <summary>What was opened before the relevant sprints.</summary>
    public OpenedSprints OpenedEarlier { get; init; } = OpenedSprints.None;

    /// <summary>What was opened after them.</summary>
    public OpenedSprints OpenedLater { get; init; } = OpenedSprints.None;

    /// <summary><c>Hide the earlier sprint</c>, <c>Hide earlier sprints</c>, or null when hiding would take none away.</summary>
    public string? HideEarlierText => OpenedEarlier.HideText("earlier");

    /// <summary><c>Hide the later sprint</c>, <c>Hide later sprints</c>, or null.</summary>
    public string? HideLaterText => OpenedLater.HideText("later");
}

/// <summary>The sprints opened at one end.</summary>
/// <param name="Ids">What hiding them forgets: also one that a slipped release shows for now, so it does not come back once that is over.</param>
/// <param name="Count">How many of them go from the page then.</param>
public sealed record OpenedSprints(IReadOnlyList<Guid> Ids, int Count)
{
    public static OpenedSprints None { get; } = new([], 0);

    internal string? HideText(string side) => Count switch
    {
        0 => null,
        1 => $"Hide the {side} sprint",
        _ => $"Hide {side} sprints",
    };
}

/// <summary>
/// What the deployments read say about production. A release is on production once its <c>x.y.0</c> or a later version
/// succeeded on every production environment that has a deployment among the runs read (<see cref="Environments"/>); one
/// with none read cannot be told and is named in <see cref="Unread"/>. Not known at all (<see cref="IsKnown"/> false, then
/// <see cref="Why"/>) when no environment the cells show is marked <c>production</c>, or none has a deployment read.
/// </summary>
/// <param name="Environments">The production environments checked, in promotion order.</param>
/// <param name="Attempts">The attempts on them.</param>
/// <param name="Unread">The production environments with no deployment among the runs read (not checked).</param>
public sealed record ProductionAttempts(IReadOnlyList<string> Environments, IReadOnlyList<EnvironmentAttempt> Attempts, IReadOnlyList<string> Unread)
{
    /// <summary>The production environments among <paramref name="environments"/> (the profile's <c>production: true</c>) and the attempts on them.</summary>
    public static ProductionAttempts Of(ConnectionProfile profile, IReadOnlyList<string> environments, IEnumerable<EnvironmentAttempt> attempts)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(environments);
        ArgumentNullException.ThrowIfNull(attempts);
        var production = environments.Where(profile.IsProduction).ToList();
        var there = attempts.Where(a => production.Contains(a.Environment, StringComparer.OrdinalIgnoreCase)).ToList();
        var read = production.Where(e => there.Any(a => string.Equals(a.Environment, e, StringComparison.OrdinalIgnoreCase))).ToList();
        return new ProductionAttempts(read, there, [.. production.Except(read, StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>Whether anything can be told: a production environment has a deployment among the runs read.</summary>
    public bool IsKnown => Environments.Count > 0;

    /// <summary>
    /// The production environments where neither <paramref name="line"/>'s <c>x.y.0</c> nor a later version succeeded, in
    /// promotion order (empty: it is on production).
    /// </summary>
    public IReadOnlyList<string> Missing(VersionLine line) =>
        [.. Environments.Where(e => !Attempts.Any(a => string.Equals(a.Environment, e, StringComparison.OrdinalIgnoreCase)
            && a.State == DeployAttemptState.Succeeded && a.Version >= line.Start))];

    /// <summary>
    /// The page's line on what it cannot tell, or null: no production environment among the cells', none with a deployment
    /// read, or some without one (not checked).
    /// </summary>
    public string? Why => (Environments.Count, Unread.Count) switch
    {
        (0, 0) => "No environment the cells show is marked production in the profile, so a release that has not reached production is not kept on the page.",
        (0, _) => $"Nothing was deployed to {WordText.Join(Unread, "or")} in the runs read, so a release that has not reached production is not kept on the page.",
        (_, > 0) => $"{WordText.Join(Unread)} {(Unread.Count == 1 ? "has" : "have")} no deployment in the runs read, so {(Unread.Count == 1 ? "it is" : "they are")} not checked for releases that have not reached production.",
        _ => null,
    };
}
