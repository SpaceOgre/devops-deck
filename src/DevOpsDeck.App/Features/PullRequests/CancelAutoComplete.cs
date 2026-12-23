using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Cancels auto-complete: <c>PATCH …/pullRequests/{id}</c> with the empty id in <c>autoCompleteSetBy</c>.
/// Shortcut: Shift+C.
/// </summary>
public static class CancelAutoComplete
{
    /// <summary>Only when auto-complete is set.</summary>
    public static ActionAvailability Check(PullRequestSnapshot pr)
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

    public static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var path = GitClient.PullRequestPath(connection.Project, pr.RepositoryId, pr.Id);
        return ActionRequest.ForWrite(
            $"Cancel auto-complete on !{pr.Id}?",
            $"The pull request stays open until someone completes it; auto-complete was set by {pr.AutoCompleteSetBy ?? "someone"}.{MergeQueueNote.OnCancel(connection, pr)}",
            WriteRequest.Json(connection.Http, "PATCH", path, GitClient.CancelAutoCompleteBody, AdoJsonContext.Default.PullRequestAutoCompleteUpdate),
            pr.About,
            "Cancel auto-complete",
            ct => connection.Git.CancelAutoCompleteAsync(connection.Project, pr.RepositoryId, pr.Id, ct)) with
        {
            SuccessMessage = $"Auto-complete cancelled on !{pr.Id}.",
            Refresh = refresh,
        };
    }
}
