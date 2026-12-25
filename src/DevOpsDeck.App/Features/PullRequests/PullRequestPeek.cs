using System.Globalization;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// A pull request as the command palette's result row shows it (<see cref="ItemPeek"/>): the row of my lists or All active
/// when one holds it (no request), else one read by id (<c>GET {project}/_apis/git/pullrequests/{id}</c>, the first of
/// the four a tab's read makes; nothing about its threads or checks).
/// </summary>
public static class PullRequestPeek
{
    /// <summary>Reads pull request <paramref name="id"/>; throws <see cref="AdoApiException"/> when it cannot be read.</summary>
    public static async Task<ItemPeek> ReadAsync(FeatureContext context, int id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var connection = context.RequireConnection();
        var snapshot = PullRequestItemTab.FindListed(connection, id)
            ?? LoadPullRequests.Map(
                await connection.Git.GetPullRequestAsync(connection.Project, id, cancellationToken),
                PullRequestGroup.Other,
                Guid.Empty);
        return Of(snapshot, snapshot.Repository.Length > 0 ? OpenInBrowser.Url(connection, snapshot) : null);
    }

    /// <summary>The row's facts from a snapshot: its state is Draft, Active, Completed or Abandoned.</summary>
    public static ItemPeek Of(PullRequestSnapshot snapshot, Uri? webUrl)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var state = PullRequestRules.StateText(snapshot.State, snapshot.IsDraft);
        var status = snapshot.State switch
        {
            PullRequestState.Completed => StatusKind.Succeeded,
            PullRequestState.Abandoned => StatusKind.Neutral,
            PullRequestState.Active => snapshot.IsDraft ? StatusKind.Neutral : StatusKind.Running,
        };
        return new ItemPeek("!" + snapshot.Id.ToString(CultureInfo.InvariantCulture), snapshot.Title, KindIcons.PullRequest, null, state, status, webUrl);
    }
}
