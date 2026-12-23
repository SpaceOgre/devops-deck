using System.Net;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// A pull request's tags (its labels): add one that exists and remove one, both sent at once and each the other's undo,
/// and create a new one, which asks first. Each reads the labels before it writes, so
/// a tag already there or already gone sends nothing. The merge queue's priority label has its own actions
/// (<c>make-priority</c>, <c>remove-priority</c>) and never comes here.
/// </summary>
public static class TagPullRequest
{
    /// <summary>Adds the existing tag <paramref name="tag"/> to the pull request (Pull Request Labels - Create).</summary>
    /// <param name="connection">The active connection.</param>
    /// <param name="pr">The pull request.</param>
    /// <param name="tag">The tag.</param>
    /// <param name="shown">Given the pull request's tags as Azure DevOps has them after the send.</param>
    /// <param name="closed">Why the pull request takes no writes any more, asked at every send and when Undo is pressed.</param>
    public static ActionRequest Add(
        ActiveConnection connection, PullRequestSnapshot pr, string tag, Action<IReadOnlyList<string>> shown, Func<string?> closed, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        var name = tag.Trim();
        var done = $"Added the tag {name} to !{pr.Id}.";
        return ActionRequest.ForDirectWrite(
            TagNames.AddAction,
            done,
            AddRequest(connection, pr, name),
            pr.About,
            async ct =>
            {
                StillOpen(closed);
                var tags = await TagsAsync(connection, pr, ct);
                StillOpen(closed);
                if (TagNames.Contains(tags, name))
                {
                    shown(tags);
                    throw new ActionAlreadyDoneException($"!{pr.Id} has the tag {name} already.");
                }

                var added = await connection.Git.AddLabelAsync(connection.Project, pr.RepositoryId, pr.Id, name, ct);
                shown([.. tags, added.Name ?? name]);
            },
            () => Remove(connection, pr, name, shown, closed, refresh)) with
        {
            UndoBlocked = closed,
            Refresh = refresh,
        };
    }

    /// <summary>Removes the tag <paramref name="tag"/> from the pull request (Pull Request Labels - Delete).</summary>
    public static ActionRequest Remove(
        ActiveConnection connection, PullRequestSnapshot pr, string tag, Action<IReadOnlyList<string>> shown, Func<string?> closed, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        var name = tag.Trim();
        return ActionRequest.ForDirectWrite(
            TagNames.RemoveAction,
            $"Removed the tag {name} from !{pr.Id}.",
            WriteRequest.WithoutBody(connection.Http, "DELETE", GitClient.LabelPath(connection.Project, pr.RepositoryId, pr.Id, name)),
            pr.About,
            async ct =>
            {
                StillOpen(closed);
                var labels = await connection.Git.ListLabelsAsync(connection.Project, pr.RepositoryId, pr.Id, ct);
                StillOpen(closed);
                var label = labels.FirstOrDefault(l => l.Active && TagNames.Same(l.Name, name));
                var tags = PullRequestRules.Tags(labels);
                if (label is null)
                {
                    shown(tags);
                    throw new ActionAlreadyDoneException($"!{pr.Id} no longer has the tag {name}.");
                }

                await connection.Git.RemoveLabelAsync(connection.Project, pr.RepositoryId, pr.Id, label.Id ?? label.Name!, ct);
                shown([.. tags.Where(t => !TagNames.Same(t, name))]);
            },
            () => Add(connection, pr, name, shown, closed, refresh)) with
        {
            UndoBlocked = closed,
            Refresh = refresh,
        };
    }

    /// <summary>
    /// Creates the tag <paramref name="tag"/> and adds it, after the confirm dialog: Pull Request Labels - Create makes a
    /// tag that does not exist. The project's tags are read again first, so another spelling made meanwhile is not doubled.
    /// </summary>
    public static ActionRequest Create(
        ActiveConnection connection, PullRequestSnapshot pr, string tag, Action<IReadOnlyList<string>> shown, Func<string?> closed, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        var name = tag.Trim();
        return ActionRequest.ForWrite(
            TagNames.CreateTitle(name),
            TagNames.CreateConsequence(name, $"!{pr.Id}", "pull request"),
            AddRequest(connection, pr, name),
            pr.About,
            "Create and add",
            async ct =>
            {
                StillOpen(closed);
                var project = ProjectTags.Of(connection);
                if (await project.ReadFreshAsync() is not { } known)
                {
                    throw new ActionNotSentException(TagNames.CannotCheck);
                }

                if (known.FirstOrDefault(t => TagNames.Same(t, name)) is { } existing)
                {
                    throw new ActionNotSentException(TagNames.ExistsAlready(existing));
                }

                StillOpen(closed);
                try
                {
                    var added = await connection.Git.AddLabelAsync(connection.Project, pr.RepositoryId, pr.Id, name, ct);
                    project.Invalidate();
                    var tags = await TagsAsync(connection, pr, ct);
                    shown(TagNames.Contains(tags, name) ? tags : [.. tags, added.Name ?? name]);
                }
                catch (AdoApiException ex) when (ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
                {
                    throw new ActionFailedException(TagNames.Refused(name, ex.Message), ex);
                }
            }) with
        {
            Name = TagNames.CreateAction,
            Refresh = refresh,
            SuccessMessage = $"Created the tag {name} and added it to !{pr.Id}.",
        };
    }

    // Asked when the send starts and again after each read: the pull request may have been completed since the choice.
    private static void StillOpen(Func<string?> closed)
    {
        if (closed() is { } reason)
        {
            throw new ActionNotSentException($"{reason} Nothing was sent.");
        }
    }

    private static async Task<IReadOnlyList<string>> TagsAsync(ActiveConnection connection, PullRequestSnapshot pr, CancellationToken cancellationToken) =>
        PullRequestRules.Tags(await connection.Git.ListLabelsAsync(connection.Project, pr.RepositoryId, pr.Id, cancellationToken));

    private static WriteRequest AddRequest(ActiveConnection connection, PullRequestSnapshot pr, string name) =>
        WriteRequest.Json(
            connection.Http,
            "POST",
            GitClient.LabelsPath(connection.Project, pr.RepositoryId, pr.Id),
            GitClient.LabelBody(name),
            AdoJsonContext.Default.PullRequestLabelCreate);
}
