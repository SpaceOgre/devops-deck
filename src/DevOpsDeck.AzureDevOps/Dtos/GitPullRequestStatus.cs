using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>A status posted on a pull request by a service (<c>pullRequests/{id}/statuses</c>).</summary>
/// <param name="Id">The status id; a later post of the same context has a higher id.</param>
/// <param name="State">Pending, succeeded, failed, …</param>
/// <param name="Description">The text shown with it.</param>
/// <param name="Context">The genre and name that identify it, such as <c>release-train/position</c>.</param>
/// <param name="CreationDate">When it was posted.</param>
/// <param name="TargetUrl">Where it links to.</param>
public sealed record GitPullRequestStatus(
    int Id,
    GitStatusState State,
    string? Description,
    GitStatusContext? Context,
    DateTimeOffset? CreationDate,
    string? TargetUrl)
{
    /// <summary>
    /// The iteration the status was posted on (<c>iterationId</c>, documented as "ID of the iteration to associate status
    /// with"); null for a status on the pull request as a whole.
    /// </summary>
    public int? IterationId { get; init; }
}

/// <summary>A status's genre and name.</summary>
/// <param name="Genre">The genre, such as <c>release-train</c>; may be empty.</param>
/// <param name="Name">The name, such as <c>position</c>.</param>
public sealed record GitStatusContext(string? Genre, string? Name);

/// <summary>A status's state. Numbers as in Azure DevOps's <c>GitStatusState</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<GitStatusState>))]
public enum GitStatusState
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>Not set.</summary>
    NotSet = 0,

    /// <summary>Running or waiting.</summary>
    Pending = 1,

    /// <summary>Succeeded.</summary>
    Succeeded = 2,

    /// <summary>Failed.</summary>
    Failed = 3,

    /// <summary>Failed with an error.</summary>
    Error = 4,

    /// <summary>Does not apply.</summary>
    NotApplicable = 5,

    /// <summary>Partly succeeded.</summary>
    PartiallySucceeded = 6,
}
