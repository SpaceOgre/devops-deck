using System.Net;
using System.Runtime.ExceptionServices;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// A work item's tags (<c>System.Tags</c>): add one that exists and remove one, both sent at once and each the other's
/// undo, and create a new one, which asks first. A send reads the item's tags and revision
/// again, changes only the one tag in that list, and patches with a <c>test</c> of <c>/rev</c>; when someone changed the
/// item in between it reads and tries once more. A tag already there or already gone sends nothing.
/// </summary>
public static class ChangeWorkItemTags
{
    /// <summary>Its entry in <c>WriteScopes</c>: the actions' names are a pull request's too.</summary>
    public const string ScopeKey = "work-item-tag";

    /// <summary>What the pane's tag editor changes: <paramref name="item"/>'s tags, each change sent at once.</summary>
    /// <param name="connection">The active connection.</param>
    /// <param name="item">The work item, as it was loaded.</param>
    /// <param name="read">Its tags as the pane shows them; null while they are not read.</param>
    /// <param name="seen">The tags the app has seen on other items.</param>
    /// <param name="refresh">What to refresh after a change was sent.</param>
    /// <param name="shown">Given the item's tags as Azure DevOps has them after a send.</param>
    public static TagTarget Target(
        ActiveConnection connection, WorkItemSnapshot item, IReadOnlyList<string>? read, Func<IEnumerable<string>> seen, Action refresh, Action<IReadOnlyList<string>> shown)
    {
        ArgumentNullException.ThrowIfNull(item);
        var tags = read ?? [];
        return new TagTarget
        {
            Key = $"wi:{item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            Words = item.Name,
            Noun = "work item",
            Tags = tags,
            Seen = seen,
            Add = tag => Add(connection, item, tags, tag, shown, refresh),
            Remove = tag => Remove(connection, item, tags, tag, shown, refresh),
            Create = tag => Create(connection, item, tags, tag, shown, refresh),
            TagsUnknown = read is null,
        };
    }

    /// <summary>Adds the existing tag <paramref name="tag"/>.</summary>
    /// <param name="connection">The active connection.</param>
    /// <param name="item">The work item, as it was loaded.</param>
    /// <param name="known">Its tags as the pane shows them (the request as it is described; a send reads them again).</param>
    /// <param name="tag">The tag.</param>
    /// <param name="shown">Given the item's tags as Azure DevOps has them after the send.</param>
    /// <param name="refresh">What to refresh after it was sent.</param>
    public static ActionRequest Add(
        ActiveConnection connection, WorkItemSnapshot item, IReadOnlyList<string> known, string tag, Action<IReadOnlyList<string>> shown, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        var name = tag.Trim();
        var done = $"Added the tag {name} to {item.Name}.";
        return ActionRequest.ForDirectWrite(
            TagNames.AddAction,
            done,
            Request(connection, item, With(known, name)),
            item.About,
            async ct => await ChangeAsync(connection, item, tags => TagNames.Contains(tags, name) ? null : With(tags, name), shown, $"{item.Name} has the tag {name} already.", ct),
            () => Remove(connection, item, With(known, name), name, shown, refresh)) with
        {
            ScopeKey = ScopeKey,
            Refresh = refresh,
        };
    }

    /// <summary>Removes the tag <paramref name="tag"/>.</summary>
    public static ActionRequest Remove(
        ActiveConnection connection, WorkItemSnapshot item, IReadOnlyList<string> known, string tag, Action<IReadOnlyList<string>> shown, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        var name = tag.Trim();
        return ActionRequest.ForDirectWrite(
            TagNames.RemoveAction,
            $"Removed the tag {name} from {item.Name}.",
            Request(connection, item, Without(known, name)),
            item.About,
            async ct => await ChangeAsync(connection, item, tags => TagNames.Contains(tags, name) ? Without(tags, name) : null, shown, $"{item.Name} no longer has the tag {name}.", ct),
            () => Add(connection, item, Without(known, name), name, shown, refresh)) with
        {
            ScopeKey = ScopeKey,
            Refresh = refresh,
        };
    }

