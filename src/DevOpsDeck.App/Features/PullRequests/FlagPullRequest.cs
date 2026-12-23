using System.Net;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Flag and Remove flag: the reviewer flag on a pull request (Azure DevOps' reviewer menu "Flag", documented as
/// <c>isFlagged</c>: "flagged for attention"), which the user uses as "I have started looking at this".
/// <list type="bullet">
/// <item>On a pull request I review: <c>PATCH …/pullRequests/{id}/reviewers/{me}</c> with <c>{ "isFlagged": … }</c>.
/// Direct (one step, undone by the same person, changes nothing else): sent at
/// once, Undo sends the opposite PATCH. Only the flag is sent: never the vote, required or declined.</item>
/// <item>On one I do not review yet: Flag adds me as an optional reviewer with the
/// flag set, <c>PUT …/reviewers/{me}</c> with <c>{ "vote": 0, "isFlagged": true }</c>. Confirmed: the dialog says it adds
/// me as a reviewer and shows the request. The reviewers are read just before the PUT (one GET): when I have become a
/// reviewer since, nothing is sent (the PUT shown would reset my vote, and a PATCH was not shown): the notice says to
/// press Flag again, which is then the direct flag. A team of mine as reviewer does not make me one: the add is personal.
/// Remove flag afterwards only clears the flag; the reviewer entry stays.</item>
/// <item>A reviewer who declined may flag too: only the flag changes, and they stay declined (said in the notice).</item>
/// </list>
/// A flag has no revision to test: Undo sets the opposite flag whatever a read since shows (the flag is the user's own,
/// so only they change it). An answer that does not say the flag is unknown, not "not set": it is said sent, with Undo.
/// A 404 on the PATCH (I am no longer a reviewer) is said in words and the list read again. After a flag is sent the row
/// shows it at once (<c>applied</c>), so a second press is "flagged already" until the next refresh confirms or corrects
/// it. Whether Azure DevOps notifies anyone of a flag is not documented (see quirks.md).
/// </summary>
public static class FlagPullRequest
{
    /// <summary>Flag: off on a closed pull request and when I flagged it already.</summary>
    public static ActionAvailability CheckFlag(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (PullRequestRules.Closed(pr) is { } closed)
        {
            return closed;
        }

        return pr.FlaggedByMe ? ActionAvailability.Unavailable("You flagged it already.") : ActionAvailability.Available;
    }

    /// <summary>Remove flag: off on a closed pull request and when I have not flagged it.</summary>
    public static ActionAvailability CheckRemove(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (PullRequestRules.Closed(pr) is { } closed)
        {
            return closed;
        }

        return pr.FlaggedByMe ? ActionAvailability.Available : ActionAvailability.Unavailable("You have not flagged it.");
    }

    /// <summary>
    /// Flag as an action: direct with Undo when I am a reviewer by name, else confirmed (adds me as an optional reviewer
    /// with the flag set).
    /// </summary>
    /// <param name="applied">Given the flag as it now is, once Azure DevOps took it (the row shows it at once); null for none.</param>
    public static ActionRequest Flag(ActiveConnection connection, PullRequestSnapshot pr, Guid me, Action? refresh, Action<bool>? applied = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        return pr.MyReviewerEntry is { } mine
            ? Set(connection, pr, me, true, mine.HasDeclined, refresh, applied)
            : AddFlagged(connection, pr, me, refresh, applied);
    }

    /// <summary>Remove flag as an action: direct with Undo (I am a reviewer: only a reviewer has a flag).</summary>
    public static ActionRequest Remove(ActiveConnection connection, PullRequestSnapshot pr, Guid me, Action? refresh, Action<bool>? applied = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        return Set(connection, pr, me, false, pr.MyReviewerEntry?.HasDeclined ?? false, refresh, applied);
    }

    // The direct PATCH that sets my flag to `flagged`; its Undo is the opposite PATCH.
    private static ActionRequest Set(ActiveConnection connection, PullRequestSnapshot pr, Guid me, bool flagged, bool declined, Action? refresh, Action<bool>? applied)
    {
        var request = WriteRequest.Json(connection.Http, "PATCH", GitClient.VotePath(connection.Project, pr.RepositoryId, pr.Id, me), GitClient.FlagBody(flagged), AdoJsonContext.Default.ReviewerFlagUpdate);
        var stillDeclined = declined ? " You still decline to review it." : string.Empty;
        var done = flagged ? $"Flagged !{pr.Id}.{stillDeclined}" : $"Removed your flag from !{pr.Id}.{stillDeclined}";
        return ActionRequest.ForDirectWrite(
            flagged ? PullRequestActions.Flag.Name : PullRequestActions.RemoveFlag.Name,
            done,
            request,
            pr.About,
            async ct =>
            {
                IdentityRefWithVote answer;
                try
                {
                    answer = await connection.Git.SetReviewerFlagAsync(connection.Project, pr.RepositoryId, pr.Id, me, flagged, ct);
                }
                catch (AdoApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    // The list said I review it; Azure DevOps has no reviewer entry of mine (any more), or no such pull request.
                    refresh?.Invoke();
                    throw new ActionFailedException(
                        $"You are no longer a reviewer of !{pr.Id}, so the flag was {(flagged ? "not set" : "not removed")}. The list is read again.", ex);
                }

                // Only an answer that says the other value contradicts what was sent; one that does not say is unknown,
                // and the next refresh shows the truth.
                if (answer.IsFlagged is { } said && said != flagged)
                {
                    applied?.Invoke(said);
                    throw new ActionDoneWithoutUndoException(
                        $"Sent, but Azure DevOps answered that your flag on !{pr.Id} is {(said ? "set" : "not set")}, not what was sent; so Undo is not offered.");
                }

                applied?.Invoke(flagged);
            },
            () => Set(connection, pr, me, !flagged, declined, refresh, applied)) with
        {
            Refresh = refresh,
        };
    }

    // Not a reviewer yet: confirmed, adds me as an optional reviewer with the flag set.
    private static ActionRequest AddFlagged(ActiveConnection connection, PullRequestSnapshot pr, Guid me, Action? refresh, Action<bool>? applied)
    {
        var request = WriteRequest.Json(connection.Http, "PUT", GitClient.VotePath(connection.Project, pr.RepositoryId, pr.Id, me), GitClient.FlaggedAddBody, AdoJsonContext.Default.ReviewerFlaggedAdd);
        return ActionRequest.ForWrite(
            $"Flag !{pr.Id} and become a reviewer?",
            "You are not a reviewer of this pull request by name (a team of yours does not count), so Flag adds you personally as an optional reviewer, with no vote and the flag set. "
                + "Remove flag later clears only the flag: you stay a reviewer until you remove yourself in Azure DevOps.",
            request,
            pr.About,
            "Flag",
            async ct =>
            {
                // Read just before: someone may have added me since the list was read, and the PUT would reset my vote.
                // Then nothing is sent: the dialog showed the PUT, and what is sent is only ever what was shown.
                var reviewers = await connection.Git.ListReviewersAsync(connection.Project, pr.RepositoryId, pr.Id, ct);
                if (reviewers.Any(r => PersonKey.IsSame(r.Id, me)))
                {
                    throw new ActionNotSentException($"You are a reviewer of !{pr.Id} now, so nothing was sent: press Flag again to flag it.");
                }

                var answer = await connection.Git.AddFlaggedReviewerAsync(connection.Project, pr.RepositoryId, pr.Id, me, ct);
                if (answer.IsFlagged == false)
                {
                    throw new ActionDoneWithoutUndoException(
                        $"Added you to !{pr.Id} as an optional reviewer, but Azure DevOps did not set the flag: press Flag again to set it.");
                }

                applied?.Invoke(true);
            }) with
        {
            Name = PullRequestActions.Flag.Name,
            SuccessMessage = $"Added you to !{pr.Id} as an optional reviewer, flagged.",
            Refresh = refresh,
        };
    }
}
