using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>A part of a sprint on the calendar.</summary>
public enum CalendarPhase
{
    /// <summary>Before the freeze.</summary>
    Development,

    /// <summary>From the freeze to the last day.</summary>
    Test,

    /// <summary>After the last day, to the expected Prod day.</summary>
    Release,

    /// <summary>A sprint of a team without a release rhythm: its own days, no part.</summary>
    Running,
}

/// <summary>
/// What the Releases page's calendar draws, worked out from the sprints the page shows by itself and, for the
/// environments, from the deploy targets' states. Days are counted from <see cref="First"/>'s local midnight, so a place
/// is a number and drawing only scales it. A word that does not fit where it goes is left out by the drawing; every fact
/// is in a tooltip and in the <c>Said</c> text, so nothing is in colour or in a word that may be left out alone. No bar is
/// drawn where nothing is known: an environment's history reaches back to the runs read, and ends where a target's
/// running version is not known. No Avalonia types.
/// </summary>
/// <param name="First">The first day drawn.</param>
/// <param name="Days">How many days the sprints (and today) take.</param>
/// <param name="Today">Now, in days from <paramref name="First"/>.</param>
/// <param name="TodayText"><c>today, 14 Dec</c>.</param>
/// <param name="Sprints">One row per sprint.</param>
/// <param name="Environments">One row per environment.</param>
public sealed record ReleaseCalendar(
    DateOnly First,
    double Days,
    double Today,
    string TodayText,
    IReadOnlyList<CalendarSprint> Sprints,
    IReadOnlyList<CalendarEnvironment> Environments)
{
    /// <summary>The most environments the calendar is unfolded with by itself.</summary>
    public const int UnfoldedEnvironments = 6;

    /// <summary>Everything the calendar says, in one text (its accessible name).</summary>
    public string Said => string.Join(' ', Sprints.Select(s => s.Said).Concat(Environments.Select(e => e.Said)));

    /// <summary>
    /// Whether this one can stay in <paramref name="later"/>'s place: it says the same and today's place has moved by less
    /// than an hour. What is drawn then stays, with what a tap or a screen reader is on.
    /// </summary>
    public bool StandsFor(ReleaseCalendar later)
    {
        ArgumentNullException.ThrowIfNull(later);
        return later.Said == Said && later.Today - Today < 1.0 / 24;
    }

    /// <summary>The Mondays up to <paramref name="days"/> days in, which may be further than <see cref="Days"/>.</summary>
    public IEnumerable<CalendarWeek> Weeks(double days)
    {
        var first = First.AddDays((8 - (int)First.DayOfWeek) % 7);
        for (var monday = first; monday.DayNumber - First.DayNumber < days; monday = monday.AddDays(7))
        {
            var week = System.Globalization.ISOWeek.GetWeekOfYear(monday.ToDateTime(TimeOnly.MinValue));
            var day = monday.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
            yield return new CalendarWeek(monday.DayNumber - First.DayNumber, $"w{week} · {day}", day);
        }
    }

    /// <summary>
    /// The calendar of <paramref name="sections"/> (the sprints the page shows by itself) and of
    /// <paramref name="environments"/>; null when there is no sprint to draw.
    /// </summary>
    /// <param name="sections">The sprints shown by themselves, with their tags.</param>
    /// <param name="environments">The environments to draw, in promotion order (none without deploy targets).</param>
    /// <param name="targets">The counted targets' states (<see cref="ReleaseAttempts.Counted"/>); empty when not read.</param>
    /// <param name="versioning">The profile's versioning.</param>
    /// <param name="now">Now.</param>
    /// <param name="zone">The zone days are read in.</param>
    public static ReleaseCalendar? Of(
        IReadOnlyList<ReleaseSection> sections,
        IReadOnlyList<string> environments,
        IReadOnlyList<TargetDeployments> targets,
        VersioningSettings versioning,
        DateTimeOffset now,
        TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(environments);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(versioning);
        ArgumentNullException.ThrowIfNull(zone);
        if (sections.Count == 0)
        {
            return null;
        }

        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        var today = DateOnly.FromDateTime(local);
        var first = sections.Min(s => s.Dates.Start);
        first = today < first ? today : first;
        var last = sections.Max(s => s.Dates.KnownProd ?? s.Dates.Finish);
        last = today > last ? today : last;
        var scale = new Scale(first, zone);
        return new ReleaseCalendar(
            first,
            last.DayNumber - first.DayNumber + 1,
            scale.At(now),
            $"today, {today.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture)}",
            [.. sections.Select(s => SprintOf(s, versioning, scale, today))],
            [.. environments.Select(e => CalendarEnvironment.Of(e, [.. targets.Where(t => string.Equals(t.Target.Environment, e, StringComparison.OrdinalIgnoreCase))], scale, now))]);
    }

    private static CalendarSprint SprintOf(ReleaseSection section, VersioningSettings versioning, Scale scale, DateOnly today)
    {
        var sprint = section.Sprint;
        var dates = sprint.Dates;
        var line = section.Version?.Line is { } version ? ReleaseGroups.LineName(versioning, version) : null;
        var name = line is null ? sprint.Sprint.Name : $"{sprint.Sprint.Name} ({line})";
        var parts = new List<CalendarPart>(3);
        var said = new List<string>(4);

        void Part(CalendarPhase phase, string word, DateOnly from, DateOnly to, params string[] words)
        {
            if (to < from)
            {
                return;
            }

            // By its own days: a sprint is releasing before its release part starts.
            var isNow = from <= today && today <= to;
            var days = from == to ? ReleaseGroups.DayWithWeek(from) : $"{ReleaseGroups.DayWithWeek(from)} to {ReleaseGroups.DayWithWeek(to)}";
            var text = $"{word}{(isNow ? " (now)" : string.Empty)} {days}";
            said.Add(text);
            parts.Add(new CalendarPart(phase, scale.Start(from), scale.Start(to.AddDays(1)), isNow, words, $"{name}: {text}") { First = from, Last = to });
        }

        if (dates is { KnownFreeze: { } freeze, KnownProd: { } prod })
        {
            Part(CalendarPhase.Development, "development", dates.Start, freeze.AddDays(-1), "Development", "Dev");
            Part(CalendarPhase.Test, "test", freeze, dates.Finish, "Test");
            Part(CalendarPhase.Release, "release", dates.Finish.AddDays(1), prod, "Release", "Rel.");
            said.Add($"freeze {ReleaseGroups.DayWithWeek(freeze)}");
            said.Add($"Prod expected {ReleaseGroups.DayWithWeek(prod)}");
        }
        else
        {
            var left = sprint.DaysLeftText;
            Part(CalendarPhase.Running, "sprint", dates.Start, dates.Finish, left is null ? [] : [left]);
            if (left is not null)
            {
                said.Add(left);
            }
        }

        var note = sprint.Phase is ReleasePhase.NotOnProduction or ReleasePhase.Ended or ReleasePhase.Planned ? sprint.PhaseName : null;
        if (note is not null)
        {
            said.Add(note);
        }

        var tags = section.Entries
            .Where(e => e.Tag is { Date: not null })
            .Select(e => e.Tag!)
            .OrderBy(t => t.Date)
            .Select(t => new CalendarTag(scale.At(t.Date!.Value), $"{t.Name} tagged {ReleaseGroups.Day(scale.DayOf(t.Date!.Value))}") { Name = t.Name, Day = scale.DayOf(t.Date!.Value) })
            .ToList();
        said.AddRange(tags.Select(t => t.Tip));
        return new CalendarSprint(
            line,
            sprint.Sprint.Name,
            parts,
            dates.KnownFreeze is { } day ? scale.Start(day) : null,
            tags,
            $"{(line is null ? sprint.Sprint.Name : $"{line} {sprint.Sprint.Name}")}: {string.Join(", ", said)}.")
        {
            FreezeDay = dates.KnownFreeze,
            ProdDay = dates.KnownProd,
            DaysLeft = dates.KnownFreeze is null ? sprint.DaysLeftText : null,
            Note = note,
        };
    }

    /// <summary>Days from a first day, read in one zone.</summary>
    internal sealed record Scale(DateOnly First, TimeZoneInfo Zone)
    {
        public double Start(DateOnly day) => day.DayNumber - First.DayNumber;

        public double At(DateTimeOffset time)
        {
            var local = TimeZoneInfo.ConvertTime(time, Zone).DateTime;
            return Start(DateOnly.FromDateTime(local)) + local.TimeOfDay.TotalDays;
        }

        public DateOnly DayOf(DateTimeOffset time) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, Zone).DateTime);
    }
}

