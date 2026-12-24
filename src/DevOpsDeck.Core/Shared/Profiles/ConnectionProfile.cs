namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// The sections of an imported profile that the connection keeps (the profile file itself is not kept): saved with the
/// connection in settings, and read by the slices through <c>ActiveConnection.Profile</c>. A new section the slices
/// need goes here, in <see cref="Profile.ConnectionProfile"/>, in <c>SavedConnection</c>, <c>SavedProject</c> and <c>FixtureConnection</c>.
/// The accessors only look things up; the rules that use them belong to the slices.
/// </summary>
/// <param name="MergeQueue">The merge queue's status context and label; null when there is none.</param>
/// <param name="PullRequests">The pull request defaults (the default merge strategy); null when there are none.</param>
/// <param name="Release">The release rhythm (how long a sprint stays releasing, freeze and Prod days); null when there is none.</param>
/// <param name="Environments">The environments in promotion order (name, colour, field, production); null when there are none.</param>
/// <param name="Deployments">The deploy targets and what Deploy and Redeploy send; null when there are none.</param>
/// <param name="Versioning">How versions are tagged; null when there is none.</param>
public sealed record ConnectionProfile(
    MergeQueueSettings? MergeQueue = null,
    PullRequestSettings? PullRequests = null,
    ReleaseRhythm? Release = null,
    IReadOnlyList<EnvironmentSettings>? Environments = null,
    DeploymentSettings? Deployments = null,
    VersioningSettings? Versioning = null)
{
    /// <summary>No profile imported.</summary>
    public static ConnectionProfile None { get; } = new();

    /// <summary>How many days a sprint shows as releasing when the profile's <c>release</c> section leaves <c>releasingDays</c> out; without the section it never does.</summary>
    public const int DefaultReleasingDays = 3;

    /// <summary>Whether the profile has deploy targets: the Deployments page exists only then.</summary>
    public bool HasDeployments => Targets.Count > 0;

    /// <summary>
    /// Why the dialogs ask for nothing extra when the profile has deploy targets and marks no environment as production
    /// (every guard for production depends on that mark); null when it marks one, or has no target.
    /// </summary>
    public string? NoProductionWarning => HasDeployments && !EnvironmentList.Any(e => e.Production)
        ? "No environment is marked as production, so the app guards none: Deploy, Redeploy, Roll back, reruns and approvals never ask for an environment's name. Mark yours in Settings › Team profile › Environments."
        : null;

    /// <summary>Whether the profile has a versioning section: the Releases page exists only then.</summary>
    public bool HasVersioning => Versioning is not null;

    /// <summary>The deploy targets, in profile order; empty without a deployments section.</summary>
    public IReadOnlyList<DeployTarget> Targets => Deployments?.Targets ?? [];

    /// <summary>The environments, in promotion order; empty without any.</summary>
    public IReadOnlyList<EnvironmentSettings> EnvironmentList => Environments ?? [];

    /// <summary>The target whose <see cref="DeployTarget.Key"/> is <paramref name="key"/> (ignoring case), or null.</summary>
    public DeployTarget? Target(string? key) =>
        Targets.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The environment named <paramref name="name"/> (ignoring case), or null.</summary>
    public EnvironmentSettings? Environment(string? name) =>
        EnvironmentList.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the environment named <paramref name="name"/> is a production one; false for an unknown name.</summary>
    public bool IsProduction(string? name) => Environment(name)?.Production == true;
}
