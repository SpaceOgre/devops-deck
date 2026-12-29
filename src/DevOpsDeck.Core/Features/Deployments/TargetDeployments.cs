using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// One run's deploy stage that ran for one target: a deployment. Part of the slice's public contract (the Deployments
/// page's rows and the Releases page's cells read it).
/// </summary>
/// <param name="RunId">The run's build id.</param>
/// <param name="RunName">The run's number or name.</param>
/// <param name="PipelineId">The run's pipeline.</param>
/// <param name="PipelineName">The run's pipeline's name.</param>
/// <param name="State">What the target's stage did on that run.</param>
/// <param name="Time">The stage's finish, else its start, else the run's queue time: what "newest" orders by.</param>
/// <param name="QueuedAt">The run's queue time: what "newer" falls back to.</param>
/// <param name="Label">The version tag (<c>v2.8.0</c>) when the run, or the run it redeployed, was built from a tag, else <c>branch @ 1a2b3c4</c>.</param>
/// <param name="Version">The version, when the tag matches the profile's pattern; null otherwise.</param>
/// <param name="RedeployOf">The run whose artifacts this redeploy deployed again, or null for a deploy run.</param>
/// <param name="Attempt">The stage's attempt: 2 and up after a rerun (a rollback).</param>
/// <param name="ApprovalId">The approval the stage waits for, while it waits.</param>
/// <param name="RequestedFor">Who queued the run.</param>
/// <param name="RequestedForId">Their identity id, or null.</param>
/// <param name="RequestedForDescriptor">Their subject descriptor, or null.</param>
/// <param name="StageName">The stage's display name (<c>Deploy to Test</c>).</param>
/// <param name="WebUrl">The run's results page as sent, or null.</param>
/// <param name="StoppedBy">For a failed deployment, what stopped its stage before its jobs ran (a rejected approval), else null.</param>
/// <param name="OnlyParts">
/// The parts the run deployed, by the profile's labels, when it left out a part that is on by default
/// (<see cref="DeploymentRules.OnlyParts"/>: <c>["API"]</c>); null when it deployed every one, or its pipeline has no parts.
/// </param>
public sealed record Deployment(
    int RunId,
    string RunName,
    int PipelineId,
    string PipelineName,
    DeployStageState State,
    DateTimeOffset Time,
    DateTimeOffset QueuedAt,
    string Label,
    VersionNumber? Version,
    int? RedeployOf,
    int Attempt,
    Guid? ApprovalId,
    string RequestedFor,
    string? RequestedForId,
    string? RequestedForDescriptor,
    string StageName,
    string? WebUrl,
    DeployStop? StoppedBy = null,
    IReadOnlyList<string>? OnlyParts = null,
    bool SentHere = false,
    bool IsRunUnfinished = false)
{
    /// <summary>Whether its run was read outside the lists of the newest runs (<see cref="DeployRunSnapshot.IsOutsideTheLists"/>).</summary>
    public bool IsOutsideTheLists { get; init; }

    /// <summary>Whether Azure DevOps no longer has its run (<see cref="DeployRunSnapshot.IsDeleted"/>).</summary>
    public bool IsRunDeleted { get; init; }

    /// <summary>The other approvals the stage waits for (<see cref="DeployStageSnapshot.OtherApprovals"/>).</summary>
    public IReadOnlyList<Guid>? OtherApprovals { get; init; }

    /// <summary>Whether it waits for approval <paramref name="approvalId"/>.</summary>
    public bool WaitsFor(Guid approvalId) => State == DeployStageState.Waiting && HasApproval(approvalId);

    /// <summary>Whether <paramref name="approvalId"/> is one of its approvals.</summary>
    public bool HasApproval(Guid approvalId) => ApprovalId == approvalId || OtherApprovals?.Contains(approvalId) == true;

    /// <summary>Running, queued or waiting: not finished yet.</summary>
    public bool IsInFlight => State is DeployStageState.Running or DeployStageState.Queued or DeployStageState.Waiting;

    /// <summary>A rerun of the stage (attempt 2 and up): how a rollback shows.</summary>
    public bool IsRerun => Attempt > 1;

    /// <summary>The stage's latest attempt: <see cref="Attempt"/>, or a later one when this is an earlier attempt's success (<see cref="EarlierDeployed"/>).</summary>
    public int LatestAttempt
    {
        get => Math.Max(field, Attempt);
        init;
    }

    /// <summary>For a rerun, what the stage's earlier attempts did.</summary>
    public BeforeRerun BeforeRerun { get; init; } = new EarlierNotKnown();

    /// <summary>For a rerun, each success of an earlier attempt that is known, newest first.</summary>
    public IReadOnlyList<Deployment> EarlierSuccesses { get; init; } = [];

    /// <summary>For a rerun, whether the result of every earlier attempt is known.</summary>
    public bool AreEarlierKnown { get; init; }

    /// <summary>For a rerun, the earliest time known by which it had begun; null when none is.</summary>
    public DateTimeOffset? BeganBy { get; init; }

    /// <summary>Whether it is as it was last read: its run's timeline could not be read since (<see cref="DeployRunSnapshot.StagesBefore"/>).</summary>
    public bool IsUnread { get; init; }

    /// <summary>When its run last changed, as far as is known.</summary>
    public DateTimeOffset? ChangedAt { get; init; }

    /// <summary>
    /// Whether it was asked for on purpose over whatever runs now (a rerun stage, or a run this app sent), so a newer
    /// success does not take it out of what is on its way.
    /// </summary>
    public bool IsOnPurpose => IsRerun || SentHere;

    /// <summary>
    /// The target's environment, while the run has not reached it and only may go there (several deploy modes fit the run, and
    /// not all of them name it); null when it goes there, or got there.
    /// </summary>
    public string? MayGoTo { get; init; }

    /// <summary>The full ref of what it deployed (<c>refs/heads/main</c>), a redeploy's from its source run; null when not known.</summary>
    public string? SourceRef { get; init; }

    /// <summary>The commit of what it deployed, a redeploy's from its source run; null when not known.</summary>
    public string? Commit { get; init; }

    /// <summary>
    /// When the run that built it was queued (a redeploy's: the run it deployed again); null when that run was not read with
    /// its time.
    /// </summary>
    public DateTimeOffset? BuiltAt { get; init; }

    /// <summary>How many stages its run has, as its timeline names them; 0 when not known.</summary>
    public int RunStages { get; init; }

    /// <summary>How many of <see cref="RunStages"/> are over, whatever their result.</summary>
    public int RunStagesDone { get; init; }

    /// <summary>Stopped by a rejected approval: someone's decision, shown as "rejected" in the neutral tone, never as a fault.</summary>
    public bool IsRejected => State == DeployStageState.Failed && StoppedBy == DeployStop.Rejected;

    /// <summary>The part note: <c>API only</c>, <c>API, Docs site only</c>; null when the run deployed every part on by default.</summary>
    public string? PartsNote => OnlyParts is { Count: > 0 } parts ? $"{string.Join(", ", parts)} only" : null;
}

