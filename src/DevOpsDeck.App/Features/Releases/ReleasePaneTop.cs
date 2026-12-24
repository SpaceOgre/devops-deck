using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// What a version's pane shows above its contents (<see cref="ReleaseDetailViewModel.Top"/>): when it was tagged, what needs
/// attention first, and More. The actions and their checks are the pane's.
/// </summary>
public sealed class ReleasePaneTop : ObservableObject
{
    private readonly ReleaseDetailViewModel _pane;
    private readonly IReleaseDetailHost _host;

    internal ReleasePaneTop(ReleaseDetailViewModel pane, IReleaseDetailHost host)
    {
        (_pane, _host) = (pane, host);
        pane.ContentsLoad.PropertyChanged += (_, _) => RefreshRead();
    }

    /// <summary><c>Tagged Mon 14 Dec 08:05 UTC</c>; null for a next version.</summary>
    public string? Tagged => _pane.Selected?.Tag is not { } tag ? null
        : tag.Date is { } date ? $"Tagged {ReleaseDetailViewModel.TimeOf(date)}" : "Tagged (date not read)";

    /// <summary>What kind of tag it is, for the tagged line's tooltip.</summary>
    public string? TagKind => _pane.Selected?.Tag is not { } tag ? null : tag.IsAnnotated ? "An annotated tag" : "A lightweight tag";

    /// <summary>The first eight characters of the tagged commit; null for a next version.</summary>
    public string? Commit => _pane.Selected?.Tag?.CommitId is { } id ? id[..Math.Min(8, id.Length)] : null;

    /// <summary>The last read of the versions, the deployments or the contents failed: the time in the header stands out.</summary>
    public bool IsReadOld => _pane.HasSelection && (_host.IsReadFailed || _pane.ContentsLoad.Failed);

    /// <summary>What needs attention first, or null.</summary>
    public PaneAttention? Attention => _pane.Selected is { } row ? ReleaseAttention.Of(row, _pane.EnvironmentLines, _host.RunsReadSince) : null;

    /// <summary>The run the box tells of first, as its button; null when it tells of no failure.</summary>
    public CursorItem? FailedRun => ReleaseAttention.Failures(_pane.EnvironmentLines) is [var first, ..] ? first.Link : null;

    /// <summary>The row's only content.</summary>
    public IReadOnlyList<MenuEntry> More => _pane.Selected is null ? [] :
    [
        MenuEntry.For(_pane.CopyIdAction),
        MenuEntry.For(_pane.CopyLinkAction),
        MenuEntry.For(_pane.OpenAction),
    ];

    /// <summary>A list or the contents were read again, or could not be.</summary>
    internal void RefreshRead() => OnPropertyChanged(nameof(IsReadOld));

    /// <summary>Another version, or what is known of it changed.</summary>
    internal void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>What a version's pane says first.</summary>
public static class ReleaseAttention
{
    /// <summary>
    /// In this order: where it failed or was stopped, and the furthest environment that runs it now; where it waits for
    /// approval; that it is not tagged yet; what the runs read say when none deployed it. Null when nothing needs attention.
    /// </summary>
    /// <param name="row">The version.</param>
    /// <param name="environments">Its environments, in promotion order.</param>
    /// <param name="runsReadSince">Since when the runs read cover every environment, or null when some has none read.</param>
    public static PaneAttention? Of(ReleaseRowViewModel row, IReadOnlyList<EnvironmentLine> environments, DateTimeOffset? runsReadSince)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(environments);
        if (row.Next is { } next)
        {
            return PaneAttention.Of(StatusKind.Neutral, [NextText(next)]);
        }

        var failed = Failures(environments);
        var waiting = environments.SelectMany(e => e.Runs).Where(r => r is { IsLater: false, State: ReleaseCellState.Waiting }).ToList();
        if (failed.Count == 0 && waiting.Count == 0)
        {
            return PaneAttention.Of(StatusKind.Neutral, [RunNewsText(row.RunNews, runsReadSince)]);
        }

