using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// What the detail pane reads for the selected work item only, never in a list refresh: its large text fields with the
/// format of each, and its children's ids.
/// </summary>
/// <param name="Id">The work item.</param>
/// <param name="Rev">The revision read.</param>
/// <param name="Description">Its description (empty when it has none).</param>
/// <param name="Sections">The other large text fields that have text, in the pane's order: acceptance criteria, repro steps, system info.</param>
/// <param name="ChildIds">Its children, in the order its links list them.</param>
/// <param name="GitLinks">
/// Its pull request and commit links (artifact links, read from the same answer: no request of their own), for the
/// Environments section.
/// </param>
public sealed record WorkItemDetails(
    int Id,
    int Rev,
    WorkItemText Description,
    IReadOnlyList<WorkItemTextField> Sections,
    IReadOnlyList<int> ChildIds,
    WorkItemGitLinks? GitLinks = null)
{
    /// <summary>Its tags, in their order.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>What the pane says of it besides its row, from the same answer.</summary>
    public WorkItemFacts Facts { get; init; } = WorkItemFacts.None;
}

/// <summary>A work item's facts that no list reads. One that Azure DevOps did not send is null: never an empty text or 0.</summary>
/// <param name="Priority">Its priority, as sent.</param>
/// <param name="AreaPath">Its area path, with the project first.</param>
/// <param name="CreatedBy">Who created it.</param>
/// <param name="CreatedAt">When.</param>
/// <param name="ChangedBy">Who changed it last.</param>
/// <param name="ChangedAt">When.</param>
/// <param name="Numbers">Every field that holds a number: which of them is the estimate, the team's backlog says (<see cref="BacklogSizeFields"/>).</param>
public sealed record WorkItemFacts(
    string? Priority,
    string? AreaPath,
    string? CreatedBy,
    DateTimeOffset? CreatedAt,
    string? ChangedBy,
    DateTimeOffset? ChangedAt,
    IReadOnlyDictionary<string, double> Numbers)
{
    public static WorkItemFacts None { get; } = new(null, null, null, null, null, null, new Dictionary<string, double>());

    /// <summary>The area below the project (<c>Web team</c>); null for the project's root, which says nothing.</summary>
    public string? Area => AreaPath is { } path && path.Contains('\\', StringComparison.Ordinal) ? WorkItemRules.IterationBelowProject(path) : null;

    /// <summary>The number in <paramref name="field"/> as people write it (<c>5</c>, <c>2.5</c>); null without the field or its value.</summary>
    public string? NumberOf(string? field) =>
        field is not null && Numbers.TryGetValue(field, out var number) ? number.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : null;

    internal static WorkItemFacts Of(WorkItem item) => new(
        item.GetString(WorkItem.PriorityField),
        item.GetString(WorkItem.AreaPathField),
        item.CreatedBy?.DisplayName,
        item.CreatedDate,
        item.ChangedBy?.DisplayName,
        item.ChangedDate,
        item.Numbers);
}

/// <summary>
/// Reads <see cref="WorkItemDetails"/>: one <c>workitemsbatch</c> for the one item with every field and its links
/// (<see cref="WorkItemsClient.GetDetailsAsync"/>, api-version 7.2-preview.1, which carries <c>multilineFieldsFormat</c>).
/// </summary>
public static class LoadWorkItemDetails
{
    /// <summary>The text fields shown besides the description, with their section titles, in order.</summary>
    public static readonly IReadOnlyList<(string Field, string Title)> SectionFields =
    [
        (WorkItem.AcceptanceCriteriaField, "Acceptance criteria"),
        (WorkItem.ReproStepsField, "Repro steps"),
        (WorkItem.SystemInfoField, "System info"),
    ];

    public static async Task<WorkItemDetails> RunAsync(ActiveConnection connection, int id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var item = await connection.WorkItems.GetDetailsAsync(id, cancellationToken)
            ?? throw new AdoApiException(AdoErrorKind.NotFound, $"Azure DevOps returned no work item {id}: it was deleted, or the token cannot read it.");
        return Map(item);
    }

    /// <summary>Maps the item read: each text in its marked format (else decided from the text), empty sections left out.</summary>
    public static WorkItemDetails Map(WorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var formats = item.MultilineFieldsFormat;
        string? FormatOf(string field) =>
            formats?.FirstOrDefault(f => string.Equals(f.Key, field, StringComparison.OrdinalIgnoreCase)).Value;

        var sections = SectionFields
            .Select(f => new WorkItemTextField(f.Field, f.Title, WorkItemText.Of(item.GetString(f.Field), FormatOf(f.Field))))
            .Where(f => !f.Text.IsEmpty)
            .ToList();
        return new WorkItemDetails(
            item.Id,
            item.Rev,
            WorkItemText.Of(item.Description, FormatOf(WorkItem.DescriptionField)),
            sections,
            item.ChildIds,
            WorkItemGitLinks.Of(item.Relations))
        {
            Tags = TagNames.Parse(item.GetString(WorkItem.TagsField)),
            Facts = WorkItemFacts.Of(item),
        };
    }
}
