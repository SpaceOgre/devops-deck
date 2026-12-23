using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>A pull request named in another slice's view: its title and state.</summary>
/// <param name="Title">Its title.</param>
/// <param name="State"><c>Active</c>, <c>Draft</c>, <c>Completed</c> or <c>Abandoned</c>.</param>
public sealed record PullRequestHeadline(string Title, string State)
{
    /// <summary><c>Retry budget for exports · Completed</c>.</summary>
    public string Text => $"{Title} · {State}";

    /// <summary>From a list that holds the pull request, else null: no request.</summary>
    public static PullRequestHeadline? Listed(ActiveConnection connection, int id) =>
        PullRequestLists.Latest(connection, id, PullRequestItemTab.FindListed(connection, id)) is { } pr
            ? new PullRequestHeadline(pr.Title, PullRequestRules.StateText(pr.State, pr.IsDraft))
            : null;

    /// <summary>Read by id. One request.</summary>
    public static async Task<PullRequestHeadline> ReadAsync(ActiveConnection connection, int id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var pr = await connection.Git.GetPullRequestAsync(connection.Project, id, cancellationToken);
        return new PullRequestHeadline(pr.Title ?? $"Pull request {id}", PullRequestRules.StateText(PullRequestRules.StateOf(pr.Status), pr.IsDraft));
    }
}
