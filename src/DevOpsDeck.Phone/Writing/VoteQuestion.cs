using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.Phone.Writing;

/// <summary>One vote on one pull request, as the person is asked about it: everything they are told before they say yes.</summary>
public sealed class VoteQuestion : PullRequestQuestion<PullRequestVote>
{
    internal VoteQuestion(PullRequestPage page, string commit, VoteRead read, PullRequestVote vote, Guid? me)
        : base(page, commit, read.PullRequest, vote)
    {
        var by = PullRequest.AutoCompleteSetBy is not { } name ? null
            : me is { } id && PersonKey.IsSame(PullRequest.AutoCompleteSetById, id) ? "You have" : $"{name} has";
        if (!VoteRules.Approves(vote))
        {
            Words = VoteRules.EffectOfOther(PullRequest, vote);
            Merges = by is not null && CanMerge(PullRequest, vote)
                ? new VoteNote("Auto-complete is on, so this can merge it", $"{by} set it, and your vote may be what holds the pull request.") : null;
            return;
        }

        Words = $"Your approval{(vote == PullRequestVote.ApproveWithSuggestions ? " with suggestions" : null)} {VoteRules.EffectOfApproval(PullRequest, read.Count)}";
        Note = VoteRules.Note(PullRequest, read.Count);
        Merges = by is null ? null
            : read.IsLast ? new VoteNote("This can merge it at once", $"{by} set auto-complete, and by the policies of {PullRequest.TargetBranch} yours is the last approval it waits for.")
            : read.CountsNowhere ? new VoteNote("Auto-complete is on", $"{by} set it. It merges when what it waits for is there, and your approval does not count toward that.")
            : new VoteNote("Auto-complete is on, so this can merge it", $"{by} set it.");
    }

    /// <summary>With auto-complete on, this vote can be what lets it merge: an approval, or taking back one of mine that holds it.</summary>
    internal static bool CanMerge(PullRequestSnapshot pr, PullRequestVote vote) =>
        VoteRules.Approves(vote) || vote == PullRequestVote.Reset && pr.MyVote < PullRequestRules.NoVote;

    public PullRequestVote Vote => Change;

    /// <inheritdoc/>
    public override string Title => VoteRules.Question(PullRequest, Vote);

    /// <summary>What the vote does, by the desktop's rules.</summary>
    public string Words { get; }

    /// <summary>What to know of whether an approval counts, or null.</summary>
    public VoteNote? Note { get; }

    /// <summary>That it can merge the pull request; null when nothing merges it by itself.</summary>
    public VoteNote? Merges { get; }

    /// <summary>Android asks who it is first: it is an approval, and can merge the pull request.</summary>
    public override bool AsksWho => Merges is not null && VoteRules.Approves(Vote);

    /// <inheritdoc/>
    public override string Confirm => Vote switch
    {
        PullRequestVote.Approve => "Approve",
        PullRequestVote.ApproveWithSuggestions => "Approve with suggestions",
        PullRequestVote.WaitForAuthor => "Wait for the author",
        PullRequestVote.Reject => "Reject",
        PullRequestVote.Reset => "Reset my vote",
    };

    /// <inheritdoc/>
    public override string PromptTitle => $"Approve !{PullRequest.Id}";
}
