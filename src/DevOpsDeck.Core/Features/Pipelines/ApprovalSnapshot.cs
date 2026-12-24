using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// A deploy approval waiting for me, as the slice keeps it (cached as JSON; never the DTO): the approval, its run and
/// the stage and resource waiting, and whether a newer run makes approving this one risky.
/// </summary>
/// <param name="Id">The approval id.</param>
/// <param name="Status">The approval's own status (pending while it is listed).</param>
/// <param name="WaitingSince">When the stage started waiting (the approval's creation).</param>
/// <param name="Run">The run waiting, with its stages; null when the approval does not say which run it is.</param>
/// <param name="PipelineName">The pipeline's name as the approval gives it (used when the run is not known).</param>
/// <param name="Stage">The stage waiting: its name; null when the run's timeline does not show it.</param>
/// <param name="StageRefName">The stage's reference name (to compare stages across runs); null as above.</param>
/// <param name="CheckSuiteId">The stage's check suite (its <c>Checkpoint</c> record), null when not found.</param>
/// <param name="Resource">The resource the approval is on: <c>Prod</c>; null when not read.</param>
/// <param name="ResourceType">Its type as sent: <c>environment</c>.</param>
/// <param name="CheckConfigurationId">The approval check's configuration, whose timeout is read once.</param>
/// <param name="TimeoutMinutes">How long the approval waits before it times out; null when not given or not read.</param>
/// <param name="MinRequiredApprovers">How many must approve; 0 means all of them.</param>
/// <param name="InSequence">Whether the approvers answer one after the other.</param>
/// <param name="Instructions">The approvers' instructions, plain text as written; null for none.</param>
/// <param name="Blocked">Who may not approve (names), the requester when the check says so.</param>
/// <param name="RequesterBlocked">Whether the run's requester is among them.</param>
/// <param name="Approvers">Every approver with their own answer.</param>
/// <param name="CanAnswer">Whether Azure DevOps lets me answer (its permissions for me say update).</param>
/// <param name="IAmBlocked">Whether I may not approve it (I requested the run, and the check forbids that).</param>
/// <param name="MyAnswer">My own answer when I already gave one, else null.</param>
/// <param name="Newer">A newer run of the same pipeline that reached, passed or waits at the same stage; null for none.</param>
public sealed record ApprovalSnapshot(
    Guid Id,
    ApproverStatus Status,
    DateTimeOffset? WaitingSince,
    PipelineRunSnapshot? Run,
    string PipelineName,
    string? Stage,
    string? StageRefName,
    Guid? CheckSuiteId,
    string? Resource,
    string? ResourceType,
    int? CheckConfigurationId,
    int? TimeoutMinutes,
    int MinRequiredApprovers,
    bool InSequence,
    string? Instructions,
    IReadOnlyList<string> Blocked,
    bool RequesterBlocked,
    IReadOnlyList<ApproverSnapshot> Approvers,
    bool CanAnswer,
    bool IAmBlocked,
    ApproverStatus? MyAnswer,
    NewerRunSnapshot? Newer)
{
    /// <summary>Whether it waits for others (<see cref="ApprovalRules.IsForOthers"/>); <see cref="CanAnswer"/> then says whether I may answer for them.</summary>
    public bool ForOthers { get; init; }

    /// <summary>
    /// Whether its run, stage, resource and newer-run verdict come from a successful read of this session's latest refresh.
    /// An approval is answered only then, mine or for others. Never cached: a value from the cache is not read.
    /// </summary>
    [JsonIgnore]
    public ApprovalReadState Details { get; init; }

    /// <summary>The build id of the run waiting, as the approval itself gives it: known also before the run is read.</summary>
    public int? RunId { get; init; }

    /// <summary>Whether <see cref="Resource"/> was read this session, not only cached: else it is read again for an approval for others.</summary>
    [JsonIgnore]
    public bool ResourceRead { get; init; }

    /// <summary>What I answered since the app started (<see cref="AnsweredApprovals"/>); never cached.</summary>
    [JsonIgnore]
    public ApprovalAnswer? Answer { get; init; }

    /// <summary>Whether my answer is on its way; never cached.</summary>
    [JsonIgnore]
    public bool IsSending { get; init; }

    /// <summary>
    /// Every deploy target waiting for it, when the targets know it: one stage can deploy several (set by
    /// <see cref="ApprovalRules.WithTargets"/>, never cached).
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<ApprovalTarget> Targets { get; init; } = [];

    /// <summary>What the deploy targets say approving needs on production (<see cref="IApprovalTargets.GuardOf"/>); null for nothing. Never cached.</summary>
    [JsonIgnore]
    public ApprovalGuard? Guard { get; init; }

    /// <summary>Whether <see cref="Details"/> is not <see cref="ApprovalReadState.Read"/> only because the deploy targets are not read; never cached.</summary>
    [JsonIgnore]
    public bool TargetsNotRead { get; init; }

    /// <summary>With <see cref="TargetsNotRead"/>: whether Azure DevOps refused to show them, so waiting does not help; never cached.</summary>
    [JsonIgnore]
    public bool TargetsRefused { get; init; }

    /// <summary>The pipeline's name: the run's, else the approval's.</summary>
    [JsonIgnore]
    public string Pipeline => Run?.Pipeline ?? PipelineName;

    /// <summary>The run's name (<c>release-20261214.2</c>), or a placeholder when the run is not known.</summary>
    [JsonIgnore]
    public string RunName => Run?.RunName ?? "(run not known)";

    /// <summary>The run as the app names it: <c>web Deploy release-20261214.2</c>.</summary>
    [JsonIgnore]
    public string Name => $"{Pipeline} {RunName}";

    /// <summary>
    /// Whether it waits at the implicit stage of a pipeline whose YAML has no stages: the app never shows that stage, and
    /// the approval gates all of the run's jobs.
    /// </summary>
    [JsonIgnore]
    public bool IsAtImplicitStage => PipelineRunRules.IsImplicitStage(StageRefName);

    /// <summary>At the implicit stage, the run's one job; null with several, or when the jobs are not known.</summary>
    [JsonIgnore]
    public string? ImplicitJob => IsAtImplicitStage && Run?.Stages is [{ Jobs: [var job] }] ? job.Name : null;

    /// <summary>Whether it gates the run's jobs, several or not known, at the implicit stage (no one job to name).</summary>
    [JsonIgnore]
    public bool GatesRunsJobs => IsAtImplicitStage && ImplicitJob is null;

    /// <summary>Whether the deploy targets judged it: read, and of its pipeline. Never cached.</summary>
    [JsonIgnore]
    public bool IsJudged { get; init; }

    /// <summary>With <see cref="IsJudged"/>: the newer run the approval's own rule names (<see cref="ApprovalRules.Newer"/>), whatever the targets say of it. Never cached.</summary>
    [JsonIgnore]
    public NewerRunSnapshot? OwnNewer { get; init; }

    /// <summary>
    /// The stage waiting, in words: its name, else "a stage". At the implicit stage it names the run's one job, else
    /// "the run's jobs": that stage is never shown.
    /// </summary>
    [JsonIgnore]
    public string StageText => GatesRunsJobs ? "the run's jobs" : ImplicitJob ?? Stage ?? "a stage";

    /// <summary>The stage and the run: <c>Deploy to Prod of web Deploy release-20261214.2</c>, <c>the jobs of docs-site CI 20261214.1</c>.</summary>
    [JsonIgnore]
    public string StageOf => GatesRunsJobs ? $"the jobs of {Name}" : $"{StageText} of {Name}";

    /// <summary>The stage waiting, to start a line or a label: as <see cref="StageText"/>, <c>The run's jobs</c>.</summary>
    [JsonIgnore]
    public string StageLabel => GatesRunsJobs ? "The run's jobs" : StageText;

    /// <summary>The pane's fact label for <see cref="StageLabel"/>: <c>Stage</c>, or <c>Job</c> / <c>Jobs</c> at the implicit stage.</summary>
    [JsonIgnore]
    public string StageFactLabel => !IsAtImplicitStage ? "Stage" : GatesRunsJobs ? "Jobs" : "Job";

    /// <summary>A side pane tab's short label: the stage, the one job, or <c>Jobs</c>.</summary>
    [JsonIgnore]
    public string ShortLabel => GatesRunsJobs ? "Jobs" : StageText;

    /// <summary>What waits, for the row and the dialogs: <c>Deploy to Prod · Prod</c>.</summary>
    [JsonIgnore]
    public string Waiting => Resource is { } resource ? $"{StageLabel} · {resource}" : StageLabel;
}

