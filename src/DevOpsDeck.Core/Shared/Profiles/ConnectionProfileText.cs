using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// What a connection carries from an imported profile, in words: shown in Settings and in the notice after an import,
/// so the user can see whether an import took.
/// </summary>
public static class ConnectionProfileText
{
    /// <summary>The merge queue's status context, or "none".</summary>
    public static string MergeQueue(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return string.IsNullOrWhiteSpace(profile.MergeQueue?.StatusContext) ? "none" : profile.MergeQueue.StatusContext;
    }

    /// <summary>The default merge strategy in words, or what is used without one.</summary>
    public static string MergeStrategy(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.PullRequests?.DefaultMergeStrategy is { } strategy and not PullRequestMergeStrategy.Unknown
            ? Describe(strategy)
            : $"not set ({Describe(PullRequestMergeStrategy.Squash)})";
    }

    /// <summary>How many days a sprint stays releasing, the default when the release section does not say, "not set" without the section (no phases).</summary>
    public static string ReleasingDays(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Release?.ReleasingDays is { } days and >= 0
            ? Days(days)
            : profile.Release is null ? "not set"
            : $"not set ({Days(ConnectionProfile.DefaultReleasingDays)})";
    }

    /// <summary>The deploy targets in words ("7 targets on 3 environments"), or "not set".</summary>
    public static string Deployments(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!profile.HasDeployments)
        {
            return "not set";
        }

        var targets = profile.Targets.Count;
        var environments = profile.Targets.Select(t => t.Environment).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return $"{WordText.Count(targets, "target")} on {WordText.Count(environments, "environment")}";
    }

    /// <summary>The version tags in words ("v{major}.{minor}.{patch} on orders-api"), or "not set".</summary>
    public static string Versioning(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Versioning is { } versioning ? $"{versioning.Tag} on {versioning.Repository}" : "not set";
    }

    /// <summary>
    /// All of them on one line: "Merge queue: release-train/position. Default merge strategy: Squash commit. Releasing
    /// days: 3 days. Deployments: 7 targets on 3 environments. Versioning: not set."
    /// </summary>
    public static string Summary(ConnectionProfile profile) =>
        $"Merge queue: {MergeQueue(profile)}. Default merge strategy: {MergeStrategy(profile)}. Releasing days: {ReleasingDays(profile)}. "
        + $"Deployments: {Deployments(profile)}. Versioning: {Versioning(profile)}.";

    /// <summary>A merge strategy in words, as Azure DevOps's complete dialog names it.</summary>
    public static string Describe(PullRequestMergeStrategy strategy) => strategy switch
    {
        PullRequestMergeStrategy.Squash => "Squash commit",
        PullRequestMergeStrategy.NoFastForward => "Merge (no fast-forward)",
        PullRequestMergeStrategy.Rebase => "Rebase and fast-forward",
        PullRequestMergeStrategy.RebaseMerge => "Semi-linear merge",
        _ => "Azure DevOps's default",
    };

    private static string Days(int days) => WordText.Count(days, "day");
}
