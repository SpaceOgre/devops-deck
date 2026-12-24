using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// A work item from <c>wit/workitemsbatch</c> or a work item update. <see cref="Fields"/> is the one dictionary in the
/// client: which fields a work item has depends on the project's process (custom fields vary), so they stay raw JSON
/// and the typed accessors below read the ones the app uses.
/// </summary>
/// <param name="Id">The work item id.</param>
/// <param name="Rev">The revision; an update with a <c>test</c> on <c>/rev</c> fails when someone changed it since.</param>
/// <param name="Fields">The fields asked for, by reference name (<c>System.Title</c>).</param>
/// <param name="Url">The REST URL of the work item.</param>
public sealed record WorkItem(
    int Id,
    int Rev,
    IReadOnlyDictionary<string, JsonElement>? Fields,
    string? Url) : IJsonOnDeserialized
{
    /// <summary>Its links (<c>$expand=relations</c>): parent, children, and artifact links to pull requests and commits.</summary>
    public IReadOnlyList<WorkItemRelation>? Relations { get; init; }

    /// <summary>
    /// The format of each large text field as its last editor chose it (<c>multilineFieldsFormat</c>, documented on the
    /// work item from api-version 7.2-preview: "Dictionary describing the Format for multiline fields selected by the
    /// last edit user"), by field reference name; values assumed <c>markdown</c> or <c>html</c>. Null when not sent
    /// (an older api-version, or a field never edited with a format).
    /// </summary>
    public IReadOnlyDictionary<string, string?>? MultilineFieldsFormat { get; init; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        foreach (var value in Fields?.Values ?? [])
        {
            IdentitiesSeen.Report(value);
        }
    }

    public const string TypeField = "System.WorkItemType";
    public const string TitleField = "System.Title";
    public const string StateField = "System.State";
    public const string AssignedToField = "System.AssignedTo";
    public const string IterationPathField = "System.IterationPath";
    public const string ParentField = "System.Parent";
    public const string ChangedDateField = "System.ChangedDate";
    public const string ChangedByField = "System.ChangedBy";
    public const string CreatedDateField = "System.CreatedDate";
    public const string CreatedByField = "System.CreatedBy";
    public const string AreaPathField = "System.AreaPath";
    public const string PriorityField = "Microsoft.VSTS.Common.Priority";
    public const string DescriptionField = "System.Description";

    /// <summary>The name of the project the work item is in.</summary>
    public const string TeamProjectField = "System.TeamProject";

    /// <summary>The tags, as one text with a semicolon between them.</summary>
    public const string TagsField = "System.Tags";
    public const string AcceptanceCriteriaField = "Microsoft.VSTS.Common.AcceptanceCriteria";
    public const string ReproStepsField = "Microsoft.VSTS.TCM.ReproSteps";
    public const string SystemInfoField = "Microsoft.VSTS.TCM.SystemInfo";

    /// <summary>The relation type of a link to a child (<c>System.LinkTypes.Hierarchy-Forward</c>).</summary>
    public const string ChildRelation = "System.LinkTypes.Hierarchy-Forward";

    /// <summary>The relation type of a link from a child to its parent.</summary>
    public const string ParentRelation = "System.LinkTypes.Hierarchy-Reverse";

    /// <summary>
    /// The ids of its children, in the order its relations list them (<c>$expand</c> with relations): each
    /// <see cref="ChildRelation"/> whose address ends in <c>/workItems/{id}</c> (any case), each id once.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<int> ChildIds =>
        [.. (Relations ?? [])
            .Where(r => string.Equals(r.Rel, ChildRelation, StringComparison.OrdinalIgnoreCase))
            .Select(r => WorkItemRelation.WorkItemIdOf(r.Url))
            .OfType<int>()
            .Distinct()];

    /// <summary>The type (<c>Task</c>, <c>Bug</c>, <c>User Story</c>).</summary>
    [JsonIgnore]
    public string? Type => GetString(TypeField);

    [JsonIgnore]
    public string? Title => GetString(TitleField);

    [JsonIgnore]
    public string? State => GetString(StateField);

    /// <summary>The project it is in; null when not read.</summary>
    [JsonIgnore]
    public string? TeamProject => GetString(TeamProjectField);

    /// <summary>Who made the last change; null when not read.</summary>
    [JsonIgnore]
    public IdentityRef? ChangedBy => GetIdentity(ChangedByField);

    /// <summary>Who created it; null when not read.</summary>
    [JsonIgnore]
    public IdentityRef? CreatedBy => GetIdentity(CreatedByField);

    [JsonIgnore]
    public DateTimeOffset? CreatedDate => GetDate(CreatedDateField);

    /// <summary>Who it is assigned to; null when unassigned (Azure DevOps then leaves the field out).</summary>
    [JsonIgnore]
    public IdentityRef? AssignedTo => GetIdentity(AssignedToField);

    [JsonIgnore]
    public string? IterationPath => GetString(IterationPathField);

    /// <summary>The parent's id, from <c>System.Parent</c>; null without a parent.</summary>
    [JsonIgnore]
    public int? Parent => GetInt(ParentField);

    [JsonIgnore]
    public DateTimeOffset? ChangedDate => GetDate(ChangedDateField);

    /// <summary>The description as Azure DevOps stores it: HTML.</summary>
    [JsonIgnore]
    public string? Description => GetString(DescriptionField);

    /// <summary>A text field (a number or boolean as its JSON text); null when absent.</summary>
    public string? GetString(string field) => Field(field) is { } value
        ? value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => value.GetRawText(),
        }
        : null;

    /// <summary>Every field that holds a number, by reference name (any case).</summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, double> Numbers =>
        (Fields ?? new Dictionary<string, JsonElement>())
            .Where(f => f.Value.ValueKind == JsonValueKind.Number && f.Value.TryGetDouble(out _))
            .ToDictionary(f => f.Key, f => f.Value.GetDouble(), StringComparer.OrdinalIgnoreCase);

    /// <summary>A whole-number field; null when absent or not a number.</summary>
    public int? GetInt(string field) => Field(field) switch
    {
        { ValueKind: JsonValueKind.Number } value when value.TryGetInt32(out var number) => number,
        { ValueKind: JsonValueKind.String } value when int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) => number,
        _ => null,
    };

    /// <summary>A date field, read like every other Azure DevOps date (no offset means UTC); null when absent or unreadable.</summary>
    public DateTimeOffset? GetDate(string field)
    {
        if (Field(field) is not { ValueKind: JsonValueKind.String } value)
        {
            return null;
        }

        try
        {
            return value.Deserialize(AdoJsonContext.Default.NullableDateTimeOffset);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>An identity field (assigned to, created by): an object with <c>displayName</c> and <c>id</c>.</summary>
    public IdentityRef? GetIdentity(string field)
    {
        switch (Field(field))
        {
            case { ValueKind: JsonValueKind.Object } value:
                try
                {
                    return value.Deserialize(AdoJsonContext.Default.IdentityRef);
                }
                catch (JsonException)
                {
                    return null;
                }

            // Older API versions send "Name <unique name>" as text.
            case { ValueKind: JsonValueKind.String } text when !string.IsNullOrWhiteSpace(text.GetString()):
                return new IdentityRef(null, text.GetString(), null, null, null);
            default:
                return null;
        }
    }

    private JsonElement? Field(string field) => Fields is not null && Fields.TryGetValue(field, out var value) ? value : null;
}

/// <summary>
/// One link of a work item (Work Items - Get Work Items Batch with <c>$expand=relations</c>, <c>WorkItemRelation</c>):
/// <see cref="Rel"/> its type, <see cref="Url"/> what it points to, <see cref="Attributes"/> its attributes.
/// </summary>
/// <param name="Rel">The relation type: <c>ArtifactLink</c> for a pull request or commit, <c>System.LinkTypes.Hierarchy-Forward</c> for a child.</param>
/// <param name="Url">The target: a work item's REST address, or an artifact URI (<c>vstfs:///Git/PullRequestId/…</c>).</param>
/// <param name="Attributes">The link's attributes (documented as an object); <c>name</c> names an artifact link's type.</param>
public sealed record WorkItemRelation(string? Rel, string? Url, IReadOnlyDictionary<string, JsonElement>? Attributes)
{
    /// <summary>The relation type of a link to something outside work item tracking (a pull request, a commit).</summary>
    public const string ArtifactLink = "ArtifactLink";

    /// <summary>The <c>name</c> attribute of an artifact link to a pull request (Learn's link type reference).</summary>
    public const string PullRequestName = "Pull Request";

    /// <summary>The <c>name</c> attribute of an artifact link to a commit (Learn names it "Commit" or "Fixed in Commit").</summary>
    public const string FixedInCommitName = "Fixed in Commit";

    /// <summary>The link's <c>name</c> attribute (<c>Pull Request</c>, <c>Fixed in Commit</c>); null without one.</summary>
    [JsonIgnore]
    public string? Name => Attributes is not null && Attributes.TryGetValue("name", out var name) && name.ValueKind == JsonValueKind.String
        ? name.GetString()
        : null;

    /// <summary>
    /// The work item id a relation's address points to (<c>https://…/_apis/wit/workItems/4111</c>): the last segment
    /// after <c>workItems</c> (any case), a positive number; null for anything else.
    /// </summary>
    public static int? WorkItemIdOf(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var segments = uri.AbsolutePath.TrimEnd('/').Split('/');
        return segments.Length >= 2
            && string.Equals(segments[^2], "workItems", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(segments[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && id > 0
            ? id
            : null;
    }

    /// <summary>Whether this is an artifact link.</summary>
    [JsonIgnore]
    public bool IsArtifactLink => string.Equals(Rel, ArtifactLink, StringComparison.OrdinalIgnoreCase);
}
