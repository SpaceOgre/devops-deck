using System.Globalization;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// What the Releases page lists: one group per shown sprint (<see cref="ReleaseSprints"/>), each headed by its phase, days
/// left, version line (derived ones "expected"), its dates with ISO weeks and a small timeline, with the line's tags as
/// rows, newest patch first, each with one cell per environment (<see cref="EnvironmentLine"/>), then one "next" row for what
/// is not tagged yet, then the hotfixes on older lines tagged during the sprint. Plain functions.
/// <list type="bullet">
/// <item>A tagged line's next row is its next patch, on its release branch since its newest tag (only when the profile
/// names <c>versioning.releaseBranch</c>).</item>
/// <item>The line after the newest <c>x.y.0</c> (an expected sprint's) has the main branch since that tag as its next row,
/// the coming <c>x.y.0</c>, expected at the sprint's freeze; a line further ahead has a next row with its expected day and
/// nothing to read yet.</item>
/// <item>A patch of an older line whose own sprint is not shown is listed under the shown sprint whose line's window holds
/// it (<see cref="VersionRanges.EarlierWindow"/>: from the <c>x.y.0</c> before the line's to the line's own, or to now for
/// the coming one): the window the line's contents check for ports, so the two never disagree. Consecutive lines' windows
/// meet, so among consecutive shown lines every dated patch has one place.</item>
/// <item>A group shows its newest <see cref="ShownTags"/> tags and its newest <see cref="ShownTags"/> hotfixes; the rest
/// behind "Show N older".</item>
/// <item>A sprint without a line (the profile does not version per sprint, or nothing could be derived) lists the tags
/// dated within its days, newest first, and no next row.</item>
/// </list>
/// </summary>
public static class ReleaseGroups
{
    /// <summary>How a day is written in a header: <c>Mon 14 Dec</c>.</summary>
    public const string DayFormat = "ddd d MMM";

    /// <summary>How many tags of a line (and how many hotfixes) a group shows before "Show N older".</summary>
    public const int ShownTags = 5;

    /// <summary>What hides the older versions of a group again.</summary>
    public const string FewerText = "Show fewer versions";

    /// <summary><c>Show 4 older versions</c>.</summary>
    public static string OlderText(int hidden) => hidden == 1 ? "Show 1 older version" : $"Show {hidden} older versions";

    /// <summary>Whether a group has more than it shows at first.</summary>
    public static bool HasOlder(ReleaseSection section)
    {
        ArgumentNullException.ThrowIfNull(section);
        return section.Entries.Count(e => e.Tag is not null) > ShownTags || section.Hotfixes.Count > ShownTags;
    }

    /// <summary>The groups, in the shown sprints' order.</summary>
    /// <param name="shown">The sprints shown (<see cref="ReleaseSprints.Shown"/>).</param>
    /// <param name="versions">Each sprint's line.</param>
    /// <param name="tags">The version tags.</param>
    /// <param name="environments">The cells' environments, in promotion order.</param>
    /// <param name="deployments">What the runs read say of the deployments.</param>
    /// <param name="versioning">The profile's versioning.</param>
    /// <param name="deploymentsRead">Whether the deployments were read (a tag with no attempt is then marked "no deploy run").</param>
    /// <param name="production">What is known of production (a slipped release's note names it), or null.</param>
    /// <param name="now">Now (main's window ends here; a tag younger than <see cref="LineReleases.NotYetFor"/> is "not yet").</param>
    public static IReadOnlyList<ReleaseSection> Build(
        IReadOnlyList<ReleaseSprint> shown,
        IReadOnlyList<SprintVersion> versions,
        IReadOnlyList<VersionTag> tags,
        IReadOnlyList<string> environments,
        VersionDeployments deployments,
        VersioningSettings versioning,
        bool deploymentsRead = false,
        ProductionAttempts? production = null,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(environments);
        ArgumentNullException.ThrowIfNull(deployments);
        ArgumentNullException.ThrowIfNull(versioning);
        var at = now ?? DateTimeOffset.MaxValue;
        ReleaseEntry EntryOf(VersionTag tag, VersionLine? olderLine = null) => ReleaseGroups.EntryOf(tag, environments, deployments, deploymentsRead, at, olderLine);

        var newestStart = tags.Where(t => t.Version.IsLineStart).MaxBy(t => t.Version);
        var lineOf = shown.ToDictionary(
            s => s.Sprint.Id,
            s => versions.FirstOrDefault(v => v.Dates.Sprint.Id == s.Sprint.Id));
        var hotfixes = OlderLineHotfixes(shown, lineOf, tags, at);
        var sections = new List<ReleaseSection>(shown.Count);
        foreach (var sprint in shown)
        {
            var version = lineOf[sprint.Sprint.Id];
            var entries = new List<ReleaseEntry>();
            if (version?.Line is { } line)
            {
                entries.AddRange(VersionRules.OfLine(tags, line).Select(t => EntryOf(t)));
                if (NextOf(line, tags, versioning, newestStart, version) is { } next)
                {
                    entries.Add(new ReleaseEntry(null, [], next));
                }
            }
            else
            {
                entries.AddRange(VersionRules.NewestFirst(tags.Where(t => t.Day is { } d && d >= sprint.Dates.Start && d <= sprint.Dates.Finish))
                    .Select(t => EntryOf(t)));
            }

            IReadOnlyList<ReleaseEntry> older = hotfixes.TryGetValue(sprint.Sprint.Id, out var list)
                ? [.. VersionRules.NewestFirst(list).Select(t => EntryOf(t, t.Version.Line))]
                : [];
            sections.Add(new ReleaseSection(sprint, version, entries, older, NoteOf(sprint, version, versioning, production)));
        }

        return sections;
    }

