using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The branch policies a write goes by, never from details the list kept (<see cref="PullRequestSnapshot.DetailsReadAt"/>):
/// they are read for the write when the pane's own read is not in yet, or failed, and for a row
/// whose policies were never read: not read is not "no policy". One request then, none when the row has its own. Null too when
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
            return StillShown(await LoadPullRequests.WithPoliciesReadAsync(connection, pr, CancellationToken.None), shown);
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
    /// For a vote. An approval's dialog says whether it counts, so it always reads the policies of this pull request, as a row's
    /// are as old as its list, and who pushed when one of them asks it: on somebody else's too, as whoever pushed last may not count. What cannot be
    /// read is said as that. Any other vote reads nothing.
    /// </summary>
    public static async Task<VoteRead?> ForVoteAsync(ActiveConnection connection, PullRequestSnapshot pr, PullRequestVote vote, Func<int?> shown)
    {
        if (!VoteRules.Approves(vote))
        {
            return StillShown(pr, shown) is null ? null : new VoteRead(pr, new ApprovalCount.NotRead());
        }

        var read = await LoadApprovalCount.ReadAsync(connection, pr, CancellationToken.None);
        return StillShown(pr, shown) is null ? null : read;
    }

    private static PullRequestSnapshot? StillShown(PullRequestSnapshot pr, Func<int?> shown) => shown() == pr.Id ? pr : null;
}
