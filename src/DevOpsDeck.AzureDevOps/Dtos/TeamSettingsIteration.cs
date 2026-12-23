using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>An iteration (sprint) a team has selected, from <c>work/teamsettings/iterations</c>.</summary>
/// <param name="Id">The iteration id.</param>
/// <param name="Name">The iteration name, for example <c>Sprint 12</c>.</param>
/// <param name="Path">The iteration path, for example <c>Project\Release 1\Sprint 12</c>.</param>
/// <param name="Attributes">Dates and time frame.</param>
/// <param name="Url">The REST URL of the iteration.</param>
public sealed record TeamSettingsIteration(
    Guid Id,
    string Name,
    string? Path,
    TeamIterationAttributes? Attributes,
    string? Url);

/// <summary>The dates of an iteration; both are missing until someone sets them.</summary>
/// <param name="StartDate">The first day.</param>
/// <param name="FinishDate">The last day.</param>
/// <param name="TimeFrame">Past, current or future, relative to today on the server.</param>
public sealed record TeamIterationAttributes(
    DateTimeOffset? StartDate,
    DateTimeOffset? FinishDate,
    IterationTimeFrame TimeFrame);

/// <summary>
/// Where an iteration lies relative to today. REST sends a name (<c>"current"</c>), some payloads a
/// number; numbers as in Azure DevOps's <c>TimeFrame</c>.
/// </summary>
[JsonConverter(typeof(TolerantEnumConverter<IterationTimeFrame>))]
public enum IterationTimeFrame
{
    /// <summary>A value this client does not know, or no value.</summary>
    Unknown = -1,

    /// <summary>Ended.</summary>
    Past = 0,

    /// <summary>Contains today. Azure DevOps marks only one iteration current even when two overlap.</summary>
    Current = 1,

    /// <summary>Not started.</summary>
    Future = 2,
}