/// <summary>A Monday on the line of dates.</summary>
/// <param name="At">Its place, in days.</param>
/// <param name="Full"><c>w50 · 7 Dec</c>.</param>
/// <param name="Brief"><c>7 Dec</c>.</param>
public sealed record CalendarWeek(double At, string Full, string Brief);

/// <summary>A sprint's row.</summary>
/// <param name="Line">Its version line (<c>v2.8</c>), or null.</param>
/// <param name="Sprint">Its name.</param>
/// <param name="Parts">Its phases, in order.</param>
/// <param name="Freeze">Where the freeze line goes, or null.</param>
/// <param name="Tags">Its version tags, oldest first.</param>
/// <param name="Said">All of it in words.</param>
public sealed record CalendarSprint(
    string? Line, string Sprint, IReadOnlyList<CalendarPart> Parts, double? Freeze, IReadOnlyList<CalendarTag> Tags, string Said)
{
    /// <summary>The day of the code freeze; null for a team without a release rhythm.</summary>
    public DateOnly? FreezeDay { get; init; }

    /// <summary>The day Prod is expected; null for a team without a release rhythm.</summary>
    public DateOnly? ProdDay { get; init; }

    /// <summary><c>5 days left</c>, for a sprint without a release rhythm that runs.</summary>
    public string? DaysLeft { get; init; }

    /// <summary>What is said of a sprint that is past, ahead or not on production; null for any other.</summary>
    public string? Note { get; init; }
}