        var waits = waiting.Count == 0 ? null : $"Waits for approval on {Places(waiting)}";
        if (failed.Count == 0)
        {
            return new PaneAttention(StatusKind.Waiting, waits!, waiting.Select(r => r.When).Distinct().ToList() is [var queued] ? WordText.Capital(queued) : null);
        }

        // "failed on A and B, rejected on C"; a date alone says enough of one.
        var what = string.Join(", ", failed.GroupBy(r => r.Word).Select(g => $"{g.Key} on {Places([.. g])}"));
        var times = failed.Select(r => failed.Count == 1 ? r.When : $"{r.Place}: {r.When}");
        return new PaneAttention(
            failed[0].Status == StatusKind.Neutral && waits is not null ? StatusKind.Waiting : failed[0].Status,
            environments.LastOrDefault(e => e.RunsNow && e.State == ReleaseCellState.Succeeded) is { } reached
                ? $"In {reached.Environment}, but {what}"
                : WordText.Capital(what),
            string.Join('\n', waits is null ? times : times.Append(waits)));
    }

    /// <summary>
    /// Where it failed or was stopped and that still matters (its target has had no higher version since), what is broken
    /// first, then what a timeout or a check stopped, then what someone rejected.
    /// </summary>
    public static IReadOnlyList<RunLine> Failures(IReadOnlyList<EnvironmentLine> environments) =>
    [
        .. environments
            .SelectMany(e => e.Runs)
            .Where(r => r is { IsLater: false, State: ReleaseCellState.Failed, IsPassed: false })
            .OrderBy(r => r.Weight),
    ];

    // "Test and Demo", "Demo (api and web)".
    private static string Places(IReadOnlyList<RunLine> runs) => WordText.Join(
        [.. runs.GroupBy(r => r.Environment).Select(g => g.Any(r => r.App is null) ? g.Key : $"{g.Key} ({WordText.Join([.. g.Select(r => r.App!)])})")]);

    // What the runs read say when none of them deployed the tag.
    private static string? RunNewsText(RunNews news, DateTimeOffset? since) => news switch
    {
        RunNews.Never => "No deploy run went out from it\nThe runs read reach back to its tag.",
        RunNews.NotYet => "No deploy run yet",
        RunNews.OutsideRunsRead => "No deploy run among the runs read\n" + (since is { } at
            ? $"They reach back to {ReleaseGroups.DayWithWeek(DateOnly.FromDateTime(at.UtcDateTime))} only."
            : "On some environment none was read, or one could not be."),
        _ => null,
    };

    // A next version: what its branch has since the last tag, or when it is expected.
    private static string NextText(NextVersion next)
    {
        var expected = next.ExpectedOn is { } day ? $"Expected {ReleaseGroups.DayWithWeek(day)}, at its sprint's freeze." : null;
        return "Not tagged yet"
            + (expected is null ? string.Empty : $"\n{expected}")
            + (next.Range is { } range
                ? $"\nBelow is what {next.Branch} has since {range.From.Name}."
                : $"\nIts commits are counted from {next.After ?? "the version before it"} once that is tagged.");
    }
}

/// <summary>
/// What became of a version on one environment: its cell in the list and its fact in the version pane, which so say the
/// same. Worked out per target (<see cref="LineReleases.Cell"/>), then put together: the target that needs attention most
/// speaks for the environment (<see cref="RunLine.Weight"/>).
/// </summary>
/// <param name="Environment">The environment's name.</param>
/// <param name="State">The version's state there, of all its targets together.</param>
public sealed record EnvironmentLine(string Environment, ReleaseCellState State)
{
    /// <summary>What became of it on each of the environment's targets, in the profile's order.</summary>
    public IReadOnlyList<TargetFact> Targets { get; init; } = [];

    /// <summary>Whether the environment is known to run the whole of this version now.</summary>
    public bool RunsNow { get; init; }

    /// <summary>The deployments told of, over all targets; empty when none had it.</summary>
    public IReadOnlyList<RunLine> Runs => [.. Targets.SelectMany(t => t.Runs)];

