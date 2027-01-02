using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// A stage in the detail pane: its dot, name, state in words and its failed jobs; for a stage a check stopped, what
/// stopped it, the approvers' answers and the jobs that did not run.
/// </summary>
/// <param name="Name">The stage's name.</param>
/// <param name="Status">Its dot.</param>
/// <param name="State">Its state and result in words.</param>
/// <param name="FailedJobs">Its failed jobs with their first error.</param>
public sealed record StageRow(string Name, StatusKind Status, string State, IReadOnlyList<FailedJobRow> FailedJobs)
{
    /// <summary>
    /// What stopped it, when its approvers do not say so: <c>Approval timed out · 12 Dec 09:00: …</c>,
    /// <c>Check failed: Business hours</c>, or a rejection whose rejecting approver is not among the steps; else null.
    /// </summary>
    public string? StoppedLine { get; init; }

    /// <summary>
    /// The approval's approvers with their answers, the one who rejected first (<see cref="PipelineRunRules.ApproverRows"/>).
    /// </summary>
    public IReadOnlyList<ApproverRow> Approvers { get; init; } = [];

    /// <summary>A check stopped it: the block under the stage shows.</summary>
    public bool IsStopped { get; init; }

    /// <summary>The jobs that never ran because a check stopped the stage.</summary>
    public IReadOnlyList<string> NotRunJobs { get; init; } = [];

    /// <summary>Its row of the lanes while the list shows lines at its left, else null.</summary>
    public StageLaneRow? Lane { get; init; }

    /// <summary>How many lanes the list shows; 0 for none.</summary>
    public int Lanes { get; init; }

    /// <summary>What it waits for in words, where the lines and the row above do not say it, else null.</summary>
    public string? After { get; init; }

    /// <summary>Its reference name: what the picture's box names it by.</summary>
    public string RefName { get; init; } = string.Empty;

    /// <summary>It can be run again: its row keeps room for the Rerun button.</summary>
    public bool CanRerun { get; init; }

    /// <summary>What changes on the row without a new one: whether it is the chosen stage.</summary>
    public StageHead? Head { get; init; }

    public bool HasLane => Lane is not null;

    /// <summary>The row as without the picture: its status and name on one line.</summary>
    public bool ShowsListRow => !IsImplicit && !HasLane;

    public bool HasAfterLine => After is not null && !HasLane;

    /// <summary>The words under the name in the lanes' row: the state, and what it waits for.</summary>
    public string Under => After is null ? State : $"{State} · {After}";

    public bool HasFailedJobs => FailedJobs.Count > 0;

    public bool HasStoppedLine => StoppedLine is not null;

    public bool HasApprovers => Approvers.Count > 0;

    public bool HasNotRunJobs => NotRunJobs.Count > 0;

    /// <summary>For a stopped stage whose jobs the timeline does not hold, the line that says so; else null.</summary>
    public string? NoJobsLine { get; init; }

    public bool HasNoJobsLine => NoJobsLine is not null;

    /// <summary>
    /// For a failed stage nothing explains, why the app cannot tell (<see cref="PipelineRunRules.UnexplainedLine"/>); else null.
    /// </summary>
    public string? UnexplainedLine { get; init; }

    public bool HasUnexplainedLine => UnexplainedLine is not null;

    /// <summary>
    /// The run pane's jobs shown at once (<see cref="PipelineRunRules.SplitJobs"/>: failed first, running, with issues,
    /// cancelled); each opens its steps and log. Empty in a snapshot cached before jobs were kept.
    /// </summary>
    public IReadOnlyList<JobRow> Jobs { get; init; } = [];

    /// <summary>The stage's other jobs behind one collapsed line (<c>3 jobs succeeded</c>), or null when there are none.</summary>
    public MoreJobsRow? MoreJobs { get; init; }

    public bool HasJobs => Jobs.Count > 0;

    /// <summary>The approval the stage waits for, as a link (opens it beside), or null.</summary>
    public ItemLinkRow? Approval { get; init; }

    public bool HasApproval => Approval is not null;

    public bool HasMoreJobs => MoreJobs is not null;

    /// <summary>The failed jobs show without opening (a stage whose jobs the timeline did not list, as in the approval pane).</summary>
    public bool ShowsFailedJobsOnly => HasFailedJobs && !KnowsJobs;