/// <summary>A phase of a sprint.</summary>
/// <param name="Phase">Which.</param>
/// <param name="From">Where it starts, in days.</param>
/// <param name="To">Where it ends.</param>
/// <param name="IsNow">Whether it is the phase the sprint is in: drawn solid.</param>
/// <param name="Words">What to write in it, the longest first; the first that fits is drawn.</param>
/// <param name="Tip">All of it in words.</param>
public sealed record CalendarPart(CalendarPhase Phase, double From, double To, bool IsNow, IReadOnlyList<string> Words, string Tip)
{
    /// <summary>Its first day.</summary>
    public DateOnly First { get; init; }

    /// <summary>Its last day.</summary>
    public DateOnly Last { get; init; }
}

/// <summary>A version tag on a sprint's row, a diamond.</summary>
public sealed record CalendarTag(double At, string Tip)
{
    /// <summary>The tag's name.</summary>
    public required string Name { get; init; }

    /// <summary>The day it was tagged.</summary>
    public DateOnly Day { get; init; }
}

/// <summary>What one target of an environment ran or runs.</summary>
/// <param name="App">The target's app.</param>
/// <param name="Name">The version or branch (<c>v2.8.0</c>, <c>main</c>).</param>
/// <param name="Label">The same as it is told: a branch with its commit (<c>main @ 4c1d9e2</c>).</param>
/// <param name="OnlyParts">The parts it took, where it took only some and they were not all there before; else empty.</param>
public sealed record CalendarRun(string App, string Name, string Label, IReadOnlyList<string> OnlyParts)
{
    /// <summary><c>Only API and Web</c>, or null when it has all of it.</summary>
    public string? OnlyText => OnlyParts.Count == 0 ? null : $"Only {WordText.Join(OnlyParts)}";

    internal string Noted(string what) => OnlyParts.Count == 0 ? what : $"{what} ({string.Join(", ", OnlyParts)} only)";
}

/// <summary>What the targets of an environment run, together.</summary>
public closed record CalendarRunning;

/// <summary>Every target runs the same: one version or build, and the same parts of it.</summary>
public sealed record RunningAlike(CalendarRun Run) : CalendarRunning;

