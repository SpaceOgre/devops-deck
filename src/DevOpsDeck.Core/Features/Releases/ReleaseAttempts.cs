using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// The Releases page's input from the Deployments slice: which version reached which environment, worked out from the
/// deploy targets' states (<see cref="TargetDeployments"/>, the Deployments slice's public contract), as
/// <see cref="EnvironmentAttempt"/>s for <see cref="LineReleases"/>, and each one's run for the detail pane. Plain
/// functions.
/// <list type="bullet">
/// <item>Only targets deployed from tags count, and of those the ones whose app is the versioned repository (ignoring
/// case: <c>orders-api</c> for <c>versioning.repository: orders-api</c>), so a docs site that shares a stage with the app
/// does not make a version look deployed. When no target's app is the repository, every target deployed from tags
/// counts.</item>
/// <item>Only deployments with a version (a tag the pattern matches, or a redeploy of such a run) count.</item>
/// </list>
/// </summary>
public static class ReleaseAttempts
{
    /// <summary>The environments a version row has a cell for: the profile's, in promotion order, else the targets' in profile order; none without deploy targets.</summary>
    public static IReadOnlyList<string> Environments(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!profile.HasDeployments)
        {
            return [];
        }

        var counted = Counted(profile).Select(t => t.Environment).ToList();
        var listed = profile.EnvironmentList.Select(e => e.Name).Where(n => counted.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
        return listed.Count > 0 ? listed : [.. counted.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The targets whose deployments make a version deployed (see the class).</summary>
    public static IReadOnlyList<DeployTarget> Counted(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var tagged = profile.Targets.Where(t => t.Source == DeploySource.Tag).ToList();
        var repository = profile.Versioning?.Repository;
        var ofRepository = tagged.Where(t => string.Equals(t.App, repository, StringComparison.OrdinalIgnoreCase)).ToList();
        return ofRepository.Count > 0 ? ofRepository : tagged;
    }

    /// <summary>
    /// Every deployment of a version to a counted target, with its environment. A stage that was run again has its latest
    /// attempt alone, so what is known of its earlier ones' successes is added while that one has not succeeded: the version is
    /// there all the same, and the Deployments page says so.
    /// </summary>
    public static IReadOnlyList<VersionDeployment> Of(IEnumerable<TargetDeployments> targets, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var counted = Counted(profile).Select(t => t.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. targets
            .Where(t => counted.Contains(t.Key))
            .SelectMany(t => t.Deployments.Concat(t.Unsure.SelectMany(d => d is { IsUnread: true, State: DeployStageState.Succeeded } ? [d] : d.EarlierSuccesses))
                .Concat(t.Deployments.Where(d => d.State != DeployStageState.Succeeded).SelectMany(d => d.EarlierSuccesses))
                .Where(d => d.Version is not null && StateOf(d.State) is not null)
                .Select(d => new VersionDeployment(t.Target, d.Version!.Value, d.MayGoTo is null ? StateOf(d.State)!.Value : DeployAttemptState.MayCome, d)
                {
                    Whole = WholeOf(d, t.History),
                    IsOverCurrent = t.Current is { } current && d.EarlierSuccesses.Contains(current, ReferenceEqualityComparer.Instance),
                }))];
    }

    // An attempt that has not started has its run's queue time, which is before what its earlier attempts did.
    private static DateTimeOffset TimeOf(Deployment deployment) =>
        deployment.EarlierSuccesses is [{ Time: var earlier }, ..] && earlier > deployment.Time ? earlier : deployment.Time;

    /// <summary>
    /// How far back the counted targets' runs read go on each environment (<see cref="RunsCoverage"/>): per target, the
    /// oldest queue time of its deployments, with or without a version, leaving out unfinished runs, runs no list of the newest runs held and runs another
    /// deployment of the same target only redeployed (read however old they are, so possibly older than the runs list); per environment, the latest of its
    /// targets' (so it never claims more than every target there read). An environment with a counted target that read
    /// nothing covers nothing, and neither does one with a run whose stages could not be read: that may have deployed any version.
    /// </summary>
    public static RunsCoverage Coverage(IEnumerable<TargetDeployments> targets, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var counted = Counted(profile).Select(t => t.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var since = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        var blind = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unread = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in targets.Where(t => counted.Contains(t.Key)))
        {
            var environment = target.Target.Environment;
            if (target.UnknownRuns.Count > 0)
            {
                blind.Add(environment);
                unread.Add(environment);
                continue;
            }

            if (ReadSince(target) is not { } oldest)
            {
                blind.Add(environment);
                continue;
            }

            since[environment] = since.TryGetValue(environment, out var other) && other > oldest ? other : oldest;
        }

        foreach (var environment in blind)
        {
            since.Remove(environment);
        }

        return new RunsCoverage(since) { Unread = unread };
    }

    /// <summary>
    /// How far back the runs read of each target go, by its key: what may be said of a version that it has nothing of. A
    /// target with a run whose stages could not be read is not in it, as that run may have deployed the version.
    /// </summary>
    public static IReadOnlyDictionary<string, DateTimeOffset> TargetsReadSince(IEnumerable<TargetDeployments> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var since = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in targets.Where(t => t.UnknownRuns.Count == 0))
        {
            if (ReadSince(target) is { } oldest)
            {
                since[target.Key] = oldest;
            }
        }

        return since;
    }

    private static DateTimeOffset? ReadSince(TargetDeployments target)
    {
        // An unfinished run, and the one a target runs, is read however old it is, so it says nothing of how far the lists reach.
        var sources = target.Deployments.Where(d => d.RedeployOf is not null).Select(d => d.RedeployOf!.Value).ToHashSet();
        return target.Deployments.Where(d => !sources.Contains(d.RunId) && !d.IsRunUnfinished && !d.IsOutsideTheLists).Min(d => (DateTimeOffset?)d.QueuedAt);
    }

    /// <summary>
    /// The deployment that put the whole of its version on the target of <paramref name="success"/>: itself, or, when it
    /// took only some parts, the newest whole one of the same version before it with no success of anything else between
    /// them. Null when the target has only those parts of it, or it did not succeed.
    /// </summary>
    /// <param name="success">A deployment to the target.</param>
    /// <param name="all">The successful deployments to the target, newest first (<see cref="TargetDeployments.History"/>).</param>
    public static Deployment? WholeOf(Deployment success, IReadOnlyList<Deployment> all) =>
        success.State != DeployStageState.Succeeded ? null
        : all.SkipWhile(d => !ReferenceEquals(d, success))
            .TakeWhile(d => d.Version == success.Version)
            .FirstOrDefault(d => d.PartsNote is null);

    /// <summary>The attempts <see cref="LineReleases"/> reads.</summary>
    public static IReadOnlyList<EnvironmentAttempt> Attempts(IEnumerable<VersionDeployment> deployments)
    {
        ArgumentNullException.ThrowIfNull(deployments);
        return [.. deployments.Select(d => new EnvironmentAttempt(d.Environment, d.Version, d.State, TimeOf(d.Deployment)) { Attempt = d.Deployment.Attempt })];
    }

    /// <summary>
    /// The newest deployment of <paramref name="version"/> to <paramref name="environment"/>, or null; one that only may go
    /// there only when there is no other, as <see cref="LineReleases.Cell"/> has it.
    /// </summary>
    public static VersionDeployment? Latest(IEnumerable<VersionDeployment> deployments, VersionNumber version, string environment)
    {
        ArgumentNullException.ThrowIfNull(deployments);
        return deployments
            .Where(d => d.Version == version && string.Equals(d.Environment, environment, StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => d.State == DeployAttemptState.MayCome)
            .ThenByDescending(d => TimeOf(d.Deployment))
            .ThenByDescending(d => d.Deployment.Attempt)
            .FirstOrDefault();
    }

    /// <summary>
    /// The version each environment runs now, by its targets' newest successful deployment (<see cref="TargetDeployments.Current"/>):
    /// only where every counted target of it runs the whole of the same one. Not in it: an environment that runs something
    /// else or has only some parts of it, or where it is not known (no success read, runs missed or a stage run again since, or a run whose stages could
    /// not be read: whatever its number, it may have deployed last, as <see cref="DeployGuards"/> has it).
    /// </summary>
    public static IReadOnlyDictionary<string, VersionNumber> RunningNow(IEnumerable<TargetDeployments> targets, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var counted = Counted(profile).Select(t => t.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var running = new Dictionary<string, VersionNumber>(StringComparer.OrdinalIgnoreCase);
        foreach (var environment in targets.Where(t => counted.Contains(t.Key)).GroupBy(t => t.Target.Environment, StringComparer.OrdinalIgnoreCase))
        {
            if (environment.Select(t => t.UnknownRuns.Count == 0 && t.Current is { } current ? WholeOf(current, t.History)?.Version : null).Distinct().ToList() is [{ } version])
            {
                running[environment.Key] = version;
            }
        }

        return running;
    }

    /// <summary>A stage's state as an attempt's; null for a stage that did not run.</summary>
    public static DeployAttemptState? StateOf(DeployStageState state) => state switch
    {
        DeployStageState.Succeeded => DeployAttemptState.Succeeded,
        DeployStageState.Failed => DeployAttemptState.Failed,
        DeployStageState.Canceled => DeployAttemptState.Canceled,
        DeployStageState.Running => DeployAttemptState.Running,
        DeployStageState.Queued => DeployAttemptState.Queued,
        DeployStageState.Waiting => DeployAttemptState.Waiting,
        DeployStageState.NotRun => null,
    };

    /// <summary>Whether the page needs the deploy targets (it leases <see cref="DeploymentLists"/> only then).</summary>
    public static bool NeedsDeployments(ActiveConnection connection) =>
        (connection ?? throw new ArgumentNullException(nameof(connection))).Profile.HasDeployments && Counted(connection.Profile).Count > 0;
}

/// <summary>What the runs read say of the versions' deployments: what the cells and the pane's facts are worked out from.</summary>
/// <param name="Targets">The targets that count (<see cref="ReleaseAttempts.Counted"/>).</param>
/// <param name="All">Every deployment of a version to one of them.</param>
/// <param name="Coverage">How far back the runs read go per environment; null: as far as needed (the rules alone).</param>
/// <param name="TargetsReadSince">How far back they go per target (<see cref="ReleaseAttempts.TargetsReadSince"/>).</param>
/// <param name="RunningNow">The version each environment runs now, where that is known (<see cref="ReleaseAttempts.RunningNow"/>).</param>
public sealed record VersionDeployments(
    IReadOnlyList<DeployTarget> Targets,
    IReadOnlyList<VersionDeployment> All,
    RunsCoverage? Coverage,
    IReadOnlyDictionary<string, DateTimeOffset> TargetsReadSince,
    IReadOnlyDictionary<string, VersionNumber> RunningNow)
{
    /// <summary>No targets and no deployments.</summary>
    public static VersionDeployments None { get; } =
        new([], [], null, new Dictionary<string, DateTimeOffset>(), new Dictionary<string, VersionNumber>());

    /// <summary><see cref="All"/> as the rules read them.</summary>
    public IReadOnlyList<EnvironmentAttempt> Attempts { get; } = ReleaseAttempts.Attempts(All);

    /// <summary>What <paramref name="targets"/> say; nothing is covered when none was read.</summary>
    public static VersionDeployments Of(IReadOnlyList<TargetDeployments> targets, ConnectionProfile profile) => new(
        ReleaseAttempts.Counted(profile),
        ReleaseAttempts.Of(targets, profile),
        ReleaseAttempts.Coverage(targets, profile),
        ReleaseAttempts.TargetsReadSince(targets),
        ReleaseAttempts.RunningNow(targets, profile));
}

/// <summary>One deployment of a version to a target.</summary>
/// <param name="Target">The target: an environment may have several.</param>
/// <param name="Version">The version it deployed.</param>
/// <param name="State">What its stage did.</param>
/// <param name="Deployment">The deployment (its run, time and stage).</param>
public sealed record VersionDeployment(DeployTarget Target, VersionNumber Version, DeployAttemptState State, Deployment Deployment)
{
    /// <summary>The target's environment.</summary>
    public string Environment => Target.Environment;

    /// <summary>Whether it is a stage that was run again, and an earlier attempt of it is known to be what the target runs now.</summary>
    public bool IsOverCurrent { get; init; }

    /// <summary>
    /// The success that put the whole of the version there: this one, or for one of only some parts an earlier one. Null
    /// when it left the target with only those parts, or did not succeed.
    /// </summary>
    public Deployment? Whole { get; init; }

    /// <summary>Whether it went to the target with <paramref name="key"/>.</summary>
    public bool IsTo(string key) => string.Equals(Target.Key, key, StringComparison.OrdinalIgnoreCase);
}