    /// <summary>Whether the timeline listed the stage's jobs (else the failed jobs show as before, without opening).</summary>
    public bool KnowsJobs { get; init; }

    /// <summary>
    /// The implicit stage of a pipeline whose YAML has no stages (<see cref="StageSnapshot.IsImplicit"/>): its own line is
    /// not shown and its jobs are not indented, so the pane lists the jobs directly.
    /// </summary>
    public bool IsImplicit { get; init; }

    /// <summary>
    /// How many jobs it lists as rows (when the timeline listed them; else its failed ones): the Jobs section's count, so
    /// it matches the rows under it (a stopped stage's jobs that never ran are its "did not run" list, not counted).
    /// </summary>
    public int JobCount { get; init; }

    /// <summary>The detail pane's row for a stage, with job durations to <paramref name="now"/> while they run.</summary>
    public static StageRow From(StageSnapshot stage, DateTimeOffset now, Guid? project = null) => Make(stage, now, project);

    /// <summary>The detail pane's row for a stage.</summary>
    public static StageRow From(StageSnapshot stage, Guid? project = null) => Make(stage, null, project);

    private static StageRow Make(StageSnapshot stage, DateTimeOffset? now, Guid? project)
    {
        ArgumentNullException.ThrowIfNull(stage);
        var check = stage.StoppedBy;
        // A rejection is told by the approver list itself, its rejecting approver first with their time and comment.
        var (shown, others) = PipelineRunRules.SplitJobs(stage);
        var toldByApprovers = check is { Outcome: StageCheckOutcome.ApprovalRejected }
            && check.Approvers.Any(a => a.Status == ApproverStatus.Rejected);
        // The implicit stage is never named: its jobs' log header shows the job alone, its approval says what waits.
        var shownName = stage.IsImplicit ? string.Empty : stage.Name;
        return new StageRow(
            stage.Name,
            PipelineRunRules.Status(stage),
            PipelineRunRules.StateText(stage),
            [.. stage.FailedJobs.Select(j => new FailedJobRow(j.Name, j.Error ?? "It logged no error message; open the run for its log."))])
        {
            RefName = stage.RefName,
            IsStopped = check is not null,
            StoppedLine = check is null || toldByApprovers ? null : PipelineRunRules.StoppedLine(check),
            Approvers = check is null ? [] : PipelineRunRules.ApproverRows(check.Approvers),
            NotRunJobs = stage.NotRunJobs ?? [],
            NoJobsLine = check is not null && stage.NoJobsRecorded
                ? stage.IsImplicit ? PipelineRunRules.NoJobsRecordedImplicitLine : PipelineRunRules.NoJobsRecordedLine
                : null,
            UnexplainedLine = stage.Unexplained is { } unexplained ? PipelineRunRules.UnexplainedLine(unexplained) : null,
            Jobs = [.. shown.Select(j => new JobRow(j, shownName, now))],
            MoreJobs = others.Count > 0 ? new MoreJobsRow(stage.RefName, [.. others.Select(j => new JobRow(j, shownName, now))]) : null,
            KnowsJobs = stage.Jobs is not null,
            IsImplicit = stage.IsImplicit,
            // The jobs listed as rows (a stopped stage's jobs that never ran are in its "did not run" list instead).
            JobCount = stage.Jobs is null ? stage.FailedJobs.Count : shown.Count + others.Count,
            Approval = stage.WaitingApprovalId is { } approval
                ? new ItemLinkRow(
                    ApprovalItemTab.RefOf(approval, project), KindIcons.Approval, "Approval", stage.IsImplicit ? "waiting before the jobs run" : $"waiting at {stage.Name}")
                : null,
        };
    }
}

/// <summary>The line of a stage in the list, kept while the same run is shown.</summary>
public sealed partial class StageHead : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    /// <summary>Its box is the chosen one.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial bool IsChosen { get; set; }
}

/// <summary>A failed job under its stage, with its first error as plain text.</summary>
/// <param name="Name">The job's name.</param>
/// <param name="Error">The first error, or a line saying it logged none.</param>
public sealed record FailedJobRow(string Name, string Error);
