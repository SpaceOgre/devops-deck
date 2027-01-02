using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Reruns the failed jobs of a completed run: one <c>PATCH {project}/_apis/build/builds/{id}/stages/{stageRefName}</c>
/// with <c>{ "state": "retry", "forceRetryAllJobs": false }</c> per failed stage, in stage order. If one fails, the
/// rest are not sent and the result says which were. On a stage a check stopped (a rejected approval) the same request
/// retries the stage from its checks, so the dialog and the button (<see cref="Describe"/>) say so. Shortcut: R.
/// </summary>
/// <remarks>
/// On a run of a deploy pipeline it deploys that run's version again, whatever runs there now, so the dialog has the deploy
/// rules (<see cref="RunDeploys"/>, read when it opens: <see cref="RerunStarter"/>).
/// </remarks>
public static class RerunFailedJobs
{
    public static ActionAvailability Check(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.IsActive)
        {
            return ActionAvailability.Unavailable("The run has not finished; its failed jobs can be rerun once it has.");
        }

        if (run.Stages is null)
        {
            return ActionAvailability.Unavailable("The run's stages are not loaded yet.");
        }

        return run.FailedStages.Count == 0
            ? ActionAvailability.Unavailable(run.HasOnlyImplicitStage ? "Nothing in this run failed." : "No stage of this run failed.")
            : ActionAvailability.Available;
    }

    /// <summary>
    /// Whether a rerun of <paramref name="run"/> can deploy, so it has the deploy rules: a run of one of the profile's
    /// deploy pipelines. One that validates a pull request only when a stage that runs again deploys a target of the
    /// profile: its other stages build and test (as do the jobs of a pipeline without stages).
    /// </summary>
    public static bool Deploys(ActiveConnection connection, PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return RerunGuards.Deploys(connection, run, StagesRunAgain.OfFailed(run.Stages ?? []));
    }

    /// <summary>The dialog for <paramref name="run"/>.</summary>
    /// <param name="connection">The active connection.</param>
    /// <param name="run">A completed run with a failed stage.</param>
    /// <param name="refresh">Runs once sent.</param>
    /// <param name="deploys">What the rerun deploys; null for a run that <see cref="Deploys"/>: not read, and the dialog says so.</param>
    /// <param name="readAgain">Reads <paramref name="deploys"/> again at Confirm: when it says something else, nothing is sent.</param>
    public static ActionRequest Create(
        ActiveConnection connection,
        PipelineRunSnapshot run,
        Action? refresh,
        RunDeploys? deploys = null,
        Func<CancellationToken, Task<RunDeploys>>? readAgain = null)
    {
        // What was compared when the dialog opened; with nothing compared, the dialog said so and took the stage's name.
        Func<CancellationToken, Task>? check = deploys is RunDeploys.Read { Targets.Count: > 0 } shown && readAgain is not null
            ? async ct => RerunGuards.RequireSame(shown, await readAgain(ct))
            : null;
        var request = CreateRequest(connection, run, refresh, check);
        return Deploys(connection, run) ? Guard(request, run, deploys ?? new RunDeploys.NotRead("The deploy targets were not read.")) : request;
    }

    // The deploy rules, with a line per target under what runs again.
    private static ActionRequest Guard(ActionRequest request, PipelineRunSnapshot run, RunDeploys deploys)
    {
        // What may follow is every later stage here, not what waits for these: nothing is said of those that fit no target.
        deploys = deploys is RunDeploys.Read known ? known with { UnmatchedAfter = [] } : deploys;
        var guarded = run.HasOnlyImplicitStage
            ? RerunGuards.Of(request, deploys, run.Pipeline, "pipeline")
            : RerunGuards.Of(request, deploys, run.FailedStages[0].Name, "stage");
        return deploys is RunDeploys.Read { Targets: { Count: > 0 } targets }
            ? guarded with { Consequence = $"{request.Consequence}\n\n{string.Join('\n', targets.Select(t => $"{RerunGuards.Where(t)}: {RerunGuards.Change(t)}"))}" }
            : guarded;
    }

    private static ActionRequest CreateRequest(ActiveConnection connection, PipelineRunSnapshot run, Action? refresh, Func<CancellationToken, Task>? check)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(run);
        var stages = run.FailedStages;
        if (stages.Count == 0)
        {
            throw new ArgumentException("The run has no failed stage.", nameof(run));
        }

        var requests = stages
            .Select(s => WriteRequest.Json(connection.Http, "PATCH", BuildClient.StagePath(connection.Project, run.Id, s.RefName), BuildClient.RetryStageBody, AdoJsonContext.Default.UpdateStageParameters))
            .ToList();
        if (run.HasOnlyImplicitStage)
        {
            return CreateForJobs(run, stages[0], requests, refresh, connection, check);
        }

        var names = Names(stages);
        var subject = $"{run.Pipeline} · {run.RunName} · {PipelineRunRules.BranchText(run.SourceBranch, run.PullRequestId)}";
        var stopped = stages.Where(s => s.StoppedBy is not null).ToList();
        if (stopped.Count > 0)
        {
            // A stage a check stopped never ran its jobs: retrying it runs it again from its checks.
            var approvals = stopped.Any(s => s.StoppedBy!.Outcome != StageCheckOutcome.CheckFailed)
                ? " Its approval is asked for again: nothing deploys until an approver approves."
                : string.Empty;
            var rest = stopped.Count == stages.Count
                ? string.Empty
                : $" The failed jobs of {Names([.. stages.Except(stopped)])} run again too.";
            return ActionRequest.ForWrites(
                $"Retry {Names(stopped)} of {run.Name}?",
                $"{Names(stopped)} runs again from its checks ({Reasons(stopped)} stopped it before its jobs ran).{approvals} The stages after it run once it passes.{rest}",
                requests,
                subject,
                stopped.Count == 1 ? "Retry the stage" : "Retry the stages",
                ct => SendAsync(connection, run, stages, refresh, check, ct)) with
            {
                SuccessMessage = $"Retrying {names} in {run.Name}.",
                Refresh = refresh,
            };
        }

        return ActionRequest.ForWrites(
            $"Rerun the failed jobs of {run.Name}?",
            stages.Count == 1
                ? $"The failed jobs of the stage {names} run again; jobs that succeeded are kept, and the stages after it run once it passes."
                : $"The failed jobs of the stages {names} run again, one request per stage in this order; jobs that succeeded are kept.",
            requests,
            subject,
            "Rerun failed jobs",
            ct => SendAsync(connection, run, stages, refresh, check, ct)) with
        {
            SuccessMessage = $"Rerunning the failed jobs of {names} in {run.Name}.",
            Refresh = refresh,
        };
    }

    // A run whose only stage is the implicit one (a pipeline whose YAML has no stages): the same request to that stage,
    // worded by the run's jobs, since the stage is never shown.
    private static ActionRequest CreateForJobs(
        PipelineRunSnapshot run, StageSnapshot stage, IReadOnlyList<WriteRequest> requests, Action? refresh, ActiveConnection connection, Func<CancellationToken, Task>? check)
    {
        var subject = $"{run.Pipeline} · {run.RunName} · {PipelineRunRules.BranchText(run.SourceBranch, run.PullRequestId)}";
        IReadOnlyList<StageSnapshot> stages = [stage];
        if (stage.StoppedBy is not null)
        {
            var approval = stage.StoppedBy.Outcome != StageCheckOutcome.CheckFailed
                ? " Its approval is asked for again: nothing deploys until an approver approves."
                : string.Empty;
            return ActionRequest.ForWrites(
                $"Retry {run.Name}?",
                $"The run's jobs run again from their checks ({Reasons(stages)} stopped them before they ran).{approval}",
                requests,
                subject,
                "Retry the jobs",
                ct => SendAsync(connection, run, stages, refresh, check, ct)) with
            {
                SuccessMessage = $"Retrying the jobs of {run.Name}.",
                Refresh = refresh,
            };
        }

        var failed = stage.FailedJobs.Select(j => j.Name).ToList();
        var which = failed.Count switch
        {
            0 => "The failed jobs run again",
            1 => $"The failed job {failed[0]} runs again",
            _ => $"The failed jobs {WordText.Join(failed)} run again",
        };
        return ActionRequest.ForWrites(
            $"Rerun the failed jobs of {run.Name}?",
            $"{which}; jobs that succeeded are kept.",
            requests,
            subject,
            "Rerun failed jobs",
            ct => SendAsync(connection, run, stages, refresh, check, ct)) with
        {
            SuccessMessage = $"Rerunning the failed jobs of {run.Name}.",
            Refresh = refresh,
        };
    }

    private static async Task SendAsync(
        ActiveConnection connection,
        PipelineRunSnapshot run,
        IReadOnlyList<StageSnapshot> stages,
        Action? refresh,
        Func<CancellationToken, Task>? check,
        CancellationToken cancellationToken)
    {
        if (check is not null)
        {
            await check(cancellationToken);
        }

        for (var i = 0; i < stages.Count; i++)
        {
            try
            {
                await connection.Builds.RetryStageAsync(connection.Project, run.Id, stages[i].RefName, cancellationToken);
            }
            catch (AdoApiException ex) when (ex.WriteMayHaveArrived)
            {
                // Not sent again (AdoHttp.PatchOnceAsync): Azure DevOps may have started the stage before it failed.
                refresh?.Invoke();
                var stage = run.HasOnlyImplicitStage ? "the rerun" : $"the rerun of {stages[i].Name}";
                var sent = i == 0 ? string.Empty : $"Rerunning {Names([.. stages.Take(i)])} was sent. ";
                var left = i + 1 == stages.Count ? string.Empty : $" Not sent: {Names([.. stages.Skip(i + 1)])}.";
                throw new ActionFailedException(
                    $"{sent}It is not known whether {stage} started: {UnclearWrite.WhyNotKnown(ex)}. It may have. Look at the run before sending it again.{left}", ex)
                { ReadAgain = true, PartWay = i > 0 };
            }
            catch (AdoApiException ex) when (i > 0)
            {
                // Some stages were sent: say which, and refresh, since the run changed.
                refresh?.Invoke();
                var notSent = stages.Skip(i + 1).ToList();
                var rest = notSent.Count == 0 ? string.Empty : $" Not sent: {Names(notSent)}.";
                throw new ActionFailedException(
                    $"Rerunning {Names([.. stages.Take(i)])} was sent; {stages[i].Name} failed: {ex.Message}{rest}", ex)
                { PartWay = true };
            }
        }
    }

    /// <summary>The action's wording for <paramref name="run"/>: retrying a stage a check stopped, or rerunning failed jobs.</summary>
    public static ActionDescriptor Describe(PipelineRunSnapshot? run) =>
        run?.FailedStages.Any(s => s.StoppedBy is not null) != true ? PipelineActions.RerunFailedJobs
        : run.HasOnlyImplicitStage ? PipelineActions.RetryJobs
        : PipelineActions.RetryStage;

    private static string Reasons(IReadOnlyList<StageSnapshot> stages) => string.Join(" and ", stages
        .Select(s => s.StoppedBy!.Outcome switch
        {
            StageCheckOutcome.ApprovalRejected => "a rejected approval",
            StageCheckOutcome.ApprovalTimedOut => "an approval that timed out",
            StageCheckOutcome.CheckFailed => $"the failed check {s.StoppedBy.CheckName}",
        })
        .Distinct());

    private static string Names(IReadOnlyList<StageSnapshot> stages) => WordText.Join([.. stages.Select(s => s.Name)]);
}