/// <summary>
/// A deployment that is not worth waiting for: a newer one to the same target already succeeded, or (for one waiting for
/// approval) a newer one is running, waiting or queued at the same target.
/// </summary>
/// <param name="Deployment">The deployment superseded.</param>
/// <param name="By">The newer deployment that supersedes it: succeeded, or running, waiting or queued.</param>
public sealed record SupersededDeployment(Deployment Deployment, Deployment By)
{
    /// <summary>
    /// Whether <see cref="By"/> has not finished (running, waiting or queued): the superseded deployment then still waits
    /// among the incoming ones (approving it is pointless); false when a newer deployment succeeded.
    /// </summary>
    public bool ByInFlight => By.IsInFlight;

    /// <summary>Whether <see cref="By"/> has the higher version; else it was only queued later, which does not say that its code is newer.</summary>
    public bool IsByVersion => Deployment.Version is { } older && By.Version is { } newer && newer > older;
}

/// <summary>Whether Roll back may be offered on a target.</summary>
public enum RollbackPolicy
{
    /// <summary>Offered.</summary>
    Allowed,

    /// <summary>Refused: another target shares its stage, and the profile does not say <c>rollback: true</c>.</summary>
    RefusedSharedStage,

    /// <summary>Refused: the profile says <c>rollback: false</c>.</summary>
    RefusedByProfile,
}