    /// <summary>
    /// The fact of <paramref name="version"/> on <paramref name="environment"/>. A target that has nothing of it takes
    /// nothing from what another one says; when none has, the environment's runs are looked at together (so a hotfix that
    /// went past it on any of them reads skipped).
    /// </summary>
    public static EnvironmentLine Of(VersionNumber version, DateTimeOffset? tagged, string environment, VersionDeployments read)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(read);
        var here = read.Targets.Where(t => string.Equals(t.Environment, environment, StringComparison.OrdinalIgnoreCase)).ToList();
        IReadOnlyList<TargetFact> targets = [.. here.Select(t => OfTarget(version, tagged, t, here.Count > 1, read))];
        var state = First(targets)?.State ?? LineReleases.Cell(version, environment, read.Attempts, read.Coverage, tagged);
        return new EnvironmentLine(environment, state)
        {
            Targets = targets,
            RunsNow = read.RunningNow.TryGetValue(environment, out var now) && now == version,
        };
    }

    private static RunLine? First(IReadOnlyList<TargetFact> targets) => targets.SelectMany(t => t.Runs).Where(r => !r.IsLater).MinBy(r => r.Weight);

    // The rule for one target, as far back as its own runs were read.
    private static TargetFact OfTarget(VersionNumber version, DateTimeOffset? tagged, DeployTarget target, bool isNamed, VersionDeployments read)
    {
        var deployments = read.All.Where(d => d.IsTo(target.Key)).ToList();
        var since = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        if (read.TargetsReadSince.TryGetValue(target.Key, out var oldest))
        {
            since[target.Environment] = oldest;
        }

        var state = LineReleases.Cell(version, target.Environment, ReleaseAttempts.Attempts(deployments), new RunsCoverage(since), tagged);
        var fact = new TargetFact(isNamed ? target.App : null, state);
        if (ReleaseAttempts.Latest(deployments, version, target.Environment) is not { } latest)
        {
            return fact;
        }

        if (state != ReleaseCellState.Succeeded)
        {
            return fact with
            {
                Runs =
                [
                    new RunLine(fact.App, state, latest)
                    {
                        IsPassed = state is ReleaseCellState.Failed or ReleaseCellState.Canceled && deployments.Any(d =>
                            d.State == DeployAttemptState.Succeeded && d.Version > version && d.Deployment.Time > latest.Deployment.Time && Covers(d.Deployment, latest.Deployment)),
                    },
                ],
            };
        }

        // Some parts of it again, after the whole of it: the target still has all, by the run that put it there.
        var success = ReleaseAttempts.Latest(deployments.Where(d => d.State == DeployAttemptState.Succeeded), version, target.Environment)!;
        var told = new RunLine(fact.App, state, success with { Deployment = success.Whole ?? success.Deployment });
        return fact with
        {
            Runs = latest.State == DeployAttemptState.Succeeded ? [told] : [told, new RunLine(fact.App, ReleaseCellState.Failed, latest) { IsLater = true }],
        };
    }

    // Whether a deployment took every part that another one meant to: "API only" leaves the rest as it was.
    private static bool Covers(Deployment deployment, Deployment other) =>
        deployment.OnlyParts is not { Count: > 0 } parts || (other.OnlyParts is { Count: > 0 } meant && meant.All(parts.Contains));

    /// <summary>The state as a colour: that of the deployment that speaks for the environment.</summary>
    public StatusKind Status => First(Targets)?.Status ?? StatusKind.Neutral;

    /// <summary>How much it needs attention, the lowest first (<see cref="RunLine.Weight"/>).</summary>
    public int Weight => First(Targets)?.Weight ?? int.MaxValue;

    /// <summary>The state in a word or two, as <see cref="Status"/>'s deployment has it.</summary>
    public string Word => First(Targets)?.Word ?? ReleaseCellViewModel.TextOf(State);

    /// <summary>
    /// The state in one sentence, which names the targets where they differ, what needs attention first: <c>deployed</c>,
    /// <c>failed on web, deployed on api</c>.
    /// </summary>
    public string Sentence
    {
        get
        {
            if (!Ran)
            {
                return ReleaseCellViewModel.TextOf(State);
            }

            var said = Targets
                .Select(t => (t.App, Run: t.Runs.Count > 0 ? t.Runs[0] : null, Word: TargetFact.WordOf(t.State)))
                .OrderBy(t => t.Run?.Weight ?? int.MaxValue)
                .GroupBy(t => (Word: t.Run?.Value ?? t.Word, Why: t.Run?.Why is { } why ? $" ({why})" : string.Empty))
                .ToList();
            if (said.Count == 1)
            {
                return said[0].Key.Word + said[0].Key.Why;
            }

            var parts = said.Select(g => $"{g.Key.Word} on {WordText.Join([.. g.Select(t => t.App!)])}{g.Key.Why}").ToList();
            return string.Join(parts.Any(p => p.Contains(',', StringComparison.Ordinal)) ? "; " : ", ", parts);
        }
    }

    /// <summary>Whether a deployment of it was read there.</summary>
    public bool Ran => Runs.Count > 0;

    /// <summary>The one line a fact's value and note tell of; null when it has several, each with its own time.</summary>
    private RunLine? Only => Runs is [{ App: null } only] ? only : null;

    /// <summary>The state in words; for several lines, all of them.</summary>
    public string Text => Ran ? string.Join("; ", Lines.Select(l => l.Text)) : TargetFact.WordOf(State);

    /// <summary>The lines to show: each deployment, which opens its run, and each other target's word for having none.</summary>
    public IReadOnlyList<EnvironmentRunText> Lines => Only is { } only ? [new(only.Value, only)]
        : [.. Targets.SelectMany(t => t.Runs.Count > 0 ? t.Runs.Select(r => new EnvironmentRunText(r.Line, r)) : [new EnvironmentRunText(t.NoRunLine, null)])];

    /// <summary>When, or why where the state alone does not say it; null for neither.</summary>
    public string? Note => Only is { } only ? WordText.Capital(string.Join('\n', only.Details))
        : State == ReleaseCellState.Skipped ? TargetFact.SkippedWhy
        : null;
}

