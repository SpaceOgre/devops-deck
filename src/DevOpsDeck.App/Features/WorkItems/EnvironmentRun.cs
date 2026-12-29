using DevOpsDeck.App.Features.Deployments;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>What one environment runs now, and what is on its way there and ran there before, as the live check reads it.</summary>
/// <param name="Environment">The environment, as the profile names it.</param>
/// <param name="Current">The newest successful deployment on it (of the counted targets), or null when it is not known (<see cref="NotKnownSince"/>).</param>
/// <param name="Commit">The commit that deployment built (a redeploy: the run it deployed again), or null when not known.</param>
/// <param name="Incoming">In-flight deployments to it (waiting for approval, deploying, queued), newest queued first.</param>
/// <param name="Earlier">The successful deployments before <paramref name="Current"/>, newest first: where "since when" looks.</param>
/// <param name="CurrentBuiltFrom">For a redeploy: when its source run was queued, when read (<see cref="DeploymentAt.BuiltFrom"/>).</param>
public sealed record EnvironmentRun(
    string Environment,
    Deployment? Current,
    string? Commit,
    IReadOnlyList<DeploymentAt>? Incoming = null,
    IReadOnlyList<DeploymentAt>? Earlier = null,
    DateTimeOffset? CurrentBuiltFrom = null)
{
    /// <summary>What runs there with its commit, or null when it is not known.</summary>
    public DeploymentAt? CurrentAt => Current is { } current ? new DeploymentAt(current, Commit, CurrentBuiltFrom) : null;

    /// <summary>What runs there, for a tooltip: <c>v2.7.1 (run 20261209.2)</c>.</summary>
    public string Label => Current is { } d ? WorkItemEnvironmentsRule.DeploymentText(d) : NotKnown;

    /// <summary>That what runs there is not known, in words: <c>not known since v2.7.1 was run again</c>, else <c>not known</c>.</summary>
    public string NotKnown => NotKnownSince is null ? "not known" : $"not known {NotKnownSince}";

    /// <summary>From when it is not known: <c>since v2.7.1 was run again</c>; null when it is known, or the runs read do not say.</summary>
    public string? NotKnownSince { get; init; }

    public IReadOnlyList<DeploymentAt> InFlight => Incoming ?? [];

    public IReadOnlyList<DeploymentAt> Before => Earlier ?? [];
}
