using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The branch policies a write goes by, never from details the list kept (<see cref="PullRequestSnapshot.DetailsReadAt"/>):
/// they are read for the write when the pane's own read is not in yet, or failed. Auto-complete also reads them for a row
/// whose details were never read (<see cref="PullRequestSnapshot.DetailsLoaded"/>): not read is not "no policy". One request
/// then, none when the row has its own. Null too when
/// another pull request was selected meanwhile, or the page was left or went with its connection (<c>shown</c>: the one the
/// pane shows now): no dialog then opens, and nothing is reported, for the one that was left.
/// </summary>
internal static class FreshPolicies
{
    /// <summary>For auto-complete, which sends the merge strategy the policy allows; null, reported, when it cannot be read.</summary>
    public static async Task<PullRequestSnapshot?> ForAutoCompleteAsync(
        ActiveConnection connection, PullRequestSnapshot pr, Func<int?> shown, ActionPipeline actions)
    {
        try
        {
            return StillShown(await LoadPullRequests.WithPoliciesReadAsync(connection, pr, whenNotRead: true, CancellationToken.None), shown);
        }
        catch (AdoApiException ex)
        {
            if (StillShown(pr, shown) is not null)
            {
                actions.ReportFailure($"Could not read which merge strategies the target branch allows, so nothing was sent. {ex.Message}");
            }

            return null;
        }
    }

    /// <summary>
    /// For a vote, whose dialog says when an approval of my own pull request does not count: that is left out, as when no
    /// policy is known, when it cannot be read.
    /// </summary>
    public static async Task<PullRequestSnapshot?> ForVoteAsync(ActiveConnection connection, PullRequestSnapshot pr, PullRequestVote vote, Func<int?> shown)
    {
        if (!pr.CreatedByMe || vote is not (PullRequestVote.Approve or PullRequestVote.ApproveWithSuggestions))
        {
            return pr;
        }

        try
        {
            return StillShown(await LoadPullRequests.WithPoliciesReadAsync(connection, pr, whenNotRead: false, CancellationToken.None), shown);
        }
        catch (AdoApiException)
        {
            return StillShown(pr with { CreatorVoteCounts = null }, shown);
        }
    }

    private static PullRequestSnapshot? StillShown(PullRequestSnapshot pr, Func<int?> shown) => shown() == pr.Id ? pr : null;
}