/// <summary>What became of the version on one target.</summary>
/// <param name="App">The target's app, where its environment has several targets; else null.</param>
/// <param name="State">The version's state on that target.</param>
public sealed record TargetFact(string? App, ReleaseCellState State)
{
    /// <summary>Why a version is skipped.</summary>
    public const string SkippedWhy = "it went straight to a higher patch";

    /// <summary>The deployment <see cref="State"/> tells of, then a later attempt that did not succeed; empty when none had it.</summary>
    public IReadOnlyList<RunLine> Runs { get; init; } = [];

    /// <summary>The line of a target without a deployment of it: <c>web: not deployed</c>.</summary>
    public string NoRunLine => $"{App}: {WordOf(State)}{(State == ReleaseCellState.Skipped ? $", {SkippedWhy}" : string.Empty)}";

    /// <summary>A state without a deployment, in words short enough for a fact.</summary>
    public static string WordOf(ReleaseCellState state) => state switch
    {
        ReleaseCellState.Skipped => "skipped",
        ReleaseCellState.NotInRunsRead => "not in the runs read",
        _ => ReleaseCellViewModel.TextOf(state),
    };
}

/// <summary>One line of an environment's fact, as it is shown.</summary>
/// <param name="Text">Its words.</param>
/// <param name="Run">What it tells of; null for a target without a deployment of the version.</param>
public sealed record EnvironmentRunText(string Text, RunLine? Run)
{
    /// <summary>Whether a click opens a run.</summary>
    public bool HasRun => Run is not null;

    public StatusKind Status => Run?.Status ?? StatusKind.Neutral;

    /// <summary>What a click opens.</summary>
    public string? ToolTip => (Run?.Link?.Value as ItemLink)?.ToolTip;
}

