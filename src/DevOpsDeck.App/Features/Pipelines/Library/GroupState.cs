using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>A variable of a group being edited. A secret has no value; a plain one may have none either.</summary>
public sealed record GroupVariable(string Name, string? Value, bool IsSecret)
{
    public override string ToString() => "Variable";
}

/// <summary>What reading one group for an edit gave.</summary>
public closed record GroupRead
{
    /// <summary>It can be edited here.</summary>
    public sealed record Editable(GroupState Group) : GroupRead;

    /// <summary>It is there, but only the browser may change it: <paramref name="Why"/> is a whole sentence.</summary>
    public sealed record BrowserOnly(string Why) : GroupRead;

    /// <summary>It is not there, or may not be read.</summary>
    public sealed record Gone : GroupRead;
}

/// <summary>
/// A variable group exactly as Azure DevOps sent it, with what the edit needs read out of it. A save replaces the whole group, so
/// one whose form is not wholly understood is not edited (<see cref="GroupRead.BrowserOnly"/>): what is misread would be lost.
/// </summary>
public sealed class GroupState
{
    private const string PlainType = "Vsts";
    private const string Unknown = "Azure DevOps sent it in a form the app does not know, so it can only be changed in the browser.";

    private readonly JsonObject _raw;

    private GroupState(JsonObject raw, int id, string name, string description, IReadOnlyList<GroupVariable> variables)
    {
        (_raw, Id, Name, Description, Variables) = (raw, id, name, description, variables);
        ChangedBy = raw["modifiedBy"] is JsonObject by && Text(by["displayName"]) is { } who ? who : string.Empty;
        ChangedAt = Text(raw["modifiedOn"]) is { } at && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;
    }

    /// <summary>
    /// Whether groups with secrets may be edited. Off: that a secret sent back as null keeps its value is not documented, and if it
    /// does not, a save would empty every secret of the group. It goes on only after a person has tried it on a test group
    /// (docs/agents/library.md, "Groups with secrets").
    /// </summary>
    public static bool AreSecretsKept => false;

    public int Id { get; }

    public string Name { get; }

    public string Description { get; }

    /// <summary>By name, as the pane shows them.</summary>
    public IReadOnlyList<GroupVariable> Variables { get; }

    public string ChangedBy { get; }

    public DateTimeOffset? ChangedAt { get; }

    /// <summary>A copy of everything Azure DevOps sent, to lay changes on.</summary>
    public JsonObject Copy() => (JsonObject)_raw.DeepClone();

    public GroupVariable? Find(string name) => Variables.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.Ordinal));

    /// <summary>The variable a new one called <paramref name="name"/> would collide with: names differ by more than case.</summary>
    public GroupVariable? Like(string name) => Variables.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));

    public override string ToString() => $"Variable group {Id}";

    /// <summary>Reads <paramref name="raw"/>, the answer for group <paramref name="id"/>.</summary>
    /// <param name="raw">The answer.</param>
    /// <param name="id">The group asked for.</param>
    /// <param name="areSecretsKept"><see cref="AreSecretsKept"/>; tests pass their own.</param>
    public static GroupRead Read(JsonObject? raw, int id, bool areSecretsKept)
    {
        if (raw is null)
        {
            return new GroupRead.Gone();
        }

        try
        {
            // Goes through all of it, so that nothing in it fails later, between a read and a save.
            _ = JsonNode.DeepEquals(raw, raw.DeepClone());
            return Parse(raw, id, areSecretsKept);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or JsonException or FormatException)
        {
            // The same name twice, or text that is none: found only when it is taken out of the answer.
            return new GroupRead.BrowserOnly(Unknown);
        }
    }

    /// <summary>
    /// Whether nothing was changed between two reads: the time of the last change, who made it, and everything else, also what the
    /// app does not know. Only how the people are described (a picture's address) may differ.
    /// </summary>
    public bool IsSameAs(GroupState other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return JsonNode.DeepEquals(WithoutPeople(this), WithoutPeople(other));

        static JsonObject WithoutPeople(GroupState group)
        {
            var copy = group.Copy();
            copy.Remove("createdBy");
            copy["modifiedBy"] = copy["modifiedBy"] is JsonObject by ? by["id"]?.DeepClone() : null;
            return copy;
        }
    }

    private static GroupRead Parse(JsonObject raw, int id, bool areSecretsKept)
    {
        var type = Text(raw["type"]);
        if (string.Equals(type, "AzureKeyVault", StringComparison.OrdinalIgnoreCase))
        {
            return new GroupRead.BrowserOnly("It is linked to an Azure Key Vault, so its variables are changed there, and which ones it has in the browser.");
        }

        if (!string.Equals(type, PlainType, StringComparison.OrdinalIgnoreCase)
            || !HasOnlyKnownSpelling(raw, "id", "type", "name", "description", "variables", "variableGroupProjectReferences", "modifiedBy", "modifiedOn")
            || raw["id"] is not JsonValue number || !number.TryGetValue<int>(out var sentId) || sentId != id
            || Text(raw["name"]) is not { Length: > 0 } name
            || (raw["description"] is { } described && Text(described) is null)
            || raw["variables"] is not JsonObject variables
            || raw["variableGroupProjectReferences"] is not JsonArray { Count: > 0 } projects || projects.Any(p => ProjectOf(p) is null))
        {
            return new GroupRead.BrowserOnly(Unknown);
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<GroupVariable> read = [];
        foreach (var (key, node) in variables)
        {
            if (node is not JsonObject variable || !names.Add(key) || !HasOnlyKnownSpelling(variable, "value", "isSecret")
                || (variable["value"] is { } sent && Text(sent) is null)
                || (variable["isSecret"] is { } flag && flag.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)))
            {
                return new GroupRead.BrowserOnly(Unknown);
            }

            var isSecret = variable["isSecret"]?.GetValue<bool>() == true;
            var value = Text(variable["value"]);
            if (isSecret && value is not null)
            {
                return new GroupRead.BrowserOnly(Unknown);
            }

            read.Add(new GroupVariable(key, value, isSecret));
        }

        if (!areSecretsKept && read.Any(v => v.IsSecret))
        {
            return new GroupRead.BrowserOnly("It has secrets. Azure DevOps does not say whether they keep their values when an app saves the group, so it can only be changed in the browser.");
        }

        return new GroupRead.Editable(new GroupState(
            raw, id, name, Text(raw["description"]) ?? string.Empty,
            [.. read.OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(v => v.Name, StringComparer.Ordinal)]));
    }

    /// <summary>A project reference's project, by its id, or null when it names none.</summary>
    internal static string? ProjectOf(JsonNode? reference) =>
        reference is JsonObject named && named["projectReference"] is JsonObject project && Text(project["id"]) is { Length: > 0 } id ? id : null;

    internal static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    // "IsSecret" would be read as no "isSecret" at all, and the secret as a plain variable without a value.
    private static bool HasOnlyKnownSpelling(JsonObject of, params ReadOnlySpan<string> names)
    {
        foreach (var (key, _) in of)
        {
            foreach (var name in names)
            {
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase) && !string.Equals(key, name, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        return true;
    }
}
