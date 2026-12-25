using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// What a policy that needs approvals says about whose count: one that is on, applies to the pull request and blocks it. A setting
/// the answer leaves out is null: not known, never no.
/// </summary>
/// <param name="Kind">Which of the two policies it is.</param>
/// <param name="Needed">How many approvals it needs; null when it does not say.</param>
/// <param name="CreatorCounts">The approval of the one who made the pull request counts; for this policy alone.</param>
/// <param name="BlocksLastPusher">The approval of the one who pushed last does not count.</param>
/// <param name="EveryPush">Every push needs an approval, and nobody's counts for a push of their own.</param>
/// <param name="IsMet">Its evaluation says that it has what it needs.</param>
public sealed record VotePolicy(VotePolicyKind Kind, int? Needed, bool? CreatorCounts, bool? BlocksLastPusher, bool? EveryPush, bool IsMet)
{
    /// <summary>I am one of the reviewers it adds; null when that is not known, as with a group that may have me in it. Not said of the minimum.</summary>
    public bool? AsksMe { get; init; }
}

public enum VotePolicyKind
{
    /// <summary>A minimum number of reviewers.</summary>
    Minimum,

    /// <summary>The policy that adds reviewers by itself.</summary>
    Included,
}

/// <summary>Who pushed to a pull request, as far as a policy asks for it.</summary>
public closed record Pushes
{
    /// <param name="IsLastMine">The last push is mine: the last iteration's, not the last commit's author.</param>
    /// <param name="IsAnyMine">One of them is.</param>
    public sealed record Read(bool IsLastMine, bool IsAnyMine) : Pushes;

    /// <summary>Not asked for, or it could not be read.</summary>
    public sealed record NotRead : Pushes;

    /// <summary>It was read, and does not say who.</summary>
    public sealed record NotSaid : Pushes;

    /// <summary>Of a pull request's iterations; one without its author makes it not known.</summary>
    public static Pushes Of(IReadOnlyList<GitPullRequestIteration> iterations, Guid me)
    {
        ArgumentNullException.ThrowIfNull(iterations);
        return iterations.Count == 0 || iterations.Any(i => !Guid.TryParse(i.Author?.Id, out _))
            ? new NotSaid()
            : new Read(PersonKey.IsSame(iterations.MaxBy(i => i.Id)!.Author!.Id, me), iterations.Any(i => PersonKey.IsSame(i.Author!.Id, me)));
    }
}

public enum WhyNotCounted
{
    /// <summary>I made the pull request.</summary>
    Creator,

    /// <summary>I pushed last.</summary>
    LastPusher,
}

/// <summary>What the policy of the other kind says of the same approval.</summary>
public enum OtherPolicy
{
    /// <summary>There is none, or it is not known.</summary>
    SaysNothing,
    CountsIt,
    DoesNotCountIt,
}

/// <summary>
/// Whether my approval of a pull request counts where its target branch needs approvals: from the policy evaluations of this pull
/// request and nothing else, never assumed. The one rule for both apps. What is met after the vote is the evaluation's to say.
/// </summary>
public closed record ApprovalCount
{
    /// <summary>Every setting that could say no was read, and none does.</summary>
    /// <param name="Needed">How many approvals the branch needs; null when a policy does not say.</param>
    public sealed record Counts(int? Needed) : ApprovalCount;

    /// <param name="Policy">Which policy does not count it. Of both, the minimum.</param>
    /// <param name="Why">Why not.</param>
    /// <param name="Other">What the policy of the other kind says.</param>
    public sealed record DoesNotCount(VotePolicyKind Policy, WhyNotCounted Why, OtherPolicy Other) : ApprovalCount;

    /// <summary>I pushed to it, and a policy needs an approval of every push by somebody else: whether mine is enough depends on who approved before.</summary>
    public sealed record MayNeedAnother : ApprovalCount;

    /// <summary>No number of approvals is needed.</summary>
    public sealed record NoPolicy : ApprovalCount;

    /// <summary>The policies could not be read.</summary>
    public sealed record NotRead : ApprovalCount;

    /// <summary>A policy asks who pushed, and that could not be read.</summary>
    public sealed record PushesNotRead : ApprovalCount;

    /// <summary>A policy leaves out a setting that decides it, or has it in a way this app does not know.</summary>
    public sealed record NotKnown : ApprovalCount;
}

/// <summary>The rule behind <see cref="ApprovalCount"/>.</summary>
public static class ApprovalCountRules
{
    // The worst one decides, so in that order.
    private enum Says
    {
        Nothing,
        Yes,
        MayNeedAnother,
        LeftOut,
        PushesNotRead,
        NotLastPusher,
        NotCreator,
    }

