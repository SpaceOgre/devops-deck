using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// The state of each version of a line on each environment (the Releases page's cells). Plain
/// functions over <see cref="EnvironmentAttempt"/>s, the small input this slice defines: which deployments of which
/// version reached which environment. Working those out from runs and stages is the Deployments slice's
/// (<c>Features/Deployments/</c>); the Releases page composes the two.
/// <list type="bullet">
/// <item>with no attempt of the version there: <b>not run</b>, or <b>skipped</b> when the environment went straight from a
/// lower version of the same line to a higher one (both succeeded there, the lower first): a hotfix passed it; but both
/// only when the runs read there reach back to when it was tagged (<see cref="RunsCoverage"/>), else <b>not in the runs
/// read</b>. Per environment: every counted target of it together (a version one of them deployed is not skipped);</item>
/// <item>else, <b>may come</b> when all that is there are runs that may go there but need not
/// (<see cref="DeployAttemptState.MayCome"/>); beside any other attempt of the version they say nothing;</item>
/// <item>else the latest attempt's state (by time), except that a failure or cancel after an earlier success of the same
/// version shows <b>succeeded</b> (the environment still runs it);</item>
/// <item><b>superseded</b> when that state is waiting or queued while a higher version has already succeeded there.</item>
/// </list>
/// </summary>
public static class LineReleases
{
    /// <summary>The state of <paramref name="version"/> on <paramref name="environment"/> (names compared ignoring case).</summary>
    /// <param name="version">The version.</param>
    /// <param name="environment">The environment.</param>
    /// <param name="attempts">Every attempt read.</param>
    /// <param name="coverage">How far back the runs read go per environment; null: treated as complete (the rules alone).</param>
    /// <param name="tagged">When the version was tagged, or null when not known (then only a complete coverage tells).</param>
    public static ReleaseCellState Cell(
        VersionNumber version,
        string environment,
        IEnumerable<EnvironmentAttempt> attempts,
        RunsCoverage? coverage = null,
        DateTimeOffset? tagged = null)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(attempts);
        var here = attempts.Where(a => string.Equals(a.Environment, environment, StringComparison.OrdinalIgnoreCase)).ToList();
        var mine = here.Where(a => a.Version == version).OrderBy(a => a.Time).ToList();
        if (mine.Count == 0)
        {
            if (coverage is not null && !coverage.Covers(environment, tagged))
            {
                return ReleaseCellState.NotInRunsRead;
            }

            return IsSkipped(version, here) ? ReleaseCellState.Skipped : ReleaseCellState.NotRun;
        }

        // A run that need not go there never hides what is known of the version there.
        var latest = (mine.LastOrDefault(a => a.State != DeployAttemptState.MayCome) ?? mine[^1]).State;
        if (latest is DeployAttemptState.Failed or DeployAttemptState.Canceled
            && mine.Any(a => a.State == DeployAttemptState.Succeeded))
        {
            return ReleaseCellState.Succeeded;
        }

        if (latest is DeployAttemptState.Waiting or DeployAttemptState.Queued or DeployAttemptState.MayCome
            && here.Any(a => a.Version > version && a.State == DeployAttemptState.Succeeded))
        {
            return ReleaseCellState.Superseded;
        }

        return latest switch
        {
            DeployAttemptState.Succeeded => ReleaseCellState.Succeeded,
            DeployAttemptState.Failed => ReleaseCellState.Failed,
            DeployAttemptState.Canceled => ReleaseCellState.Canceled,
            DeployAttemptState.Running => ReleaseCellState.Running,
            DeployAttemptState.Queued => ReleaseCellState.Queued,
            DeployAttemptState.MayCome => ReleaseCellState.MayCome,
            _ => ReleaseCellState.Waiting,
        };
    }

    /// <summary>
    /// Whether the environment of <paramref name="here"/> went straight from a lower version of <paramref name="version"/>'s
    /// line to a higher one: a success of each there, the lower one before the higher one, and none of the version itself.
    /// </summary>
    public static bool IsSkipped(VersionNumber version, IEnumerable<EnvironmentAttempt> here)
    {
        ArgumentNullException.ThrowIfNull(here);
        var line = here.Where(a => a.Version.Line == version.Line && a.State == DeployAttemptState.Succeeded).ToList();
        if (line.Any(a => a.Version == version))
        {
            return false;
        }

        var lower = line.Where(a => a.Version < version).Select(a => a.Time).ToList();
        return lower.Count > 0 && line.Any(a => a.Version > version && lower.Any(l => l < a.Time));
    }

    /// <summary>Whether no run went out from <paramref name="version"/> among the runs read: no attempt of it on any environment, whatever its state.</summary>
    public static bool NoRunWentOut(VersionNumber version, IEnumerable<EnvironmentAttempt> attempts)
    {
        ArgumentNullException.ThrowIfNull(attempts);
        return !attempts.Any(a => a.Version == version);
    }

    /// <summary>How long after its tag a version with no run is "not deployed yet" rather than "no deploy run".</summary>
    public static readonly TimeSpan NotYetFor = TimeSpan.FromDays(1);

    /// <summary>
    /// What can be said of a tag's runs: <see cref="RunNews.Ran"/> when an attempt of it was read; otherwise
    /// <see cref="RunNews.NotYet"/> while it is younger than <see cref="NotYetFor"/>, <see cref="RunNews.Never"/> when the runs
    /// read on every environment reach back to its tag (<see cref="RunsCoverage.Covers"/>), else
    /// <see cref="RunNews.OutsideRunsRead"/>: its runs may be older than those read.
    /// </summary>
    public static RunNews NewsOf(
        VersionNumber version,
        DateTimeOffset? tagged,
        IReadOnlyList<string> environments,
        IEnumerable<EnvironmentAttempt> attempts,
        RunsCoverage coverage,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(environments);
        ArgumentNullException.ThrowIfNull(coverage);
        if (!NoRunWentOut(version, attempts))
        {
            return RunNews.Ran;
        }

        if (tagged is { } at && now - at < NotYetFor)
        {
            return RunNews.NotYet;
        }

        return environments.Count > 0 && environments.All(e => coverage.Covers(e, tagged)) ? RunNews.Never : RunNews.OutsideRunsRead;
    }

    /// <summary>
    /// One row per tag of <paramref name="line"/>, newest patch first, each with one cell per environment in
    /// <paramref name="environments"/>' order (the profile's promotion order).
    /// </summary>
    public static IReadOnlyList<LineRelease> Rows(
        VersionLine line,
        IEnumerable<VersionTag> tags,
        IReadOnlyList<string> environments,
        IReadOnlyList<EnvironmentAttempt> attempts)
    {
        ArgumentNullException.ThrowIfNull(environments);
        ArgumentNullException.ThrowIfNull(attempts);
        return [.. VersionRules.OfLine(tags, line)
            .Select(tag => new LineRelease(tag, [.. environments.Select(e => new ReleaseCell(e, Cell(tag.Version, e, attempts)))]))];
    }
}

