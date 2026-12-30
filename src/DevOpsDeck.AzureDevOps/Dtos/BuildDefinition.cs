using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// A pipeline as Definitions - Get answers it (<c>BuildDefinition</c>), only what Run new reads: whether it can be queued,
/// its repository's default branch, and its variables (those settable at queue time are offered; secret ones never).
/// </summary>
/// <param name="Id">The pipeline (definition) id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Path">Its folder: <c>\</c>, <c>\Deploy</c>.</param>
/// <param name="QueueStatus">Whether builds can be queued: enabled, paused (queued, not started) or disabled.</param>
/// <param name="Repository">Its repository, with the default branch.</param>
/// <param name="Variables">Its variables by name, as defined in the pipeline's Variables UI.</param>
public sealed record BuildDefinition(
    int Id,
    string? Name,
    string? Path,
    DefinitionQueueStatus QueueStatus,
    BuildDefinitionRepository? Repository,
    IReadOnlyDictionary<string, BuildDefinitionVariable>? Variables);

/// <summary>
/// A pipeline as Definitions - List answers it with <c>includeLatestBuilds=true</c> (<c>BuildDefinitionReference</c>):
/// its folder, whether it can be queued, and its latest run and latest completed run (the Pipelines page's Pipelines view).
/// </summary>
/// <param name="Id">The pipeline (definition) id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Path">Its folder: <c>\</c>, <c>\Deploy</c>.</param>
/// <param name="QueueStatus">Whether runs can be queued: enabled, paused or disabled.</param>
/// <param name="LatestBuild">Its latest run (queued, running or completed), or null when it has none.</param>
/// <param name="LatestCompletedBuild">Its latest completed run, or null.</param>
public sealed record BuildDefinitionSummary(
    int Id,
    string? Name,
    string? Path,
    DefinitionQueueStatus QueueStatus,
    Build? LatestBuild,
    Build? LatestCompletedBuild);

/// <summary>A pipeline's repository: what it builds (the YAML's own, <c>self</c>).</summary>
/// <param name="Name">The repository's name.</param>
/// <param name="DefaultBranch">The default branch, a full ref: <c>refs/heads/main</c>.</param>
/// <param name="Id">The repository's id (a GUID in Azure Repos).</param>
/// <param name="Type">What holds it: <see cref="AzureReposType"/>, <c>GitHub</c>, …</param>
public sealed record BuildDefinitionRepository(string? Name, string? DefaultBranch, string? Id = null, string? Type = null, string? Url = null)
{
    /// <summary>The <see cref="Type"/> of a Git repository in Azure Repos, the only one whose branches the app can read.</summary>
    public const string AzureReposType = "TfsGit";
}

/// <summary>A variable of a pipeline (<c>BuildDefinitionVariable</c>).</summary>
/// <param name="Value">Its value (absent for a secret one).</param>
/// <param name="AllowOverride">"Indicates whether the value can be set at queue time"; null when the answer leaves it out.</param>
/// <param name="IsSecret">Whether it is a secret; null when the answer leaves it out (then it is not taken as not secret).</param>
public sealed record BuildDefinitionVariable(string? Value, bool? AllowOverride, bool? IsSecret);

/// <summary>Whether builds can be queued against a pipeline (<c>DefinitionQueueStatus</c>).</summary>
[JsonConverter(typeof(TolerantEnumConverter<DefinitionQueueStatus>))]
public enum DefinitionQueueStatus
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>Builds can be queued and are started.</summary>
    Enabled = 0,

    /// <summary>Builds can be queued but are not started by the system.</summary>
    Paused = 1,

    /// <summary>Builds cannot be queued.</summary>
    Disabled = 2,
}