    /// <summary>The row of one tag, also of one that no shown sprint has.</summary>
    /// <param name="tag">The tag.</param>
    /// <param name="environments">The environments it has a cell for, in promotion order.</param>
    /// <param name="deployments">What the runs read say of the versions.</param>
    /// <param name="deploymentsRead">Whether they were read: until then nothing is said of its runs.</param>
    /// <param name="now">Now.</param>
    /// <param name="olderLine">For a hotfix on an older line, that line.</param>
    public static ReleaseEntry EntryOf(
        VersionTag tag, IReadOnlyList<string> environments, VersionDeployments deployments, bool deploymentsRead, DateTimeOffset now, VersionLine? olderLine = null)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(environments);
        ArgumentNullException.ThrowIfNull(deployments);
        return new(
            tag,
            [.. environments.Select(e => EnvironmentLine.Of(tag.Version, tag.Date, e, deployments))],
            null,
            deploymentsRead && environments.Count > 0
                ? LineReleases.NewsOf(tag.Version, tag.Date, environments, deployments.Attempts, deployments.Coverage ?? Complete(environments), now)
                : RunNews.Ran,
            olderLine);
    }

    /// <summary>
    /// The patches of older lines to list under a shown sprint: those of a line no shown sprint has, in the window of the
    /// sprint's own line (<see cref="WindowOf"/>, the window its contents check for ports). By sprint id.
    /// </summary>
    public static IReadOnlyDictionary<Guid, List<VersionTag>> OlderLineHotfixes(
        IReadOnlyList<ReleaseSprint> shown,
        IReadOnlyDictionary<Guid, SprintVersion?> lineOf,
        IReadOnlyCollection<VersionTag> tags,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(lineOf);
        ArgumentNullException.ThrowIfNull(tags);
        var shownLines = lineOf.Values.Where(v => v?.Line is not null).Select(v => v!.Line!.Value).ToHashSet();
        var result = new Dictionary<Guid, List<VersionTag>>();
        foreach (var sprint in shown)
        {
            if (lineOf.GetValueOrDefault(sprint.Sprint.Id)?.Line is { } line)
            {
                var patches = WindowOf(line, tags, now).Patches.Where(t => !shownLines.Contains(t.Version.Line)).ToList();
                if (patches.Count > 0)
                {
                    result[sprint.Sprint.Id] = patches;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// A line's window for older lines' patches: its <c>x.y.0</c>'s range when tagged, the main branch's next range for the
    /// line just after the newest <c>x.y.0</c>, else none (<see cref="VersionRanges.EarlierWindow"/>).
    /// </summary>
    public static PatchWindow WindowOf(VersionLine line, IReadOnlyCollection<VersionTag> tags, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Any(t => t.Version == line.Start))
        {
            return VersionRanges.Of(line.Start, tags) is { } range ? VersionRanges.EarlierWindow(range, tags, now) : PatchWindow.None;
        }

        var newest = tags.Where(t => t.Version.IsLineStart).MaxBy(t => t.Version);
        return newest is not null && line.Major == newest.Version.Major && line.Minor == newest.Version.Minor + 1
            ? VersionRanges.EarlierWindow(new VersionRange(RangeEnd.OfTag(newest), RangeEnd.OfBranch("main"), null, IsMain: true), tags, now)
            : PatchWindow.None;
    }

    // Without a coverage, the rules alone: every environment read as far back as needed.
    private static RunsCoverage Complete(IReadOnlyList<string> environments) =>
        new(environments.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(e => e, _ => DateTimeOffset.MinValue, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// The not-yet-tagged version of <paramref name="line"/>: its next patch on its release branch when the line has
    /// tags; the coming <c>x.y.0</c> on the main branch for the line just after the newest one (expected at
    /// <paramref name="sprint"/>'s freeze); for an expected line further ahead, its <c>x.y.0</c> with the expected day and
    /// no range yet; null otherwise.
    /// </summary>
    public static NextVersion? NextOf(
        VersionLine line,
        IReadOnlyCollection<VersionTag> tags,
        VersioningSettings versioning,
        VersionTag? newestStart,
        SprintVersion? sprint = null)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(versioning);
        var newest = tags.Where(t => t.Version.Line == line).MaxBy(t => t.Version);
        if (newest is not null)
        {
            return VersionRanges.NextOnReleaseBranch(line, tags, versioning) is { } range
                ? new NextVersion(new VersionNumber(line.Major, line.Minor, newest.Version.Patch + 1), range, null)
                : null;
        }

        var expectedOn = sprint is { IsExpected: true } ? sprint.Dates.KnownFreeze : null;
        if (newestStart is { } start
            && line.Major == start.Version.Major && line.Minor == start.Version.Minor + 1
            && VersionRanges.NextOnMain(tags, versioning) is { } main)
        {
            return new NextVersion(line.Start, main, expectedOn);
        }

        if (sprint is { IsExpected: true } && (newestStart is null || line > newestStart.Version.Line))
        {
            var after = line.Minor > 0 ? VersionNames.TagName(versioning.Tag, new VersionNumber(line.Major, line.Minor - 1, 0)) : null;
            return new NextVersion(line.Start, null, expectedOn, after);
        }

        return null;
    }

    /// <summary>
    /// A group's header: <c>Sprint 23 · test · 5 days left · v2.8</c> (<c>v2.9 expected</c>, or no version); without phases
    /// <c>Sprint 23, 5 days left · v2.8</c>.
    /// </summary>
    public static string Title(ReleaseSection section, VersioningSettings versioning)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(versioning);
        var title = section.Sprint.PhaseName is { } phase ? $"{section.Sprint.Sprint.Name} · {phase}" : section.Sprint.Sprint.Name;
        if (section.Sprint.DaysLeftText is { } left)
        {
            title += section.Sprint.PhaseName is null ? $", {left}" : $" · {left}";
        }

        return section.Version?.Line is { } line
            ? $"{title} · {LineName(versioning, line)}{(section.Version.IsExpected ? " expected" : string.Empty)}"
            : title;
    }

    /// <summary>
    /// The line under a group's header, every day with its ISO week: <c>freeze Mon 14 Dec · w51 · Prod expected Mon 21 Dec ·
    /// w52</c>; an ended sprint <c>ended …</c> first, a planned one <c>starts …</c>. Without a release rhythm only the
    /// sprint's own days: <c>ended …</c>, <c>starts …</c>, <c>last day …</c>.
    /// </summary>
    public static string DatesLine(ReleaseSection section)
    {
        ArgumentNullException.ThrowIfNull(section);
        var dates = section.Sprint.Dates;
        if (dates is not { KnownFreeze: { } freeze, KnownProd: { } prod })
        {
            return section.Sprint.Phase switch
            {
                ReleasePhase.Ended or ReleasePhase.NotOnProduction => $"ended {DayWithWeek(dates.Finish)}",
                ReleasePhase.Planned => $"starts {DayWithWeek(dates.Start)}",
                ReleasePhase.Releasing or ReleasePhase.Test or ReleasePhase.Development or ReleasePhase.Running => $"last day {DayWithWeek(dates.Finish)}",
            };
        }

        var freezeAndProd = $"freeze {DayWithWeek(freeze)} · Prod expected {DayWithWeek(prod)}";
        return section.Sprint.Phase switch
        {
            ReleasePhase.Ended or ReleasePhase.NotOnProduction => $"ended {DayWithWeek(dates.Finish)} · {freezeAndProd}",
            ReleasePhase.Planned => $"starts {DayWithWeek(dates.Start)} · {freezeAndProd}",
            ReleasePhase.Releasing or ReleasePhase.Test or ReleasePhase.Development or ReleasePhase.Running => freezeAndProd,
        };
    }

    /// <summary>A slipped release's line, naming every production environment it has not reached: <c>v2.8 has not reached Prod: …</c>; null for any other sprint.</summary>
    public static string? NoteOf(ReleaseSprint sprint, SprintVersion? version, VersioningSettings versioning, ProductionAttempts? production)
    {
        ArgumentNullException.ThrowIfNull(sprint);
        ArgumentNullException.ThrowIfNull(versioning);
        if (sprint.Phase != ReleasePhase.NotOnProduction || version?.Line is not { } line)
        {
            return null;
        }

        var missing = production?.Missing(line) ?? [];
        var where = missing.Count > 0 ? WordText.Join(missing) : "production";
        var start = VersionNames.TagName(versioning.Tag, line.Start);
        var expected = sprint.Dates.KnownProd is { } prod ? $", though it was expected {DayWithWeek(prod)}" : string.Empty;
        return $"{LineName(versioning, line)} has not reached {where}: no deployment of {start} or a later version succeeded there "
            + $"in the runs read{expected}. It stays here until one does.";
    }

    /// <summary>A line as its tags start it, without the patch: <c>v2.8</c> for <c>v{major}.{minor}.{patch}</c>.</summary>
    public static string LineName(VersioningSettings versioning, VersionLine line)
    {
        ArgumentNullException.ThrowIfNull(versioning);
        var prefix = VersionNames.LiteralPrefix(versioning.Tag);
        return $"{prefix}{line}";
    }

    /// <summary><c>Mon 14 Dec</c>.</summary>
    public static string Day(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);

    /// <summary><c>Mon 28 Dec · w53</c>: the day and its ISO 8601 week.</summary>
    public static string DayWithWeek(DateOnly day) =>
        string.Create(CultureInfo.InvariantCulture, $"{Day(day)} · w{ISOWeek.GetWeekOfYear(day.ToDateTime(TimeOnly.MinValue))}");

    /// <summary>
    /// A sprint's days from its first to its expected Prod day, each with its part (development before the freeze, test
    /// from the freeze to its last day, release after it), its marks (start, freeze, end, expected Prod) and whether it
    /// is <paramref name="today"/>. Without a release rhythm: its own days, first to last, with no part.
    /// </summary>
    public static IReadOnlyList<TimelineDay> Timeline(SprintDates dates, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(dates);
        var days = new List<TimelineDay>();
        for (var day = dates.Start; day <= (dates.KnownProd ?? dates.Finish); day = day.AddDays(1))
        {
            var part = dates.KnownFreeze is not { } freeze ? TimelinePart.None : day < freeze ? TimelinePart.Development : day <= dates.Finish ? TimelinePart.Test : TimelinePart.Release;
            var marks = new List<string>(2);
            if (day == dates.Start)
            {
                marks.Add("start");
            }

            if (day == dates.KnownFreeze)
            {
                marks.Add("freeze");
            }

            if (day == dates.Finish)
            {
                marks.Add("last day");
            }

            if (day == dates.KnownProd)
            {
                marks.Add("Prod expected");
            }

            if (day == today)
            {
                marks.Add("today");
            }

            var tip = marks.Count == 0 ? DayWithWeek(day) : $"{DayWithWeek(day)}: {string.Join(", ", marks)}";
            days.Add(new TimelineDay(day, part, day == dates.Start || day == dates.KnownFreeze || day == dates.Finish || day == dates.KnownProd, day == today, tip));
        }

        return days;
    }

    /// <summary>The line in place of a group's rows when it has none, or null.</summary>
    public static string? EmptyText(ReleaseSection section, VersioningSettings versioning)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(versioning);
        if (section.Entries.Count > 0 || section.Hotfixes.Count > 0)
        {
            return null;
        }

        return section.Version switch
        {
            { Line: { } line, IsExpected: true } => $"{LineName(versioning, line)} is not tagged yet, and nothing is on its way to it.",
            { Line: { } line } => $"No tag of {LineName(versioning, line)} was found.",
            not null when section.Dates.HasRhythm => "No version could be worked out for this sprint: no x.y.0 tag falls near any sprint's freeze.",
            not null => "No version could be worked out for this sprint: no x.y.0 tag could be matched to a sprint.",
            null => "No version tag was set during this sprint.",
        };
    }
}

/// <summary>A shown sprint and its rows.</summary>
/// <param name="Sprint">The sprint, its dates and its phase.</param>
/// <param name="Version">Its version line, or null when the profile does not version per sprint.</param>
/// <param name="Entries">Its rows: tags newest first, then the next one.</param>
/// <param name="Hotfixes">Patches of older lines tagged during it, newest first.</param>
/// <param name="Note">A slipped release's line (<see cref="ReleaseGroups.NoteOf"/>), or null.</param>
public sealed record ReleaseSection(
    ReleaseSprint Sprint,
    SprintVersion? Version,
    IReadOnlyList<ReleaseEntry> Entries,
    IReadOnlyList<ReleaseEntry> Hotfixes,
    string? Note = null)
{
    /// <summary>Its dates.</summary>
    public SprintDates Dates => Sprint.Dates;
}

/// <summary>A row: a tagged version with its cells, or the next version not yet tagged.</summary>
/// <param name="Tag">The tag, or null for the next version.</param>
/// <param name="Cells">One per environment (none for the next version).</param>
/// <param name="Next">The next version, or null for a tag.</param>
/// <param name="RunNews">What the runs read say when none deployed the tag (<see cref="LineReleases.NewsOf"/>; only once they are read).</param>
/// <param name="OlderLine">For a hotfix on an older line, that line; else null.</param>
public sealed record ReleaseEntry(VersionTag? Tag, IReadOnlyList<EnvironmentLine> Cells, NextVersion? Next, RunNews RunNews = RunNews.Ran, VersionLine? OlderLine = null)
{
    /// <summary>The row's key: the tag's name, or <c>next:2.8.1</c>.</summary>
    public string Key => Tag?.Name ?? $"next:{Next!.Version}";
}

/// <summary>A version that is not tagged yet: what its branch has since the last tag, when it can be told.</summary>
/// <param name="Version">The version it will be.</param>
/// <param name="Range">Its branch since the last tag, or null when the version before it is not tagged either.</param>
/// <param name="ExpectedOn">The day it is expected to be tagged (its sprint's freeze), or null.</param>
/// <param name="After">The version it will follow (<c>v2.9.0</c>) when it has no range yet, else null.</param>
public sealed record NextVersion(VersionNumber Version, VersionRange? Range, DateOnly? ExpectedOn, string? After = null)
{
    /// <summary>The branch it is on (<c>release/2.8</c>, <c>main</c>), or empty without a range.</summary>
    public string Branch => Range?.To.Branch ?? string.Empty;
}

/// <summary>Which part of a sprint a day is in.</summary>
public enum TimelinePart
{
    /// <summary>Before the freeze.</summary>
    Development,

    /// <summary>From the freeze to the last day.</summary>
    Test,

    /// <summary>After the last day, to the expected Prod day.</summary>
    Release,

    /// <summary>A day of a sprint whose team has no release rhythm: no part.</summary>
    None,
}

/// <summary>One day of a sprint's timeline.</summary>
/// <param name="Day">The day.</param>
/// <param name="Part">Its part.</param>
/// <param name="IsMark">Whether it is the start, the freeze, the last day or the expected Prod day.</param>
/// <param name="IsToday">Whether it is today.</param>
/// <param name="ToolTip">The day with its week and marks: <c>Mon 14 Dec · w51: freeze, today</c>.</param>
public sealed record TimelineDay(DateOnly Day, TimelinePart Part, bool IsMark, bool IsToday, string ToolTip)
{
    public bool IsTest => Part == TimelinePart.Test;

    public bool IsRelease => Part == TimelinePart.Release;
}
