using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>Organisation-level calls: who am I, projects and teams.</summary>
public sealed class CoreClient(AdoHttp http)
{
    /// <summary>
    /// <c>connectionData</c> exists only as a preview resource: a plain <c>7.1</c> is rejected with
    /// "the -preview flag must be supplied".
    /// </summary>
    internal const string ConnectionDataApiVersion = "7.1-preview.1";

    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>
    /// Returns who the credential belongs to (<c>_apis/connectionData</c>). The cheapest call that proves a
    /// token works: the Connect screen uses it for "signed in as".
    /// </summary>
    public Task<ConnectionData> GetConnectionDataAsync(CancellationToken cancellationToken = default) =>
        _http.GetAsync(
            "_apis/connectionData",
            AdoJsonContext.Default.ConnectionData,
            apiVersion: ConnectionDataApiVersion,
            cancellationToken: cancellationToken);

    /// <summary>Lists the projects the user can see (<c>_apis/projects</c>), following continuation tokens.</summary>
    public IAsyncEnumerable<TeamProjectReference> ListProjectsAsync(CancellationToken cancellationToken = default) =>
        _http.GetPagedAsync(
            "_apis/projects",
            AdoJsonContext.Default.AdoListTeamProjectReference,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Lists the teams of <paramref name="project"/> (name or id) (<c>_apis/projects/{project}/teams</c>),
    /// paging with <c>$top</c>/<c>$skip</c>. With <paramref name="mine"/>, only the teams the user is in.
    /// </summary>
    public IAsyncEnumerable<WebApiTeam> ListTeamsAsync(string project, bool mine = false, CancellationToken cancellationToken = default) =>
        _http.GetPagedBySkipAsync(
            $"_apis/projects/{AdoPath.Segment(project)}/teams",
            AdoJsonContext.Default.AdoListWebApiTeam,
            query: new AdoQuery { { "$mine", mine ? "true" : null } },
            cancellationToken: cancellationToken);

    /// <summary>
    /// One page of a team's members (<c>_apis/projects/{project}/teams/{team}/members?$top=…</c>, Teams - Get Team
    /// Members With Extended Properties; scope <c>vso.profile</c> or <c>vso.project</c>).
    /// </summary>
    public Task<IReadOnlyList<TeamMember>> ListTeamMembersAsync(string project, string team, int top, CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            $"_apis/projects/{AdoPath.Segment(project)}/teams/{AdoPath.Segment(team)}/members",
            AdoJsonContext.Default.AdoListTeamMember,
            query: new AdoQuery { { "$top", top.ToString(System.Globalization.CultureInfo.InvariantCulture) } },
            cancellationToken: cancellationToken);
}
