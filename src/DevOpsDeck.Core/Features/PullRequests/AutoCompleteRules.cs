using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>When auto-complete can be set and cancelled, what is sent, and what is said of it: one for both apps.</summary>
public static class AutoCompleteRules
{
    /// <summary>Whether it can be set: not on a draft, and not when it is already set.</summary>
    public static ActionAvailability CheckSet(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (PullRequestRules.Closed(pr) is { } closed)
        {
            return closed;
        }

        if (pr.IsDraft)
        {
            return ActionAvailability.Unavailable("A draft cannot auto-complete; publish it first.");
        }

        return pr.AutoCompleteSetBy is { } setBy
            ? ActionAvailability.Unavailable($"Auto-complete is already set by {setBy}.")
            : ActionAvailability.Available;
    }

    /// <summary>Whether it can be cancelled: only when it is set, whoever set it.</summary>
    public static ActionAvailability CheckCancel(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (PullRequestRules.Closed(pr) is { } closed)
        {
            return closed;
        }

        return pr.AutoCompleteSetBy is null
            ? ActionAvailability.Unavailable("Auto-complete is not set.")
            : ActionAvailability.Available;
    }

    /// <summary>The merge strategy to send and why, or null when nothing decides it and the person is asked (<see cref="MergeStrategyRules.Decided"/>).</summary>
    public static MergeStrategyChoice? Strategy(PullRequestSnapshot pr, PullRequestMergeStrategy? profileDefault)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return MergeStrategyRules.Decided(MergeStrategyRules.Own(pr.Completion, pr.MergePolicy), pr.MergePolicy, profileDefault);
    }

    /// <summary>
    /// The completion options to send: the pull request's own, else the <paramref name="defaults"/>, always
    /// with <paramref name="strategy"/>.
    /// </summary>
    public static GitPullRequestCompletionOptions Options(PullRequestSnapshot pr, PullRequestMergeStrategy strategy, AutoCompleteDefaults defaults) =>
        OptionsOf(pr, defaults) with { MergeStrategy = strategy };

    /// <summary>The same before a strategy is chosen: what else happens is the same whichever it is.</summary>
    public static GitPullRequestCompletionOptions OptionsOf(PullRequestSnapshot pr, AutoCompleteDefaults defaults)
    {
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(defaults);
        return pr.Completion?.ToOptions() ?? new GitPullRequestCompletionOptions(null, defaults.DeleteSourceBranch, defaults.TransitionWorkItems);
    }

    /// <summary>What happens to the source branch: <c>feature/export-retry is deleted</c>.</summary>
    public static string BranchAfter(PullRequestSnapshot pr, GitPullRequestCompletionOptions options)
    {
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(options);
        return options.DeleteSourceBranch == true ? $"{pr.SourceBranch} is deleted" : $"{pr.SourceBranch} is kept";
    }

    /// <summary>What happens to the linked work items, inside a sentence.</summary>
    public static string WorkItemsAfter(GitPullRequestCompletionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.TransitionWorkItems == true
            ? "linked work items move on to their next state (such as Resolved or Closed)"
            : "linked work items are left as they are";
    }

    /// <summary>
    /// What is sent again from the pull request's own options and is no choice of this question: its merge commit message
    /// and the checks auto-complete was told not to wait for, a sentence each; empty when it has neither.
    /// </summary>
    public static IReadOnlyList<string> Kept(GitPullRequestCompletionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var kept = new List<string>();
        if (options.AutoCompleteIgnoreConfigIds is { Count: > 0 } ignored)
        {
            var checks = ignored.Count == 1 ? "1 optional check" : $"{ignored.Count.ToString(CultureInfo.InvariantCulture)} optional checks";
            kept.Add($"As before, it does not wait for {checks}.");
        }

        if (options.MergeCommitMessage?.Trim() is { Length: > 0 } message)
        {
            var line = message.ReplaceLineEndings(" ");
            kept.Add($"The merge commit message stays: \"{(line.Length > 200 ? string.Concat(line.AsSpan(0, 199), "…") : line)}\"");
        }

        return kept;
    }

    /// <summary>What is said once it is set.</summary>
    public static string DoneSet(int id, PullRequestMergeStrategy strategy) =>
        $"Auto-complete set on !{id.ToString(CultureInfo.InvariantCulture)} ({MergeStrategyRules.Describe(strategy).ToLowerInvariant()}).";

    /// <summary>What is said when setting it merged the pull request.</summary>
    public static string DoneMerged(int id) => $"Auto-complete was set, and !{id.ToString(CultureInfo.InvariantCulture)} is merged.";

    /// <summary>What cancelling does, with what it does to the merge queue of <paramref name="queue"/>.</summary>
    public static string EffectOfCancel(PullRequestSnapshot pr, MergeQueueSettings? queue)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return $"The pull request stays open until someone completes it; auto-complete was set by {pr.AutoCompleteSetBy ?? "someone"}.{MergeQueueNote.OnCancel(queue, pr)}";
    }

    /// <summary>What is said once it is cancelled.</summary>
    public static string DoneCancel(int id) => $"Auto-complete cancelled on !{id.ToString(CultureInfo.InvariantCulture)}.";

    /// <summary>
    /// What auto-complete on <paramref name="pr"/> would wait for, from its policy evaluations of now. That nothing is open is said only when
    /// that is certain: each policy is met, the optional ones it waits for too, it merges cleanly, and no reviewer stands against it.
    /// </summary>
    public static AutoCompleteWait WaitsFor(PullRequestSnapshot pr, IReadOnlyList<PolicyEvaluationRecord> evaluations, IReadOnlyList<IdentityRefWithVote> reviewers)
    {
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(evaluations);
        ArgumentNullException.ThrowIfNull(reviewers);
        List<string> open = [];
        List<AutoCompleteDoubt> doubts = [];
        HashSet<Guid> named = [];
        foreach (var evaluation in evaluations.Where(e => IsWaitedFor(pr, e)))
        {
            if (PullRequestRules.OpenPolicyName(evaluation, reviewers) is not { } name)
            {
                doubts.Add(AutoCompleteDoubt.Policy);
                continue;
            }

            open.Add(name);
            if (evaluation.Configuration is { Type.Id: var type, Settings.RequiredReviewerIds: { } ids } && type == PolicyTypes.RequiredReviewers)
            {
                named.UnionWith(ids.Select(id => Guid.TryParse(id, out var one) ? one : Guid.Empty));
            }
        }

        if (pr.HasConflicts)
        {
            open.Add("The merge conflicts to be solved");
        }

        // One whom an open policy names is not said again.
        List<string> notVoted = [.. pr.Reviewers.Where(r => r is { IsRequired: true, HasDeclined: false, Vote: PullRequestRules.NoVote } && !(Guid.TryParse(r.Id, out var id) && named.Contains(id))).Select(r => r.Name)];
        if (open.Count > 0)
        {
            return new AutoCompleteWait.Open([.. notVoted.Concat(open).Distinct(StringComparer.Ordinal)]);
        }

        if (pr.MergesCleanly != true)
        {
            doubts.Add(AutoCompleteDoubt.MergeStatus);
        }

        if (pr.Reviewers.Any(r => r.Vote < PullRequestRules.NoVote))
        {
            doubts.Add(AutoCompleteDoubt.VoteAgainst);
        }

        if (pr.Reviewers.Any(r => r is { IsRequired: true, HasDeclined: true }))
        {
            doubts.Add(AutoCompleteDoubt.Declined);
        }

        if (notVoted.Count > 0)
        {
            doubts.Add(AutoCompleteDoubt.NotVoted);
        }

        return doubts.Count == 0 ? new AutoCompleteWait.AtOnce() : new AutoCompleteWait.NotKnown([.. doubts.Distinct()], notVoted);
    }

    // Azure DevOps waits for an optional policy too, unless the options say that it does not.
    private static bool IsWaitedFor(PullRequestSnapshot pr, PolicyEvaluationRecord evaluation) => evaluation switch
    {
        { Status: PolicyEvaluationStatus.Approved or PolicyEvaluationStatus.NotApplicable } or { Configuration.IsInForce: false } => false,
        { Configuration: { IsBlocking: false, Id: var id } } => pr.Completion?.AutoCompleteIgnoreConfigIds?.Contains(id) != true,
        _ => true,
    };
}

