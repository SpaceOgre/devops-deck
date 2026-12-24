using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The branch policies a write goes by, never from details the list kept (<see cref="PullRequestSnapshot.DetailsReadAt"/>):
/// they are read for the write when the pane's own read is not in yet, or failed. No request otherwise. Null too when
/// another pull request was selected meanwhile: no dialog then opens for the one that was left.
/// </summary>
internal static class FreshPolicies
{
    /// <summary>For auto-complete, which sends the merge strategy the policy allows; null, reported, when it cannot be read.</summary>
    public static async Task<PullRequestSnapshot?> ForAutoCompleteAsync(
        ActiveConnection connection, PullRequestSnapshot pr, Func<int?> selected, ActionPipeline actions)
    {
        try
        {
            return StillSelected(await LoadPullRequests.WithPoliciesReadAsync(connection, pr, CancellationToken.None), selected);
        }
        catch (AdoApiException ex)
        {
            actions.ReportFailure($"Could not read which merge strategies the target branch allows, so nothing was sent. {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// For a vote, whose dialog says when an approval of my own pull request does not count: that is left out, as when no
    /// policy is known, when it cannot be read.
    /// </summary>
    public static async Task<PullRequestSnapshot?> ForVoteAsync(ActiveConnection connection, PullRequestSnapshot pr, PullRequestVote vote, Func<int?> selected)
    {
        if (!pr.CreatedByMe || vote is not (PullRequestVote.Approve or PullRequestVote.ApproveWithSuggestions))
        {
            return pr;
        }

        try
        {
            return StillSelected(await LoadPullRequests.WithPoliciesReadAsync(connection, pr, CancellationToken.None), selected);
        }
        catch (AdoApiException)
        {
            return StillSelected(pr with { CreatorVoteCounts = null }, selected);
        }
    }

    private static PullRequestSnapshot? StillSelected(PullRequestSnapshot pr, Func<int?> selected) => selected() == pr.Id ? pr : null;
}
