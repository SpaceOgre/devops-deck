using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>Whether a long text of a work item can be edited here.</summary>
public enum EditTextKind
{
    /// <summary>It holds nothing: what is typed is saved as Markdown.</summary>
    Empty,

    /// <summary>Azure DevOps marks it as Markdown.</summary>
    Markdown,

    /// <summary>Azure DevOps marks it as HTML: saving Markdown over it is for good, so it is only shown.</summary>
    Html,

    /// <summary>It holds text and Azure DevOps marks no format: a guess is not enough to change it for good, so it is only shown.</summary>
    Unmarked,
}

/// <summary>
/// A work item as one read gave it, which an edit is made from: its revision and the values the form can change. Never
/// built from what a list or the pane kept.
/// </summary>
public sealed partial class EditedItem
{
    /// <summary>The long texts the form edits, in its order.</summary>
    public static readonly IReadOnlyList<(string Field, string Name)> TextFields =
    [
        (WorkItem.DescriptionField, "Description"),
        (WorkItem.AcceptanceCriteriaField, "Acceptance criteria"),
    ];

    public EditedItem(WorkItem read)
    {
        ArgumentNullException.ThrowIfNull(read);
        Read = read;
        Tags = TagNames.Parse(read.GetString(WorkItem.TagsField));
        Assignee = read.AssignedTo is { } person
            ? new StoryPerson(person.DisplayName ?? person.UniqueName ?? "Someone", string.IsNullOrWhiteSpace(person.UniqueName) ? null : person.UniqueName)
            : null;
        var parents = (read.Relations ?? [])
            .Select((relation, index) => (relation, index))
            .Where(r => string.Equals(r.relation.Rel, WorkItem.ParentRelation, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (parents is [var (link, at)] && WorkItemRelation.WorkItemIdOf(link.Url) is { } linked)
        {
            ParentId = linked;
            ParentLink = at;
        }
        else
        {
            ParentId = read.Parent;
        }

        // A parent named without exactly one link to it cannot be replaced: which link to remove is not known.
        IsParentClear = parents.Count == 0 ? read.Parent is null : ParentLink is not null && (read.Parent is null || read.Parent == ParentId);
    }

    public WorkItem Read { get; }

    public int Id => Read.Id;

    public int Rev => Read.Rev;

    public string Type => Read.Type ?? string.Empty;

    /// <summary><c>User Story 4110</c>.</summary>
    public string Name => $"{Type} {Id.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    public string Title => Read.Title ?? string.Empty;

    public string State => Read.State ?? string.Empty;

    /// <summary>Who has it; null for nobody. One without a unique name can be kept or taken away, not given back.</summary>
    public StoryPerson? Assignee { get; }

    public int? ParentId { get; }

    /// <summary>The place of the parent's link among the item's links.</summary>
    public int? ParentLink { get; }

    /// <summary>Whether its links say plainly which parent it has, or that it has none.</summary>
    public bool IsParentClear { get; }

    public IReadOnlyList<string> Tags { get; }

    /// <summary>The text as stored; empty without one.</summary>
    public string TextOf(string field) => Read.GetString(field) ?? string.Empty;

    /// <summary>The format Azure DevOps marks <paramref name="field"/> with, or null.</summary>
    public string? FormatOf(string field) =>
        Read.MultilineFieldsFormat?.FirstOrDefault(f => string.Equals(f.Key, field, StringComparison.OrdinalIgnoreCase)).Value;

    public EditTextKind KindOf(string field)
    {
        var text = TextOf(field);
        var format = FormatOf(field);
        return string.Equals(format, "markdown", StringComparison.OrdinalIgnoreCase) ? EditTextKind.Markdown
            : IsBlank(text) ? EditTextKind.Empty
            : string.Equals(format, "html", StringComparison.OrdinalIgnoreCase) ? EditTextKind.Html
            : EditTextKind.Unmarked;
    }

    /// <summary>Whether <paramref name="field"/> can be typed in.</summary>
    public bool TakesText(string field) => KindOf(field) is EditTextKind.Empty or EditTextKind.Markdown;

    /// <summary>What the box starts with: a blank HTML text (empty tags) starts empty.</summary>
    public string TypedTextOf(string field) => KindOf(field) == EditTextKind.Empty ? string.Empty : TextOf(field);

    /// <summary>This item with <paramref name="field"/> as <paramref name="other"/> has it: what an edit of that field is then an edit of.</summary>
    public EditedItem With(string field, EditedItem other)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(other);
        static bool IsParent(WorkItemRelation relation) => string.Equals(relation.Rel, WorkItem.ParentRelation, StringComparison.OrdinalIgnoreCase);
        return new EditedItem(Read with
        {
            Fields = Taking(Read.Fields, other.Read.Fields, field),
            MultilineFieldsFormat = Taking(Read.MultilineFieldsFormat, other.Read.MultilineFieldsFormat, field),
            Relations = !string.Equals(field, WorkItem.ParentField, StringComparison.OrdinalIgnoreCase) ? Read.Relations
                : [.. (Read.Relations ?? []).Where(r => !IsParent(r)), .. (other.Read.Relations ?? []).Where(IsParent)],
        });
    }

    private static Dictionary<string, T> Taking<T>(IReadOnlyDictionary<string, T>? own, IReadOnlyDictionary<string, T>? other, string field)
    {
        bool Is(KeyValuePair<string, T> value) => string.Equals(value.Key, field, StringComparison.OrdinalIgnoreCase);
        return new Dictionary<string, T>([.. (own ?? new Dictionary<string, T>()).Where(v => !Is(v)), .. (other ?? new Dictionary<string, T>()).Where(Is)]);
    }

    // Azure DevOps leaves "<div><br></div>" in a field someone emptied.
    private static bool IsBlank(string text) => string.IsNullOrWhiteSpace(BlankTag().Replace(text, " "));

    [GeneratedRegex(@"</?(?:div|p|br|span)\s*/?>|&nbsp;", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BlankTag();
}
