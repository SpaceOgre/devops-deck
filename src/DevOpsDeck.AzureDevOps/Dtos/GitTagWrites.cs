using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// One entry of Refs - Update Refs' body (<c>GitRefUpdate</c>). Built only by <see cref="GitClient.TagBody"/>, whose old id is
/// always <see cref="GitClient.NoObject"/>: a ref that is not there yet, so nothing that exists is moved or deleted.
/// </summary>
/// <param name="Name">The full name: <c>refs/tags/v2.9.0</c>.</param>
/// <param name="OldObjectId">What the ref is at now: 40 zeros for "it does not exist".</param>
/// <param name="NewObjectId">What it will point to.</param>
public sealed record GitRefUpdate(string Name, string OldObjectId, string NewObjectId);

/// <summary>
/// What happened to one entry (<c>GitRefUpdateResult</c>). The call answers 200 also when a ref was refused, so
/// <see cref="Success"/> and <see cref="UpdateStatus"/> are what say it.
/// </summary>
/// <param name="Name">The ref's full name.</param>
/// <param name="NewObjectId">What it points to now.</param>
/// <param name="Success">"True if the ref update succeeded, false otherwise".</param>
/// <param name="UpdateStatus">Why not, when it did not.</param>
/// <param name="CustomMessage">"Custom message from plugin" (documented; a policy's own words).</param>
public sealed record GitRefUpdateResult(string? Name, string? NewObjectId, bool? Success, GitRefUpdateStatus? UpdateStatus, string? CustomMessage);

/// <summary>Why a ref was not updated. Numbers as in Azure DevOps's <c>GitRefUpdateStatus</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<GitRefUpdateStatus>))]
public enum GitRefUpdateStatus
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>It was updated.</summary>
    Succeeded = 0,

    /// <summary>The person may not force push.</summary>
    ForcePushRequired = 1,

    /// <summary>The ref was not at the old id: for a new tag, a tag of that name exists.</summary>
    StaleOldObjectId = 2,

    /// <summary>The ref's name is malformed.</summary>
    InvalidRefName = 3,

    /// <summary>The request could not be processed.</summary>
    Unprocessed = 4,

    /// <summary>The commit does not exist or is not whole.</summary>
    UnresolvableToCommit = 5,

    /// <summary>The person has no write permission.</summary>
    WritePermissionRequired = 6,

    /// <summary>The person may not create notes.</summary>
    ManageNotePermissionRequired = 7,

    /// <summary>The person may not create branches.</summary>
    CreateBranchPermissionRequired = 8,

    /// <summary>The person may not create tags.</summary>
    CreateTagPermissionRequired = 9,

    /// <summary>Refused by a server plugin.</summary>
    RejectedByPlugin = 10,

    /// <summary>The ref is locked by someone else.</summary>
    Locked = 11,

    /// <summary>A ref of that name in another case exists, or one of its folders is a ref.</summary>
    RefNameConflict = 12,

    /// <summary>Refused by a policy.</summary>
    RejectedByPolicy = 13,

    /// <summary>It succeeded, though the ref did not exist (a delete).</summary>
    SucceededNonExistentRef = 14,

    /// <summary>It succeeded, though the ref was corrupt (a delete).</summary>
    SucceededCorruptRef = 15,
}

/// <summary>The body of Annotated Tags - Create: a tag object with a message, and its ref.</summary>
/// <param name="Name">The tag's name without <c>refs/tags/</c>.</param>
/// <param name="TaggedObject">The commit.</param>
/// <param name="Message">The message.</param>
public sealed record GitAnnotatedTagCreate(string Name, GitObjectId TaggedObject, string Message);

/// <summary>A git object named by its id alone.</summary>
/// <param name="ObjectId">Its SHA-1.</param>
public sealed record GitObjectId(string ObjectId);
