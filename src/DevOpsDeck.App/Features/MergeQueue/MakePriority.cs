using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// Makes a pull request in the queue priority: adds the profile's priority label (<c>mergeQueue.priorityLabel</c>) with
/// <c>POST …/pullRequests/{id}/labels</c> and <c>{ "name": … }</c>. What the queue then does is its own
/// (<c>mergeQueue.priorityNote</c> says it). Direct: sent at once, Undo removes the label again.
/// </summary>
public static class MakePriority
{
    /// <summary>Off without a priority label in the profile, on a closed pull request, on one that failed in the queue, or when it is priority already.</summary>
    public static ActionAvailability Check(MergeQueueEntry entry, string? priorityLabel)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (PriorityChecks.Common(entry, priorityLabel) is { } off)
        {
            return off;
        }

        return entry.HasPriorityLabel
            ? ActionAvailability.Unavailable($"It already carries the priority label {priorityLabel!.Trim()}.")
            : ActionAvailability.Available;
    }

    public static ActionRequest Create(ActiveConnection connection, MergeQueueEntry entry, string priorityLabel, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Add(connection, entry.PullRequest, priorityLabel, refresh);
    }

    /// <summary>
    /// Adds the label, direct: sent at once, and Undo removes it again, by the id Azure
    /// DevOps gave the label in its answer (by name when it gave none). Also Remove priority's Undo. The add's answer is the
    /// same whether the label was new or already there, so the pull request's labels are read just before it (one GET): a
    /// label someone added since the list was read is left alone, said, and offers no Undo (which would remove their label).
    /// </summary>
    internal static ActionRequest Add(ActiveConnection connection, PullRequestSnapshot pr, string priorityLabel, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentException.ThrowIfNullOrWhiteSpace(priorityLabel);
        var label = priorityLabel.Trim();
        var path = GitClient.LabelsPath(connection.Project, pr.RepositoryId, pr.Id);
        string? addedId = null;
        return ActionRequest.ForDirectWrite(
            MergeQueueActions.MakePriority.Name,
            $"Made !{pr.Id} priority (label {label}).{PriorityChecks.WhenItCounts(connection, pr)}",
            WriteRequest.Json(connection.Http, "POST", path, GitClient.LabelBody(label), AdoJsonContext.Default.PullRequestLabelCreate),
            pr.About,
            async ct =>
            {
                var labels = await connection.Git.ListLabelsAsync(connection.Project, pr.RepositoryId, pr.Id, ct);
                if (labels.Any(l => l.Active && string.Equals(l.Name?.Trim(), label, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new ActionAlreadyDoneException(
                        $"!{pr.Id} already carries the label {label} (added since the list was read); nothing was added, so there is nothing to undo.");
                }

                addedId = (await connection.Git.AddLabelAsync(connection.Project, pr.RepositoryId, pr.Id, label, ct)).Id;
            },
            () => RemovePriority.Remove(connection, pr, label, string.IsNullOrWhiteSpace(addedId) ? label : addedId, refresh)) with
        {
            Refresh = refresh,
        };
    }
}

/// <summary>What Make and Remove priority both check.</summary>
internal static class PriorityChecks
{
    public static ActionAvailability? Common(MergeQueueEntry entry, string? priorityLabel)
    {
        if (string.IsNullOrWhiteSpace(priorityLabel))
        {
            return ActionAvailability.Unavailable("The profile's merge queue has no priority label (mergeQueue.priorityLabel).");
        }

        if (PullRequestRules.Closed(entry.PullRequest) is { } closed)
        {
            return closed;
        }

        return entry.Queue.Standing == MergeQueueStanding.Removed
            ? ActionAvailability.Unavailable("The queue removed it, so it is not waiting in it; priority applies to pull requests in the queue.")
            : null;
    }

    /// <summary>
    /// When the label counts, as far as the profile says it, with a space before it: its <c>priorityNote</c> for one in the
    /// queue, that it is not in the queue yet for one without auto-complete when that is what it joins by.
    /// </summary>
    public static string WhenItCounts(ActiveConnection connection, PullRequestSnapshot pr) => connection.Profile.MergeQueue switch
    {
        { IsJoinedByAutoComplete: true } when !MergeQueueState.IsQueuedByAutoComplete(pr) =>
            " It is not in the queue yet: it joins the queue once auto-complete is set.",
        { PriorityNote: { } note } when !string.IsNullOrWhiteSpace(note) => $" {note.Trim()}",
        _ => string.Empty,
    };
}
