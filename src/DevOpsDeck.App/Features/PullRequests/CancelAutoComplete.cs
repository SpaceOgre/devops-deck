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
    /// <summary>Whether it can be cancelled (<see cref="AutoCompleteRules.CheckCancel"/>).</summary>
    public static ActionAvailability Check(PullRequestSnapshot pr) => AutoCompleteRules.CheckCancel(pr);

    public static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var path = GitClient.PullRequestPath(connection.Project, pr.RepositoryId, pr.Id);
        return ActionRequest.ForWrite(
            $"Cancel auto-complete on !{pr.Id}?",
            AutoCompleteRules.EffectOfCancel(pr, connection.Profile.MergeQueue),
            WriteRequest.Json(connection.Http, "PATCH", path, GitClient.CancelAutoCompleteBody, AdoJsonContext.Default.PullRequestAutoCompleteUpdate),
            pr.About,
            "Cancel auto-complete",
            ct => connection.Git.CancelAutoCompleteAsync(connection.Project, pr.RepositoryId, pr.Id, ct)) with
        {
            SuccessMessage = AutoCompleteRules.DoneCancel(pr.Id),
            Refresh = refresh,
        };
    }
}
