using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>What one stage of a finished run can be asked to run again.</summary>
public enum StageRerunKind
{
    /// <summary>Its failed jobs, and the jobs of it that wait for them; what succeeded is kept.</summary>
    FailedJobs,

    /// <summary>All its jobs.</summary>
    WholeStage,

    /// <summary>A stage a check stopped before its jobs ran: it runs from its checks, so an approval is asked for again.</summary>
    Retry,
}

/// <summary>What a stage can be asked: at least one thing, in the order a menu has them.</summary>
public sealed record StageRerunChoices(StageSnapshot Stage, IReadOnlyList<StageRerunKind> Kinds);

/// <summary>The stage cannot be run again from here.</summary>
/// <param name="Reason">Why, as a sentence.</param>
public sealed record NoStageRerun(string Reason);

/// <summary>Whether and how a stage can be run again.</summary>
public union StageReruns(StageRerunChoices, NoStageRerun);

/// <summary>
/// The stages a rerun reaches: those it runs again for sure, and those that may run after them. Every deploy guard is given
/// this, so a stage that succeeded is looked at as one that failed is.
/// </summary>
/// <param name="Again">Run again, in the run's order.</param>
/// <param name="MayFollow">May run again after them: never said as certain, always counted as reached.</param>
public sealed record StagesRunAgain(IReadOnlyList<StageSnapshot> Again, IReadOnlyList<StageSnapshot> MayFollow)
{
    /// <summary>Both, in the run's order.</summary>
    public IEnumerable<StageSnapshot> Reached => Again.Concat(MayFollow).OrderBy(s => s.Order);

    /// <summary>Whether <paramref name="stage"/> is one that only may run again.</summary>
    public bool OnlyMay(StageSnapshot stage) => !Again.Contains(stage);

    /// <summary>A rerun of every failed stage: each of them, and every other stage after the first.</summary>
    public static StagesRunAgain OfFailed(IReadOnlyList<StageSnapshot> stages)
    {
        var reached = PipelineRunRules.StagesThatRunAgain(stages).ToList();
        return new StagesRunAgain([.. reached.Where(s => s.Result == StageResult.Failed)], [.. reached.Where(s => s.Result != StageResult.Failed)]);
    }

    /// <summary>
    /// A rerun of <paramref name="stage"/> alone: what waits for it, directly or through others, may run after it. Without
    /// what the run's YAML says, or when that does not fit the run's stages, every later stage may.
    /// </summary>
    /// <param name="stages">The run's stages.</param>
    /// <param name="declared">Which stage waits for which, as the run's YAML says; null when that is not known.</param>
    public static StagesRunAgain Of(StageSnapshot stage, IReadOnlyList<StageSnapshot> stages, DeclaredStages? declared)
    {
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(stages);
        var at = stages.ToList().IndexOf(stage);
        IEnumerable<StageSnapshot> after = at >= 0 && declared is not null && StageGraph.Match(declared, stages) is { } graph
            ? graph.Followers(at).Select(i => stages[i])
            : stages.Where(s => s != stage && s.Order >= stage.Order);
        return new StagesRunAgain([stage], [.. after.OrderBy(s => s.Order)]);
    }
}

/// <summary>
/// Running one stage of a run again, for the desktop and the phone: what a stage can be asked, and the words for it. Pure
/// functions; what Azure DevOps does with the request is in docs/agents/quirks.md ("Stages - Update").
/// </summary>
public static class StageRerunRules
{
    /// <summary>More job names than this are only counted.</summary>
    private const int MostNames = 3;

    /// <summary>What the stage of <paramref name="run"/> with that reference name can be asked.</summary>
    public static StageReruns Of(PipelineRunSnapshot run, string refName)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(refName);
        if (run.IsActive)
        {
            return new NoStageRerun("The run has not finished; a stage can be run again once it has.");
        }

        if (run.Stages is not { } stages)
        {
            return new NoStageRerun("The run's stages are not loaded yet.");
        }

        if (stages.FirstOrDefault(s => string.Equals(s.RefName, refName, StringComparison.OrdinalIgnoreCase)) is not { } stage)
        {
            return new NoStageRerun("The run has no such stage.");
        }

        if (stage.IsImplicit)
        {
            return new NoStageRerun("This pipeline has no stages.");
        }

