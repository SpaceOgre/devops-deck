using System.Text.Json.Serialization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// What one refresh of a connection's deploy targets read, cached as JSON: the runs the target queries found (each with
/// its deploy stages from its timeline) and the redeploy sources read by id. The target states are worked out from it
/// by <see cref="DeploymentRules"/>, never cached themselves, so a rule change applies to a cached list at once.
/// </summary>
/// <param name="Runs">Every run a target query found that counts for at least one target, once each, newest queued first.</param>
/// <param name="Sources">Runs a redeploy deployed again that no query found, read by id; kept for good (they never change).</param>
/// <param name="Version">
/// What the runs' stages mean; compared with <see cref="CurrentVersion"/> for equality before a completed run's stages are
/// kept (see "Sync" in docs/agents/platform.md). Absent (0) in a payload written before it existed.
/// </param>
public sealed record DeploymentList(
    IReadOnlyList<DeployRunSnapshot> Runs,
    IReadOnlyList<SourceRunSnapshot>? Sources = null,
    int Version = 0) : IReadEarlier
{
    /// <summary>When the approvals' list read the pending approvals this refresh used (<see cref="ApprovalRounds"/>); null when it read them itself.</summary>
    [JsonIgnore]
    public DateTimeOffset? ReadAt { get; init; }

    /// <summary>
    /// The version of what a cached run holds. 1: each run's stages with their state (succeeded, failed, canceled, not
    /// run, waiting, running, queued) by the rule of <see cref="DeploymentRules.StateOf"/>, and a waiting stage's approval id.
    /// 2: a failed stage also carries what stopped it (<see cref="DeployStageSnapshot.StoppedBy"/>: a rejected or
    /// timed-out approval, another check) and whether an approval of it could not be read
    /// (<see cref="DeployStageSnapshot.CheckUnread"/>).
    /// 3: a stage that was run again also carries how its earlier attempts ended, as far as that is known
    /// (<see cref="DeployStageSnapshot.Earlier"/>), and where they are (<see cref="DeployStageSnapshot.Before"/>).
    /// Bump it whenever what a cached run or stage holds or means changes, and say here what the new number means.
    /// </summary>
    public const int CurrentVersion = 3;

    /// <summary>
    /// The run each target runs now, by the target's key: read by id while no list finds it, until a newer success takes its
    /// place, so it is not lost behind later runs. Ids alone, so they hold whatever <see cref="Version"/> says.
    /// </summary>
    public IReadOnlyDictionary<string, int>? Running { get; init; }

    /// <summary>
    /// When the newest run any list has held so far was queued: every run queued up to then was in a list, or is older than
    /// one was. A full list whose oldest run is newer leaves runs between them that nothing read (<see cref="Missed"/>).
    /// </summary>
    public DateTimeOffset? ReadUntil { get; init; }

    /// <summary>
    /// The keys of the targets whose run in <see cref="Running"/> may not be what they run any more: runs were missed since
    /// it was read (the targets are read only while a page needs them), and no list holds a success since.
    /// </summary>
    public IReadOnlyList<string>? Missed { get; init; }

    /// <summary>
    /// For a target read from several runs lists (an untagged one with several pipelines) of which one came back full: the
    /// time from which every one of them holds the target's runs, by the target's key.
    /// </summary>
    public IReadOnlyDictionary<string, DateTimeOffset>? ReachedSince { get; init; }

    /// <summary>
    /// A part of this read failed and was left out (the unfinished runs, the pending approvals, runs by id, a redeploy's source):
    /// a page shows what there is, and the phone answers no approval on it. A run's own failure is <see cref="DeployRunSnapshot.TimelineError"/>.
    /// </summary>
    [JsonIgnore]
    public bool IsPartial { get; init; }

    /// <summary>No target, or no run found.</summary>
    public static DeploymentList Empty { get; } = new([], [], CurrentVersion);

    /// <summary>Whether the stages it holds mean what this version of the app reads them as.</summary>
    [JsonIgnore]
    public bool IsCurrent => Version == CurrentVersion;
}

