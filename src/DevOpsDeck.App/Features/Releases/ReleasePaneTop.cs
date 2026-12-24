using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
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
    public CursorItem? FailedRun => ReleaseAttention.Failures(_pane.EnvironmentLines) is [var first, ..] ? first.Run : null;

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
        var waiting = environments.Where(e => e.State == ReleaseCellState.Waiting).ToList();
        if (failed.Count == 0 && waiting.Count == 0)
        {
            return PaneAttention.Of(StatusKind.Neutral, [RunNewsText(row.RunNews, runsReadSince)]);
        }

        // A date alone says enough of one environment.
        var waits = waiting.Count == 0 ? null : $"Waits for approval on {WordText.Join([.. waiting.Select(e => e.Environment)])}";
        if (failed.Count == 0)
        {
            return new PaneAttention(StatusKind.Waiting, waits!, waiting is [{ When: { } queued }] ? queued : null);
        }

        // "failed on A and B, rejected on C"
        var what = string.Join(", ", failed.GroupBy(e => e.Text).Select(g => $"{g.Key} on {WordText.Join([.. g.Select(e => e.Environment)])}"));
        var times = failed.Where(e => e.When is not null).Select(e => failed.Count == 1 ? e.When! : $"{e.Environment}: {e.When}");
        return new PaneAttention(
            failed[0].Status == StatusKind.Neutral && waits is not null ? StatusKind.Waiting : failed[0].Status,
            environments.LastOrDefault(e => e.RunsNow && e.State == ReleaseCellState.Succeeded) is { } reached
                ? $"In {reached.Environment}, but {what}"
                : WordText.Capital(what),
            string.Join('\n', waits is null ? times : times.Append(waits)) is { Length: > 0 } under ? under : null);
    }

    /// <summary>
    /// Where it failed or was stopped and that still matters (no higher version was deployed there since), what is broken
    /// first, then what a timeout or a check stopped, then what someone rejected.
    /// </summary>
    public static IReadOnlyList<EnvironmentLine> Failures(IReadOnlyList<EnvironmentLine> environments) =>
    [
        .. environments
            .Where(e => e.State == ReleaseCellState.Failed && !e.IsPassed)
            .OrderBy(e => e.Status switch { StatusKind.Failed => 0, StatusKind.Waiting => 1, _ => 2 }),
    ];

    // What the runs read say when none of them deployed the tag.
    private static string? RunNewsText(RunNews news, DateTimeOffset? since) => news switch
    {
        RunNews.Never => "No deploy run went out from it\nThe runs read reach back to its tag.",
        RunNews.NotYet => "No deploy run yet",
        RunNews.OutsideRunsRead => "No deploy run among the runs read\n" + (since is { } at
            ? $"They reach back to {ReleaseGroups.DayWithWeek(DateOnly.FromDateTime(at.UtcDateTime))} only."
            : "On some environment none was read."),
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

/// <summary>One environment's fact in the version pane: its state, and the deployment that state tells of.</summary>
/// <param name="Environment">The environment's name.</param>
/// <param name="State">The version's state there, as its cell in the list has it.</param>
public sealed record EnvironmentLine(string Environment, ReleaseCellState State)
{
    /// <summary>The deployment <see cref="State"/> tells of: the newest success of a deployed one, else the newest; null without one.</summary>
    public VersionDeployment? Deployment { get; init; }

    /// <summary>The newest attempt, when it came after the success the fact tells of and did not succeed; else null.</summary>
    public VersionDeployment? Later { get; init; }

    /// <summary>Whether the environment is known to run this version now.</summary>
    public bool RunsNow { get; init; }

    /// <summary>Whether a higher version was deployed there after this one failed.</summary>
    public bool IsPassed { get; init; }

    /// <summary><see cref="Deployment"/>'s run, which a click opens beside.</summary>
    public CursorItem? Run { get; init; }

    /// <summary><see cref="Later"/>'s run.</summary>
    public CursorItem? LaterRun { get; init; }

    /// <summary>The fact of <paramref name="version"/> on <paramref name="environment"/>.</summary>
    /// <param name="version">The version.</param>
    /// <param name="environment">The environment.</param>
    /// <param name="state">Its state there (<see cref="LineReleases.Cell"/>).</param>
    /// <param name="deployments">Every deployment of a version read.</param>
    /// <param name="runningNow">The version each environment runs now, where known.</param>
    public static EnvironmentLine Of(
        VersionNumber version,
        string environment,
        ReleaseCellState state,
        IReadOnlyList<VersionDeployment> deployments,
        IReadOnlyDictionary<string, VersionNumber> runningNow)
    {
        ArgumentNullException.ThrowIfNull(deployments);
        ArgumentNullException.ThrowIfNull(runningNow);
        var latest = ReleaseAttempts.Latest(deployments, version, environment);
        var told = state == ReleaseCellState.Succeeded
            ? ReleaseAttempts.Latest(deployments.Where(d => d.State == DeployAttemptState.Succeeded), version, environment)
            : latest;
        return new EnvironmentLine(environment, state)
        {
            Deployment = told,
            Later = ReferenceEquals(latest, told) ? null : latest,
            RunsNow = runningNow.TryGetValue(environment, out var now) && now == version,
            IsPassed = state == ReleaseCellState.Failed && deployments.Any(d =>
                d.State == DeployAttemptState.Succeeded && d.Version > version && d.Deployment.Time > told?.Deployment.Time
                && string.Equals(d.Environment, environment, StringComparison.OrdinalIgnoreCase)),
        };
    }

    /// <summary>What a deployment did, in words: a failure says what stopped it (<see cref="DeploymentPresenter.FailedWord"/>).</summary>
    public static string WordOf(VersionDeployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return deployment.State switch
        {
            DeployAttemptState.Succeeded => ReleaseCellViewModel.TextOf(ReleaseCellState.Succeeded),
            DeployAttemptState.Failed or DeployAttemptState.Canceled => DeploymentPresenter.FailedWord(deployment.Deployment),
            DeployAttemptState.Running => ReleaseCellViewModel.TextOf(ReleaseCellState.Running),
            DeployAttemptState.Queued => ReleaseCellViewModel.TextOf(ReleaseCellState.Queued),
            DeployAttemptState.MayCome => ReleaseCellViewModel.TextOf(ReleaseCellState.MayCome),
            _ => ReleaseCellViewModel.TextOf(ReleaseCellState.Waiting),
        };
    }

    /// <summary>The state as a colour: a rejected approval is a decision, not a fault.</summary>
    public StatusKind Status => State == ReleaseCellState.Failed && Deployment is { } failed
        ? DeploymentPresenter.FailedStatus(failed.Deployment)
        : ReleaseCellViewModel.StatusOf(State);

    /// <summary>Whether a deployment of it was read there.</summary>
    public bool Ran => Deployment is not null;

    /// <summary>The state in words.</summary>
    public string Text => State switch
    {
        ReleaseCellState.Superseded => "superseded",
        ReleaseCellState.Skipped => "skipped",
        ReleaseCellState.NotInRunsRead => "not in the runs read",
        ReleaseCellState.Failed when Deployment is { } failed => WordOf(failed),
        _ => ReleaseCellViewModel.TextOf(State),
    };

    /// <summary>
    /// When: the deployment's finish or start. One that has not started has only its run's queue time, which says nothing of
    /// how long it has waited, so it is named as that.
    /// </summary>
    public string? When => Deployment is not { } told ? null
        : told.State is DeployAttemptState.Waiting or DeployAttemptState.Queued or DeployAttemptState.MayCome
            ? $"Run queued {ReleaseDetailViewModel.TimeOf(told.Deployment.QueuedAt)}"
            : ReleaseDetailViewModel.TimeOf(told.Deployment.Time);

    /// <summary>The state, with its time when another attempt's line follows it.</summary>
    public string Line => Later is null ? Text : $"{Text}, {When}";

    /// <summary><c>Later attempt: failed, Fri 11 Dec 16:20 UTC</c>, or null.</summary>
    public string? LaterText => Later is null ? null : $"Later attempt: {WordOf(Later)}, {ReleaseDetailViewModel.TimeOf(Later.Deployment.Time)}";

    /// <summary><see cref="Later"/> as a colour.</summary>
    public StatusKind LaterStatus => Later is null ? StatusKind.Neutral : DeploymentPresenter.FailedStatus(Later.Deployment);

    /// <summary>When, or why where the state alone does not say it; null for neither.</summary>
    public string? Note => State switch
    {
        ReleaseCellState.Superseded => $"{(When is null ? string.Empty : When + "\n")}a higher version is already deployed",
        ReleaseCellState.Skipped => "it went straight to a higher patch",
        _ when IsPassed => $"{When}\na higher version was deployed since",
        _ when Later is not null => null,
        _ => When,
    };
}
