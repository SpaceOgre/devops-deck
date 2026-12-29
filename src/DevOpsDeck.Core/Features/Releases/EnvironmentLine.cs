using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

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

        // Run again where it runs: it does until that attempt is done, whatever that attempt does meanwhile.
        var newest = ReleaseAttempts.Latest(deployments, version, target.Environment);
        var state = newest is { IsOverCurrent: true } ? ReleaseCellState.Succeeded
            : LineReleases.Cell(version, target.Environment, ReleaseAttempts.Attempts(deployments), new RunsCoverage(since), tagged);
        var fact = new TargetFact(isNamed ? target.App : null, state);
        if (newest is not { } latest)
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
            Runs = latest.State == DeployAttemptState.Succeeded ? [told] : [told, new RunLine(fact.App, LaterState(latest.State), latest) { IsLater = true }],
        };
    }

    // One that was cancelled says so by what stopped it (RunLine.Word).
    private static ReleaseCellState LaterState(DeployAttemptState state) => state switch
    {
        DeployAttemptState.Running => ReleaseCellState.Running,
        DeployAttemptState.Queued => ReleaseCellState.Queued,
        DeployAttemptState.Waiting => ReleaseCellState.Waiting,
        DeployAttemptState.MayCome => ReleaseCellState.MayCome,
        DeployAttemptState.Failed or DeployAttemptState.Canceled or DeployAttemptState.Succeeded => ReleaseCellState.Failed,
    };

    // Whether a deployment took every part that another one meant to: "API only" leaves the rest as it was.
    private static bool Covers(Deployment deployment, Deployment other) =>
        deployment.OnlyParts is not { Count: > 0 } parts || (other.OnlyParts is { Count: > 0 } meant && meant.All(parts.Contains));

    /// <summary>The state as a colour: that of the deployment that speaks for the environment.</summary>
    public StatusKind Status => First(Targets)?.Status ?? StatusKind.Neutral;

    /// <summary>How much it needs attention, the lowest first (<see cref="RunLine.Weight"/>).</summary>
    public int Weight => First(Targets)?.Weight ?? int.MaxValue;

    /// <summary>The state in a word or two, as <see cref="Status"/>'s deployment has it.</summary>
    public string Word => First(Targets)?.Word ?? ReleaseWords.TextOf(State);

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
                return ReleaseWords.TextOf(State);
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

    /// <summary>
    /// Where it runs now and its stage was run again since, that and what became of the later attempt: <c>, runs now; later
    /// attempt: failed</c>; empty for any other.
    /// </summary>
    public string RunAgainText =>
        RunsNow && Runs.Where(r => r is { IsLater: true, Deployment.IsOverCurrent: true }).ToList() is { Count: > 0 } later
            ? $", runs now; {string.Join(", ", later.Select(r => $"{(r.App is null ? string.Empty : $"{r.App}, ")}later attempt: {r.Word}"))}"
            : string.Empty;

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
    public static string WordOf(ReleaseCellState state) =>
        state == ReleaseCellState.Skipped ? "skipped"
        : state == ReleaseCellState.NotInRunsRead ? "not in the runs read"
        : ReleaseWords.TextOf(state);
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
    public string? ToolTip => Run?.LinkToolTip;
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

    /// <summary>What <see cref="Link"/> opens, in words.</summary>
    public string? LinkToolTip { get; init; }

    public string Environment => Deployment.Environment;

    /// <summary><c>Demo</c>, or <c>Demo (web)</c> where the environment has several targets.</summary>
    public string Place => App is null ? Environment : $"{Environment} ({App})";

    /// <summary>What it did, in words: a failure says what stopped it (<see cref="DeploymentPresenter.FailedWord"/>).</summary>
    public string Word => State == ReleaseCellState.Failed ? DeploymentPresenter.FailedWord(Deployment.Deployment) : ReleaseWords.TextOf(State);

    /// <summary>The word, and the parts when it left some out: <c>deployed · API only</c>.</summary>
    public string Value => Deployment.Deployment.PartsNote is { } parts ? $"{Word} · {parts}" : Word;

    /// <summary>The state as a colour: a rejected approval is a decision, not a fault.</summary>
    public StatusKind Status => State == ReleaseCellState.Failed ? DeploymentPresenter.FailedStatus(Deployment.Deployment) : ReleaseWords.StatusOf(State);

    /// <summary>
    /// Which of an environment's targets speaks for it, the lowest: what failed, then what a timeout or a check stopped;
    /// then what is on its way, which a decision already taken (rejected, then cancelled) never hides; then deployed. What a higher version has passed on its own target
    /// does not take that from a target that has it, and neither does a run that is superseded or need not go there.
    /// </summary>
    public int Weight
    {
        get
        {
            var stopped = Status switch { StatusKind.Failed => 0, StatusKind.Waiting => 1, StatusKind.Neutral or StatusKind.Succeeded or StatusKind.Running => 5 };
            return State switch
            {
                ReleaseCellState.Failed => IsPassed ? 10 + stopped : stopped,
                ReleaseCellState.Running => 2,
                ReleaseCellState.Queued => 3,
                ReleaseCellState.Waiting => 4,
                ReleaseCellState.Canceled => IsPassed ? 16 : 6,
                ReleaseCellState.Succeeded => 7,
                ReleaseCellState.Superseded => 17,
                ReleaseCellState.MayCome or ReleaseCellState.Skipped or ReleaseCellState.NotInRunsRead or ReleaseCellState.NotRun => 18,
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
        ? $"run queued {ReleaseWords.TimeOf(Deployment.Deployment.QueuedAt)}"
        : ReleaseWords.TimeOf(Deployment.Deployment.Time);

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
