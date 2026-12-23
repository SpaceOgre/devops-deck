using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// One commit with its parents and changes (Commits - Get, <c>…/repositories/{repositoryId}/commits/{commitId}</c> with
/// <c>changeCount</c>). Which parent the changes are against is not documented: the app takes them as against the first
/// parent, as git does (see the quirks guide).
/// </summary>
/// <param name="CommitId">The SHA-1, 40 hex digits.</param>
/// <param name="Author">Who wrote it, and when.</param>
/// <param name="Committer">Who committed it, and when.</param>
/// <param name="Comment">The message (may be cut: <paramref name="CommentTruncated"/>).</param>
/// <param name="CommentTruncated">Whether the message was cut.</param>
/// <param name="Parents">"An enumeration of the parent commit IDs for this commit": two or more on a merge commit, none on a root commit.</param>
/// <param name="Changes">"An enumeration of the changes included with the commit", at most <c>changeCount</c>.</param>
/// <param name="CommitTooManyChanges">"Indicates that commit contains too many changes to be displayed".</param>
public sealed record GitCommit(
    string? CommitId,
    GitUserDate? Author,
    GitUserDate? Committer,
    string? Comment,
    bool CommentTruncated,
    IReadOnlyList<string>? Parents,
    IReadOnlyList<GitChange>? Changes,
    bool CommitTooManyChanges = false);

/// <summary>One changed item of a commit (<c>GitChange</c>).</summary>
/// <param name="ChangeType">What happened to it (<c>"add"</c>, <c>"edit, rename"</c>, …).</param>
/// <param name="Item">The item as the commit has it: its path, whether it is a folder; its blob only when sent (the documented samples carry none).</param>
/// <param name="OriginalPath">"Original path of item if different from current path" (a rename).</param>
public sealed record GitChange(
    [property: JsonConverter(typeof(ChangeTypeConverter))] VersionControlChangeType ChangeType,
    GitChangeItem? Item,
    string? OriginalPath);
