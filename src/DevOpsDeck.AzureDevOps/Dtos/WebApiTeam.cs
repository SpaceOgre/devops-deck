namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>A team, as <c>_apis/projects/{project}/teams</c> lists it.</summary>
/// <param name="Id">The team id.</param>
/// <param name="Name">The team name.</param>
/// <param name="Description">The description, if any.</param>
/// <param name="Url">The REST URL of the team.</param>
/// <param name="IdentityUrl">The REST URL of the team's identity.</param>
/// <param name="ProjectName">The project the team belongs to.</param>
/// <param name="ProjectId">The id of that project.</param>
public sealed record WebApiTeam(
    Guid Id,
    string Name,
    string? Description,
    string? Url,
    string? IdentityUrl,
    string? ProjectName,
    Guid ProjectId);
