using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Runs one chosen stage of a finished run again: its failed jobs, or all its jobs
/// (<c>PATCH {project}/_apis/build/builds/{id}/stages/{stageRefName}</c> with <c>{ "state": "retry", "forceRetryAllJobs":
/// false|true }</c>), sent once. What a stage can be asked is <see cref="StageRerunRules"/>'s.
/// </summary>
/// <remarks>
/// On a run of a deploy pipeline it has every rule of <see cref="RerunFailedJobs"/> (<see cref="RerunGuards"/>), for the
/// stage and for each that may run after it, also when the stage succeeded: an old run's stage puts its version back.
/// </remarks>
public static class RerunStage
{
    public static ActionAvailability Check(PipelineRunSnapshot run, string refName, StageRerunKind kind)
    {
        ArgumentNullException.ThrowIfNull(run);
        return StageRerunRules.Of(run, refName) switch
        {
            NoStageRerun no => ActionAvailability.Unavailable(no.Reason),
            StageRerunChoices choices => choices.Kinds.Contains(kind)
                ? ActionAvailability.Available
                : ActionAvailability.Unavailable($"{choices.Stage.Name} did not end in a way that allows this."),
        };
    }

    /// <summary>The dialog.</summary>
    /// <param name="connection">The run's connection.</param>
    /// <param name="run">A finished run.</param>
    /// <param name="stages">The one stage that runs again, and those that may run after it.</param>
    /// <param name="kind">What it is asked.</param>
    /// <param name="refresh">Runs once sent.</param>
    /// <param name="deploys">What the rerun deploys; null for a run that deploys: not read, and the dialog says so.</param>
    /// <param name="readAgain">Reads <paramref name="deploys"/> again at Confirm: when it says something else, nothing is sent.</param>
    /// <param name="readRun">
    /// Reads the run again right before the send, and ends it when the run is not as shown; what it gives is called once sent
    /// (<see cref="IDeployTargetSource.RequireSameRunAsync"/>).
    /// </param>
    public static ActionRequest Create(
        ActiveConnection connection,
        PipelineRunSnapshot run,
        StagesRunAgain stages,
        StageRerunKind kind,
        Action? refresh,
        RunDeploys? deploys = null,
        Func<CancellationToken, Task<RunDeploys>>? readAgain = null,
        Func<CancellationToken, Task<Action>>? readRun = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(stages);
        if (stages.Again is not [var stage] || !Check(run, stage.RefName, kind).CanRun)
        {
            throw new ArgumentException("The stage cannot be run again like this.", nameof(stages));
        }

        var guards = RerunGuards.Deploys(connection, run, stages) ? deploys ?? new RunDeploys.NotRead("The deploy targets were not read.") : null;
        var (title, confirm, sent) = kind switch
        {
            StageRerunKind.FailedJobs => ($"Rerun the failed jobs of {stage.Name}?", "Rerun failed jobs", $"Rerunning the failed jobs of {stage.Name} in {run.Name}."),
            StageRerunKind.WholeStage => ($"Rerun the whole stage {stage.Name}?", "Rerun the stage", $"Rerunning {stage.Name} in {run.Name}."),
            StageRerunKind.Retry => ($"Retry {stage.Name}?", "Retry stage", $"Retrying {stage.Name} in {run.Name}."),
        };
        var request = ActionRequest.ForWrite(
            title,
            string.Empty,
            WriteRequest.Json(
                connection.Http,
                "PATCH",
                BuildClient.StagePath(connection.Project, run.Id, stage.RefName),
                BuildClient.RetryStage(StageRerunRules.AllJobs(kind)),
                AdoJsonContext.Default.UpdateStageParameters),
            $"{run.Pipeline} · {run.RunName} · {PipelineRunRules.BranchText(run.SourceBranch, run.PullRequestId)}",
            confirm,
            async ct =>
            {
                // With nothing compared, the dialog said so and took the stage's name.
                if (guards is RunDeploys.Read { Targets.Count: > 0 } shown && readAgain is not null)
                {
                    RerunGuards.RequireSame(shown, await readAgain(ct));
                }

                var announce = readRun is null ? null : await readRun(ct);
                await SendAsync(connection, run, stage, kind, refresh, ct);
                announce?.Invoke();
            }) with
        {
            Facts = Facts(stage, stages, kind, guards),
            SuccessMessage = sent,
            Refresh = refresh,
        };
        return guards is null ? request : RerunGuards.Of(request, guards, stage.Name, "stage");
    }

    // What runs again, what may after it, and what each environment has and gets.
    private static IReadOnlyList<ActionFact> Facts(StageSnapshot stage, StagesRunAgain stages, StageRerunKind kind, RunDeploys? deploys)
    {
        IReadOnlyList<RunDeploy> targets = deploys is RunDeploys.Read read ? read.Targets : [];

        // Said of each target only where some are reached for sure: else the line above says it of all.
        var isMixed = targets.Any(t => t.After is null);
        return
        [
            new("Runs again", StageRerunRules.RunsAgain(stage, kind)),
            .. StageRerunRules.AsksAgain(stage, kind)
                ? [new ActionFact("Approval", "Asked for again: nothing of the stage runs until an approver approves")]
                : Array.Empty<ActionFact>(),
            .. stages.MayFollow.Count > 0
                ? [new ActionFact("May run after it", WordText.Join([.. stages.MayFollow.Select(s => s.Name)]))]
                : Array.Empty<ActionFact>(),
            .. targets.Select(t => new ActionFact(RerunGuards.Where(t), isMixed ? RerunGuards.Change(t) : $"{t.Now} → {t.Deploys}")),
        ];
    }

    private static async Task SendAsync(
        ActiveConnection connection, PipelineRunSnapshot run, StageSnapshot stage, StageRerunKind kind, Action? refresh, CancellationToken cancellationToken)
    {
        try
        {
            await connection.Builds.RetryStageAsync(connection.Project, run.Id, stage.RefName, StageRerunRules.AllJobs(kind), cancellationToken);
        }
        catch (AdoApiException ex) when (ex.WriteMayHaveArrived)
        {
            // Not sent again (AdoHttp.PatchOnceAsync): Azure DevOps may have started the stage before it failed.
            refresh?.Invoke();
            throw new ActionFailedException(
                $"It is not known whether the rerun of {stage.Name} started: {UnclearWrite.WhyNotKnown(ex)}. It may have. Look at the run before sending it again.", ex)
            { ReadAgain = true };
        }
    }
}
