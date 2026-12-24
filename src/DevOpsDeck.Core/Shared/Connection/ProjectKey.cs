namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// One project of one organisation, and the place that builds the text of a key the desktop app stores for it: a list in the
/// snapshot store, an entry in the settings. (The phone app, with a store of its own, writes its own.) Two projects of an organisation share the store and the settings, so a key without its
/// project shows one project's data as the other's. The texts are on people's computers: a changed one loses what was stored.
/// </summary>
/// <param name="Organisation">The organisation's base address (<see cref="OrganisationSession.CacheKey"/>).</param>
/// <param name="ProjectId">The project's id.</param>
public sealed record ProjectKey(string Organisation, Guid ProjectId)
{
    /// <summary>
    /// The project's key in the settings: <c>{organisation's base address}|{project id, 32 digits}</c>.
    /// </summary>
    public override string ToString() => $"{Organisation}|{ProjectId:N}";

    /// <summary>A team's key in the settings: its project's and its id.</summary>
    public string Team(Guid teamId) => $"{this}|{teamId:N}";

    /// <summary>
    /// The key of one of the project's lists in the snapshot store, whose rows carry the organisation beside it:
    /// <c>{list}/{project id}</c>, with <paramref name="part"/> after it for a list that has several.
    /// </summary>
    public string Source(string list, string? part = null) => part is null ? $"{list}/{ProjectId:N}" : $"{list}/{ProjectId:N}/{part}";

    /// <summary>The key of one of a team's lists in the snapshot store: <c>{list}/{project id}/{team id}</c>, with <paramref name="part"/> after it.</summary>
    public string TeamSource(string list, Guid teamId, string? part = null) => Source(list, part is null ? $"{teamId:N}" : $"{teamId:N}/{part}");

    /// <summary>
    /// Whether <paramref name="source"/>, a key in the snapshot store beside this organisation, is of this project: made by
    /// <see cref="Source"/> or <see cref="TeamSource"/>. The first id in it is the project's; a team, or a part that looks
    /// like an id, comes after it. A key without one is the organisation's, and no project's.
    /// </summary>
    public bool Owns(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        foreach (var part in source.Split('/'))
        {
            if (Guid.TryParseExact(part, "N", out var id))
            {
                return id == ProjectId;
            }
        }

        return false;
    }
}
