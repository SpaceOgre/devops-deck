using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>The Edit form's review: each changed field, old to new; a long text by its lines.</summary>
internal static class EditReview
{
    /// <param name="item">The item as it was read.</param>
    /// <param name="changes">What is changed on it.</param>
    /// <param name="categoryOf">What a state of its type counts as.</param>
    /// <param name="parentNow">The parent it has.</param>
    /// <param name="texts">The form's long texts, for their names and order.</param>
    public static IReadOnlyList<EditReviewRow> Of(
        EditedItem item, EditedChanges changes, Func<string, WorkItemStateCategory> categoryOf, StoryParent parentNow, IEnumerable<EditedText> texts)
    {
        List<EditReviewRow> rows = [];
        if (changes.Title is { } title)
        {
            rows.Add(new("Title", item.Title, title.Trim()));
        }

        if (changes.Assignee is { } person)
        {
            rows.Add(new("Assigned to", item.Assignee?.Name ?? EditedChanges.Nobody.Name, person.Name));
        }

        if (changes.State is { } state)
        {
            rows.Add(new("State", item.State, state)
            {
                Note = categoryOf(state) switch
                {
                    WorkItemStateCategory.Completed => $"{state} is a completed state: the item counts as done.",
                    WorkItemStateCategory.Removed => $"{state} takes the item off the backlog and the boards.",
                    WorkItemStateCategory.Unknown => $"The app does not know whether {state} is an open or a closed state.",
                    WorkItemStateCategory.Proposed or WorkItemStateCategory.InProgress or WorkItemStateCategory.Resolved => null,
                },
            });
        }

        if (changes.Parent is { } parent)
        {
            rows.Add(new("Parent", parentNow.ToString(), parent.ToString()));
        }

        if (changes.HasTags)
        {
            var tags = changes.TagsOn(item);
            rows.Add(new("Tags", item.Tags.Count == 0 ? "None" : string.Join(", ", item.Tags), tags.Count == 0 ? "None" : string.Join(", ", tags))
            {
                Note = changes.NewTags.Length == 0 ? null
                    : $"{WordText.Join([.. changes.NewTags.Select(t => $"“{t}”")])} {(changes.NewTags.Length == 1 ? "is a new tag" : "are new tags")}, created for the whole project.",
            });
        }

        foreach (var text in texts)
        {
            if (changes.Texts.TryGetValue(text.Field, out var after))
            {
                var isConverted = changes.IsConverted(item, text.Field);
                var before = isConverted ? changes.ConvertedFrom[text.Field].Markdown : item.TypedTextOf(text.Field);
                var lines = TextChanges.Between(before, string.IsNullOrWhiteSpace(after) ? string.Empty : after);
                var inNames = text.Mentions.InNames(before, after);
                rows.Add(new(text.Name, string.Empty, isConverted && lines.Lines.Count == 0 ? "Only its format changes" : lines.Summary,
                    [.. lines.Lines.Select(l => l with { Text = inNames(l.Text) })])
                {
                    Note = string.IsNullOrWhiteSpace(after) ? "The text is emptied."
                        : Joined(
                            isConverted ? "It uses the older formatting (HTML). Saving turns it into Markdown for good."
                            : item.KindOf(text.Field) == EditTextKind.Empty ? "It is saved as Markdown."
                            : null,
                            text.Mentions.NewlyNamed(before, after, item.Id)),
                });
            }
        }

        return rows;
    }

    private static string? Joined(string? first, string? second) =>
        first is null ? second : second is null ? first : $"{first} {second}";
}