    /// <summary>The policies of a pull request that need approvals.</summary>
    /// <param name="evaluations">Its policy evaluations.</param>
    /// <param name="me">Who I am.</param>
    /// <param name="people">The ids of its reviewers that are a person, not a group.</param>
    public static IReadOnlyList<VotePolicy> Policies(IReadOnlyList<PolicyEvaluationRecord> evaluations, Guid me, IEnumerable<string?> people)
    {
        ArgumentNullException.ThrowIfNull(evaluations);
        ArgumentNullException.ThrowIfNull(people);
        var persons = people.ToList();
        return [.. PullRequestRules.ReviewerEvaluations(evaluations).Where(e => e.Configuration!.IsBlocking != false).Select(e => PolicyOf(e, me, persons))];
    }

    /// <summary>The ids of the reviewers of <paramref name="pr"/> that are a person, not a group.</summary>
    public static IEnumerable<string?> PeopleOf(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return pr.Reviewers.Where(r => !r.IsGroup).Select(r => r.Id);
    }

    /// <summary>
    /// Whether it is certain that my approval moves nothing that <paramref name="pr"/> waits for: every policy that asks for approvals,
    /// also an optional one that auto-complete waits for, refuses it or does not mean me, no vote of mine against it is taken back with
    /// it, and I am no required reviewer, nor may be one in a group.
    /// </summary>
    public static bool CountsNowhere(PullRequestSnapshot pr, IReadOnlyList<PolicyEvaluationRecord> evaluations, Guid me, Pushes pushes)
    {
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(evaluations);
        ArgumentNullException.ThrowIfNull(pushes);
        var persons = PeopleOf(pr).ToList();
        return (pr.MyVote ?? PullRequestRules.NoVote) >= PullRequestRules.NoVote
            && !pr.Reviewers.Any(r => r.IsRequired && (r.IsMe || r.IsGroup))
            && PullRequestRules.ReviewerEvaluations(evaluations)
                .Where(e => e.Configuration!.IsBlocking != false || pr.Completion?.AutoCompleteIgnoreConfigIds?.Contains(e.Configuration.Id) != true)
                .Select(e => PolicyOf(e, me, persons))
                .All(p => p.Kind switch
                {
                    VotePolicyKind.Minimum => MinimumSays(p, pr.CreatedByMe, pushes) is Says.NotCreator or Says.NotLastPusher,
                    VotePolicyKind.Included => p.AsksMe == false || CreatorSays(p, pr.CreatedByMe) == Says.NotCreator,
                });
    }

    private static VotePolicy PolicyOf(PolicyEvaluationRecord evaluation, Guid me, List<string?> people)
    {
        var configuration = evaluation.Configuration!;
        var settings = configuration.Settings;
        return new VotePolicy(
            configuration.Type!.Id == PolicyTypes.MinimumReviewers ? VotePolicyKind.Minimum : VotePolicyKind.Included,
            settings?.MinimumApproverCount is > 0 and var needed ? needed : null,
            // One that does not say whether it blocks may be one that says no.
            configuration.IsBlocking is null ? null : settings?.CreatorVoteCounts, settings?.BlockLastPusherVote, settings?.RequireVoteOnEachIteration,
            evaluation.Status == PolicyEvaluationStatus.Approved)
        {
            AsksMe = settings?.RequiredReviewerIds is not { Count: > 0 } asked ? null
                : asked.Any(id => PersonKey.IsSame(id, me)) ? true
                : asked.All(id => Guid.TryParse(id, out var one) && people.Exists(p => PersonKey.IsSame(p, one))) ? false
                : null,
        };
    }

    /// <summary>
    /// Whether auto-complete waits for nothing but approvals: no conflict, and every other policy that it waits for is met. An
    /// optional one is waited for unless the pull request says that it is not.
    /// </summary>
    public static bool OnlyWaitsForApprovals(PullRequestSnapshot pr, IReadOnlyList<PolicyEvaluationRecord> evaluations)
    {
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(evaluations);
        return !pr.HasConflicts && evaluations.All(e => e switch
        {
            { Status: PolicyEvaluationStatus.Approved or PolicyEvaluationStatus.NotApplicable } or { Configuration.IsInForce: false } => true,
            { Configuration: { IsBlocking: true, Type.Id: var type } } when type == PolicyTypes.MinimumReviewers => true,
            { Configuration: { IsBlocking: false, Id: var id } } => pr.Completion?.AutoCompleteIgnoreConfigIds?.Contains(id) == true,
            _ => false,
        });
    }

    /// <summary>
    /// Whether <see cref="Of"/> has to know who pushed: a policy asks it, or does not say that it does not. Not where mine does not
    /// count anyway, as the one who made it.
    /// </summary>
    public static bool AsksWhoPushed(IReadOnlyList<VotePolicy>? policies, bool createdByMe) =>
        policies?.Where(p => p.Kind == VotePolicyKind.Minimum).ToList() is { } minimum
        && minimum.Exists(p => p.BlocksLastPusher != false || p.EveryPush != false)
        && !(createdByMe && minimum.Exists(p => p.CreatorCounts == false));

