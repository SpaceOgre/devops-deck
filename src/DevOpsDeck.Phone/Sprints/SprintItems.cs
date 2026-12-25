using System.Text.Json.Serialization;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;

namespace DevOpsDeck.Phone.Sprints;

/// <summary>The work of some sprints, or of the backlog, as it was read.</summary>
/// <param name="List">The items, every sprint of the team, and the types' states and colours.</param>
/// <param name="StoryTypes">The types that are stories to this team (its backlog's requirement level); null when that could not be read.</param>
/// <param name="Paths">The sprints that were read; none for the backlog, null in what an earlier version stored.</param>
/// <param name="BacklogPath">The iteration an item in no sprint is in; null when that could not be read.</param>
public sealed record SprintItems(WorkItemList List, IReadOnlyList<string>? StoryTypes, string? BacklogPath, IReadOnlyList<string>? Paths)
{
    /// <summary>The backlog, when that is what was read. It is not kept on the phone.</summary>
    [JsonIgnore]
    public BacklogList? Backlog { get; init; }

    /// <summary>
    /// What is under the stories but not in <see cref="List"/>, because it is in another sprint: only for counting. Null when
    /// that is not known, and then nothing is counted.
    /// </summary>
    public WorkItemList? Elsewhere { get; init; }

    /// <summary>Everything under the stories, to count what is done as the item's own page does; null when it is not known.</summary>
    [JsonIgnore]
    public WorkItemList? Counted => Elsewhere is null ? null
        : List with { Items = [.. List.Items, .. Elsewhere.Items], States = [.. List.States, .. Elsewhere.States] };

    /// <summary>Whether the sprint at <paramref name="path"/> is among what was read.</summary>
    public bool Holds(string path) => Paths?.Contains(path, StringComparer.OrdinalIgnoreCase) == true;

    /// <summary>Whether <paramref name="type"/> is a story: what the team's own backlog says, else the usual names.</summary>
    public bool IsStory(string type) => StoryTypes?.Contains(type, StringComparer.OrdinalIgnoreCase) ?? WorkItemRules.IsStory(type);

    /// <summary>The same with only what may be stored: ids, titles, states, names and dates, and no description.</summary>
    internal SprintItems ToStore() => this with
    {
        List = List with { Items = [.. List.Items.Select(Bare)], Parents = [.. List.Parents.Select(Bare)] },
        Elsewhere = Elsewhere is null ? null : Elsewhere with { Items = [.. Elsewhere.Items.Select(Bare)] },
    };

    private static WorkItemSnapshot Bare(WorkItemSnapshot item) => item with
    {
        Description = string.Empty,
        AssignedToDescriptor = null,
        AssignedToUniqueName = null,
        ChangedById = null,
        Deployed = null,
    };
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true, Converters =
    [
        typeof(Storage.StoredName<WorkItemStateCategory>),
    ])]
[JsonSerializable(typeof(SprintItems))]
internal sealed partial class SprintsJsonContext : JsonSerializerContext;
