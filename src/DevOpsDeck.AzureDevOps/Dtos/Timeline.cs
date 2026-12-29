using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>A run's timeline (<c>build/builds/{id}/timeline</c>): its stages, phases, jobs and tasks.</summary>
/// <param name="Records">Every record, in no particular order; <see cref="TimelineRecord.ParentId"/> links them.</param>
public sealed record Timeline(IReadOnlyList<TimelineRecord>? Records);

/// <summary>One record of a timeline.</summary>
/// <param name="Id">The record id.</param>
/// <param name="ParentId">Its parent: a job's phase, a phase's stage; null for a stage.</param>
/// <param name="Type">The kind: <c>Stage</c>, <c>Phase</c>, <c>Job</c>, <c>Task</c>, <c>Checkpoint</c>, … (as sent).</param>
/// <param name="Name">The name shown.</param>
/// <param name="Identifier">
/// A name consistent across attempts; for a stage its reference name, which the stage update takes (inferred, not
/// documented).
/// </param>
/// <param name="Order">The order among its siblings.</param>
/// <param name="State">Pending, in progress or completed.</param>
/// <param name="Result">The result once completed; <see cref="TaskResult.Unknown"/> before (Azure DevOps sends null).</param>
/// <param name="StartTime">When it started.</param>
/// <param name="FinishTime">When it finished.</param>
/// <param name="Attempt">The attempt number.</param>
/// <param name="Issues">Errors and warnings it logged.</param>
/// <param name="Log">
/// Its log (a job's or a task's), once it has one: <c>id</c> is what Builds - Get Build Log takes. Its <c>url</c> is never
/// followed; the address is built from the ids.
/// </param>
/// <param name="PreviousAttempts">Where its earlier attempts are, once it was run again; null or empty before.</param>
public sealed record TimelineRecord(
    Guid Id,
    Guid? ParentId,
    string? Type,
    string? Name,
    string? Identifier,
    int? Order,
    TimelineRecordState State,
    TaskResult Result,
    DateTimeOffset? StartTime,
    DateTimeOffset? FinishTime,
    int Attempt,
    IReadOnlyList<TimelineIssue>? Issues,
    BuildLogReference? Log = null,
    IReadOnlyList<TimelineAttempt>? PreviousAttempts = null);

/// <summary>An earlier attempt of a record: which record of which of the run's timelines it is.</summary>
/// <param name="Attempt">The attempt's number.</param>
/// <param name="TimelineId">The timeline that holds it (<c>BuildClient.GetEarlierTimelineAsync</c>).</param>
/// <param name="RecordId">The record's id in that timeline.</param>
public sealed record TimelineAttempt(int Attempt, Guid? TimelineId, Guid? RecordId);

/// <summary>A record's log, as the timeline names it (<c>BuildLogReference</c>).</summary>
/// <param name="Id">The log's id within the run.</param>
/// <param name="Type">The kind of log location (<c>Container</c>), as sent.</param>
/// <param name="Url">The log's address as sent; not used (the app builds it from the ids).</param>
public sealed record BuildLogReference(int Id, string? Type, string? Url);

/// <summary>One log of a run (Builds - Get Build Logs): its id and how many lines it has.</summary>
/// <param name="Id">The log's id.</param>
/// <param name="LineCount">Its number of lines.</param>
/// <param name="LastChangedOn">When it last changed.</param>
public sealed record BuildLog(int Id, long? LineCount, DateTimeOffset? LastChangedOn);

/// <summary>An error or warning a record logged.</summary>
/// <param name="Type">Error or warning.</param>
/// <param name="Message">The message.</param>
public sealed record TimelineIssue(IssueType Type, string? Message);

/// <summary>A record's state. Numbers as in Azure DevOps's <c>TimelineRecordState</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<TimelineRecordState>))]
public enum TimelineRecordState
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>Not started.</summary>
    Pending = 0,

    /// <summary>Running.</summary>
    InProgress = 1,

    /// <summary>Finished; see the result.</summary>
    Completed = 2,
}

/// <summary>A record's result. Numbers as in Azure DevOps's <c>TaskResult</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<TaskResult>))]
public enum TaskResult
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>Succeeded.</summary>
    Succeeded = 0,

    /// <summary>Succeeded with warnings or allowed failures.</summary>
    SucceededWithIssues = 1,

    /// <summary>Failed.</summary>
    Failed = 2,

    /// <summary>Cancelled.</summary>
    Canceled = 3,

    /// <summary>Skipped.</summary>
    Skipped = 4,

    /// <summary>Abandoned.</summary>
    Abandoned = 5,
}

/// <summary>An issue's kind. Numbers as in Azure DevOps's <c>IssueType</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<IssueType>))]
public enum IssueType
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>An error.</summary>
    Error = 1,

    /// <summary>A warning.</summary>
    Warning = 2,
}