/// <summary>The targets run different things, or different parts.</summary>
/// <param name="Apps">What each runs, in the profile's order.</param>
public sealed record RunningApart(IReadOnlyList<CalendarRun> Apps) : CalendarRunning
{
    /// <summary>The version or branch they all have, where they differ only in commit or parts; else null.</summary>
    public string? Name => Apps.Select(a => a.Name).Distinct(StringComparer.Ordinal).Count() == 1 ? Apps[0].Name : null;

    /// <summary>Whether only the parts differ: the version or the build is the same.</summary>
    public bool IsOfParts => Apps.Select(a => a.Label).Distinct(StringComparer.Ordinal).Count() == 1;
}

/// <summary>What runs there is not known.</summary>
public sealed record RunningUnknown : CalendarRunning;

/// <summary>What ran on an environment between two moments.</summary>
/// <param name="From">From when, in days.</param>
/// <param name="To">Until when.</param>
/// <param name="Running">What ran; never <see cref="RunningUnknown"/>, as no bar is drawn for that.</param>
/// <param name="IsNow">Whether it runs now: drawn solid.</param>
/// <param name="IsVersion">Whether it is a version of a tag.</param>
/// <param name="Tip">All of it in words.</param>
public sealed record CalendarSpan(double From, double To, CalendarRunning Running, bool IsNow, bool IsVersion, string Tip)
{
    /// <summary>The version or branch every target ran, with the parts where only some; null when they ran different ones.</summary>
    public string? Word => Running switch
    {
        RunningAlike alike => alike.Run.Noted(alike.Run.Name),
        RunningApart or RunningUnknown => null,
    };

    /// <summary>The day it was first there; earlier than <see cref="From"/> says when it is before the calendar.</summary>
    public DateOnly Since { get; init; }

    /// <summary>The day it was replaced; today while it runs.</summary>
    public DateOnly Until { get; init; }

    /// <summary>Whether it got there on <see cref="Since"/>, and was not perhaps there before.</summary>
    public bool IsSinceKnown { get; init; }
}

/// <summary>A deployment that did not succeed, on an environment's row.</summary>
/// <param name="At">When, in days.</param>
/// <param name="Status">Its colour and shape (<see cref="DeploymentPresenter.FailedStatus"/>: a timeout is not a fault).</param>
/// <param name="What"><c>v2.8.0 failed on web</c>.</param>
/// <param name="When">The time of it.</param>
public sealed record CalendarMark(double At, StatusKind Status, string What, string When)
{
    /// <summary>All of it in words.</summary>
    public string Tip => $"{What}, {When}";
}

/// <summary>What waits, is queued, deploys or failed on an environment, after today.</summary>
/// <param name="Text"><c>v2.8.0 waits</c>.</param>
/// <param name="Status">Its colour and its shape.</param>
public sealed record CalendarNote(string Text, StatusKind Status);