/// <summary>How far the read of an approval's run, stage and checks got.</summary>
public enum ApprovalReadState
{
    /// <summary>Not read yet: only the list call, or a cached value.</summary>
    Reading,

    /// <summary>Tried, and some part of it (or the refresh) failed.</summary>
    Failed,

    /// <summary>Read in full.</summary>
    Read,
}

/// <summary>How far a newer run of the same pipeline got at the stage an approval waits at.</summary>
public enum NewerRunProgress
{
    /// <summary>It waits at the same stage too.</summary>
    Waiting,

    /// <summary>It is running that stage now.</summary>
    Running,

    /// <summary>It ran that stage and it succeeded: it deployed.</summary>
    Deployed,

    /// <summary>It ran that stage and it did not succeed.</summary>
    Ran,

    /// <summary>
    /// It has not reached that stage yet: it waits or runs at an earlier one. Only the deploy targets' verdict says it
    /// (a newer deployment queued for the same target); <see cref="ApprovalRules.Newer"/> never does.
    /// </summary>
    Queued,
}

/// <summary>A newer run of the same pipeline that makes approving an older one risky.</summary>
/// <param name="Id">Its build id.</param>
/// <param name="Name">The run as the app names it: <c>web Deploy release-20261214.3</c>.</param>
/// <param name="Progress">Waiting, running, deployed, or ran.</param>
/// <param name="StageResult">The stage's result in words when it ran (<c>failed</c>), else null.</param>
/// <param name="Warning">
/// The warning in the deploy targets' words, when they judged it (versions and the target named), else null
/// (<see cref="ApprovalRules.NewerWarning"/> then words it from <paramref name="Progress"/>).
/// </param>
/// <param name="IsByVersion">Whether it has a higher version; else it was only queued later, which does not say that its code is newer.</param>
public sealed record NewerRunSnapshot(int Id, string Name, NewerRunProgress Progress, string? StageResult, string? Warning = null, bool IsByVersion = false);

