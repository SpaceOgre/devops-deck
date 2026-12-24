using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shared.Access;

/// <summary>An area Azure DevOps refused to show.</summary>
/// <param name="Area">Its <see cref="AccessArea.Key"/>.</param>
/// <param name="At">When it was refused last.</param>
public sealed record RefusedArea(string Area, DateTimeOffset At);

/// <summary>
/// What one person may not see in one project, in <c>settings.json</c>, so the next start leaves it out at once. A state
/// beside the user's own choices (<see cref="PageLayoutSettings"/>), which it never changes. Read it with <see cref="Of"/>:
/// it says nothing of another connection.
/// </summary>
/// <param name="OrganizationUrl">The organisation it was seen in.</param>
/// <param name="ProjectId">The project it was seen in.</param>
/// <param name="UserId">Who was refused; null when that was not known yet.</param>
/// <param name="Refused">What was refused.</param>
/// <param name="ShownAnyway">The pages and home blocks the user shows all the same (<see cref="PageKey"/>, <see cref="BlockKey"/>).</param>
/// <param name="LineClosedFor">The areas home's line named when the user closed it; null: not closed since they changed.</param>
public sealed record AccessSettings(
    string OrganizationUrl,
    Guid ProjectId,
    Guid? UserId,
    IReadOnlyList<RefusedArea>? Refused = null,
    IReadOnlyList<string>? ShownAnyway = null,
    IReadOnlyList<string>? LineClosedFor = null)
{
    private static readonly AccessSettings _none = new(string.Empty, Guid.Empty, null);

    /// <summary>What is known for the connection <paramref name="settings"/> hold: nothing without one, or when it is of another.</summary>
    public static AccessSettings Of(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Connection is not { } connection)
        {
            return _none;
        }

        return settings.Access is { } access
            && access.ProjectId == connection.ProjectId
            && string.Equals(access.OrganizationUrl, connection.OrganizationUrl, StringComparison.OrdinalIgnoreCase)
            && (access.UserId is null || connection.UserId is null || access.UserId == connection.UserId)
                ? access
                : _none with { OrganizationUrl = connection.OrganizationUrl, ProjectId = connection.ProjectId, UserId = connection.UserId };
    }

    /// <summary>
    /// <see cref="Of(AppSettings)"/> for <paramref name="project"/>: nothing when that is another project than the one it is
    /// known of. What one project refuses says nothing of the next.
    /// </summary>
    public static AccessSettings Of(AppSettings settings, ProjectKey project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Of(settings) is { } known && known.ProjectId == project.ProjectId ? known : _none;
    }

    public static string PageKey(string page) => "page/" + page;

    public static string BlockKey(string block) => "block/" + block;

    /// <summary>The refused areas, in the order they are named.</summary>
    [JsonIgnore]
    public IReadOnlyList<AccessArea> Areas => [.. AccessArea.All.Where(IsRefused)];

    public bool IsRefused(AccessArea area) => RefusedAt(area) is not null;

    /// <summary>When <paramref name="area"/> was refused last, or null when it is not refused.</summary>
    public DateTimeOffset? RefusedAt(AccessArea? area) => Refused?.FirstOrDefault(r => r.Area == area?.Key)?.At;

    public bool IsShownAnyway(string place) => ShownAnyway?.Contains(place) == true;

    /// <summary>Whether <paramref name="place"/>, which shows <paramref name="area"/>, is left out.</summary>
    public bool LeavesOut(string place, AccessArea? area) => area is not null && IsRefused(area) && !IsShownAnyway(place);

    /// <summary>With <paramref name="areas"/> refused now. A refusal that is new opens home's line again.</summary>
    public AccessSettings WithRefused(IReadOnlyCollection<AccessArea> areas, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(areas);
        var line = areas.All(IsRefused) ? LineClosedFor : null;
        return this with
        {
            Refused = [.. (Refused ?? []).Where(r => areas.All(a => a.Key != r.Area)), .. areas.Select(a => new RefusedArea(a.Key, at))],
            LineClosedFor = line,
        };
    }

    /// <summary>With <paramref name="areas"/> open again; what the user shows anyway stays theirs.</summary>
    public AccessSettings WithOpen(IReadOnlyCollection<AccessArea> areas)
    {
        ArgumentNullException.ThrowIfNull(areas);
        return areas.Any(IsRefused)
            ? this with { Refused = [.. (Refused ?? []).Where(r => areas.All(a => a.Key != r.Area))], LineClosedFor = null }
            : this;
    }

    public AccessSettings WithShownAnyway(string place, bool shown)
    {
        var others = (ShownAnyway ?? []).Where(p => p != place);
        return this with { ShownAnyway = shown ? [.. others, place] : [.. others] };
    }

    /// <summary>Whether home's line was closed while it named exactly <paramref name="areas"/>.</summary>
    public bool IsLineClosedFor(IEnumerable<AccessArea> areas) =>
        LineClosedFor is { } closed && closed.ToHashSet(StringComparer.Ordinal).SetEquals(areas.Select(a => a.Key));

    public AccessSettings WithLineClosedFor(IEnumerable<AccessArea> areas) => this with { LineClosedFor = [.. areas.Select(a => a.Key)] };
}
