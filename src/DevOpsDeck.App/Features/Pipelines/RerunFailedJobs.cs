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
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(run);
        return RunPipelineRules.DeployPipelines(connection.Profile.Deployments).Contains(run.PipelineId)
            && (!run.SourceBranch.StartsWith("refs/pull/", StringComparison.OrdinalIgnoreCase)
                || StagesThatRunAgain(run.Stages ?? []).Any(s => !PipelineRunRules.IsImplicitStage(s.RefName)
                    && connection.Profile.Targets.Any(t => t.Pipelines.Contains(run.PipelineId)
                        && string.Equals(t.Stage, s.RefName, StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary>
    /// The stages a rerun of the failed ones may run: the first failed stage and every one after it (Azure DevOps runs what
    /// depends on a stage again, and the timeline does not say what does).
    /// </summary>
    public static IEnumerable<StageSnapshot> StagesThatRunAgain(IReadOnlyList<StageSnapshot> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        return stages.OrderBy(s => s.Order).SkipWhile(s => s.Result != StageResult.Failed);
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
        Func<CancellationToken, Task>? check = deploys is { Problem: null, Targets.Count: > 0 } && readAgain is not null
            ? async ct => RequireSame(deploys, await readAgain(ct))
            : null;
        var request = CreateRequest(connection, run, refresh, check);
        return Deploys(connection, run) ? Guard(request, run, deploys ?? new RunDeploys([], "The deploy targets were not read.")) : request;
    }

    // What runs now is what the dialog said: else nothing is sent.
    private static void RequireSame(RunDeploys shown, RunDeploys now)
    {
        if (now.Problem is { } problem)
        {
            throw new ActionNotSentException($"Nothing was sent: what runs now where this run deploys could not be read again: {problem}");
        }

        var changed = now.Targets
            .Where(t => shown.Targets.FirstOrDefault(s => s.Target == t.Target) is not { } before || before.Now != t.Now || before.Age != t.Age)
            .Select(t => $"{t.Target} runs {t.Now} now")
            .ToList();
        if (changed.Count > 0)
        {
            throw new ActionNotSentException(
                $"Nothing was sent: what this run would replace changed since the dialog opened ({string.Join("; ", changed)}). Start the rerun again to see it compared.");
        }
    }

    // The deploy rules (DeployToTarget): what each target runs now and gets; on production Enter never confirms, and an
    // older version, or one that cannot be compared, takes the environment's name.
    private static ActionRequest Guard(ActionRequest request, PipelineRunSnapshot run, RunDeploys deploys)
    {
        if (deploys.Problem is not null || deploys.Targets.Count == 0)
        {
            var why = deploys.Problem is { } problem
                ? $"What runs now where this run deploys could not be read, so it could not be compared: {problem} It may put an older version back."
                : "None of the profile's deploy targets matches the stages that run again, so what they replace is not known. It may put an older version back.";
            return request with
            {
                Warning = why,
                IsDestructive = true,
                ConfirmsOnEnter = false,
                RequiredName = run.HasOnlyImplicitStage ? run.Pipeline : run.FailedStages[0].Name,
                RequiredNameOf = run.HasOnlyImplicitStage ? "pipeline" : "stage",
            };
        }

        var lines = deploys.Targets.Select(t =>
            $"{t.Target}{(t.IsProduction ? " (production)" : string.Empty)}: {t.Now} → {t.Deploys}{(t.After is { } stage ? $", if {stage} runs after it" : string.Empty)}");
        var warnings = deploys.Targets
            .Select(t => t.Age switch
            {
                RunDeployAge.Older => $"{t.Deploys} is older than what {t.Target} runs now, {t.Now}: this takes {t.Environment} back.",
                RunDeployAge.Unknown => $"{t.Deploys} could not be compared with what {t.Target} runs now, {t.Now}: it may be older.",
                _ => null,
            })
            .Concat(deploys.Targets.Select(t => t.NotAllowed).Distinct(StringComparer.Ordinal))
            .Concat(deploys.Targets.Select(t => t.InFlight is { } other ? $"{t.Target} has {other} already: this run deploys there as well." : null))
            .Concat((deploys.Unmatched ?? []).Select(s => $"{s} fits none of the profile's deploy targets, so what it replaces is not known. It may put an older version back."))
            .OfType<string>()
            .ToList();
        // A stage that fits no target beside one that does (a build, the tests) is only said: a name asked for too often is
        // typed without reading.
        var takesBack = deploys.Targets.Where(t => t.Age != RunDeployAge.NotOlder).ToList();
        var production = TypedNames.For(takesBack.Where(t => t.IsProduction).Select(t => t.Environment));
        return request with
        {
            Consequence = $"{request.Consequence}\n\n{string.Join('\n', lines)}",
            Warning = warnings.Count == 0 ? request.Warning : string.Join('\n', warnings),
            IsDestructive = request.IsDestructive || takesBack.Count > 0,
            ConfirmsOnEnter = !deploys.Targets.Any(t => t.IsProduction),
            RequiredName = production?.Text,
            RequiredNameOf = production?.Of ?? "environment",
        };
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
                    $"{sent}It is not known whether {stage} started: {RunPipelineRules.WhyNotKnown(ex)}. It may have. Look at the run before sending it again.{left}", ex)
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
            _ => $"the failed check {s.StoppedBy.CheckName}",
        })
        .Distinct());

    private static string Names(IReadOnlyList<StageSnapshot> stages) => WordText.Join([.. stages.Select(s => s.Name)]);
}