/// <summary>What auto-complete would wait for if it was set now.</summary>
public closed record AutoCompleteWait
{
    /// <summary>Nothing is open, and that is certain: Azure DevOps merges it at once.</summary>
    public sealed record AtOnce : AutoCompleteWait;

    /// <param name="What">What is open, as each is named elsewhere.</param>
    public sealed record Open(IReadOnlyList<string> What) : AutoCompleteWait;

    /// <summary>It is not certain whether something holds it.</summary>
    /// <param name="Why">Each reason once; at least one.</param>
    /// <param name="NotVoted">The required reviewers without a vote whom no open policy asks for.</param>
    public sealed record NotKnown(IReadOnlyList<AutoCompleteDoubt> Why, IReadOnlyList<string> NotVoted) : AutoCompleteWait;
}

/// <summary>Why it is not certain whether something holds a merge.</summary>
public enum AutoCompleteDoubt
{
    /// <summary>A policy that is not met has no name to say.</summary>
    Policy,

    /// <summary>Azure DevOps does not say now whether it merges without conflicts.</summary>
    MergeStatus,

    /// <summary>Somebody rejected it or waits for the author.</summary>
    VoteAgainst,

    /// <summary>A required reviewer declined to review it.</summary>
    Declined,

    /// <summary>A required reviewer has not voted. Azure DevOps does not document that it waits for one no policy asks for.</summary>
    NotVoted,
}

