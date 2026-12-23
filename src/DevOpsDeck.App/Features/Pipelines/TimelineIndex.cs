using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The records of one run's timeline, linked: each record's children, each record's stage, and each stage's checks.
/// How a stage's checks hang in the timeline is not documented, so more than one shape is accepted: a check
/// (<c>Checkpoint</c>, <c>Checkpoint.*</c>) under the stage by <c>parentId</c> (directly or deeper), else a check that
/// sits outside every stage and names it: its own or an ancestor's <c>identifier</c> or <c>name</c> equals the stage's
/// identifier or name, or its identifier starts with the stage's identifier and a dot (<c>Deploy_Prod.Checkpoint</c>).
/// </summary>
public sealed class TimelineIndex
{
    /// <summary>The record type of a stage.</summary>
    public const string StageType = "Stage";

    /// <summary>The record type of a job.</summary>
    public const string JobType = "Job";

    /// <summary>The record type of a phase, which holds jobs.</summary>
    public const string PhaseType = "Phase";

    /// <summary>A step of a job.</summary>
    public const string TaskType = "Task";

    /// <summary>The record type of a stage's check suite (<c>Checkpoint</c>); each check is a <c>Checkpoint.*</c>.</summary>
    public const string CheckpointType = "Checkpoint";

    /// <summary>The record type of an approval check; its id is the approval's (not documented).</summary>
    public const string ApprovalCheckType = "Checkpoint.Approval";

    private readonly Dictionary<Guid, TimelineRecord> _byId;
    private readonly ILookup<Guid, TimelineRecord> _children;

    public TimelineIndex(IReadOnlyList<TimelineRecord>? records)
    {
        Records = records ?? [];
        _byId = Records.DistinctBy(r => r.Id).ToDictionary(r => r.Id);
        _children = Records.Where(r => r.ParentId is not null).ToLookup(r => r.ParentId!.Value);
        Stages = [.. Records.Where(IsStage)];
    }

    public IReadOnlyList<TimelineRecord> Records { get; }

    /// <summary>The records of type <c>Stage</c>, in the timeline's order.</summary>
    public IReadOnlyList<TimelineRecord> Stages { get; }

    /// <summary>Every record under <paramref name="id"/>, at any depth.</summary>
    public IEnumerable<TimelineRecord> Descendants(Guid id)
    {
        foreach (var child in _children[id])
        {
            yield return child;
            foreach (var grandchild in Descendants(child.Id))
            {
                yield return grandchild;
            }
        }
    }

    /// <summary>
    /// The stage a record belongs to: its <c>Stage</c> ancestor; else, for a check outside every stage, the stage that it
    /// or one of its ancestors names. Null when neither says.
    /// </summary>
    public TimelineRecord? StageOf(TimelineRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var chain = WithAncestors(record);
        if (chain.Skip(1).FirstOrDefault(IsStage) is { } stage)
        {
            return stage;
        }

        return chain.Any(IsCheckRecord)
            ? Stages.FirstOrDefault(stage => chain.Any(r => Names(r, stage)))
            : null;
    }

    /// <summary>
    /// The job and phase records of a stage (<c>Job</c>, <c>Phase</c>), whichever way they are linked: under the stage by
    /// <c>parentId</c> at any depth, else outside every stage with an identifier (its own or an ancestor's) that starts
    /// with the stage's identifier and a dot (<c>deploy_prod.__default</c>, <c>deploy_prod.Deploy_web</c>), as Azure
    /// Pipelines names a stage's phases and jobs. How a stage that never started records its jobs is not documented.
    /// </summary>
    public IReadOnlyList<TimelineRecord> JobsOf(TimelineRecord stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        var under = Descendants(stage.Id).Where(IsJobOrPhase);
        var named = string.IsNullOrWhiteSpace(stage.Identifier)
            ? []
            : Records.Where(r => IsJobOrPhase(r) && !HasStageAncestor(r) && WithAncestors(r).Any(a =>
                a.Identifier?.StartsWith(stage.Identifier + ".", StringComparison.OrdinalIgnoreCase) == true));
        return [.. under.Concat(named).DistinctBy(r => r.Id)];
    }

    /// <summary>The checks of a stage (<c>Checkpoint</c> and <c>Checkpoint.*</c> records), whichever way they are linked.</summary>
    public IReadOnlyList<TimelineRecord> ChecksOf(TimelineRecord stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return [.. Records.Where(r => IsCheckRecord(r) && StageOf(r)?.Id == stage.Id)];
    }

    /// <summary>A <c>Job</c> record.</summary>
    public static bool IsJob(TimelineRecord record) => IsType(record, JobType);

    /// <summary>A job's steps: its <c>Task</c> records (by <c>parentId</c>), in no particular order.</summary>
    public IReadOnlyList<TimelineRecord> StepsOf(TimelineRecord job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return [.. _children[job.Id].Where(r => IsType(r, TaskType))];
    }

    /// <summary>A <c>Phase</c> record: what holds a stage's jobs (one per job in YAML, <c>__default</c> for a stage's own).</summary>
    public static bool IsPhase(TimelineRecord record) => IsType(record, PhaseType);

    /// <summary>A stage's check suite: a <c>Checkpoint</c> record.</summary>
    public static bool IsCheckSuite(TimelineRecord record) => IsType(record, CheckpointType);

    /// <summary>One check of a stage: a <c>Checkpoint.*</c> record (<c>Checkpoint.Approval</c>, ...).</summary>
    public static bool IsCheck(TimelineRecord record) =>
        record?.Type?.StartsWith(CheckpointType + ".", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>An approval check: a <c>Checkpoint.Approval</c> record, whose id is the approval's.</summary>
    public static bool IsApprovalCheck(TimelineRecord record) => IsType(record, ApprovalCheckType);

    /// <summary>The record and its ancestors by <c>parentId</c>, nearest first (a loop in the data ends it).</summary>
    public IReadOnlyList<TimelineRecord> WithAncestors(TimelineRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var chain = new List<TimelineRecord>();
        var seen = new HashSet<Guid>();
        var current = record;
        while (seen.Add(current.Id))
        {
            chain.Add(current);
            if (current.ParentId is not { } parent || !_byId.TryGetValue(parent, out var up))
            {
                break;
            }

            current = up;
        }

        return chain;
    }

    private static bool IsType(TimelineRecord? record, string type) =>
        string.Equals(record?.Type, type, StringComparison.OrdinalIgnoreCase);

    private static bool IsJobOrPhase(TimelineRecord record) => IsJob(record) || IsPhase(record);

    private bool HasStageAncestor(TimelineRecord record) => WithAncestors(record).Skip(1).Any(IsStage);

    private static bool IsStage(TimelineRecord record) => IsType(record, StageType);

    // A check suite or one of its checks.
    private static bool IsCheckRecord(TimelineRecord record) => IsCheckSuite(record) || IsCheck(record);

    private static bool Names(TimelineRecord record, TimelineRecord stage)
    {
        static bool Same(string? a, string? b) =>
            !string.IsNullOrWhiteSpace(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        return Same(record.Identifier, stage.Identifier)
            || Same(record.Identifier, stage.Name)
            || Same(record.Name, stage.Identifier)
            || Same(record.Name, stage.Name)
            || (!string.IsNullOrWhiteSpace(stage.Identifier)
                && record.Identifier?.StartsWith(stage.Identifier + ".", StringComparison.OrdinalIgnoreCase) == true);
    }
}
