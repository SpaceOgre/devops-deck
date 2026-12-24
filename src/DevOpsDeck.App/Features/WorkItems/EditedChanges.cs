using System.Collections.Immutable;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// What a person changed on a work item, and nothing else: a null (or a text that is not listed) is not changed and never
/// sent. Kept when the form closes, and put on a newer revision after someone else changed the item.
/// </summary>
/// <param name="Title">The new title.</param>
/// <param name="State">The new state.</param>
/// <param name="Assignee">The new assignee (<see cref="EditedChanges.Nobody"/> for none).</param>
/// <param name="Parent">The new parent (<see cref="StoryParent.None"/> for none).</param>
public sealed record EditedChanges(string? Title = null, string? State = null, StoryPerson? Assignee = null, StoryParent? Parent = null)
{
    public static StoryPerson Nobody { get; } = new("Nobody", null);

    public ImmutableArray<string> AddedTags { get; init; } = [];

    public ImmutableArray<string> RemovedTags { get; init; } = [];

    /// <summary>The added tags no tag of the project has yet: saving creates them.</summary>
    public ImmutableArray<string> NewTags { get; init; } = [];

    /// <summary>The changed long texts by field; an empty one is emptied.</summary>
    public ImmutableSortedDictionary<string, string> Texts { get; init; } = ImmutableSortedDictionary<string, string>.Empty;

    /// <summary>
    /// The HTML each converted text was made from, by field: that text may take the place of this HTML and of no other, and
    /// it is a change also when not a word of it was typed.
    /// </summary>
    public ImmutableSortedDictionary<string, string> ConvertedFrom { get; init; } = ImmutableSortedDictionary<string, string>.Empty;

    public bool HasTags => AddedTags.Length + RemovedTags.Length > 0;

    /// <summary>How many fields are changed.</summary>
    public int Count => new[] { Title is not null, State is not null, Assignee is not null, Parent is not null, HasTags }.Count(c => c) + Texts.Count;

    /// <summary>The fields changed, by reference name.</summary>
    public IEnumerable<string> Fields =>
    [
        .. Title is null ? Array.Empty<string>() : [WorkItem.TitleField],
        .. State is null ? Array.Empty<string>() : [WorkItem.StateField],
        .. Assignee is null ? Array.Empty<string>() : [WorkItem.AssignedToField],
        .. Parent is null ? Array.Empty<string>() : [WorkItem.ParentField],
        .. HasTags ? [WorkItem.TagsField] : Array.Empty<string>(),
        .. Texts.Keys,
    ];

    /// <summary>These changes without what <paramref name="item"/> already has.</summary>
    public EditedChanges Against(EditedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var texts = Texts.Where(t => IsConverted(item, t.Key) || (!IsOnlyConverted(t.Key, t.Value) && !SameText(t.Value, item.TypedTextOf(t.Key))
            && !(IsBlank(t.Value) && IsBlank(item.TypedTextOf(t.Key))))).ToImmutableSortedDictionary();
        return this with
        {
            Title = Title is { } title && title.Trim() != item.Title.Trim() ? title : null,
            State = State is { } state && state != item.State ? state : null,
            Assignee = Assignee is { } person && !IsAssignee(item, person) ? person : null,
            Parent = Parent is { } parent && parent.Id != (item.ParentId ?? 0) ? parent : null,
            AddedTags = [.. AddedTags.Where(t => !TagNames.Contains(item.Tags, t))],
            RemovedTags = [.. RemovedTags.Where(t => TagNames.Contains(item.Tags, t))],
            Texts = texts,
            ConvertedFrom = ConvertedFrom.Where(c => texts.ContainsKey(c.Key) && IsConverted(item, c.Key)).ToImmutableSortedDictionary(),
        };
    }

    /// <summary>Whether the text of <paramref name="field"/> was made from the very HTML <paramref name="item"/> has.</summary>
    public bool IsConverted(EditedItem item, string field)
    {
        ArgumentNullException.ThrowIfNull(item);
        return ConvertedFrom.TryGetValue(field, out var html) && item.KindOf(field) == EditTextKind.Html && html == item.TextOf(field);
    }

