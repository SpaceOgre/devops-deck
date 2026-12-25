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

    /// <summary>The team profile's <c>pullRequests.defaultMergeStrategy</c>.</summary>
    ProfileDefault,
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
/// Which merge strategy "Set auto-complete" sends, or that the person has to choose it: never Azure DevOps's default (a merge
/// commit), which a branch policy may block, and never one of the app's own. Plain functions; where the rule comes from is in <c>docs/agents/pull-requests.md</c>.
/// </summary>
public static class MergeStrategyRules
{
    // In the order of Azure DevOps's own complete dialog.
    private static readonly PullRequestMergeStrategy[] _all =
        [PullRequestMergeStrategy.NoFastForward, PullRequestMergeStrategy.Squash, PullRequestMergeStrategy.Rebase, PullRequestMergeStrategy.RebaseMerge];

    /// <summary>
    /// The strategy to send when something decides it, else null: then the person has to choose one of
    /// <see cref="Allowed"/>, and nothing is sent before that. In order: the pull request's own, the only one the target
    /// branch's merge strategy policy allows, <paramref name="profileDefault"/>. One the policy forbids would block
    /// completion, so it decides nothing.
    /// </summary>
    public static MergeStrategyChoice? Decided(
        PullRequestMergeStrategy? current,
        MergeStrategyPolicy? policy,
        PullRequestMergeStrategy? profileDefault)
    {
        var allowed = Allowed(policy);
        return current is { } own && allowed.Contains(own) ? new MergeStrategyChoice(own, MergeStrategySource.PullRequest)
            : allowed is [var only] ? new MergeStrategyChoice(only, MergeStrategySource.BranchPolicy)
            : profileDefault is { } set && allowed.Contains(set) ? new MergeStrategyChoice(set, MergeStrategySource.ProfileDefault)
            : null;
    }

    /// <summary>
    /// The strategies the policy allows, in the order Azure DevOps lists them: all four without a policy, and also when it
    /// allows none (two policies with nothing in common), which no choice here can put right.
    /// </summary>
    public static IReadOnlyList<PullRequestMergeStrategy> Allowed(MergeStrategyPolicy? policy) =>
        policy is not null && _all.Where(s => Allows(policy, s)).ToList() is { Count: > 0 } allowed ? allowed : _all;

    /// <summary>Why the person is asked, in words: what does not decide it.</summary>
    public static string WhyAsked(
        PullRequestMergeStrategy? current,
        MergeStrategyPolicy? policy,
        PullRequestMergeStrategy? profileDefault,
        string targetBranch)
    {
        if (policy is null)
        {
            return $"Neither the pull request, a policy on {targetBranch} nor a team profile says how to merge it.";
        }

        if (!AllowsAny(policy))
        {
            return $"The merge strategy policies on {targetBranch} allow no strategy in common, so it may not complete with any of these.";
        }

        var forbidden = IsKnown(current) ? $"The pull request's own, {Describe(current!.Value)}, is not one of them."
            : IsKnown(profileDefault) ? $"The team profile's default, {Describe(profileDefault!.Value)}, is not one of them."
            : "Neither the pull request nor a team profile says which.";
        return $"The merge strategy policy on {targetBranch} allows these. {forbidden}";
    }

    /// <summary>
    /// The pull request's own strategy, or null when it names none. The older <c>squashMerge</c> counts as squash only where
    /// Azure DevOps uses it: without a <c>mergeStrategy</c> and without a merge strategy policy.
    /// </summary>
    public static PullRequestMergeStrategy? Own(CompletionSettings? completion, MergeStrategyPolicy? policy) =>
        completion is { MergeStrategy: null, SquashMerge: true } && policy is null ? PullRequestMergeStrategy.Squash : completion?.MergeStrategy;

    /// <summary>
    /// What the enabled, applicable "Require a merge strategy" policies among a pull request's evaluations allow, or null
    /// when there is none. A policy written before the <c>allow*</c> settings with only <c>useSquashMerge</c> allows squash.
    /// A strategy must be allowed by every required one (a repository and a cross-repository policy, say). Optional ones only
    /// narrow that while something is left: one with nothing in common with the required ones is left out, and so are all
    /// of them when they have nothing in common with each other. One that does not say whether it blocks is required.
    /// </summary>
    public static MergeStrategyPolicy? FindPolicy(IReadOnlyList<PolicyEvaluationRecord> evaluations)
    {
        ArgumentNullException.ThrowIfNull(evaluations);
        var policies = evaluations
            .Where(e => e.Configuration is { IsInForce: true, Type.Id: var type } && type == PolicyTypes.MergeStrategy
                && e.Status != PolicyEvaluationStatus.NotApplicable)
            .Select(e => (IsRequired: e.Configuration!.IsBlocking != false, Allowed: PolicyOf(e.Configuration.Settings)))
            .ToList();
        var required = policies.Where(p => p.IsRequired).Select(p => p.Allowed).Aggregate((MergeStrategyPolicy?)null, Both);
        var narrowed = policies
            .Where(p => !p.IsRequired && AllowsAny(Both(required, p.Allowed)))
            .Select(p => p.Allowed)
            .Aggregate(required, Both);
        return narrowed is not null && AllowsAny(narrowed) ? narrowed : required;
    }

    private static MergeStrategyPolicy PolicyOf(PolicySettings? settings) =>
        settings is { AllowSquash: not null } or { AllowNoFastForward: not null } or { AllowRebase: not null } or { AllowRebaseMerge: not null }
            ? new MergeStrategyPolicy(settings.AllowSquash == true, settings.AllowNoFastForward == true, settings.AllowRebase == true, settings.AllowRebaseMerge == true)
            : new MergeStrategyPolicy(settings?.UseSquashMerge == true, settings?.UseSquashMerge != true, false, false);

    private static MergeStrategyPolicy Both(MergeStrategyPolicy? one, MergeStrategyPolicy other) =>
        one is null
            ? other
            : new MergeStrategyPolicy(
                one.AllowSquash && other.AllowSquash,
                one.AllowNoFastForward && other.AllowNoFastForward,
                one.AllowRebase && other.AllowRebase,
                one.AllowRebaseMerge && other.AllowRebaseMerge);

    private static bool AllowsAny(MergeStrategyPolicy policy) => _all.Any(s => Allows(policy, s));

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
            // The client's enum of what Azure DevOps sends: no policy allows one it does not know.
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
        MergeStrategySource.ProfileDefault => "the team profile's default",
    };

    /// <summary>What a strategy does to the target branch's history, in plain words.</summary>
    public static string Meaning(PullRequestMergeStrategy strategy, string targetBranch) => strategy switch
    {
        PullRequestMergeStrategy.Squash => $"All commits become one new commit on {targetBranch}.",
        PullRequestMergeStrategy.Rebase => $"Each commit is replayed on top of {targetBranch}, without a merge commit.",
        PullRequestMergeStrategy.RebaseMerge => $"Each commit is replayed on top of {targetBranch}, then joined by a merge commit.",
        // NoFastForward; the client's enum of what Azure DevOps sends, and an unknown one is never sent.
        _ => $"Every commit is kept, and a merge commit joins them to {targetBranch}.",
    };

    private static bool IsKnown(PullRequestMergeStrategy? strategy) =>
        strategy is PullRequestMergeStrategy.Squash or PullRequestMergeStrategy.NoFastForward
            or PullRequestMergeStrategy.Rebase or PullRequestMergeStrategy.RebaseMerge;
}