    /// <param name="policies">Those of this pull request; null when they are not read.</param>
    /// <param name="createdByMe">I made the pull request.</param>
    /// <param name="pushes">Who pushed to it.</param>
    public static ApprovalCount Of(IReadOnlyList<VotePolicy>? policies, bool createdByMe, Pushes pushes)
    {
        ArgumentNullException.ThrowIfNull(pushes);
        if (policies is null)
        {
            return new ApprovalCount.NotRead();
        }

        var minimum = Worst(policies.Where(p => p.Kind == VotePolicyKind.Minimum).Select(p => MinimumSays(p, createdByMe, pushes)));

        // Its one setting about whose approval counts is about the creator's, and only when it asks the creator.
        var included = createdByMe ? Worst(policies.Where(p => p.Kind == VotePolicyKind.Included).Select(IncludedSays)) : Says.Nothing;
        if (included == Says.NotCreator && minimum is not (Says.NotCreator or Says.NotLastPusher))
        {
            return new ApprovalCount.DoesNotCount(VotePolicyKind.Included, WhyNotCounted.Creator, OtherOf(minimum));
        }

        return minimum switch
        {
            Says.NotCreator => new ApprovalCount.DoesNotCount(VotePolicyKind.Minimum, WhyNotCounted.Creator, OtherOf(included)),
            Says.NotLastPusher => new ApprovalCount.DoesNotCount(VotePolicyKind.Minimum, WhyNotCounted.LastPusher, OtherOf(included)),
            Says.PushesNotRead => new ApprovalCount.PushesNotRead(),
            Says.LeftOut => new ApprovalCount.NotKnown(),
            Says.MayNeedAnother => new ApprovalCount.MayNeedAnother(),
            Says.Yes => included == Says.LeftOut ? new ApprovalCount.NotKnown() : new ApprovalCount.Counts(NeededOf(policies)),
            Says.Nothing => new ApprovalCount.NoPolicy(),
        };
    }

    /// <summary>
    /// Whether it is certain that mine is the last approval that <paramref name="pr"/> waits for. False when it is not, and when
    /// anything about it is open: whose approval counts already, a required reviewer who has not voted, a vote against it,
    /// or something else that holds it (<see cref="OnlyWaitsForApprovals"/>).
    /// </summary>
    public static bool IsLastApproval(PullRequestSnapshot pr, ApprovalCount mine, bool onlyApprovals)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (!onlyApprovals || mine is not ApprovalCount.Counts || pr.VotePolicies is not { } policies || (pr.MyVote ?? PullRequestRules.NoVote) != PullRequestRules.NoVote)
        {
            return false;
        }

        var voting = pr.Reviewers.Where(r => !r.HasDeclined && !r.IsMe).ToList();
        var approved = voting.Where(r => r is { IsGroup: false, Vote: > PullRequestRules.NoVote }).ToList();
        var unmet = policies.Where(p => !p.IsMet).ToList();
        return unmet.Count > 0
            && !voting.Exists(r => r.Vote < PullRequestRules.NoVote || r is { IsRequired: true, Vote: PullRequestRules.NoVote })
            && unmet.TrueForAll(p => p.Kind == VotePolicyKind.Minimum && p.Needed == approved.Count + 1
                && (approved.Count == 0 || p.BlocksLastPusher == false && p.EveryPush == false && (p.CreatorCounts == true || !approved.Exists(r => IsAuthor(pr, r)))));
    }

    // Without both ids it may be.
    private static bool IsAuthor(PullRequestSnapshot pr, ReviewerSnapshot reviewer) =>
        !Guid.TryParse(pr.AuthorId, out var author) || !Guid.TryParse(reviewer.Id, out var id) || author == id;

    private static Says MinimumSays(VotePolicy policy, bool createdByMe, Pushes pushes) =>
        Worst([CreatorSays(policy, createdByMe), LastPusherSays(policy, pushes), EveryPushSays(policy, pushes)]);

    // Of my own pull request. That I am not meant is certain, or it is not known.
    private static Says IncludedSays(VotePolicy policy) => (policy.AsksMe, policy.CreatorCounts) switch
    {
        (false, _) or (null, true) => Says.Nothing,
        (true, true) => Says.Yes,
        (true, false) => Says.NotCreator,
        (_, null) or (null, false) => Says.LeftOut,
    };

    private static Says CreatorSays(VotePolicy policy, bool createdByMe) => !createdByMe ? Says.Yes : policy.CreatorCounts switch
    {
        true => Says.Yes,
        false => Says.NotCreator,
        null => Says.LeftOut,
    };

    private static Says LastPusherSays(VotePolicy policy, Pushes pushes) => policy.BlocksLastPusher == false ? Says.Yes : pushes switch
    {
        Pushes.NotRead => Says.PushesNotRead,
        Pushes.NotSaid => Says.LeftOut,
        Pushes.Read { IsLastMine: false } => Says.Yes,
        Pushes.Read => policy.BlocksLastPusher is null ? Says.LeftOut : Says.NotLastPusher,
    };

    private static Says EveryPushSays(VotePolicy policy, Pushes pushes) => policy.EveryPush == false ? Says.Yes : pushes switch
    {
        Pushes.NotRead => Says.PushesNotRead,
        Pushes.NotSaid => Says.LeftOut,
        Pushes.Read { IsAnyMine: false } => Says.Yes,
        Pushes.Read => policy.EveryPush is null ? Says.LeftOut : Says.MayNeedAnother,
    };

    private static Says Worst(IEnumerable<Says> all) => all.DefaultIfEmpty(Says.Nothing).Max();

    private static OtherPolicy OtherOf(Says other) => other switch
    {
        Says.NotCreator or Says.NotLastPusher => OtherPolicy.DoesNotCountIt,
        Says.Yes => OtherPolicy.CountsIt,
        Says.Nothing or Says.MayNeedAnother or Says.LeftOut or Says.PushesNotRead => OtherPolicy.SaysNothing,
    };

    private static int? NeededOf(IReadOnlyList<VotePolicy> policies)
    {
        var minimum = policies.Where(p => p.Kind == VotePolicyKind.Minimum).ToList();
        return minimum.Exists(p => p.Needed is null) ? null : minimum.Max(p => p.Needed);
    }
}

