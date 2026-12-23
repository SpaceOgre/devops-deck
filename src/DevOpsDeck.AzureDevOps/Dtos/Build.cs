using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>A pipeline run (a build), as <c>build/builds</c> lists it.</summary>
/// <param name="Id">The build id.</param>
/// <param name="BuildNumber">The run's number or name (<c>20261214.3</c>).</param>
/// <param name="Status">Not started, in progress, cancelling, completed, …</param>
/// <param name="Result">The result once completed; none before.</param>
/// <param name="QueueTime">When it was queued.</param>
/// <param name="StartTime">When it started; null while queued.</param>
/// <param name="FinishTime">When it finished; null while it runs.</param>
/// <param name="SourceBranch">The branch it built: <c>refs/heads/main</c>, or <c>refs/pull/4821/merge</c> for a pull request.</param>
/// <param name="SourceVersion">The commit it built.</param>
/// <param name="Reason">Why it ran: manual, CI, pull request, schedule, …</param>
/// <param name="RequestedFor">On whose behalf it was queued.</param>
/// <param name="Definition">The pipeline.</param>
/// <param name="TriggerInfo">
/// Source-provider details of what triggered it. Documented only as an object; the keys read here
/// (<c>ci.message</c>, <c>pr.number</c>) are not documented, so they are optional.
/// </param>
/// <param name="Links">Links: <c>web.href</c> is the run's results page (not documented, so optional).</param>
public sealed record Build(
    int Id,
    string? BuildNumber,
    BuildStatus Status,
    BuildResult Result,
    DateTimeOffset? QueueTime,
    DateTimeOffset? StartTime,
    DateTimeOffset? FinishTime,
    string? SourceBranch,
    string? SourceVersion,
    BuildReason Reason,
    IdentityRef? RequestedFor,
    DefinitionReference? Definition,
    IReadOnlyDictionary<string, JsonElement>? TriggerInfo,
    [property: JsonPropertyName("_links")] BuildLinks? Links)
{
    /// <summary>The project the run is in (documented).</summary>
    public GitProjectRef? Project { get; init; }

    /// <summary>The repository it built (documented).</summary>
    public BuildRunRepository? Repository { get; init; }

    /// <summary>The run's tags (documented <c>string[]</c>): a deploy stage may tag its run with the environment's name.</summary>
    public IReadOnlyList<string>? Tags { get; init; }

    /// <summary>When the run last changed (documented). Assumed, not checked: a rerun stage moves it.</summary>
    public DateTimeOffset? LastChangedDate { get; init; }

    /// <summary>
    /// The values the run was queued with for the pipeline's YAML parameters (documented as an <c>object</c>, "Parameters
    /// to template expression evaluation"), raw; read one with <see cref="GetTemplateParameter"/>.
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement>? TemplateParameters { get; init; }

    /// <summary>The run's queue-time variables as a JSON text (documented as a <c>string</c>); not parsed here.</summary>
    public string? Parameters { get; init; }

    /// <summary>
    /// One template parameter as text: a string as it is, a number or boolean as its JSON text (<c>true</c>); null when the
    /// run was queued without it (the pipeline's default then applied, which the run does not carry).
    /// </summary>
    public string? GetTemplateParameter(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (TemplateParameters is null || !TemplateParameters.TryGetValue(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => value.GetRawText(),
        };
    }
}

/// <summary>The repository a run built.</summary>
/// <param name="Id">Its id: a GUID for an Azure Repos repository (<c>TfsGit</c>), another form elsewhere.</param>
/// <param name="Name">Its name, when sent.</param>
/// <param name="Type"><c>TfsGit</c>, <c>GitHub</c>, …</param>
public sealed record BuildRunRepository(string? Id, string? Name, string? Type);

/// <summary>The pipeline a run belongs to.</summary>
/// <param name="Id">The definition id.</param>
/// <param name="Name">The pipeline name.</param>
/// <param name="Path">Its folder: <c>\</c> or <c>\Services</c>.</param>
public sealed record DefinitionReference(int Id, string? Name, string? Path);

/// <summary>A run's links; only the web page is read.</summary>
/// <param name="Web">The run's results page.</param>
public sealed record BuildLinks(ReferenceLink? Web);

/// <summary>One link.</summary>
/// <param name="Href">The address.</param>
public sealed record ReferenceLink(string? Href);

/// <summary>A run's status. Numbers as in Azure DevOps's <c>BuildStatus</c> (a flags enum).</summary>
[JsonConverter(typeof(TolerantEnumConverter<BuildStatus>))]
public enum BuildStatus
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>No status.</summary>
    None = 0,

    /// <summary>Running.</summary>
    InProgress = 1,

    /// <summary>Finished; see the result.</summary>
    Completed = 2,

    /// <summary>Being cancelled.</summary>
    Cancelling = 4,

    /// <summary>On hold.</summary>
    Postponed = 8,

    /// <summary>Queued, not started.</summary>
    NotStarted = 32,
}

