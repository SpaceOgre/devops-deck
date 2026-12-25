using System.Globalization;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>The votes a reviewer can give, numbered as Azure DevOps numbers them.</summary>
public enum PullRequestVote
{
    Reject = PullRequestRules.Rejected,
    WaitForAuthor = PullRequestRules.WaitingForAuthor,
    Reset = PullRequestRules.NoVote,
    ApproveWithSuggestions = PullRequestRules.ApprovedWithSuggestions,
    Approve = PullRequestRules.Approved,
}

/// <summary>What the question before a vote says about it beside what it does.</summary>
/// <param name="Title">In a few words.</param>
/// <param name="Text">The sentence or two under it.</param>
public sealed record VoteNote(string Title, string Text);

/// <summary>When a vote can be given, and what is said of it: one for both apps.</summary>
public static class VoteRules
{
    /// <summary>
    /// Whether I can give <paramref name="vote"/>: any vote but the one I already gave. My own pull request too: Azure
    /// DevOps lets the author vote; the policies decide whether that vote counts (<see cref="ApprovalCount"/>). Never on a draft:
    /// "Voting is disabled while in draft mode" (Microsoft Learn, "Create draft PRs").
    /// </summary>
    public static ActionAvailability Check(PullRequestSnapshot pr, PullRequestVote vote)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (PullRequestRules.Closed(pr) is { } closed)
        {
            return closed;
        }

        if (pr.IsDraft)
        {
            return ActionAvailability.Unavailable(pr.CreatedByMe
                ? "Voting is off on a draft; publish it first."
                : $"Voting is off on a draft until {pr.Author} publishes it.");
        }

        var current = pr.MyVote ?? PullRequestRules.NoVote;
        if (vote == PullRequestVote.Reset)
        {
            return current == PullRequestRules.NoVote
                ? ActionAvailability.Unavailable("You have not voted on this pull request.")
                : ActionAvailability.Available;
        }

        return current == (int)vote
            ? ActionAvailability.Unavailable($"Your vote is already: {PullRequestRules.DescribeVote(current).ToLowerInvariant()}.")
            : ActionAvailability.Available;
    }

    /// <summary>A vote that says yes: whether it counts matters, and it can be the one that lets the pull request merge.</summary>
    public static bool Approves(PullRequestVote vote) => vote is PullRequestVote.Approve or PullRequestVote.ApproveWithSuggestions;

    /// <summary>The question: <c>Approve !4830?</c>, or <c>Approve your own !4821?</c></summary>
    public static string Question(PullRequestSnapshot pr, PullRequestVote vote)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var own = pr.CreatedByMe ? "your own " : null;
        return vote switch
        {
            PullRequestVote.Approve => $"Approve {own}!{pr.Id}?",
            PullRequestVote.ApproveWithSuggestions => $"Approve {own}!{pr.Id} with suggestions?",
            PullRequestVote.WaitForAuthor => $"Wait for the author on !{pr.Id}?",
            PullRequestVote.Reject => $"Reject {own}!{pr.Id}?",
            PullRequestVote.Reset => $"Reset your vote on !{pr.Id}?",
        };
    }

    /// <summary>What is said once it is done: <c>Approved !4830.</c></summary>
    public static string Done(int id, PullRequestVote vote) => vote switch
    {
        PullRequestVote.Approve => $"Approved !{id}.",
        PullRequestVote.ApproveWithSuggestions => $"Approved !{id} with suggestions.",
        PullRequestVote.WaitForAuthor => $"Voted \"waiting for author\" on !{id}.",
        PullRequestVote.Reject => $"Rejected !{id}.",
        PullRequestVote.Reset => $"Reset your vote on !{id}.",
    };

    /// <summary>What an approval does, after its subject: <c>shows on the pull request, and Noor Sample is notified.</c> That it counts is said only when that is certain.</summary>
    public static string EffectOfApproval(PullRequestSnapshot pr, ApprovalCount count)
    {
        ArgumentNullException.ThrowIfNull(pr);

        // On my own pull request nobody else is told about my vote.
        return !pr.CreatedByMe ? $"shows on the pull request, and {pr.Author} is notified."
            : count is ApprovalCount.Counts { Needed: var needed } ? $"shows on the pull request, and counts toward {ApprovalsOf(needed, pr.TargetBranch)}."
            : "shows on the pull request.";
    }

    /// <summary>What a vote that is no approval does.</summary>
    public static string EffectOfOther(PullRequestSnapshot pr, PullRequestVote vote)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return vote switch
        {
            // Whether it keeps the pull request from completing is the policies' to say, if there are any.
            PullRequestVote.WaitForAuthor => pr.CreatedByMe
                ? "Your vote \"waiting for author\" is sent to Azure DevOps and shows that you still have something to do on it."
                : $"Your vote \"waiting for author\" is sent to Azure DevOps and asks {pr.Author} to act.",
            PullRequestVote.Reject => pr.CreatedByMe
                ? "Your rejection is sent to Azure DevOps and says that you do not want it merged as it is."
                : $"Your rejection is sent to Azure DevOps and says that you do not want it merged as it is. {pr.Author} is notified.",
            PullRequestVote.Reset => "Your vote is removed from the pull request in Azure DevOps; you stay a reviewer.",
            PullRequestVote.Approve or PullRequestVote.ApproveWithSuggestions => throw new ArgumentOutOfRangeException(nameof(vote)),
        };
    }

    /// <summary>What to know of whether an approval counts, or null when there is nothing to say, or nothing that is known.</summary>
    public static VoteNote? Note(PullRequestSnapshot pr, ApprovalCount count)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var branch = pr.TargetBranch;
        return count switch
        {
            ApprovalCount.DoesNotCount { Policy: VotePolicyKind.Included, Other: var other } => new(
                "It will not count for the added reviewers",
                "The policy that adds reviewers to it does not count the approval of the one who made the pull request."
                    + (other == OtherPolicy.CountsIt ? $" It does count toward the approvals that {branch} needs." : null)),
            ApprovalCount.DoesNotCount { Why: WhyNotCounted.Creator, Other: var other } => new(
                $"It will not count on {branch}", $"The policy of {branch} does not count the approval of the one who made the pull request.{AlsoSays(other)}"),
            ApprovalCount.DoesNotCount { Other: var other } => new(
                "It will not count now", $"You pushed last, and the policy of {branch} does not count that person's approval.{AlsoSays(other)}"),
            ApprovalCount.MayNeedAnother => new(
                $"It may not be enough on {branch}", $"The policy of {branch} needs an approval of every push by somebody else, and you pushed to this pull request."),
            ApprovalCount.NotRead => new(
                "Not known whether it counts", $"The policies of {branch} could not be read just now. Your approval will show on the pull request all the same."),
            ApprovalCount.PushesNotRead => new(
                "Not known whether it counts", $"It could not be read who pushed, which can matter on {branch}. Your approval will show on the pull request all the same."),
            ApprovalCount.Counts or ApprovalCount.NoPolicy or ApprovalCount.NotKnown => null,
        };
    }

    private static string? AlsoSays(OtherPolicy other) => other switch
    {
        OtherPolicy.SaysNothing => null,
        OtherPolicy.CountsIt => " The policy that adds reviewers to it does count it.",
        OtherPolicy.DoesNotCountIt => " Nor does the policy that adds reviewers to it.",
    };

    private static string ApprovalsOf(int? needed, string branch) => needed switch
    {
        null => $"the approvals that {branch} needs",
        1 => $"the 1 approval that {branch} needs",
        { } n => $"the {n.ToString(CultureInfo.InvariantCulture)} approvals that {branch} needs",
    };
}