/// <summary>What a vote is asked about.</summary>
/// <param name="PullRequest">The pull request, with its policies when they could be read.</param>
/// <param name="Count">Whether an approval counts.</param>
/// <param name="IsLast">It is certain that mine is the last approval it waits for, and that nothing else holds it.</param>
/// <param name="CountsNowhere">It is certain that an approval of mine moves nothing that it waits for.</param>
public sealed record VoteRead(PullRequestSnapshot PullRequest, ApprovalCount Count, bool IsLast = false, bool CountsNowhere = false);

/// <summary>Reads what <see cref="ApprovalCount"/> rests on.</summary>
public static class LoadApprovalCount
{
    /// <summary>A pull request as it is now, without its threads, checks and policies: one request.</summary>
    public static async Task<PullRequestSnapshot> PullRequestNowAsync(ActiveConnection connection, int id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var me = await connection.GetUserIdAsync(cancellationToken);
        return LoadPullRequests.Map(await connection.Git.GetPullRequestAsync(connection.Project, id, cancellationToken), PullRequestGroup.Other, me);
    }

    /// <summary><paramref name="pr"/> with its policies as they are now, always read, and whether my approval counts. What cannot be read is said as that.</summary>
    public static async Task<VoteRead> ReadAsync(ActiveConnection connection, PullRequestSnapshot pr, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        IReadOnlyList<PolicyEvaluationRecord>? evaluations = null;
        var me = Guid.Empty;
        try
        {
            me = await connection.GetUserIdAsync(cancellationToken);
            evaluations = await connection.Git.ListPolicyEvaluationsAsync(connection.Project, connection.ProjectId, pr.Id, cancellationToken);
        }
        catch (AdoApiException)
        {
            // Said by the count.
        }

        pr = pr with { VotePolicies = evaluations is null ? null : ApprovalCountRules.Policies(evaluations, me, ApprovalCountRules.PeopleOf(pr)) };
        var pushes = await PushesAsync(connection, pr, me, cancellationToken);
        var count = ApprovalCountRules.Of(pr.VotePolicies, pr.CreatedByMe, pushes);
        return evaluations is null ? new VoteRead(pr, count) : new VoteRead(
            pr, count,
            ApprovalCountRules.IsLastApproval(pr, count, ApprovalCountRules.OnlyWaitsForApprovals(pr, evaluations)),
            ApprovalCountRules.CountsNowhere(pr, evaluations, me, pushes));
    }

    // Who pushed is asked for only when a policy asks it: one request, else none.
    private static async Task<Pushes> PushesAsync(ActiveConnection connection, PullRequestSnapshot pr, Guid me, CancellationToken cancellationToken)
    {
        if (ApprovalCountRules.AsksWhoPushed(pr.VotePolicies, pr.CreatedByMe))
        {
            try
            {
                return Pushes.Of(await connection.Git.ListIterationsAsync(connection.Project, pr.RepositoryId, pr.Id, cancellationToken), me);
            }
            catch (AdoApiException)
            {
                // Said by the count.
            }
        }

        return new Pushes.NotRead();
    }
}