/// <summary>One deployment of the version to one target, as the version pane tells of it.</summary>
/// <param name="App">The target's app, where its environment has several targets; else null.</param>
/// <param name="State">The version's state on that target.</param>
/// <param name="Deployment">The deployment the state tells of: the newest success of a deployed one (the whole one, when only some parts went out again after it), else the newest.</param>
public sealed record RunLine(string? App, ReleaseCellState State, VersionDeployment Deployment)
{
    /// <summary>An attempt on the same target after the success the line before it tells of.</summary>
    public bool IsLater { get; init; }

    /// <summary>Whether a higher version was deployed to the same target after this one failed or was cancelled.</summary>
    public bool IsPassed { get; init; }

    /// <summary>Its run, which a click opens beside.</summary>
    public CursorItem? Link { get; init; }

    public string Environment => Deployment.Environment;

    /// <summary><c>Demo</c>, or <c>Demo (web)</c> where the environment has several targets.</summary>
    public string Place => App is null ? Environment : $"{Environment} ({App})";

    /// <summary>What it did, in words: a failure says what stopped it (<see cref="DeploymentPresenter.FailedWord"/>).</summary>
    public string Word => State switch
    {
        ReleaseCellState.Failed => DeploymentPresenter.FailedWord(Deployment.Deployment),
        _ => ReleaseCellViewModel.TextOf(State),
    };

    /// <summary>The word, and the parts when it left some out: <c>deployed · API only</c>.</summary>
    public string Value => Deployment.Deployment.PartsNote is { } parts ? $"{Word} · {parts}" : Word;

    /// <summary>The state as a colour: a rejected approval is a decision, not a fault.</summary>
    public StatusKind Status => State == ReleaseCellState.Failed ? DeploymentPresenter.FailedStatus(Deployment.Deployment) : ReleaseCellViewModel.StatusOf(State);

    /// <summary>
    /// Which of an environment's targets speaks for it, the lowest: what failed, then what a timeout or a check stopped;
    /// then what is on its way, which a decision already taken (rejected, then cancelled) never hides; then deployed. What a higher version has passed on its own target
    /// does not take that from a target that has it, and neither does a run that is superseded or need not go there.
    /// </summary>
    public int Weight
    {
        get
        {
            var stopped = Status switch { StatusKind.Failed => 0, StatusKind.Waiting => 1, _ => 5 };
            return State switch
            {
                ReleaseCellState.Failed => IsPassed ? 10 + stopped : stopped,
                ReleaseCellState.Running => 2,
                ReleaseCellState.Queued => 3,
                ReleaseCellState.Waiting => 4,
                ReleaseCellState.Canceled => IsPassed ? 16 : 6,
                ReleaseCellState.Succeeded => 7,
                ReleaseCellState.Superseded => 17,
                _ => 18,
            };
        }
    }

    /// <summary>Why it no longer matters there, where a higher version is on the same target; else null.</summary>
    public string? Why =>
        State == ReleaseCellState.Superseded ? "a higher version is already deployed"
        : IsPassed ? "a higher version was deployed since"
        : null;

    /// <summary>
    /// The deployment's finish or start. One that has not started has only its run's queue time, which says nothing of how
    /// long it has waited, so it is named as that.
    /// </summary>
    public string When => Deployment.State is DeployAttemptState.Waiting or DeployAttemptState.Queued or DeployAttemptState.MayCome
        ? $"run queued {ReleaseDetailViewModel.TimeOf(Deployment.Deployment.QueuedAt)}"
        : ReleaseDetailViewModel.TimeOf(Deployment.Deployment.Time);

    /// <summary>When, and why where the word alone does not say it.</summary>
    public IReadOnlyList<string> Details => Why is { } why ? [When, why] : [When];

    /// <summary>All of it in one line: <c>web: failed, Fri 11 Dec 16:20 UTC</c>, <c>Later attempt: failed, …</c>.</summary>
    public string Line
    {
        get
        {
            var said = $"{Value}, {string.Join(", ", Details)}";
            return (App, IsLater) switch
            {
                (null, false) => said,
                (null, true) => $"Later attempt: {said}",
                (_, false) => $"{App}: {said}",
                _ => $"{App}, later attempt: {said}",
            };
        }
    }
}
