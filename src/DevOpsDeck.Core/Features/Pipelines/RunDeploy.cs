namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>One deploy target a rerun reaches.</summary>
/// <param name="Target">The target as it is shown: <c>orders-api · Prod</c>.</param>
/// <param name="Environment">Its environment's name in the profile.</param>
/// <param name="IsProduction">Whether the profile marks that environment as production.</param>
/// <param name="Now">What it runs now: <c>v2.8.0 (run 9128)</c>.</param>
/// <param name="Deploys">What the run deploys: <c>v2.7.1</c>.</param>
/// <param name="Age">Whether that is older than what runs now.</param>
/// <param name="InFlight">What waits or runs there already: <c>v2.8.0 waiting for approval (run 9131)</c>, or null.</param>
/// <param name="After">The stage that deploys it when that stage did not fail itself but comes after one that did; else null.</param>
/// <param name="NotAllowed">That the profile does not allow the run's branch there, as a sentence; null when it does, or does not say.</param>
public sealed record RunDeploy(
    string Target, string Environment, bool IsProduction, string Now, string Deploys, RunDeployAge Age, string? InFlight = null, string? After = null,
    string? NotAllowed = null);

/// <summary>Whether a run deploys something older than what a target runs now.</summary>
public enum RunDeployAge
{
    /// <summary>The same, or newer.</summary>
    NotOlder,

    /// <summary>Older: it takes the environment back.</summary>
    Older,

    /// <summary>It cannot be compared.</summary>
    Unknown,
}