/// <summary>
/// The state of one deploy target, worked out from the runs read (<see cref="DeploymentRules.StateOf(DeployTarget, DeploymentList, ConnectionProfile)"/>).
/// Part of the slice's public contract: the Deployments page's row and detail pane, and the Releases page's cells.
/// </summary>
/// <param name="Target">The target, as the profile names it.</param>
/// <param name="Environment">The profile's environment of that name (colour, production), or null when it lists none.</param>
/// <param name="Deployments">Every deployment found, newest first (by <see cref="Deployment.Time"/>).</param>
/// <param name="Now">What runs there now, or why that is not known (<see cref="RerunRules.NowOf"/>).</param>
/// <param name="Incoming">Running, queued and waiting deployments no successful one is newer than, newest queued first; those that only may go there (<see cref="Deployment.MayGoTo"/>) last.</param>
/// <param name="Failed">The newest finished deployment when it failed or was cancelled (it is then not the current one), or null.</param>
/// <param name="History">The successful deployments, newest first, one per run: what Redeploy and Roll back can go back to.</param>
/// <param name="Superseded">In-flight deployments a newer one supersedes, newest queued first.</param>
/// <param name="SharesStageWith">The keys of the other targets that deploy with the same stage of a same pipeline.</param>
/// <param name="Rollback">Whether Roll back may be offered.</param>
/// <param name="RunsRead">How many runs the target's query asked for: "in the last N runs" in an empty line.</param>
/// <param name="UnknownRuns">Runs of the target whose timeline could not be read, with the (safe) reason: their deployment is unknown.</param>
public sealed record TargetDeployments(
    DeployTarget Target,
    EnvironmentSettings? Environment,
    IReadOnlyList<Deployment> Deployments,
    RunsNow Now,
    IReadOnlyList<Deployment> Incoming,
    Deployment? Failed,
    IReadOnlyList<Deployment> History,
    IReadOnlyList<SupersededDeployment> Superseded,
    IReadOnlyList<string> SharesStageWith,
    RollbackPolicy Rollback,
    int RunsRead,
    IReadOnlyList<UnknownRun> UnknownRuns)
{
    /// <summary>The deployment known to run there now; null when that is not known, never "nothing there": <see cref="Now"/> says why.</summary>
    public Deployment? Current => Now switch
    {
        RunsThere there => there.Deployment,
        NotKnownSinceRerun or NotKnownRunUnread or NotKnownRunsMissed or NoSuccessRead => null,
    };

    /// <summary>What it ran when that was last known, while <see cref="Now"/> is not known; null when nothing is.</summary>
    public Deployment? LastKnown => Now switch
    {
        NotKnownSinceRerun since => since.Last,
        NotKnownRunUnread unread => unread.Last,
        NotKnownRunsMissed missed => missed.Last,
        RunsThere or NoSuccessRead => null,
    };

    /// <summary>
    /// What is not among <see cref="Deployments"/> but may have changed what runs there: stages asked to run again that have not
    /// run, whose earlier attempts may have, and those of runs that could not be read since (<see cref="Deployment.IsUnread"/>).
    /// </summary>
    public IReadOnlyList<Deployment> Unsure { get; init; } = [];

    /// <summary>
    /// From when all the runs lists the target is read from hold its runs, when it is read from several and one came back
    /// full (<see cref="DeploymentList.ReachedSince"/>): before it another list's deployments may be missing. Else null.
    /// </summary>
    public DateTimeOffset? ReachedSince { get; init; }

    /// <summary>The target's key, <c>{app}/{environment}</c>.</summary>
    public string Key => Target.Key;

    /// <summary>The incoming deployments that wait for an approval.</summary>
    public IReadOnlyList<Deployment> Waiting => [.. Incoming.Where(d => d.State == DeployStageState.Waiting)];

    /// <summary>Whether no deployment was found at all.</summary>
    public bool IsEmpty => Deployments.Count == 0 && Unsure.Count == 0;

    /// <summary>The run because of which what the target runs is not known: run again, or not read since; null when it is known, or not known for another reason.</summary>
    public Deployment? Cause => Now switch
    {
        NotKnownSinceRerun since => since.Rerun,
        NotKnownRunUnread unread => unread.Unread,
        NotKnownRunsMissed or NoSuccessRead or RunsThere => null,
    };
}

/// <summary>A run of a target whose timeline could not be read: whether it deployed the target is unknown.</summary>
/// <param name="RunId">The run's build id.</param>
/// <param name="Error">Why its timeline could not be read (a safe message).</param>
/// <param name="IsFinished">Whether the run has finished: it deploys nothing more.</param>
public sealed record UnknownRun(int RunId, string Error, bool IsFinished = false);

/// <summary>What a run deploys (<see cref="DeploymentRules.WhatItDeploys"/>), or would: a version or a branch chosen in the Deploy dialog.</summary>
/// <param name="Label">The version tag or <c>branch @ 1a2b3c4</c>, or <c>redeploy of 9071</c> when the source is not known.</param>
/// <param name="Version">Its version, when it has one.</param>
/// <param name="RedeployOf">The run it deploys again, for a redeploy.</param>
/// <param name="Ref">The full ref it is built from, when known.</param>
/// <param name="Commit">The commit it is built from, when known.</param>
public sealed record RunSource(string Label, VersionNumber? Version, int? RedeployOf, string? Ref = null, string? Commit = null)
{
    /// <summary>When the run that built it was queued; null when not known.</summary>
    public DateTimeOffset? BuiltAt { get; init; }
}

/// <summary>The deploy targets' verdict on one approval.</summary>
/// <param name="Newer">What supersedes it, as the approvals name a newer run; null: nothing does.</param>
public sealed record ApprovalVerdict(NewerRunSnapshot? Newer);
