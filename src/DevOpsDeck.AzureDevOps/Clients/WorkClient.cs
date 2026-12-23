using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>Boards and sprint settings (the <c>work</c> area).</summary>
public sealed class WorkClient(AdoHttp http)
{
    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>
    /// Lists the iterations <paramref name="team"/> has selected in <paramref name="project"/>
    /// (<c>{project}/{team}/_apis/work/teamsettings/iterations</c>). All of them, not only
    /// <c>$timeframe=current</c>: Azure DevOps marks only one iteration current even when two overlap, so
    /// the app works phases out from the dates itself.
    /// </summary>
    public Task<IReadOnlyList<TeamSettingsIteration>> ListTeamIterationsAsync(
        string project,
        string team,
        CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            $"{AdoPath.Segment(project)}/{AdoPath.Segment(team)}/_apis/work/teamsettings/iterations",
            AdoJsonContext.Default.AdoListTeamSettingsIteration,
            cancellationToken: cancellationToken);

    /// <summary>
    /// The area paths whose work items belong to <paramref name="team"/>
    /// (<c>{project}/{team}/_apis/work/teamsettings/teamfieldvalues</c>, Team Field Values - Get).
    /// </summary>
    public Task<TeamFieldValues> GetTeamFieldValuesAsync(
        string project,
        string team,
        CancellationToken cancellationToken = default) =>
        _http.GetAsync(
            $"{AdoPath.Segment(project)}/{AdoPath.Segment(team)}/_apis/work/teamsettings/teamfieldvalues",
            AdoJsonContext.Default.TeamFieldValues,
            cancellationToken: cancellationToken);

    /// <summary>
    /// The team's settings (<c>{project}/{team}/_apis/work/teamsettings</c>, Teamsettings - Get 7.1): its backlog
    /// iteration and where bugs sit.
    /// </summary>
    public Task<TeamSetting> GetTeamSettingsAsync(
        string project,
        string team,
        CancellationToken cancellationToken = default) =>
        _http.GetAsync(
            TeamSettingsPath(project, team),
            AdoJsonContext.Default.TeamSetting,
            cancellationToken: cancellationToken);

    /// <summary>
    /// The team's backlog configuration (<c>{project}/{team}/_apis/work/backlogconfiguration</c>, Backlog Configuration -
    /// Get): its levels and their types, the order field and each type's states by category.
    /// </summary>
    public Task<BacklogConfiguration> GetBacklogConfigurationAsync(
        string project,
        string team,
        CancellationToken cancellationToken = default) =>
        _http.GetAsync(
            BacklogConfigurationPath(project, team),
            AdoJsonContext.Default.BacklogConfiguration,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Moves items within the backlog order (<c>PATCH {project}/{team}/_apis/work/workitemsorder</c>, Reorder Backlog Work
    /// Items 7.1).
    /// </summary>
    public Task ReorderAsync(string project, string team, ReorderOperation operation, CancellationToken cancellationToken = default) =>
        _http.PatchAsync(ReorderPath(project, team), operation, AdoJsonContext.Default.ReorderOperation, cancellationToken: cancellationToken);

    /// <summary>The path of Reorder Backlog Work Items.</summary>
    public static string ReorderPath(string project, string team) =>
        $"{AdoPath.Segment(project)}/{AdoPath.Segment(team)}/_apis/work/workitemsorder";

    /// <summary>
    /// Moves items within a sprint's order (<c>PATCH {project}/{team}/_apis/work/iterations/{iterationId}/workitemsorder</c>,
    /// Reorder Iteration Work Items 7.1).
    /// </summary>
    public Task ReorderIterationAsync(string project, string team, Guid iterationId, ReorderOperation operation, CancellationToken cancellationToken = default) =>
        _http.PatchAsync(IterationReorderPath(project, team, iterationId), operation, AdoJsonContext.Default.ReorderOperation, cancellationToken: cancellationToken);

    /// <summary>The path of Reorder Iteration Work Items.</summary>
    public static string IterationReorderPath(string project, string team, Guid iterationId) =>
        $"{AdoPath.Segment(project)}/{AdoPath.Segment(team)}/_apis/work/iterations/{iterationId:D}/workitemsorder";

    /// <summary>The path of Teamsettings - Get.</summary>
    public static string TeamSettingsPath(string project, string team) =>
        $"{AdoPath.Segment(project)}/{AdoPath.Segment(team)}/_apis/work/teamsettings";

    /// <summary>The path of Backlog Configuration - Get.</summary>
    public static string BacklogConfigurationPath(string project, string team) =>
        $"{AdoPath.Segment(project)}/{AdoPath.Segment(team)}/_apis/work/backlogconfiguration";
}
