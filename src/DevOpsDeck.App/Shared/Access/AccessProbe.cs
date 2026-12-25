using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Access;

/// <summary>Asks Azure DevOps whether an area may be seen: its main read, for one item, and nothing chosen in it.</summary>
public static class AccessProbe
{
    // Any item will do: only whether the query is answered counts.
    private const string AnyWorkItem = "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.ChangedDate] >= @Today";

    /// <summary>One request, completing when it was answered; throws the client's exception when it was not.</summary>
    public static Task ReadAsync(ActiveConnection connection, AccessArea area, TimeProvider time, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(area);
        ArgumentNullException.ThrowIfNull(time);
        return area switch
        {
            _ when area == AccessArea.PullRequests => FirstPullRequestAsync(connection, cancellationToken),
            _ when area == AccessArea.Runs => connection.Builds.ListProjectRunsAsync(connection.Project, time.GetUtcNow() - TimeSpan.FromDays(1), 1, cancellationToken: cancellationToken),
            _ when area == AccessArea.Approvals => connection.Approvals.ListPendingAsync(connection.Project, 1, cancellationToken),
            _ when area == AccessArea.WorkItems => connection.WorkItems.QueryIdsAsync(connection.Project, AnyWorkItem, 1, cancellationToken),
            _ when area == AccessArea.Releases => connection.Git.ListRepositoriesAsync(connection.Project, cancellationToken),
            _ when area == AccessArea.Wiki => connection.Wikis.ListAsync(connection.Project, cancellationToken),
            _ when area == AccessArea.Library => connection.VariableGroups.ListAsync(connection.Project, 1, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(area)),
        };
    }

    // The first page of my own, which is seldom more than a few: the smallest list there is of them.
    private static async Task FirstPullRequestAsync(ActiveConnection connection, CancellationToken cancellationToken)
    {
        await foreach (var _ in connection.Git.ListActivePullRequestsAsync(connection.Project, connection.UserId, cancellationToken: cancellationToken))
        {
            return;
        }
    }
}