/// <summary>What can be said of a tag's deploy runs (<see cref="LineReleases.NewsOf"/>).</summary>
public enum RunNews
{
    /// <summary>A run of it was read (or nothing is known: no deployments read).</summary>
    Ran,

    /// <summary>No run went out from it: the runs read on every environment reach back to its tag.</summary>
    Never,

    /// <summary>No run of it among those read, which do not reach back to its tag: nothing is claimed.</summary>
    OutsideRunsRead,

    /// <summary>No run yet, and it was tagged less than <see cref="LineReleases.NotYetFor"/> ago.</summary>
    NotYet,
}

/// <summary>
/// How far back the runs read go on each environment: the queue time of the oldest deployment read there (the runs lists
/// read the newest runs, so every run queued since is among them). Deployments read only as another one's redeploy source
/// are left out, as they may be older than any list. An environment with none read covers nothing.
/// </summary>
/// <param name="Since">Per environment (names ignoring case), the oldest queue time read.</param>
public sealed record RunsCoverage(IReadOnlyDictionary<string, DateTimeOffset> Since)
{
    /// <summary>Nothing read: covers nothing.</summary>
    public static RunsCoverage None { get; } = new(new Dictionary<string, DateTimeOffset>());

    /// <summary>Whether the runs read on <paramref name="environment"/> reach back to <paramref name="time"/> (false when it is not known).</summary>
    public bool Covers(string environment, DateTimeOffset? time) =>
        time is { } at && Since.TryGetValue(environment, out var since) && at >= since;

    /// <summary>The oldest queue time read on <paramref name="environment"/>, or null.</summary>
    public DateTimeOffset? SinceOf(string environment) => Since.TryGetValue(environment, out var since) ? since : null;
}

/// <summary>What one deployment did, as the release rules need it.</summary>
public enum DeployAttemptState
{
    /// <summary>The stage succeeded (with or without issues).</summary>
    Succeeded,

    /// <summary>The stage failed.</summary>
    Failed,

    /// <summary>The stage was cancelled or abandoned.</summary>
    Canceled,

    /// <summary>The stage is running.</summary>
    Running,

    /// <summary>The stage has not started.</summary>
    Queued,

    /// <summary>The stage waits for an approval.</summary>
    Waiting,

    /// <summary>The run may go there but need not, and has not reached it (<see cref="Deployments.Deployment.MayGoTo"/>).</summary>
    MayCome,
}

/// <summary>One deployment of a version to an environment: the input of <see cref="LineReleases"/>.</summary>
/// <param name="Environment">The environment's name.</param>
/// <param name="Version">The version it deployed (a redeploy's is its source run's).</param>
/// <param name="State">What the stage did.</param>
/// <param name="Time">When: the stage's finish, else its start, else the run's queue time.</param>
public sealed record EnvironmentAttempt(string Environment, VersionNumber Version, DeployAttemptState State, DateTimeOffset Time);

/// <summary>A version's state on one environment.</summary>
public enum ReleaseCellState
{
    /// <summary>Nothing deployed the version there.</summary>
    NotRun,

    /// <summary>It succeeded there (also after a later failed retry).</summary>
    Succeeded,

    /// <summary>Its latest attempt failed.</summary>
    Failed,

    /// <summary>Its latest attempt was cancelled.</summary>
    Canceled,

    /// <summary>It is deploying.</summary>
    Running,

    /// <summary>It is queued.</summary>
    Queued,

    /// <summary>A run of it is queued that may go there but need not.</summary>
    MayCome,

    /// <summary>It waits for an approval.</summary>
    Waiting,

    /// <summary>It still waits or is queued, but a higher version already succeeded there.</summary>
    Superseded,

    /// <summary>Nothing deployed it there: the environment went from a lower patch of its line straight to a higher one.</summary>
    Skipped,

    /// <summary>No attempt of it among the runs read there, which do not reach back to its tag: not known.</summary>
    NotInRunsRead,
}

/// <summary>A version's state on one environment.</summary>
/// <param name="Environment">The environment's name.</param>
/// <param name="State">The state.</param>
public sealed record ReleaseCell(string Environment, ReleaseCellState State);

/// <summary>A tag of a line with one cell per environment.</summary>
/// <param name="Tag">The tag.</param>
/// <param name="Cells">One per environment, in promotion order.</param>
public sealed record LineRelease(VersionTag Tag, IReadOnlyList<ReleaseCell> Cells);
