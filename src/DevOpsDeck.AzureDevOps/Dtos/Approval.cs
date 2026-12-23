using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>A pipeline approval (<c>pipelines/approvals</c>): who must approve a stage's use of a protected resource.</summary>
/// <param name="Id">The approval id. The run's timeline holds a <c>Checkpoint.Approval</c> record with the same id (not documented).</param>
/// <param name="Status">Pending, approved, rejected, timed out, …</param>
/// <param name="CreatedOn">When it was created: when the stage started waiting.</param>
/// <param name="LastModifiedOn">When it last changed.</param>
/// <param name="ExecutionOrder">Whether the approvers answer in any order or in sequence.</param>
/// <param name="MinRequiredApprovers">How many must approve; 0 when every approver must (as the UI's "all" reads; inferred).</param>
/// <param name="Instructions">The instructions for the approvers, as written (may hold Markdown; shown as plain text).</param>
/// <param name="BlockedApprovers">Who may not approve (the run's requester when the check says so).</param>
/// <param name="Steps">One step per approver (with <c>$expand=steps</c>).</param>
/// <param name="Permissions">What the signed-in user may do with it (with <c>$expand=permissions</c>).</param>
/// <param name="Pipeline">The pipeline and run it belongs to: not in the documented shape, so optional.</param>
public sealed record Approval(
    Guid Id,
    ApprovalStatus Status,
    DateTimeOffset? CreatedOn,
    DateTimeOffset? LastModifiedOn,
    ApprovalExecutionOrder ExecutionOrder,
    int MinRequiredApprovers,
    string? Instructions,
    IReadOnlyList<IdentityRef>? BlockedApprovers,
    IReadOnlyList<ApprovalStep>? Steps,
    [property: JsonConverter(typeof(ApprovalPermissionsConverter))] ApprovalPermissions Permissions,
    ApprovalPipelineReference? Pipeline);

/// <summary>One approver's part of an approval.</summary>
/// <param name="AssignedApprover">Who should answer: a person or a group (<see cref="IdentityRef.IsContainer"/>).</param>
/// <param name="ActualApprover">Who answered (a member, for a group's step).</param>
/// <param name="Status">This step's status.</param>
/// <param name="Comment">The comment given with the answer.</param>
/// <param name="InitiatedOn">When the step became actionable.</param>
/// <param name="LastModifiedOn">When it was answered (or last changed).</param>
/// <param name="Order">Its place when approvers answer in sequence.</param>
/// <param name="Permissions">What the signed-in user may do with this step.</param>
public sealed record ApprovalStep(
    IdentityRef? AssignedApprover,
    IdentityRef? ActualApprover,
    ApprovalStatus Status,
    string? Comment,
    DateTimeOffset? InitiatedOn,
    DateTimeOffset? LastModifiedOn,
    int Order,
    [property: JsonConverter(typeof(ApprovalPermissionsConverter))] ApprovalPermissions Permissions);

/// <summary>
/// The pipeline an approval belongs to, as Azure DevOps sends it (not documented): the pipeline's id and name, and its
/// owner, the run (build id and run name).
/// </summary>
/// <param name="Id">The pipeline (definition) id; sent as text.</param>
/// <param name="Name">The pipeline's name.</param>
/// <param name="Owner">The run waiting.</param>
public sealed record ApprovalPipelineReference(
    [property: JsonConverter(typeof(LenientInt32Converter))] int? Id,
    string? Name,
    ApprovalPipelineOwner? Owner);

/// <summary>The run an approval waits in.</summary>
/// <param name="Id">The build id.</param>
/// <param name="Name">The run's number or name.</param>
public sealed record ApprovalPipelineOwner(
    [property: JsonConverter(typeof(LenientInt32Converter))] int? Id,
    string? Name);

/// <summary>
/// One answer to an approval (the body of <c>PATCH pipelines/approvals</c> is a list of these):
/// <c>{ "approvalId", "status": "approved" | "rejected", "comment" }</c>.
/// </summary>
/// <param name="ApprovalId">The approval answered.</param>
/// <param name="Status">Approved or rejected.</param>
/// <param name="Comment">The comment; left out when null.</param>
public sealed record ApprovalUpdateParameters(Guid ApprovalId, ApprovalStatus Status, string? Comment);

/// <summary>An approval's or a step's status. Numbers as in Azure DevOps's <c>ApprovalStatus</c> (a flags enum).</summary>
[JsonConverter(typeof(TolerantEnumConverter<ApprovalStatus>))]
public enum ApprovalStatus
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>Not set.</summary>
    Undefined = 0,

    /// <summary>Not actionable yet: an approver later in a sequence.</summary>
    Uninitiated = 1,

    /// <summary>Waiting for an answer.</summary>
    Pending = 2,

    /// <summary>Approved.</summary>
    Approved = 4,

    /// <summary>Rejected.</summary>
    Rejected = 8,

    /// <summary>Skipped.</summary>
    Skipped = 16,

    /// <summary>Cancelled (the run was cancelled, or another check on the stage failed).</summary>
    Canceled = 32,

    /// <summary>Nobody answered in time.</summary>
    TimedOut = 64,

    /// <summary>Failed.</summary>
    Failed = 128,

    /// <summary>Any completed status (a filter value).</summary>
    Completed = 252,

    /// <summary>Every status (a filter value).</summary>
    All = 255,
}

/// <summary>Whether approvers answer in any order or one after the other.</summary>
[JsonConverter(typeof(TolerantEnumConverter<ApprovalExecutionOrder>))]
public enum ApprovalExecutionOrder
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>In any order.</summary>
    AnyOrder = 1,

    /// <summary>In the order they were assigned.</summary>
    InSequence = 2,
}

/// <summary>
/// What the signed-in user may do with an approval or a step. Documented as an enumeration of names; sent as a number
/// or as names separated by commas (read by <see cref="ApprovalPermissionsConverter"/>). Numbers as in Azure DevOps's
/// <c>ApprovalPermissions</c> flags.
/// </summary>
[Flags]
public enum ApprovalPermissions
{
    /// <summary>Nothing, or not sent.</summary>
    None = 0,

    /// <summary>May see it.</summary>
    View = 1,

    /// <summary>May approve or reject it.</summary>
    Update = 2,

    /// <summary>May reassign it.</summary>
    Reassign = 4,

    /// <summary>Administers the resource.</summary>
    ResourceAdmin = 8,

    /// <summary>May queue the pipeline.</summary>
    QueueBuild = 16,
}