/// <summary>An environment's row.</summary>
/// <param name="Environment">Its name.</param>
/// <param name="Running">What runs there now.</param>
/// <param name="Spans">What ran when, oldest first.</param>
/// <param name="Failures">The failed attempts that no success came after.</param>
/// <param name="Since"><c>since 9 Dec</c>, or null when what runs is not known.</param>
/// <param name="Note">What is on its way or failed, or null.</param>
/// <param name="Said">All of it in words.</param>
public sealed record CalendarEnvironment(
    string Environment,
    CalendarRunning Running,
    IReadOnlyList<CalendarSpan> Spans,
    IReadOnlyList<CalendarMark> Failures,
    string? Since,
    CalendarNote? Note,
    string Said)
{
    /// <summary>The version or branch every target runs, with the parts where only some; null when they run different ones or it is not known.</summary>
    public string? Runs => Spans.Count > 0 && Spans[^1] is { IsNow: true } now ? now.Word : null;

    internal static CalendarEnvironment Of(string environment, IReadOnlyList<TargetDeployments> targets, ReleaseCalendar.Scale scale, DateTimeOffset now)
    {
        // A run that could not be read may have deployed anything: no history is claimed then.
        var known = targets.Count > 0 && targets.All(t => t.UnknownRuns.Count == 0);
        var spans = known ? SpansOf(environment, targets, scale, now) : [];
        var current = spans.Count > 0 && spans[^1].Span.IsNow ? spans[^1] : null;
        var since = current is { IsSinceKnown: true } ? $"since {ReleaseGroups.Day(scale.DayOf(current.Since)).Split(' ', 2)[1]}" : null;
        var failures = targets
            .Where(t => t.Failed is { State: DeployStageState.Failed } failed && !failed.IsRejected)
            .Select(t => (t, Failed: t.Failed!))
            .Where(f => scale.At(f.Failed.Time) >= 0)
            .Select(f => new CalendarMark(
                scale.At(f.Failed.Time),
                DeploymentPresenter.FailedStatus(f.Failed),
                $"{f.Failed.Label} {DeploymentPresenter.FailedWord(f.Failed)}{On(f.t, targets)}",
                ReleaseWords.TimeOf(f.Failed.Time)))
            .ToList();
        var note = NoteOf(targets);
        var said = new List<string>();
        said.Add(current is null ? "what runs there is not known" : since is null ? $"runs {current.State}" : $"runs {current.State} {since}");
        if (note is not null)
        {
            said.Add(note.Text);
        }

        said.AddRange(failures.Select(f => f.Tip));
        if (spans.Count > (current is null ? 0 : 1))
        {
            said.Add("before: " + string.Join("; ", spans.Where(s => s != current).Select(s => s.Span.Tip)));
        }

        return new CalendarEnvironment(
            environment,
            current?.Span.Running ?? new RunningUnknown(),
            [.. spans.Select(s => s.Span)],
            failures,
            since,
            note,
            $"{environment}: {string.Join(". ", said)}.");
    }

    // A branch build is named by its branch: the commit is in the label.
    private static string Word(Deployment deployment) =>
        deployment.Version is null && deployment.Label.IndexOf(" @ ", StringComparison.Ordinal) is var at and > 0
            ? deployment.Label[..at]
            : deployment.Label;

    private static string On(TargetDeployments target, IReadOnlyList<TargetDeployments> all) => all.Count > 1 ? $" on {target.Target.App}" : string.Empty;

    private sealed record Told(CalendarSpan Span, string State, DateTimeOffset Since, bool IsSinceKnown);

    private sealed record Run(DateTimeOffset From, DateTimeOffset To, string State, CalendarRunning What, bool IsVersion, DateTimeOffset Since, bool IsSinceKnown);

    // What every target ran, moment by moment (EnvironmentHistory). A time at which one target's is not known is left out,
    // and so is the time up to now when what a target runs now is not known.
    private static List<Told> SpansOf(string environment, IReadOnlyList<TargetDeployments> targets, ReleaseCalendar.Scale scale, DateTimeOffset now)
    {
        var histories = targets.Select(t => (Target: t, Held: EnvironmentHistory.Of(t, now))).ToList();
        var bounds = histories.SelectMany(h => h.Held.SelectMany(x => new[] { x.From, x.To })).Distinct().Order().ToList();
        var isNowKnown = targets.All(t => t.Current is not null);
        var runs = new List<Run>();
        for (var i = 0; i + 1 < bounds.Count; i++)
        {
            var (from, to) = (bounds[i], bounds[i + 1]);
            var states = histories
                .Select(h => (h.Target, Held: h.Held.FirstOrDefault(x => x.From <= from && x.To >= to)))
                .ToList();
            if ((to == now && !isNowKnown) || states.Any(s => s.Held is null))
            {
                continue;
            }

            var apps = states.Select(s => RunOf(s.Target, s.Held!.Run)).ToList();
            var same = apps.Select(a => a.Noted(a.Label)).Distinct(StringComparer.Ordinal).Count() == 1;
            var state = same ? apps[0].Noted(apps[0].Label) : string.Join(", ", apps.Select(a => $"{a.App}: {a.Noted(a.Label)}"));
            CalendarRunning what = same ? new RunningAlike(apps[0]) : new RunningApart(apps);
            var follows = runs.Count > 0 && runs[^1].To == from;
            if (follows && runs[^1].State == state)
            {
                // The same again (a rerun, or another target's change): one bar, since when it first was there.
                runs[^1] = runs[^1] with { To = to };
                continue;
            }

            var isSinceKnown = follows || states.Where(s => s.Held!.From == from).All(s => s.Held!.IsSinceKnown);
            runs.Add(new Run(from, to, state, what, same && states[0].Held!.Run.Version is not null, from, isSinceKnown));
        }

        // Cut to the calendar's days only now: a time before them still says since when.
        var spans = new List<Told>();
        foreach (var run in runs)
        {
            var (start, end) = (Math.Max(0, scale.At(run.From)), scale.At(run.To));
            if (end <= 0 || end <= start)
            {
                continue;
            }

            var isNow = run.To == now;
            var since = ReleaseGroups.Day(scale.DayOf(run.Since));
            var until = isNow ? "now" : ReleaseGroups.Day(scale.DayOf(run.To));
            var tip = $"{run.State} on {environment}, {(run.IsSinceKnown ? string.Empty : "at least from ")}{since} to {until}";
            var span = new CalendarSpan(start, end, run.What, isNow, run.IsVersion, tip)
            {
                Since = scale.DayOf(run.Since),
                Until = scale.DayOf(run.To),
                IsSinceKnown = run.IsSinceKnown,
            };
            spans.Add(new Told(span, run.State, run.Since, run.IsSinceKnown));
        }

        return spans;
    }

    // What a success left on its target: the version or build, and the parts when it took some of one not there before.
    private static CalendarRun RunOf(TargetDeployments target, Deployment success) => new(
        target.Target.App,
        Word(success),
        success.Label,
        success.OnlyParts is { Count: > 0 } parts && ReleaseAttempts.WholeOf(success, target.History) is null ? parts : []);

    // What matters most next: something waiting or deploying that is newer than the last failure, else the failure, else
    // what is queued. A superseded deployment and one that only may come here are left out.
    private static CalendarNote? NoteOf(IReadOnlyList<TargetDeployments> targets)
    {
        var incoming = targets
            .SelectMany(t => t.Incoming
                .Where(d => d.MayGoTo is null && t.Superseded.All(s => !ReferenceEquals(s.Deployment, d)))
                .Select(d => (t, d)))
            .ToList();
        var live = incoming
            .Where(i => i.d.State is DeployStageState.Waiting or DeployStageState.Running)
            .OrderBy(i => i.d.State == DeployStageState.Waiting ? 0 : 1)
            .ThenByDescending(i => i.d.QueuedAt)
            .Cast<(TargetDeployments t, Deployment d)?>()
            .FirstOrDefault();
        var failed = targets
            .Where(t => t.Failed is { State: DeployStageState.Failed } f && !f.IsRejected)
            .Select(t => (t, d: t.Failed!))
            .OrderByDescending(f => f.d.QueuedAt)
            .Cast<(TargetDeployments t, Deployment d)?>()
            .FirstOrDefault();
        if (live is { } on && (failed is not { } before || on.d.QueuedAt > before.d.QueuedAt))
        {
            return Waiting(on);
        }

        if (failed is { } f)
        {
            return new CalendarNote($"{Word(f.d)} {DeploymentPresenter.FailedWord(f.d)}{On(f.t, targets)}", DeploymentPresenter.FailedStatus(f.d));
        }

        var queued = incoming
            .Where(i => i.d.State == DeployStageState.Queued)
            .OrderByDescending(i => i.d.QueuedAt)
            .Cast<(TargetDeployments t, Deployment d)?>()
            .FirstOrDefault();
        return queued is { } next ? new CalendarNote($"{Word(next.d)} queued{On(next.t, targets)}", StatusKind.Running) : null;

        CalendarNote Waiting((TargetDeployments t, Deployment d) i) => i.d.State == DeployStageState.Waiting
            ? new CalendarNote($"{Word(i.d)} waits{On(i.t, targets)}", StatusKind.Waiting)
            : new CalendarNote($"{Word(i.d)} deploying{On(i.t, targets)}", StatusKind.Running);
    }
}
