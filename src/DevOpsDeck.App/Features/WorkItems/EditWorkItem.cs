using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>What the Edit form is opened with, all read when it opens.</summary>
/// <param name="Connection">The connection it is saved with.</param>
/// <param name="Item">The item as it is now.</param>
/// <param name="FieldNames">The fields the item's type has, by reference name, with what the type calls them.</param>
/// <param name="States">The type's states in workflow order; empty when they could not be read.</param>
/// <param name="StatesNote">Why only its own state is offered, or null.</param>
/// <param name="Parents">None first, then what can be its parent.</param>
/// <param name="ParentNote">What is not offered as a parent, or null.</param>
/// <param name="ParentReason">Why the parent cannot be changed here, or null when it can.</param>
/// <param name="People">Nobody, me, then the people the app knows.</param>
/// <param name="Me">The signed-in person's unique name, or null when it could not be read.</param>
public sealed record EditWorkItemContext(
    ActiveConnection Connection,
    EditedItem Item,
    IReadOnlyDictionary<string, string> FieldNames,
    IReadOnlyList<WorkItemState> States,
    string? StatesNote,
    IReadOnlyList<StoryParent> Parents,
    string? ParentNote,
    string? ParentReason,
    IReadOnlyList<StoryPerson> People,
    string? Me);

/// <summary>
/// Edit on a work item: what is read when its form opens (the item itself, never what a list or the pane kept) and the
/// action it becomes. Always asks, in a review that names every change; it cannot be taken back from the app.
/// </summary>
public static class EditWorkItem
{
    /// <summary>The name the log gives the save: it holds nothing the user typed.</summary>
    public const string RequestName = "edit-work-item";

    public const string UnclearParentReason = "Its links do not say plainly which parent it has, so the parent can only be changed in the browser.";

    public const string OtherParentReason = "Its parent is in another project or cannot be read, so the parent can only be changed in the browser.";

    /// <summary>
    /// Reads what the form offers. Throws <see cref="AdoApiException"/> or <see cref="ActionFailedException"/> when the item or
    /// its type's fields cannot be read; a failed read of the states, the parents or who is signed in only narrows the form.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="id">The work item.</param>
    /// <param name="states">The types' states.</param>
    /// <param name="time">The clock.</param>
    /// <param name="known">The work items the app holds, whose assignees are offered.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    public static async Task<EditWorkItemContext> ReadAsync(
        ActiveConnection connection,
        int id,
        WorkItemStatesCache states,
        TimeProvider time,
        IEnumerable<WorkItemSnapshot> known,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(states);
        var item = await ReadItemAsync(connection, id, cancellationToken);
        if (item.Rev < 1 || item.Type.Length == 0)
        {
            throw new ActionFailedException("Azure DevOps did not say the work item's type and revision.");
        }