    /// <summary>Creates the tag <paramref name="tag"/> by adding it, after the confirm dialog.</summary>
    public static ActionRequest Create(
        ActiveConnection connection, WorkItemSnapshot item, IReadOnlyList<string> known, string tag, Action<IReadOnlyList<string>> shown, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        var name = tag.Trim();
        return ActionRequest.ForWrite(
            TagNames.CreateTitle(name),
            TagNames.CreateConsequence(name, item.Name, "work item")
                + " The work item's other tags stay; it is read again just before, and if someone changes it at that moment it is read once more.",
            Request(connection, item, With(known, name)),
            item.About,
            "Create and add",
            async ct =>
            {
                var project = ProjectTags.Of(connection);
                if (await project.ReadFreshAsync() is not { } known)
                {
                    throw new ActionNotSentException(TagNames.CannotCheck);
                }

                if (known.FirstOrDefault(t => TagNames.Same(t, name)) is { } existing)
                {
                    throw new ActionNotSentException(TagNames.ExistsAlready(existing));
                }

                try
                {
                    await ChangeAsync(connection, item, tags => TagNames.Contains(tags, name) ? null : With(tags, name), shown, $"{item.Name} has the tag {name} already.", ct);
                    project.Invalidate();
                }
                catch (AdoApiException ex) when (ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
                {
                    throw new ActionFailedException(TagNames.Refused(name, ex.Message), ex);
                }
            }) with
        {
            Name = TagNames.CreateAction,
            SuccessMessage = $"Created the tag {name} and added it to {item.Name}.",
            ScopeKey = ScopeKey,
            Refresh = refresh,
        };
    }

    private static List<string> With(IReadOnlyList<string> tags, string tag) => [.. tags, tag];

    private static List<string> Without(IReadOnlyList<string> tags, string tag) => [.. tags.Where(t => !TagNames.Same(t, tag))];

    // The request as it is described: at the revision the item was loaded at. A send reads the revision and tags again.
    private static WriteRequest Request(ActiveConnection connection, WorkItemSnapshot item, IReadOnlyList<string> tags) =>
        WorkItemPatch.Request(connection, item.Id, WorkItemsClient.TagsPatch(item.Rev, tags));

    // Reads the tags, applies `change` to them (null: nothing to do) and patches at the revision read. A refusal whose
    // revision has moved since is someone else's change: read, apply and send once more.
    private static async Task ChangeAsync(
        ActiveConnection connection,
        WorkItemSnapshot item,
        Func<IReadOnlyList<string>, IReadOnlyList<string>?> change,
        Action<IReadOnlyList<string>> shown,
        string alreadyDone,
        CancellationToken cancellationToken)
    {
        var (tags, rev) = await ReadAsync(connection, item, cancellationToken);
        AdoApiException? first = null;
        for (var attempt = 1; ; attempt++)
        {
            if (change(tags) is not { } next)
            {
                shown(tags);
                throw new ActionAlreadyDoneException(alreadyDone);
            }

            try
            {
                var updated = await connection.WorkItems.UpdateAsync(item.Id, WorkItemsClient.TagsPatch(rev, next), cancellationToken);
                shown(updated.Fields?.ContainsKey(WorkItem.TagsField) == true ? TagNames.Parse(updated.GetString(WorkItem.TagsField)) : next);
                return;
            }
            catch (AdoApiException ex) when (ex.StatusCode != HttpStatusCode.Unauthorized)
            {
                // The second try failed for another reason than the first (no permission, the server): that is the news.
                if (first is not null)
                {
                    if (ex.StatusCode != first.StatusCode)
                    {
                        throw;
                    }

                    ExceptionDispatchInfo.Throw(first);
                }

                first = ex;
                (IReadOnlyList<string> Tags, int Rev) now = ([], 0);
                try
                {
                    now = await ReadAsync(connection, item, cancellationToken);
                }
                catch (Exception second) when (second is AdoApiException or ActionFailedException)
                {
                    // The read after the refusal failed too: the refusal is what to report.
                }

                // Tried again only when the revision moved, so someone else's change may be why it was refused. Otherwise,
                // and when the second try is refused the same way, what Azure DevOps said first is reported.
                if (now.Rev == 0 || now.Rev == rev)
                {
                    ExceptionDispatchInfo.Throw(first);
                }

                (tags, rev) = now;
            }
        }
    }

    private static async Task<(IReadOnlyList<string> Tags, int Rev)> ReadAsync(ActiveConnection connection, WorkItemSnapshot item, CancellationToken cancellationToken)
    {
        var read = await connection.WorkItems.GetBatchAsync([item.Id], [WorkItem.TagsField], cancellationToken);
        return read is [{ Rev: > 0 } now]
            ? (TagNames.Parse(now.GetString(WorkItem.TagsField)), now.Rev)
            : throw new ActionFailedException($"Could not read {item.Name} again, so nothing was sent.");
    }
}