/// <summary>A pull request as it is now, with what its policies say of auto-complete.</summary>
/// <param name="PullRequest">With the ways to merge that its target branch allows.</param>
/// <param name="Wait">What auto-complete would wait for.</param>
public sealed record AutoCompleteRead(PullRequestSnapshot PullRequest, AutoCompleteWait Wait);

/// <summary>Reads what a question about auto-complete rests on.</summary>
public static class LoadAutoComplete
{
    /// <summary>For setting it: the pull request and its policies as they are now. Two requests, and what cannot be read is thrown: without the policies nothing is known to be allowed.</summary>
    public static async Task<AutoCompleteRead> ForSettingAsync(ActiveConnection connection, int id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var me = await connection.GetUserIdAsync(cancellationToken);
        var pr = await connection.Git.GetPullRequestAsync(connection.Project, id, cancellationToken);
        var evaluations = await connection.Git.ListPolicyEvaluationsAsync(connection.Project, connection.ProjectId, id, cancellationToken);
        var now = LoadPullRequests.Map(pr, PullRequestGroup.Other, me, new(null, null, evaluations));
        return new AutoCompleteRead(now, AutoCompleteRules.WaitsFor(now, evaluations, pr.Reviewers ?? []));
    }

    /// <summary>
    /// For cancelling it: <paramref name="pr"/> with where it stands in the merge queue of <paramref name="queue"/>, which it leaves. One
    /// request, and none when auto-complete is not what puts it there. What cannot be read is said as that.
    /// </summary>
    public static async Task<PullRequestSnapshot> ForCancellingAsync(ActiveConnection connection, PullRequestSnapshot pr, MergeQueueSettings? queue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        if (queue is not { IsJoinedByAutoComplete: true })
        {
            return pr;
        }

        try
        {
            return pr with { MergeQueue = MergeQueueStatus.Find(await PostedStatuses.ReadAsync(connection, pr.RepositoryId, pr.Id, cancellationToken), queue) };
        }
        catch (AdoApiException)
        {
            return pr with { MergeQueue = MergeQueueStatus.NotRead };
        }
    }
}
