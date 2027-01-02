using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// Whether a run read right before one of its stages is asked to run again is still as it was shown: what Roll back looks at
/// (<see cref="RollBackPlan"/>), for a run that a run pane shows.
/// </summary>
public static class RunAsShown
{
    /// <summary>Why <paramref name="now"/> is not the run that was shown, as a sentence; null when it is.</summary>
    public static string? Change(PipelineRunSnapshot shown, DeployRunSnapshot? now)
    {
        ArgumentNullException.ThrowIfNull(shown);
        var name = $"Run {shown.Id.ToString(CultureInfo.InvariantCulture)}";
        if (now is null)
        {
            return $"Azure DevOps does not have {char.ToLowerInvariant(name[0])}{name[1..]} any more.";
        }

        if (!now.IsCompleted)
        {
            return $"{name} was run again meanwhile, and has not finished.";
        }

        if (shown.Stages is not { } before || now.Stages is not { } stages || before.Count != stages.Count)
        {
            return $"{name} does not have the stages any more that were shown.";
        }

        foreach (var stage in before)
        {
            if (stages.FirstOrDefault(s => string.Equals(s.Identifier, stage.RefName, StringComparison.OrdinalIgnoreCase)) is not { } read)
            {
                return $"{name} does not have the stages any more that were shown.";
            }

            // An attempt that a cached run does not know is not compared; how the stage ended always is.
            if (read.State != Ended(stage) || (stage.Attempt > 0 && read.Attempt != stage.Attempt))
            {
                return $"{name} was run again meanwhile: {stage.Name} is not as it was shown.";
            }
        }

        return null;
    }

    private static DeployStageState Ended(StageSnapshot stage) => stage.State != StageState.Completed ? DeployStageState.NotRun : stage.Result switch
    {
        StageResult.Succeeded or StageResult.SucceededWithIssues => DeployStageState.Succeeded,
        StageResult.Failed => DeployStageState.Failed,
        StageResult.Canceled or StageResult.Abandoned => DeployStageState.Canceled,
        StageResult.Skipped or StageResult.None or StageResult.Unknown => DeployStageState.NotRun,
    };
}
