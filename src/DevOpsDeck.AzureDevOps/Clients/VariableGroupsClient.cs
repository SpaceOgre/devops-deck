using System.Globalization;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// The variable groups of a project's Library (scope Variable Groups (Read), <c>vso.variablegroups_read</c>), on the
/// organisation's own host. It only reads.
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

    /// <summary>The path of a project's variable groups.</summary>
    public static string GroupsPath(string project) => $"{AdoPath.Segment(project)}/_apis/distributedtask/variablegroups";
}