/// <summary>
/// One run a target query found, without anything a target adds: the target rules decide which targets it deployed.
/// </summary>
/// <param name="Id">The build id.</param>
/// <param name="DefinitionId">The pipeline's id.</param>
/// <param name="PipelineName">The pipeline's name (<c>orders-api Deploy</c>).</param>
/// <param name="Name">The run's number or name (<c>20261214.3</c>).</param>
/// <param name="Status">Queued, running, cancelling or completed.</param>
/// <param name="SourceBranch">The ref it ran from (<c>refs/tags/v2.8.0</c>, <c>refs/heads/main</c>).</param>
/// <param name="Commit">The commit it built, or null.</param>
/// <param name="QueuedAt">When it was queued.</param>
/// <param name="FinishedAt">When it finished, or null while it runs.</param>
/// <param name="LastChangedAt">When it last changed (a stage rerun is assumed to move it): with the finish time, what decides whether its stages are read again.</param>
/// <param name="Tags">Its tags (the environments its deploy stages reached, when the pipeline tags them).</param>
/// <param name="Parameters">The template parameters it was queued with, as text; a parameter left out is absent.</param>
/// <param name="RequestedFor">Who queued it, by name.</param>
/// <param name="RequestedForId">Their identity id, or null.</param>
/// <param name="RequestedForDescriptor">Their subject descriptor (for the avatar), or null.</param>
/// <param name="WebUrl">Its results page as Azure DevOps sends it, or null.</param>
/// <param name="Stages">Its stages from its timeline, in order; null when the timeline was not read (see <paramref name="TimelineError"/>).</param>
/// <param name="TimelineError">Why its timeline could not be read (a safe message), or null.</param>
public sealed record DeployRunSnapshot(
    int Id,
    int DefinitionId,
    string PipelineName,
    string Name,
    RunState Status,
    string SourceBranch,
    string? Commit,
    DateTimeOffset? QueuedAt,
    DateTimeOffset? FinishedAt,
    DateTimeOffset? LastChangedAt,
    IReadOnlyList<string> Tags,
    IReadOnlyDictionary<string, string> Parameters,
    string RequestedFor,
    string? RequestedForId = null,
    string? RequestedForDescriptor = null,
    string? WebUrl = null,
    IReadOnlyList<DeployStageSnapshot>? Stages = null,
    string? TimelineError = null)
{
    /// <summary>Whether it has finished (its stages can then only change by a rerun).</summary>
    [JsonIgnore]
    public bool IsCompleted => Status == RunState.Completed;

    /// <summary>
    /// While its timeline could not be read (<see cref="Stages"/> null), its stages as they were last read; null when they never
    /// were. They may have changed since: the run did, or it had not finished.
    /// </summary>
    public IReadOnlyList<DeployStageSnapshot>? StagesBefore { get; init; }

    /// <summary>
    /// The environments this app sent it to, when it queued it or reran a stage of it (<see cref="StartedRuns"/>), else
    /// null; never cached.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string>? SentTo { get; init; }

    /// <summary>
    /// Whether none of the lists of a target's newest runs held it at the last read: it was read however old it is (what a
    /// target runs, an unfinished run), so it says nothing of how far back those lists go.
    /// </summary>
    public bool IsOutsideTheLists { get; init; }

    /// <summary>Whether Azure DevOps answered without it when it was last asked for by id: its retention deleted it.</summary>
    public bool IsDeleted { get; init; }

    /// <summary>
    /// The environments it may go to but need not (<see cref="DeploymentOverlay.MayGoTo"/>: several deploy modes fit it, and
    /// not all of them name these); never cached.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string>? MayGoTo { get; init; }
}

