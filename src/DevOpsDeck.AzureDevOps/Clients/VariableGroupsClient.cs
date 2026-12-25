using System.Globalization;
using System.Text.Json.Nodes;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// The variable groups of a project's Library, on the organisation's own host. Reading needs the scope Variable Groups (Read),
/// <c>vso.variablegroups_read</c>; saving one needs Variable Groups (Read, create &amp; manage), <c>vso.variablegroups_manage</c>.
/// </summary>
public sealed class VariableGroupsClient(AdoHttp http)
{
    /// <summary>How many groups one page asks for.</summary>
    public const int PageSize = 100;

    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>
    /// The project's variable groups with their variables, at most <paramref name="max"/>, newest first (Variablegroups -
    /// Get Variable Groups 7.1, <c>GET {project}/_apis/distributedtask/variablegroups</c>), one request per
    /// <see cref="PageSize"/> of them.
    /// </summary>
    public Task<IReadOnlyList<VariableGroup>> ListAsync(string project, int max, CancellationToken cancellationToken = default) =>
        _http.GetPagedListAsync(
            GroupsPath(project),
            AdoJsonContext.Default.AdoListVariableGroup,
            new AdoQuery { { "$top", Math.Min(max, PageSize).ToString(CultureInfo.InvariantCulture) }, { "queryOrder", "idDescending" } },
            max,
            cancellationToken);

    /// <summary>
    /// The ids of the groups the signed-in person may change (<c>actionFilter=manage</c>), at most <paramref name="max"/>, newest
    /// first. The answer has the variables too: nothing but the ids is read from it.
    /// </summary>
    public async Task<IReadOnlyList<int>> ListManageableAsync(string project, int max, CancellationToken cancellationToken = default)
    {
        var groups = await _http.GetPagedListAsync(
            GroupsPath(project),
            AdoJsonContext.Default.AdoListVariableGroupId,
            new AdoQuery { { "$top", Math.Min(max, PageSize).ToString(CultureInfo.InvariantCulture) }, { "queryOrder", "idDescending" }, { "actionFilter", "manage" } },
            max,
            cancellationToken).ConfigureAwait(false);
        return [.. groups.Select(g => g.Id)];
    }

    /// <summary>
    /// One group exactly as Azure DevOps sends it (Variablegroups - Get 7.1), so that everything in it can go back with
    /// <see cref="UpdateAsync"/>, also what the app does not know. Its names are found by their exact spelling. Throws
    /// <see cref="AdoApiException"/> for an answer that is no object, null included.
    /// </summary>
    public async Task<JsonObject> GetAsync(string project, int id, CancellationToken cancellationToken = default) =>
        Exact(await _http.GetAsync($"{GroupsPath(project)}/{id.ToString(CultureInfo.InvariantCulture)}", AdoJsonContext.Default.JsonObject, cancellationToken: cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Replaces a group with <paramref name="group"/> (Variablegroups - Update 7.1): what it leaves out is gone, for every
    /// project that uses the group, and Azure DevOps tests no revision. Sent once: not again after a 503 or a 429, and not to where
    /// a redirect points, since it holds every value.
    /// </summary>
    public async Task<JsonObject> UpdateAsync(int id, JsonObject group, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(group);
        return Exact(await _http.PutOnceAsync(GroupPath(id), group, AdoJsonContext.Default.JsonObject, AdoJsonContext.Default.JsonObject, cancellationToken).ConfigureAwait(false));
    }

    // The context reads names without regard to case, and its objects go on doing so: "Region" and "region" would be one variable.
    private static JsonObject Exact(JsonObject read) => (JsonObject)JsonNode.Parse(read.ToJsonString(), new JsonNodeOptions { PropertyNameCaseInsensitive = false })!;

    /// <summary>The path a group is saved at: the organisation's, as a group can be in several projects.</summary>
    public static string GroupPath(int id) => $"_apis/distributedtask/variablegroups/{id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The path of a project's variable groups.</summary>
    public static string GroupsPath(string project) => $"{AdoPath.Segment(project)}/_apis/distributedtask/variablegroups";
}
