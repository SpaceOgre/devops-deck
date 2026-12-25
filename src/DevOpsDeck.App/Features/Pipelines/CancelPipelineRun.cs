using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Cancels a run that has not finished: <c>PATCH {project}/_apis/build/builds/{id}</c> with
/// <c>{ "status": "cancelling" }</c>. A danger action. Shortcut: Shift+X.
/// </summary>
public static class CancelPipelineRun
{
    public static ActionAvailability Check(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.State switch
        {
            RunState.Queued or RunState.Running or RunState.Postponed => ActionAvailability.Available,
            RunState.Cancelling => ActionAvailability.Unavailable("It is already being cancelled."),
            RunState.Completed => ActionAvailability.Unavailable("It has finished; only a run in progress or not started can be cancelled."),
            RunState.Unknown => ActionAvailability.Unavailable("Its status is one the app does not know; open it in the browser to cancel it."),
        };
    }

    public static ActionRequest Create(ActiveConnection connection, PipelineRunSnapshot run, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(run);
        // A run without stages (only the implicit one) is said in jobs: the app never names that stage.
        var parts = run.HasOnlyImplicitStage ? "jobs" : "stages";
        var what = run.State == RunState.Running
            ? $"The job in progress is stopped and the run's remaining {parts} do not run."
            : $"It never starts: none of its {parts} run.";
        return ActionRequest.ForWrite(
            $"Cancel {run.Name}?",
            $"{what} A cancelled run cannot be resumed, only run again.",
            WriteRequest.Json(connection.Http, "PATCH", BuildClient.BuildPath(connection.Project, run.Id), BuildClient.CancelBody, AdoJsonContext.Default.BuildStatusUpdate),
            $"{run.Pipeline} · {run.RunName} · {PipelineRunRules.BranchText(run.SourceBranch, run.PullRequestId)}",
            "Cancel the run",
            async ct => await connection.Builds.CancelAsync(connection.Project, run.Id, ct)) with
        {
            IsDestructive = true,
            SuccessMessage = $"Cancelling {run.Name}.",
            Refresh = refresh,
        };
    }
}