/// <summary>One stage of a run, as the target rules read it.</summary>
/// <param name="Identifier">The stage's identifier (the YAML <c>stage:</c> name, <c>deploy_test</c>), else its name.</param>
/// <param name="Name">Its display name (<c>Deploy to Test</c>).</param>
/// <param name="State">What it did (<see cref="DeploymentRules.StateOf"/>).</param>
/// <param name="StartedAt">When it started, or null.</param>
/// <param name="FinishedAt">When it finished, or null.</param>
/// <param name="Attempt">Its attempt (2 and up after a rerun: a rollback).</param>
/// <param name="ApprovalId">The approval it waits for (an in-progress <c>Checkpoint.Approval</c> under it), or null.</param>
/// <param name="StoppedBy">
/// For a failed stage, the check that stopped it (a rejected or timed-out approval, another check that failed), as the
/// Pipelines slice reads it (<see cref="PipelineRunRules.StoppedBy"/>); null when a job failed, or the app cannot tell.
/// </param>
/// <param name="CheckUnread">Whether an approval check of the failed stage could not be read: the next refresh reads it again.</param>
public sealed record DeployStageSnapshot(
    string Identifier,
    string Name,
    DeployStageState State,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    int Attempt = 1,
    Guid? ApprovalId = null,
    DeployStop? StoppedBy = null,
    bool CheckUnread = false)
{
    /// <summary>
    /// The other approvals it waits for at the same time (a stage can have several), or null. Of an unfinished run alone,
    /// whose stages are never kept, so the cache's version did not change with it.
    /// </summary>
    public IReadOnlyList<Guid>? OtherApprovals { get; init; }

    /// <summary>Whether it is as it was last read, beside a stage sent to run again since (<see cref="DeploymentOverlay"/>); never cached.</summary>
    [JsonIgnore]
    public bool IsUnread { get; init; }

    /// <summary>
    /// Whether it only may run: it may follow a stage that this app asked to run again (<see cref="StartedRun.MayFollow"/>) and
    /// has not begun. Said of the stage, as a surer one of the run may go to the same environment; never cached.
    /// </summary>
    [JsonIgnore]
    public bool MayRun { get; init; }

    /// <summary>How its earlier attempts ended, those that are known: seen by an earlier refresh, or read afterwards. Null for none.</summary>
    public IReadOnlyList<EarlierAttempt>? Earlier { get; init; }

    /// <summary>Where each attempt before this one can be read; null for a first attempt, or when Azure DevOps does not say.</summary>
    public IReadOnlyList<AttemptBefore>? Before { get; init; }
}

/// <summary>How an earlier attempt of a stage ended. It never changes, so it is kept for good.</summary>
/// <param name="Attempt">The attempt's number.</param>
/// <param name="State">Succeeded, failed, cancelled or not run.</param>
/// <param name="FinishedAt">When it finished, or null.</param>
public sealed record EarlierAttempt(int Attempt, DeployStageState State, DateTimeOffset? FinishedAt);

/// <summary>An attempt before a stage's latest one: which record of which timeline of the run.</summary>
/// <param name="Attempt">The attempt's number.</param>
/// <param name="TimelineId">The timeline that holds it.</param>
/// <param name="RecordId">Its record there.</param>
/// <param name="IsUnreadable">Whether Azure DevOps answered without it: it is not asked for again.</param>
/// <param name="Tries">How often it was asked for without an answer: one asked for less often goes first.</param>
public sealed record AttemptBefore(int Attempt, Guid TimelineId, Guid RecordId, bool IsUnreadable = false, int Tries = 0);

/// <summary>What stopped a failed deploy stage before its jobs ran.</summary>
public enum DeployStop
{
    /// <summary>An approver rejected it: a decision, not a fault (neutral, as on the Pipelines page).</summary>
    Rejected,

    /// <summary>Nobody approved it in time.</summary>
    TimedOut,

    /// <summary>Another check failed (business hours, branch control).</summary>
    CheckFailed,
}

/// <summary>A run a redeploy deployed again, read by id when no target query found it: what labels the redeploy.</summary>
/// <param name="Id">The build id.</param>
/// <param name="DefinitionId">Its pipeline's id.</param>
/// <param name="SourceBranch">The ref it ran from.</param>
/// <param name="Commit">The commit it built, or null.</param>
public sealed record SourceRunSnapshot(int Id, int DefinitionId, string SourceBranch, string? Commit);

/// <summary>What a run's stage did, by the rule of <see cref="DeploymentRules.StateOf"/>.</summary>
public enum DeployStageState
{
    /// <summary>Skipped, never reached, or the run ended without it: not a deployment.</summary>
    NotRun,

    /// <summary>Completed and succeeded, with or without issues.</summary>
    Succeeded,

    /// <summary>Failed (an approval that timed out or was rejected included: <see cref="DeployStageSnapshot.StoppedBy"/> tells them apart).</summary>
    Failed,

    /// <summary>Cancelled or abandoned.</summary>
    Canceled,

    /// <summary>Waiting for an approval.</summary>
    Waiting,

    /// <summary>Running.</summary>
    Running,

    /// <summary>Not started yet in a run that has not finished.</summary>
    Queued,
}

// Enums as names, as in every cache context, so a renumbered enum never misreads a cached snapshot.
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(DeploymentList))]
internal sealed partial class DeploymentsJsonContext : JsonSerializerContext;