/// <summary>A run's result. Numbers as in Azure DevOps's <c>BuildResult</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<BuildResult>))]
public enum BuildResult
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>No result (not completed).</summary>
    None = 0,

    /// <summary>Succeeded.</summary>
    Succeeded = 2,

    /// <summary>Succeeded, with failures in steps allowed to fail.</summary>
    PartiallySucceeded = 4,

    /// <summary>Failed.</summary>
    Failed = 8,

    /// <summary>Cancelled.</summary>
    Canceled = 32,
}

/// <summary>Why a run was queued. Numbers as in Azure DevOps's <c>BuildReason</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<BuildReason>))]
public enum BuildReason
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>No reason.</summary>
    None = 0,

    /// <summary>Queued by hand.</summary>
    Manual = 1,

    /// <summary>A push (continuous integration).</summary>
    IndividualCI = 2,

    /// <summary>Pushes batched together.</summary>
    BatchedCI = 4,

    /// <summary>A schedule.</summary>
    Schedule = 8,

    /// <summary>A schedule, run without changes.</summary>
    ScheduleForced = 16,

    /// <summary>Created by a user.</summary>
    UserCreated = 32,

    /// <summary>Shelveset validation.</summary>
    ValidateShelveset = 64,

    /// <summary>Gated check-in.</summary>
    CheckInShelveset = 128,

    /// <summary>A pull request.</summary>
    PullRequest = 256,

    /// <summary>Another build completed.</summary>
    BuildCompletion = 512,

    /// <summary>A resource (another pipeline, a container, …).</summary>
    ResourceTrigger = 1024,
}

/// <summary>
/// The body of <c>PATCH build/builds/{id}</c> that cancels a run: <c>{ "status": "cancelling" }</c>. Only the status is
/// sent; the documented body is the whole build, and a partial one is what Azure DevOps's own clients send.
/// </summary>
/// <param name="Status">The status to set.</param>
public sealed record BuildStatusUpdate(BuildStatus Status);

/// <summary>
/// The body of <c>PATCH build/builds/{id}/stages/{stageRefName}</c>: <c>{ "state": "retry", "forceRetryAllJobs": false }</c>
/// reruns the stage's failed jobs; with <c>"forceRetryAllJobs": true, "retryDependencies": false</c> it reruns all of them
/// (a roll back). Built by <see cref="BuildClient.RetryStage"/>.
/// </summary>
/// <param name="State">Retry or cancel.</param>
/// <param name="ForceRetryAllJobs">Whether every job reruns, not only the failed ones.</param>
public sealed record UpdateStageParameters(StageUpdateType State, bool ForceRetryAllJobs)
{
    /// <summary>
    /// Whether the stages this one depends on rerun too. Not on the 7.1 page (which lists <c>state</c> and
    /// <c>forceRetryAllJobs</c> only); it is in the SDK's <c>UpdateStageParameters</c>. Left out when null.
    /// </summary>
    public bool? RetryDependencies { get; init; }
}

/// <summary>What a stage update does. Numbers as in Azure DevOps's <c>StageUpdateType</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<StageUpdateType>))]
public enum StageUpdateType
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>Cancels the stage.</summary>
    Cancel = 0,

    /// <summary>Reruns the stage.</summary>
    Retry = 1,
}
