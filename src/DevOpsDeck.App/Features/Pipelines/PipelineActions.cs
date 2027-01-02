using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The pipeline run actions, named once: <see cref="PipelineRunDetailViewModel.StartAction"/>, the palette, the keys
/// (<see cref="PipelineKeyboard"/>) and the detail pane's buttons read them. The order is the palette's.
/// </summary>
public static class PipelineActions
{
    /// <summary>R: reruns the failed jobs of every failed stage.</summary>
    public static ActionDescriptor RerunFailedJobs { get; } =
        new("rerun-failed", "Pipeline run: rerun failed jobs", "Rerun failed jobs", "R") { Icon = "Icon.Refresh", Main = 1 };

    /// <summary>
    /// R on a run a check stopped (a rejected or timed-out approval): the same request as <see cref="RerunFailedJobs"/>,
    /// worded for what it does there: the stage runs again from its checks, so its approval is asked for again.
    /// </summary>
    public static ActionDescriptor RetryStage { get; } =
        new("rerun-failed", "Pipeline run: retry the stopped stage", "Retry stage", "R")
        {
            ToolTipLabel = "Retry the stage: its checks run again, so its approval is asked for again",
            Icon = "Icon.Refresh",
            Main = 1,
        };

    /// <summary>
    /// <see cref="RetryStage"/> on a run whose only stage is the implicit one (a pipeline without stages): the same request,
    /// worded for the jobs, as the app never names that stage. Not in <see cref="All"/> (the same name).
    /// </summary>
    public static ActionDescriptor RetryJobs { get; } =
        new("rerun-failed", "Pipeline run: retry the stopped jobs", "Retry jobs", "R")
        {
            ToolTipLabel = "Retry the jobs: their checks run again, so the approval is asked for again",
            Icon = "Icon.Refresh",
            Main = 1,
        };

    /// <summary>
    /// One stage's failed jobs again, or a stage a check stopped (the same request): in the stage's own menu
    /// (<see cref="StageRerunMenus"/>). Not in <see cref="All"/>: it acts on a stage. No key.
    /// </summary>
    public static ActionDescriptor RerunStageFailed { get; } =
        new("rerun-stage-failed", "Stage: rerun failed jobs", "Rerun failed jobs", string.Empty) { Icon = "Icon.Refresh" };

    /// <summary>One stage again with all its jobs, also one that succeeded: in the stage's own menu.</summary>
    public static ActionDescriptor RerunWholeStage { get; } =
        new("rerun-stage", "Stage: rerun the whole stage", "Rerun the whole stage", string.Empty) { Icon = "Icon.Refresh" };

    /// <summary>Shift+X: cancels a run that has not finished (a danger action).</summary>
    public static ActionDescriptor Cancel { get; } = new("cancel-run", "Pipeline run: cancel", "Cancel run", "Shift+X") { Icon = "Icon.Neutral", Main = 3 };

    /// <summary>
    /// Run new…: queues a new run of the run's pipeline at a branch, after a dry run and a confirm (<see cref="RunPipeline"/>).
    /// No key: it starts a build.
    /// </summary>
    public static ActionDescriptor RunNew { get; } =
        new("run-new", "Pipeline run: run new…", "Run new…", string.Empty) { ToolTipLabel = "Run the pipeline again at a branch: opens the dialog, sends nothing yet", Icon = "Icon.Play", Main = 2 };

    /// <summary>New tag…: the dialog on the run's commit and branch (<see cref="TagPipelineRun"/>). No key: it may start a deployment.</summary>
    public static ActionDescriptor NewTag { get; } = NewGitTag.On("Pipeline run", "the commit it built");

    public static ActionDescriptor Open { get; } =
        new("open", "Pipeline run: open in browser", "Open in browser", "O") { ToolTipLabel = "Open in the browser", Icon = "Icon.External" };

    public static ActionDescriptor CopyId { get; } = CopyActions.Id("Pipeline run", "the run's build id");

    public static ActionDescriptor CopyLink { get; } = CopyActions.Link("Pipeline run", "the run's results");

    /// <summary>Every action, in the palette's order.</summary>
    public static IReadOnlyList<ActionDescriptor> All { get; } = [RerunFailedJobs, Cancel, RunNew, NewTag, Open, CopyId, CopyLink];
}