    /// <summary>What becomes of the change of <paramref name="field"/> when it is put on <paramref name="theirs"/>, who changed it too.</summary>
    public string NoteOver(EditedItem theirs, string field)
    {
        ArgumentNullException.ThrowIfNull(theirs);
        return string.Equals(field, WorkItem.TagsField, StringComparison.OrdinalIgnoreCase) ? "You changed it too: your tags are added to and removed from theirs."
            : !Texts.TryGetValue(field, out var text) || IsConverted(theirs, field) ? "You changed it too: saving yours replaces theirs."
            : IsOnlyConverted(field, text) ? "You only turned it into Markdown: that is dropped, and theirs will be used."
            : theirs.TakesText(field) ? "You changed it too: saving yours replaces theirs."
            : "You changed it too, but theirs uses the older formatting: yours stays here to copy and cannot replace it.";
    }

    /// <summary>Whether a text is a conversion's result with not a word typed in it.</summary>
    public bool IsOnlyConverted(string field, string text) =>
        ConvertedFrom.TryGetValue(field, out var html) && HtmlConversion.Of(html).Markdown is { } markdown && SameText(text, markdown);

    /// <summary>Whether <paramref name="person"/> is who has <paramref name="item"/> now.</summary>
    public static bool IsAssignee(EditedItem item, StoryPerson person)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(person);
        return item.Assignee is not { } now ? person == Nobody
            : now.UniqueName is { } name ? string.Equals(name, person.UniqueName, StringComparison.OrdinalIgnoreCase)
            : person == now;
    }

    /// <summary>The tags as they become on <paramref name="item"/>: its own in their order without the removed, then the added.</summary>
    public IReadOnlyList<string> TagsOn(EditedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return [.. item.Tags.Where(t => !TagNames.Contains(RemovedTags, t)), .. AddedTags.Where(t => !TagNames.Contains(item.Tags, t))];
    }

    /// <summary>
    /// The one request that saves these changes: a <c>test</c> of the revision read, so someone else's change makes the
    /// whole of it fail, then only what is changed.
    /// </summary>
    /// <param name="item">The item as it was read.</param>
    /// <param name="address">A work item's address, for the parent's link.</param>
    public IReadOnlyList<JsonPatchOperation> Operations(EditedItem item, Func<int, Uri> address)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(address);
        var changes = Against(item);
        var operations = new List<JsonPatchOperation> { WorkItemsClient.RevisionOperation(item.Rev) };
        if (changes.Title is { } title)
        {
            operations.Add(WorkItemsClient.FieldOperation(WorkItem.TitleField, title.Trim()));
        }

        if (changes.Assignee is { } person)
        {
            // An empty value is the documented way to clear an identity field.
            operations.Add(WorkItemsClient.FieldOperation(WorkItem.AssignedToField, person.UniqueName ?? string.Empty));
        }

        if (changes.State is { } state)
        {
            operations.Add(WorkItemsClient.FieldOperation(WorkItem.StateField, state));
        }

        if (changes.HasTags)
        {
            operations.Add(changes.TagsOn(item) is { Count: > 0 } tags
                ? WorkItemsClient.FieldOperation(WorkItem.TagsField, string.Join("; ", tags))
                : WorkItemsClient.RemoveFieldOperation(WorkItem.TagsField));
        }

        foreach (var (field, text) in changes.Texts.Where(t => item.TakesText(t.Key) || changes.IsConverted(item, t.Key)))
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                operations.Add(WorkItemsClient.RemoveFieldOperation(field));
                continue;
            }

            operations.Add(WorkItemsClient.FieldOperation(field, changes.IsConverted(item, field) ? Lines(text) : TextChanges.WithEndingsOf(text, item.TextOf(field))));
            operations.Add(WorkItemsClient.MarkdownOperation(field));
        }

        if (changes.Parent is { } parent && item.IsParentClear)
        {
            if (item.ParentLink is { } link)
            {
                operations.Add(WorkItemsClient.RemoveRelationOperation(link));
            }

            if (parent.Id > 0)
            {
                operations.Add(WorkItemsClient.ParentOperation(address(parent.Id)));
            }
        }

        return operations;
    }

    private static bool IsBlank(string text) => string.IsNullOrWhiteSpace(text);

    /// <summary>Whether two texts are the same but for the way their lines end (a text box writes its own).</summary>
    public static bool SameText(string a, string b) => string.Equals(Lines(a), Lines(b), StringComparison.Ordinal);

    /// <summary><paramref name="text"/> with every line ended by a line feed. Only the two usual endings: other characters stay.</summary>
    public static string Lines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }
}
