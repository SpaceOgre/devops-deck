using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Opens the pull request's page in the browser. Sends nothing to Azure DevOps, so it skips the confirmation.
/// Shortcut: O (Enter focuses the detail pane).
/// </summary>
public static class OpenInBrowser
{
    /// <inheritdoc cref="PullRequestAddress.Url"/>
    public static Uri Url(ActiveConnection connection, PullRequestSnapshot pr) => PullRequestAddress.Url(connection, pr);

    /// <inheritdoc cref="PullRequestAddress.CommitUrl"/>
    public static Uri? CommitUrl(ActiveConnection connection, PullRequestSnapshot pr, string commitId) => PullRequestAddress.CommitUrl(connection, pr, commitId);

    /// <inheritdoc cref="PullRequestAddress.CommitsUrl"/>
    public static Uri CommitsUrl(ActiveConnection connection, PullRequestSnapshot pr) => PullRequestAddress.CommitsUrl(connection, pr);

    public static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, IUrlLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        return ActionRequest.OpenInBrowser($"!{pr.Id}", "the pull request's", Url(connection, pr), launcher.OpenAsync);
    }
}
