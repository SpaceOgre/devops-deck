using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>A row the run pane's link cursor walks (a job, a stage's collapsed jobs, a step): it shows when the cursor is on it.</summary>
public interface ICursorRow
{
    /// <summary>What identifies the row across refreshes (the record id).</summary>
    string Key { get; }

    /// <summary>The cursor is on it: drawn with the <c>link-cursor</c> class.</summary>
    bool IsCursor { get; set; }
}

/// <summary>One job under its stage in the run pane: a click (or Enter on it) opens its steps and log.</summary>
public sealed partial class JobRow : ObservableObject, ICursorRow
{
    public JobRow(JobSnapshot job, string stageName, DateTimeOffset? now)
    {
        Job = job ?? throw new ArgumentNullException(nameof(job));
        StageName = stageName ?? throw new ArgumentNullException(nameof(stageName));
        Status = PipelineRunRules.JobStatus(job.State, job.Result);
        State = PipelineRunRules.JobStateLine(job.State, job.Result, job.StartTime, job.FinishTime, now);
        Error = job.Result == StageResult.Failed ? job.Error ?? "It logged no error message; open it for its log." : null;
    }

    public JobSnapshot Job { get; }

    /// <summary>The stage it belongs to, for the log's header; empty for the implicit stage, which is never shown.</summary>
    public string StageName { get; }

    public string Key => Job.Id.ToString("N");

    public string Name => Job.Name;

    public StatusKind Status { get; }

    /// <summary>Its state and how long it ran: <c>failed · 3m 12s</c>.</summary>
    public string State { get; }

    /// <summary>A failed job's first error, as plain text; null otherwise.</summary>
    public string? Error { get; }

    public bool HasError => Error is not null;

    [ObservableProperty]
    public partial bool IsCursor { get; set; }
}

/// <summary>A stage's jobs that need no look (succeeded, skipped, not started), behind one line that opens them.</summary>
public sealed partial class MoreJobsRow : ObservableObject, ICursorRow
{
    public MoreJobsRow(string stageKey, IReadOnlyList<JobRow> jobs)
    {
        Key = "more:" + (stageKey ?? throw new ArgumentNullException(nameof(stageKey)));
        Jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
        Text = PipelineRunRules.OtherJobsLine([.. jobs.Select(j => j.Job)]);
    }

    public string Key { get; }

    public IReadOnlyList<JobRow> Jobs { get; }

    /// <summary><c>3 jobs succeeded</c>, or <c>3 more jobs: 2 succeeded, 1 not started</c>.</summary>
    public string Text { get; }

    /// <summary>Its jobs are listed under the line.</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsCursor { get; set; }
}

/// <summary>One step of the open job: its dot, name, state and duration; Enter or a click shows its log.</summary>
public sealed partial class StepRow : ObservableObject, ICursorRow
{
    public StepRow(StepSnapshot step, DateTimeOffset? now, bool nested = false)
    {
        Update(step, now, nested);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(HasLog), nameof(ToolTip))]
    public partial StepSnapshot Step { get; private set; }

    /// <summary>Its step's id: the same row through a refresh.</summary>
    public string Key => Step.Id.ToString("N");

    public string Name => Step.Name;

    [ObservableProperty]
    public partial StatusKind Status { get; private set; }

    [ObservableProperty]
    public partial string State { get; private set; } = string.Empty;

    /// <summary>The step has a log to show.</summary>
    public bool HasLog => Step.LogId is not null;

    /// <summary>Its tooltip: its whole name (the column trims it) and what a click does.</summary>
    public string ToolTip => $"{Name}: show its log (Enter)";

    /// <summary>Under its job in the steps column (indented one level more when the job is under a stage's name).</summary>
    [ObservableProperty]
    public partial bool IsNested { get; private set; }

    /// <summary>Its log is the one shown.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsCursor { get; set; }

    /// <summary>Takes the step's new state in place (a refresh), so its row, its focus and the column's scroll stay.</summary>
    public void Update(StepSnapshot step, DateTimeOffset? now, bool nested)
    {
        Step = step ?? throw new ArgumentNullException(nameof(step));
        Status = PipelineRunRules.JobStatus(step.State, step.Result);
        State = PipelineRunRules.JobStateLine(step.State, step.Result, step.StartTime, step.FinishTime, now);
        IsNested = nested;
    }
}

