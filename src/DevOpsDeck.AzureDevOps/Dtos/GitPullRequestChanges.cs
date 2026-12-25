using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>An iteration of a pull request (<c>pullRequests/{id}/iterations</c>): one push to its source branch.</summary>
/// <param name="Id">Its id: 1 for the first push, counting up.</param>
/// <param name="Description">Its description, if any.</param>
/// <param name="SourceRefCommit">"The source Git commit of this iteration": the pull request's files as pushed.</param>
/// <param name="TargetRefCommit">"The target Git commit of this iteration".</param>
/// <param name="CommonRefCommit">
/// "The first common Git commit of the source and target refs" (the merge base): what the changes are compared with.
/// </param>
/// <param name="CreatedDate">"The creation date of the pull request iteration": when this push arrived.</param>
public sealed record GitPullRequestIteration(
    int Id,
    string? Description,
    GitCommitRef? SourceRefCommit = null,
    GitCommitRef? TargetRefCommit = null,
    GitCommitRef? CommonRefCommit = null,
    DateTimeOffset? CreatedDate = null)
{
    /// <summary>"Author of the pull request iteration": who pushed it. Null when the answer leaves it out.</summary>
    public IdentityRef? Author { get; init; }
}

/// <summary>The changes of an iteration (<c>…/iterations/{id}/changes</c>), one page.</summary>
/// <param name="ChangeEntries">The changes of this page.</param>
/// <param name="NextSkip">The <c>$skip</c> of the next page; 0 when there is none.</param>
/// <param name="NextTop">The <c>$top</c> of the next page; 0 when there is none.</param>
public sealed record GitPullRequestIterationChanges(
    IReadOnlyList<GitPullRequestChange>? ChangeEntries,
    int NextSkip,
    int NextTop);

/// <summary>One changed item of a pull request.</summary>
/// <param name="ChangeId">Its id within the changes.</param>
/// <param name="ChangeTrackingId">"ID used to track files through multiple changes": what a comment thread on the file names.</param>
/// <param name="ChangeType">What happened to it (flags: <c>"edit, rename"</c>).</param>
/// <param name="Item">The item as it is now.</param>
/// <param name="OriginalPath">The path before a rename, else null.</param>
public sealed record GitPullRequestChange(
    int ChangeId,
    int ChangeTrackingId,
    [property: JsonConverter(typeof(ChangeTypeConverter))] VersionControlChangeType ChangeType,
    GitChangeItem? Item,
    string? OriginalPath);

/// <summary>A changed item: its path (<c>/src/Retry.cs</c>) and whether it is a folder.</summary>
/// <param name="Path">The path from the repository's root, starting with <c>/</c>.</param>
/// <param name="IsFolder">A folder (its files are listed on their own).</param>
/// <param name="ObjectId">The blob's SHA-1 (the file as it is now).</param>
/// <param name="OriginalObjectId">
/// The blob's SHA-1 before the change, when Azure DevOps sends it ("Git object id": documented without a meaning, and
/// in a sample only with <c>$compareTo</c>; null otherwise).
/// </param>
public sealed record GitChangeItem(string? Path, bool IsFolder, string? ObjectId, string? OriginalObjectId = null);

/// <summary>What happened to an item, as flags (Azure DevOps's <c>VersionControlChangeType</c>).</summary>
[Flags]
public enum VersionControlChangeType
{
    None = 0,
    Add = 1,
    Edit = 2,
    Encoding = 4,
    Rename = 8,
    Delete = 16,
    Undelete = 32,
    Branch = 64,
    Merge = 128,
    Lock = 256,
    Rollback = 512,
    SourceRename = 1024,
    TargetRename = 2048,
    Property = 4096,
}