        return stage.State != StageState.Completed ? new NoStageRerun($"{stage.Name} has not finished.") : stage.Result switch
        {
            StageResult.Failed => new StageRerunChoices(stage, stage.StoppedBy is null ? [StageRerunKind.FailedJobs, StageRerunKind.WholeStage] : [StageRerunKind.Retry]),
            StageResult.Succeeded or StageResult.SucceededWithIssues or StageResult.Canceled => new StageRerunChoices(stage, [StageRerunKind.WholeStage]),
            StageResult.Skipped => new NoStageRerun($"{stage.Name} was skipped: there is nothing to run again."),
            StageResult.None or StageResult.Abandoned or StageResult.Unknown => new NoStageRerun($"How {stage.Name} ended is not known."),
        };
    }

    /// <summary>Whether the request asks for all the stage's jobs, or only for those that failed.</summary>
    public static bool AllJobs(StageRerunKind kind) => kind switch
    {
        StageRerunKind.WholeStage => true,
        StageRerunKind.FailedJobs or StageRerunKind.Retry => false,
    };

    /// <summary>The line under a choice: which jobs (<c>1 of 2 jobs: Smoke tests job 1</c>, <c>Both jobs, also the one that succeeded</c>).</summary>
    public static string Jobs(StageSnapshot stage, StageRerunKind kind)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return kind switch
        {
            StageRerunKind.FailedJobs => FailedJobs(stage),
            StageRerunKind.WholeStage => AllJobs(stage),
            StageRerunKind.Retry => AsksAgain(stage, kind) ? "From its checks: its approval is asked for again" : "From its checks",
        };
    }

    /// <summary>What runs again, for the dialog: the jobs by name while they are few.</summary>
    public static string RunsAgain(StageSnapshot stage, StageRerunKind kind)
    {
        ArgumentNullException.ThrowIfNull(stage);
        IReadOnlyList<string> names = kind switch
        {
            StageRerunKind.FailedJobs => [.. stage.FailedJobs.Select(j => j.Name)],
            StageRerunKind.WholeStage => [.. (stage.Jobs ?? []).Select(j => j.Name)],
            StageRerunKind.Retry => [],
        };
        return kind switch
        {
            StageRerunKind.Retry => $"{stage.Name}, from its checks",
            StageRerunKind.FailedJobs when names.Count == 0 => $"The failed jobs of {stage.Name}",
            StageRerunKind.FailedJobs when names.Count > MostNames => $"{names.Count} failed jobs of {stage.Name}{Waiting(stage)}",
            StageRerunKind.WholeStage when names.Count == 0 => $"All jobs of {stage.Name}",
            StageRerunKind.WholeStage when names.Count > MostNames => $"All {names.Count} jobs of {stage.Name}",
            StageRerunKind.FailedJobs => $"{WordText.Join(names)}{Waiting(stage)}",
            StageRerunKind.WholeStage => WordText.Join(names),
        };
    }

    /// <summary>Whether an approval the stage had is asked for again: its checks run again with it.</summary>
    public static bool AsksAgain(StageSnapshot stage, StageRerunKind kind)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return kind switch
        {
            StageRerunKind.Retry => stage.StoppedBy?.Outcome != StageCheckOutcome.CheckFailed || stage.ApprovalAskedAt is not null,
            StageRerunKind.WholeStage => stage.ApprovalAskedAt is not null,

            // Not known, so not said.
            StageRerunKind.FailedJobs => false,
        };
    }

    private static string FailedJobs(StageSnapshot stage) => (stage.FailedJobs, stage.Jobs?.Count) switch
    {
        ([], _) => "Which jobs failed is not known",
        ([var only], 1) => $"Its only job: {only.Name}",
        ([var only], null) => $"{only.Name}{Waiting(stage)}",
        ([var only], { } all) => $"1 of {all} jobs: {only.Name}{Waiting(stage)}",
        ({ } failed, null) => $"{failed.Count} jobs{Waiting(stage)}",
        ({ } failed, { } all) => $"{failed.Count} of {all} jobs{Waiting(stage)}",
    };

    private static string AllJobs(StageSnapshot stage)
    {
        if (stage.Jobs is not { Count: > 0 } jobs)
        {
            return "All its jobs";
        }

        if (jobs is [var only])
        {
            return $"Its only job: {only.Name}";
        }

        var succeeded = jobs.Count(j => j.Result is StageResult.Succeeded or StageResult.SucceededWithIssues);
        var also = succeeded == 0 || succeeded == jobs.Count ? string.Empty : succeeded == 1 ? ", also the one that succeeded" : $", also the {succeeded} that succeeded";
        return $"{(jobs.Count == 2 ? "Both jobs" : $"All {jobs.Count} jobs")}{also}";
    }

    // Azure DevOps also runs what waits for a failed job. Those did not run or were cancelled, but the timeline does not say
    // what waits for what, so it is said as what may be.
    private static string Waiting(StageSnapshot stage) =>
        stage.Jobs?.Any(j => j.Result is StageResult.Skipped or StageResult.Canceled) == true ? $", and jobs that may wait for {(stage.FailedJobs.Count == 1 ? "it" : "them")}" : string.Empty;
}