/// <summary>
/// A link of the run pane to another item, walked by its link cursor with the jobs: the pull request a pull request run
/// validates (above the stages), and the approval a stage waits for (under the stage). A click or Enter opens it beside;
/// Ctrl+click or Shift+Enter opens the run's results page, which shows both (the pane cannot build the pull request's
/// address: the run does not say its repository).
/// </summary>
public sealed partial class ItemLinkRow(Shared.Items.ItemRef itemRef, string iconKey, string label, string note) : ObservableObject, ICursorRow
{
    /// <summary>The item it opens.</summary>
    public Shared.Items.ItemRef Ref { get; } = itemRef;

    /// <summary>The kind's icon.</summary>
    public string IconKey { get; } = iconKey;

    /// <summary>What it is: <c>!4821</c>, <c>Approval</c>.</summary>
    public string Label { get; } = label;

    /// <summary>What it is to the run: <c>validated by this run</c>, <c>waiting at Deploy to Prod</c>.</summary>
    public string Note { get; } = note;

    public string Key => Ref.ToString();

    public string ToolTip => $"{Label}: {Note}. Opens beside; Ctrl+click opens the run in the browser.";

    [ObservableProperty]
    public partial bool IsCursor { get; set; }
}

/// <summary>A stage's name in an open job's steps column, above its jobs; only when the run has more than one stage.</summary>
/// <param name="Key">Its place in the column (<c>stage:2:Deploy</c>): the same row through a refresh.</param>
/// <param name="Name">The stage's name.</param>
public sealed record LogStageRow(string Key, string Name);

/// <summary>
/// A job in an open job's steps column: the open one heads its steps; any other opens a click (or Enter on it) away, at
/// the step it opens at. Its own row, not the stages' <see cref="JobRow"/>, so the two cursors never mark each other's.
/// </summary>
public sealed partial class LogJobRow : ObservableObject, ICursorRow
{
    public LogJobRow(JobRow job, bool isOpen, bool nested)
    {
        Update(job, isOpen, nested);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Status), nameof(State), nameof(ToolTip))]
    public partial JobRow Job { get; private set; }

    /// <summary>Its job's id: the same row through a refresh, and when another job opens.</summary>
    public string Key => "job:" + Job.Key;

    public string Name => Job.Name;

    public StatusKind Status => Job.Status;

    /// <summary>Its state and how long it ran: <c>failed · 3m 12s</c>.</summary>
    public string State => Job.State;

    /// <summary>The open job: its steps are listed under it, and it is not on the cursor.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    public partial bool IsOpen { get; private set; }

    /// <summary>Under a stage's name (the run has more than one stage): indented.</summary>
    [ObservableProperty]
    public partial bool IsNested { get; private set; }

    /// <summary>Its tooltip: what a click does.</summary>
    public string ToolTip => IsOpen ? $"{Name}: its steps are listed below" : $"Open {Name}'s steps and log (Enter)";

    [ObservableProperty]
    public partial bool IsCursor { get; set; }

    /// <summary>The open job while it shows no step: then it is the column's one highlighted row.</summary>
    [ObservableProperty]
    public partial bool IsMarked { get; set; }

    /// <summary>Takes the job's new state in place (a refresh, another job opened).</summary>
    public void Update(JobRow job, bool isOpen, bool nested)
    {
        Job = job ?? throw new ArgumentNullException(nameof(job));
        IsOpen = isOpen;
        IsNested = nested;
    }
}