        var readingFields = connection.WorkItems.ListTypeFieldsAsync(connection.Project, item.Type, cancellationToken);
        var readingStates = StatesAsync(states, item.Type, cancellationToken);
        var readingParents = ParentsAsync(connection, item, states, time, cancellationToken);
        var readingMe = MeAsync(connection, cancellationToken);
        await Task.WhenAll(readingFields, readingStates, readingParents, readingMe);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in await readingFields)
        {
            if (field.ReferenceName is { Length: > 0 } reference)
            {
                names[reference] = field.Name ?? reference;
            }
        }

        var (typeStates, statesNote) = await readingStates;
        var (parents, note, reason) = await readingParents;
        var me = await readingMe;
        return new EditWorkItemContext(connection, item, names, typeStates, statesNote, parents, note, reason, NewStoryRules.People(me, known), me);
    }

    /// <summary>The item as it is now, or a failure when it is gone or another project's.</summary>
    public static async Task<EditedItem> ReadItemAsync(ActiveConnection connection, int id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var read = await connection.WorkItems.GetDetailsAsync(id, cancellationToken)
            ?? throw new AdoApiException(AdoErrorKind.NotFound, "Azure DevOps returned no such work item: it was deleted, or the token cannot read it.");
        return await connection.WorkItems.IsOwnProjectAsync(read.TeamProject, cancellationToken)
            ? new EditedItem(read)
            : throw new ActionFailedException("It is in another project, so it can only be changed in the browser.");
    }

    /// <summary>Work item <paramref name="id"/> as a parent; null when it cannot be read or is another project's.</summary>
    public static async Task<StoryParent?> ReadParentAsync(ActiveConnection connection, int id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        try
        {
            var read = (await connection.WorkItems.GetBatchAsync([id], WorkItemEnvironmentFields.BatchFields(connection.Profile), cancellationToken))
                .FirstOrDefault(i => i.Id == id);
            return read is not null && await connection.WorkItems.IsOwnProjectAsync(read.TeamProject, cancellationToken)
                ? new StoryParent(id, read.Type ?? "Work item", read.Title ?? string.Empty)
                : null;
        }
        catch (AdoApiException)
        {
            return null;
        }
    }

    /// <summary>The save as an action: the dialog draws <paramref name="form"/> and confirms what it sends.</summary>
    public static ActionRequest Request(EditWorkItemForm form, Action refresh)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(refresh);
        return ActionRequest.ForForm($"Edit {form.Name}", string.Empty, form, "Save") with
        {
            Name = RequestName,
            SendingMessage = "Saving…",
            Refresh = refresh,
        };
    }

    /// <summary>
    /// The team's settings as an item of <paramref name="type"/> sees them, whose <see cref="TeamBacklog.ParentTypes"/> are the
    /// types it can be put under; null when the type is on no level of the team's backlog.
    /// </summary>
    public static TeamBacklog? LevelOf(TeamBacklog backlog, string type)
    {
        ArgumentNullException.ThrowIfNull(backlog);
        bool Has(IReadOnlyList<string> types) => types.Contains(type, StringComparer.OrdinalIgnoreCase);
        if (Has(backlog.RequirementTypes))
        {
            return backlog;
        }

        if (Has(backlog.TaskTypes))
        {
            return backlog with { ParentTypes = backlog.RequirementTypes };
        }

        var levels = (backlog.Levels ?? []).ToList();
        var index = levels.FindIndex(l => Has(l.Types));
        return index < 0 ? null : backlog with { ParentTypes = index == 0 ? [] : levels[index - 1].Types };
    }

    private static readonly Dictionary<string, string> _defaultNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [WorkItem.TitleField] = "Title",
        [WorkItem.AssignedToField] = "Assigned To",
        [WorkItem.StateField] = "State",
        [WorkItem.TagsField] = "Tags",
        [WorkItem.ParentField] = "Parent",
    };

    /// <summary>The field a rule's refusal names ("Rule Error for field Assigned To. …"), by reference name; null when it names none.</summary>
    /// <param name="message">What Azure DevOps answered.</param>
    /// <param name="names">What the type calls its fields.</param>
    public static string? RefusedField(string? message, IReadOnlyDictionary<string, string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return message is not { Length: > 0 } ? null
            : names.Concat(_defaultNames.Where(d => !names.ContainsKey(d.Key)))
                .Where(f => message.Contains(f.Key, StringComparison.OrdinalIgnoreCase) || message.Contains($"field {f.Value}", StringComparison.OrdinalIgnoreCase)
                    || message.Contains($"field '{f.Value}'", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.Value.Length)
                .Select(f => f.Key)
                .FirstOrDefault();
    }

    private static async Task<(IReadOnlyList<WorkItemState> States, string? Note)> StatesAsync(
        WorkItemStatesCache states, string type, CancellationToken cancellationToken)
    {
        try
        {
            return ((await states.GetAsync(type, cancellationToken)).States, null);
        }
        catch (AdoApiException ex)
        {
            return ([], $"The states of {type} could not be read, so only its own is offered. {ex.Message}");
        }
    }

    private static async Task<string?> MeAsync(ActiveConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            return (await connection.GetSignedInUserAsync(cancellationToken)).UniqueName;
        }
        catch (AdoApiException)
        {
            // Me is then not offered; the others still are.
            return null;
        }
    }

    private static async Task<(IReadOnlyList<StoryParent> Parents, string? Note, string? Reason)> ParentsAsync(
        ActiveConnection connection, EditedItem item, WorkItemStatesCache states, TimeProvider time, CancellationToken cancellationToken)
    {
        List<StoryParent> parents = [StoryParent.None];
        string? note = null;
        string? reason = null;
        if (!item.IsParentClear)
        {
            reason = UnclearParentReason;
        }
        else
        {
            try
            {
                var team = TeamReads.For(connection, time);
                var (areas, backlog) = (team.ReadAreasAsync(cancellationToken), team.BacklogAsync(cancellationToken));
                await Task.WhenAll(areas, backlog);
                if (LevelOf(await backlog, item.Type) is not { } level)
                {
                    reason = $"{item.Type} is on no level of the team's backlog, so what can be its parent is not known here.";
                }
                else if (level.ParentTypes is not { Count: > 0 } && item.ParentId is null)
                {
                    reason = $"The team's backlog has no level above {item.Type}.";
                }
                else
                {
                    (var offered, note) = await NewStory.ReadParentsAsync(connection, level, await areas, states, cancellationToken);
                    parents = [.. offered.Where(p => p.Id != item.Id)];
                }
            }
            catch (AdoApiException ex)
            {
                reason = $"What can be its parent could not be read. {ex.Message}";
            }
        }

        if (item.ParentId is { } id && parents.All(p => p.Id != id))
        {
            if (await ReadParentAsync(connection, id, cancellationToken) is { } own)
            {
                parents.Insert(1, own);
            }
            else
            {
                reason ??= OtherParentReason;
            }
        }

        return (parents, note, reason);
    }
}
