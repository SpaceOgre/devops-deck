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

    /// <summary>What is known for the first project of the connection <paramref name="settings"/> hold: nothing without one.</summary>
    public static AccessSettings Of(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Connection is { } connection ? Of(settings, connection, connection.ProjectId) : _none;
    }

    /// <summary>What is known for <paramref name="project"/>, the first or one beside it: what one project refuses says nothing of the next.</summary>
    public static AccessSettings Of(AppSettings settings, ProjectKey project)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(project);
        return settings.Connection is { } connection ? Of(settings, connection, project.ProjectId) : _none;
    }

    private static AccessSettings Of(AppSettings settings, SavedConnection connection, Guid project) =>
        All(settings).FirstOrDefault(access =>
            access.ProjectId == project
            && string.Equals(access.OrganizationUrl, connection.OrganizationUrl, StringComparison.OrdinalIgnoreCase)
            && (access.UserId is null || connection.UserId is null || access.UserId == connection.UserId))
        ?? _none with { OrganizationUrl = connection.OrganizationUrl, ProjectId = project, UserId = connection.UserId };

    private static IEnumerable<AccessSettings> All(AppSettings settings) =>
        [.. new[] { settings.Access }.Concat(settings.MoreAccess ?? []).OfType<AccessSettings>()];

    /// <summary><paramref name="settings"/> with <paramref name="access"/> in place of what was known for its project; what is known of a project not worked with goes.</summary>
    public static AppSettings Keep(AppSettings settings, AccessSettings access)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(access);
        if (settings.Connection is not { } connection)
        {
            return settings;
        }

        var listed = (connection.MoreProjects ?? []).OfType<SavedProject>().Select(p => p.ProjectId).Append(connection.ProjectId).ToHashSet();
        List<AccessSettings> kept = [.. All(settings).Where(a => a.ProjectId != access.ProjectId).Append(access).Where(a => listed.Contains(a.ProjectId)).DistinctBy(a => a.ProjectId)];
        List<AccessSettings> others = [.. kept.Where(a => a.ProjectId != connection.ProjectId)];
        return settings with { Access = kept.Find(a => a.ProjectId == connection.ProjectId), MoreAccess = others.Count == 0 ? null : others };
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