/// <summary>What the deploy targets say before an approval: a name to type, since it may put an older version on production or where is not known, a warning, or both.</summary>
/// <param name="Name">What is typed: the production environment's name, or the stage's when no target waits for the approval; null when only the warning is said.</param>
/// <param name="Warning">What could not be compared, and what the profile does not allow, for the dialog; null when the newer run's warning says it already.</param>
/// <param name="NameOf">What the name is of: <c>environment</c>, <c>stage</c> or <c>pipeline</c>.</param>
public sealed record ApprovalGuard(string? Name, string? Warning = null, string NameOf = "environment");

/// <summary>What one refresh reads: the approvals waiting for me, the one waiting longest first, and those waiting for others.</summary>
/// <param name="Approvals">The approvals waiting for me: what home, the notifications and every count of mine use.</param>
/// <param name="Others">
/// The pending approvals waiting for others, waiting longest first, at most <see cref="ApprovalRules.MaxOtherApprovals"/>.
/// From the list call alone unless <see cref="OthersRead"/>: then with their runs, stages and checks.
/// </param>
/// <param name="OthersTotal">How many wait for others, also those past the cap.</param>
/// <param name="ListCapped">Whether the list call answered as many as it asks for, so more may wait.</param>
public sealed record ApprovalList(
    IReadOnlyList<ApprovalSnapshot> Approvals,
    IReadOnlyList<ApprovalSnapshot>? Others = null,
    int OthersTotal = 0,
    bool ListCapped = false) : IReadEarlier
{
    public static ApprovalList Empty { get; } = new([]);

    /// <summary>When the deploy targets read the pending approvals this refresh used (<see cref="ApprovalRounds"/>); null when it read them itself.</summary>
    [JsonIgnore]
    public DateTimeOffset? ReadAt { get; init; }

    /// <summary>Whether this refresh read the others' runs, stages and checks. Never cached.</summary>
    [JsonIgnore]
    public bool OthersRead { get; init; }

    /// <summary>Why it could not, in a sentence; null when it did or did not try. Never cached.</summary>
    [JsonIgnore]
    public string? OthersError { get; init; }
}

// Enums as names, as in every cache context, so a renumbered enum never misreads a cached snapshot.
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(ApprovalList))]
internal sealed partial class ApprovalsJsonContext : JsonSerializerContext;

/// <summary>The approvals that wait at one moment, from the list call alone.</summary>
/// <param name="Mine">Those that wait for me, with since when.</param>
/// <param name="All">Every one that was read, mine and those of others.</param>
/// <param name="ListCapped">Whether the list call answered as many as it asks for, so more may wait.</param>
public sealed record PendingApprovals(IReadOnlyDictionary<Guid, DateTimeOffset?> Mine, IReadOnlySet<Guid> All, bool ListCapped);
