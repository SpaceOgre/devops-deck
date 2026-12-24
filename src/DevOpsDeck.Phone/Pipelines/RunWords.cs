using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.Phone.Pipelines;

/// <summary>What stopped a run, for the box at the top of its page.</summary>
/// <param name="Title">What failed first: <c>Integration tests failed</c>.</param>
/// <param name="Lines">Why, as far as it is known.</param>
/// <param name="Status">The box's colour: a rejection is a decision, not a failure.</param>
public sealed record RunProblem(string Title, IReadOnlyList<string> Lines, StatusKind Status)
{
    public bool Equals(RunProblem? other) => other is not null && Title == other.Title && Status == other.Status && Lines.SequenceEqual(other.Lines);

    public override int GetHashCode() => HashCode.Combine(Title, Status, Lines.Count);
}

/// <summary>A run in a phone's words, from the desktop's rules (<see cref="PipelineRunRules"/>).</summary>
public static class RunWords
{
    /// <summary>
    /// The one line under a run in a list: the stage it is at or waits at, the stage that failed or was stopped, or how it
    /// ended otherwise. None for one that succeeded, and none for a running one whose stage is not known.
    /// </summary>
    public static (string? Text, StatusKind Status) Note(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (PipelineRunRules.StageOfNote(run) is { } stage)
        {
            if (run.IsActive && stage.AwaitingApproval)
            {
                return (Waits(stage), StatusKind.Waiting);
            }

            var (text, tone) = PipelineRunRules.StageBadge(run);
            if (text.Length > 0)
            {
                return tone == BadgeTone.Failed ? ($"{text} failed", StatusKind.Failed)
                    : (text, run.IsActive ? StatusKind.Running : PipelineRunRules.Status(run));
            }
        }

        return run.State == RunState.Running || run.Result == RunResult.Succeeded ? (null, StatusKind.Neutral)
            : (PipelineRunRules.StateText(run), PipelineRunRules.Status(run));
    }

    /// <summary><c>Waits for approval on Test</c>. The stage of a pipeline without stages has no name to say.</summary>
    public static string Waits(StageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return stage.IsImplicit ? "Waits for approval" : $"Waits for approval on {stage.Name}";
    }

    /// <summary>What failed first and why, also in a run that goes on; null when nothing did, or it is not known.</summary>
    public static RunProblem? Problem(PipelineRunSnapshot run, RunTests? tests)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.FailedStages is not [var stage, ..])
        {
            return null;
        }

        var name = run.HasOnlyImplicitStage ? null : stage.Name;
        if (stage.StoppedBy is { } check)
        {
            return new(RunFailure.StoppedText(name, check), [PipelineRunRules.StoppedLine(check)], PipelineRunRules.Status(stage));
        }

        var lines = new List<string>();
        if (tests is { FailedTotal: > 0 and var failed })
        {
            lines.Add(tests.Total is { } total && total >= failed ? $"{Count(failed)} of {Count(total)} tests failed" : failed == 1 ? "1 test failed" : $"{Count(failed)} tests failed");
        }

        if (RunFailure.Of([stage]) is { } failure)
        {
            lines.Add(failure.Error is { } error ? $"{failure.Where}: {error}" : failure.Where);
        }
        else if (stage.Unexplained is { } unexplained)
        {
            lines.Add(PipelineRunRules.UnexplainedLine(unexplained));
        }

        return new($"{name ?? PipelineRunRules.FailedName(run) ?? "The run"} failed", lines, StatusKind.Failed);
    }

    /// <summary>What stands beside a stage's name: how long it took, or why it did not run.</summary>
    public static string Beside(StageSnapshot stage, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(stage);
        if (stage.AwaitingApproval)
        {
            return "Waits for approval";
        }

        if (stage is { State: StageState.Completed, Result: StageResult.Skipped })
        {
            return "Did not run";
        }

        var jobs = stage.Jobs ?? [];
        var started = jobs.Min(j => j.StartTime);
        var finished = stage.State == StageState.Completed ? jobs.Max(j => j.FinishTime) : null;
        return stage.StoppedBy is null && started is not null && (stage.State == StageState.Running || finished is not null)
            ? PipelineRunRules.Duration(started, finished, now)
            : Capital(PipelineRunRules.StateText(stage));
    }

    /// <summary>What stands beside a job or a step.</summary>
    public static string Beside(StageState state, StageResult result, DateTimeOffset? started, DateTimeOffset? finished, DateTimeOffset now) =>
        (state, result) is (StageState.Completed, StageResult.Skipped) ? "Did not run"
        : started is null || state == StageState.Completed && finished is null ? Capital(PipelineRunRules.JobStateText(state, result))
        : PipelineRunRules.Duration(started, finished, now);

    /// <summary>The line under a stage that explains it: who rejected it, which jobs never ran; null when its jobs do.</summary>
    public static string? Under(StageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return stage.StoppedBy is { } check ? PipelineRunRules.StoppedLine(check)
            : stage.Unexplained is { } unexplained ? PipelineRunRules.UnexplainedLine(unexplained)
            : null;
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static string Count(long number) => number.ToString("N0", CultureInfo.InvariantCulture);
}
