using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// Takes priority away: removes the profile's priority label with <c>DELETE …/pullRequests/{id}/labels/{label id, else name}</c>. The
/// label's definition stays in the project. A priority the queue's text names without the label cannot be removed here.
/// Direct: sent at once, Undo adds the label again.
/// </summary>
public static class RemovePriority
{
    /// <summary>Off without a priority label in the profile, on a closed pull request, on one that failed, or without the label.</summary>
    public static ActionAvailability Check(MergeQueueEntry entry, string? priorityLabel)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (PriorityChecks.Common(entry, priorityLabel) is { } off)
        {
            return off;
        }

        if (entry.HasPriorityLabel)
        {
            return ActionAvailability.Available;
        }

        return entry.Queue.Status.IsPriority
            ? ActionAvailability.Unavailable($"The queue says it is priority, but it does not carry the label {priorityLabel!.Trim()}, so there is no label to remove.")
            : ActionAvailability.Unavailable("It is not priority.");
    }

    public static ActionRequest Create(ActiveConnection connection, MergeQueueEntry entry, string priorityLabel, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(priorityLabel);

        // By the label's id when the pull request's labels gave it (a name with "/" would be %2F in the path), else by name.
        return Remove(connection, entry.PullRequest, priorityLabel.Trim(), entry.Queue.Status.PriorityLabelId ?? priorityLabel.Trim(), refresh);
    }

    /// <summary>
    /// Removes the label, direct: sent at once, and Undo adds it again by name. Also
    /// Make priority's Undo.
    /// </summary>
    internal static ActionRequest Remove(ActiveConnection connection, PullRequestSnapshot pr, string label, string idOrName, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var path = GitClient.LabelPath(connection.Project, pr.RepositoryId, pr.Id, idOrName);
        return ActionRequest.ForDirectWrite(
            MergeQueueActions.RemovePriority.Name,
            $"Removed priority from !{pr.Id} (label {label}).{PriorityChecks.WhenItCounts(connection, pr)}",
            WriteRequest.WithoutBody(connection.Http, "DELETE", path),
            pr.About,
            ct => connection.Git.RemoveLabelAsync(connection.Project, pr.RepositoryId, pr.Id, idOrName, ct),
            () => MakePriority.Add(connection, pr, label, refresh)) with
        {
            Refresh = refresh,
        };
    }
}
