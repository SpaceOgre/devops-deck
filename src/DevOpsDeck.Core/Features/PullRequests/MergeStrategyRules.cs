using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Where the merge strategy that auto-complete sends comes from.</summary>
public enum MergeStrategySource
{
    /// <summary>The pull request already had one in its completion options.</summary>
    PullRequest,

    /// <summary>The target branch's "Require a merge strategy" policy.</summary>
    BranchPolicy,

    /// <summary>The connection's default (the profile's <c>pullRequests.defaultMergeStrategy</c>, else squash).</summary>
    ConnectionDefault,
}

/// <summary>The merge strategy to send and why.</summary>
/// <param name="Strategy">The strategy.</param>
/// <param name="Source">Where it comes from.</param>
public sealed record MergeStrategyChoice(PullRequestMergeStrategy Strategy, MergeStrategySource Source);

/// <summary>
/// The merge strategies a target branch's "Require a merge strategy" policy allows, as read from the pull request's
/// policy evaluations.
/// </summary>
/// <param name="AllowSquash">Squash merge.</param>
/// <param name="AllowNoFastForward">A merge commit (no fast-forward).</param>
/// <param name="AllowRebase">Rebase and fast-forward.</param>
/// <param name="AllowRebaseMerge">Rebase with a merge commit (semi-linear).</param>
public sealed record MergeStrategyPolicy(bool AllowSquash, bool AllowNoFastForward, bool AllowRebase, bool AllowRebaseMerge);

/// <summary>
/// Which merge strategy "Set auto-complete" sends, so it never falls back to Azure DevOps's default (a merge commit)
/// that a branch policy may block. Plain functions; where the rule comes from is in <c>docs/agents/pull-requests.md</c>.
/// </summary>
public static class MergeStrategyRules
{
    /// <summary>The strategy used when neither the pull request, a policy nor the profile names one.</summary>
    public const PullRequestMergeStrategy FallbackDefault = PullRequestMergeStrategy.Squash;

    /// <summary>
    /// The strategy to send: the pull request's own when there is no policy or the policy allows it, else what the
    /// target branch's merge strategy policy allows (squash if allowed, else the first of rebase, rebase with merge
    /// commit, no fast-forward), else <paramref name="connectionDefault"/>, else squash. A pull request's own strategy
    /// that the policy forbids would block completion, so the policy's pick replaces it.
    /// </summary>
    public static MergeStrategyChoice Choose(
        PullRequestMergeStrategy? current,
        MergeStrategyPolicy? policy,
        PullRequestMergeStrategy? connectionDefault)
    {
        var fromPolicy = policy is null ? null : FromPolicy(policy);
        if (IsKnown(current) && (fromPolicy is null || Allows(policy!, current!.Value)))
        {
            return new MergeStrategyChoice(current!.Value, MergeStrategySource.PullRequest);
        }

        if (fromPolicy is { } allowed)
        {
            return new MergeStrategyChoice(allowed, MergeStrategySource.BranchPolicy);
        }

        return new MergeStrategyChoice(IsKnown(connectionDefault) ? connectionDefault!.Value : FallbackDefault, MergeStrategySource.ConnectionDefault);
    }

    /// <summary>The policy's pick: squash if allowed, else rebase, rebase with merge commit, no fast-forward; null when it allows none.</summary>
    public static PullRequestMergeStrategy? FromPolicy(MergeStrategyPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return policy switch
        {
            { AllowSquash: true } => PullRequestMergeStrategy.Squash,
            { AllowRebase: true } => PullRequestMergeStrategy.Rebase,
            { AllowRebaseMerge: true } => PullRequestMergeStrategy.RebaseMerge,
            { AllowNoFastForward: true } => PullRequestMergeStrategy.NoFastForward,
            _ => null,
        };
    }

    /// <summary>
    /// The enabled, applicable "Require a merge strategy" policy among a pull request's evaluations, or null when it
    /// has none. A policy written before the <c>allow*</c> settings with only <c>useSquashMerge</c> allows squash.
    /// With several (a repository and a cross-repository policy), a strategy must be allowed by all of them.
    /// </summary>
    public static MergeStrategyPolicy? FindPolicy(IReadOnlyList<PolicyEvaluationRecord> evaluations)
    {
        ArgumentNullException.ThrowIfNull(evaluations);
        MergeStrategyPolicy? found = null;
        foreach (var evaluation in evaluations)
        {
            if (evaluation.Configuration is not { IsEnabled: true, Type.Id: var type } configuration
                || type != PolicyTypes.MergeStrategy
                || evaluation.Status == PolicyEvaluationStatus.NotApplicable)
            {
                continue;
            }

            var settings = configuration.Settings;
            var anyAllow = settings is { AllowSquash: not null } or { AllowNoFastForward: not null } or { AllowRebase: not null } or { AllowRebaseMerge: not null };
            var policy = anyAllow
                ? new MergeStrategyPolicy(settings!.AllowSquash == true, settings.AllowNoFastForward == true, settings.AllowRebase == true, settings.AllowRebaseMerge == true)
                : new MergeStrategyPolicy(settings?.UseSquashMerge == true, settings?.UseSquashMerge != true, false, false);
            found = found is null
                ? policy
                : new MergeStrategyPolicy(
                    found.AllowSquash && policy.AllowSquash,
                    found.AllowNoFastForward && policy.AllowNoFastForward,
                    found.AllowRebase && policy.AllowRebase,
                    found.AllowRebaseMerge && policy.AllowRebaseMerge);
        }

        return found;
    }

    /// <summary>Whether <paramref name="policy"/> allows <paramref name="strategy"/>.</summary>
    public static bool Allows(MergeStrategyPolicy policy, PullRequestMergeStrategy strategy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return strategy switch
        {
            PullRequestMergeStrategy.Squash => policy.AllowSquash,
            PullRequestMergeStrategy.NoFastForward => policy.AllowNoFastForward,
            PullRequestMergeStrategy.Rebase => policy.AllowRebase,
            PullRequestMergeStrategy.RebaseMerge => policy.AllowRebaseMerge,
            _ => false,
        };
    }

    /// <summary>A strategy in words, as Azure DevOps's complete dialog names it.</summary>
    public static string Describe(PullRequestMergeStrategy strategy) => ConnectionProfileText.Describe(strategy);

    /// <summary>Why this strategy, in words, for the confirm dialog.</summary>
    public static string DescribeSource(MergeStrategySource source, string targetBranch) => source switch
    {
        MergeStrategySource.PullRequest => "already chosen on the pull request",
        MergeStrategySource.BranchPolicy => $"allowed by the merge strategy policy on {targetBranch}",
        _ => "the connection's default",
    };

    private static bool IsKnown(PullRequestMergeStrategy? strategy) =>
        strategy is PullRequestMergeStrategy.Squash or PullRequestMergeStrategy.NoFastForward
            or PullRequestMergeStrategy.Rebase or PullRequestMergeStrategy.RebaseMerge;
}
