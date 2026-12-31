namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>What a stage says of its time, from its jobs.</summary>
public static class StageTimes
{
    /// <summary>
    /// How long a stage ran, or has run, from its jobs: <c>3m 24s</c>, <c>1m 5s so far</c>; null where there is no time
    /// to say (not started, waiting for approval, skipped, or stopped by a check).
    /// </summary>
    public static string? StageTime(StageSnapshot stage, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(stage);
        var jobs = stage.Jobs ?? [];
        var started = jobs.Min(j => j.StartTime);
        var finished = stage.State == StageState.Completed ? jobs.Max(j => j.FinishTime) : null;
        return stage.AwaitingApproval || stage is { State: StageState.Completed, Result: StageResult.Skipped } || stage.StoppedBy is not null
            || started is null || stage.State != StageState.Running && finished is null
            ? null
            : PipelineRunRules.Duration(started, finished, now) + (finished is null ? " so far" : string.Empty);
    }

    /// <summary>
    /// The second line of a stage's box: the time, with the state's words before it where they say more; the words alone
    /// where there is no time.
    /// </summary>
    public static string StageBoxLine(StageSnapshot stage, DateTimeOffset now) =>
        StageTime(stage, now) is not { } time ? PipelineRunRules.StateText(stage)
        : stage.State == StageState.Running || stage.Result == StageResult.Succeeded ? time
        : $"{PipelineRunRules.StateText(stage)} · {time}";
}
