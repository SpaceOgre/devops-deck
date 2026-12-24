using System.Globalization;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>What a pipeline run's pane says first, and the one button that leads to it.</summary>
/// <param name="Box">The words, at most three lines.</param>
/// <param name="ButtonText">The button; null: none.</param>
/// <param name="Action">What the button starts (<see cref="PipelineRunDetailViewModel.StartAction"/>).</param>
public sealed record RunAttention(PaneAttention Box, string? ButtonText = null, string? Action = null)
{
    private const int MaxLines = 3;

    // What one line of a build's own text shows at most; the whole text is in the tab the button opens.
    private const int MaxChars = 200;

    private sealed record Cause(StatusKind Status, string Text, string? Detail, string? ButtonText = null, string? Action = null);

    /// <summary>
    /// Why a run that ended failed, in this order: failed tests, a failed job, a rejected approval, another check, or that
    /// the app cannot tell; the first gives the colour, its detail and the button, the others a line each. A run still going
    /// says only that it waits for an approval. Null: nothing is known, or nothing needs attention.
    /// </summary>
    /// <param name="run">The run, with what is known of its stages.</param>
    /// <param name="tests">The test results of this very attempt; null: not read.</param>
    public static RunAttention? Of(PipelineRunSnapshot run, RunTests? tests)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.IsActive)
        {
            return Waiting(run) is { } waits ? new RunAttention(new PaneAttention(StatusKind.Waiting, waits)) : null;
        }

        var causes = run.Result is RunResult.Failed or RunResult.PartiallySucceeded ? Causes(run, tests).ToList() : [];
        if (causes.Count == 0)
        {
            return null;
        }

        var first = causes[0];
        var under = causes.Skip(1).Select(c => c.Text).Prepend(first.Detail).OfType<string>().Take(MaxLines - 1).ToList();
        return new RunAttention(
            new PaneAttention(first.Status, first.Text, under.Count == 0 ? null : string.Join('\n', under)), first.ButtonText, first.Action);
    }

    /// <summary>
    /// That a check stopped a stage, in few words: <c>Deploy to Prod rejected</c>, <c>Deploy to Prod: check failed</c>;
    /// without <paramref name="stage"/> (the implicit one is never named) <c>Rejected</c>, <c>Check failed</c>.
    /// </summary>
    public static string StoppedText(string? stage, StageCheckSnapshot check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return check.Outcome switch
        {
            StageCheckOutcome.ApprovalRejected => stage is null ? "Rejected" : $"{stage} rejected",
            StageCheckOutcome.ApprovalTimedOut => stage is null ? "Approval timed out" : $"{stage}: approval timed out",
            _ => stage is null ? "Check failed" : $"{stage}: check failed",
        };
    }

    private static IEnumerable<Cause> Causes(PipelineRunSnapshot run, RunTests? tests)
    {
        if (tests is { HasFailures: true })
        {
            yield return new Cause(
                StatusKind.Failed, TestsText(tests), tests.Failed is [var test, ..] ? Line(test.Name, test.Message) : null,
                "Show the tests", PipelineRunDetailViewModel.ShowTestsAction);
        }

        var stages = run.Stages ?? [];
        var opens = PipelineRunRules.FirstFailedJob(stages);
        var names = stages.SelectMany(s => s.Jobs is { } jobs ? jobs.Where(j => j.Result == StageResult.Failed).Select(j => j.Name) : s.FailedJobs.Select(j => j.Name)).Select(Name).ToList();
        if (names.Count > 0)
        {
            var error = opens is not null ? opens.Error : stages.SelectMany(s => s.FailedJobs).First().Error;
            yield return new Cause(
                StatusKind.Failed,
                names.Count == 1 ? $"{names[0]} failed" : $"{(opens is null ? names[0] : Name(opens.Name))} and {WordText.Count(names.Count - 1, "more job")} failed",
                RunFailure.Clean(error, MaxChars),
                opens is null ? null : "Show the job",
                opens is null ? null : PipelineRunDetailViewModel.OpenFailedJobAction);
        }

        var stopped = run.FailedStages.Where(s => s.StoppedBy is not null).OrderBy(s => s.IsRejected ? 0 : 1);
        foreach (var stage in stopped)
        {
            var line = RunFailure.Clean(PipelineRunRules.StoppedLine(stage.StoppedBy!), MaxChars);
            yield return new Cause(
                PipelineRunRules.Status(stage),
                stage.IsImplicit ? line! : StoppedText(Name(stage.Name), stage.StoppedBy!),
                stage.IsImplicit ? null : line);
        }

        foreach (var stage in run.FailedStages.Where(s => s.Unexplained is not null))
        {
            var line = RunFailure.Clean(PipelineRunRules.UnexplainedLine(stage.Unexplained!), MaxChars);
            yield return new Cause(StatusKind.Failed, stage.IsImplicit ? line! : $"{Name(stage.Name)} failed", stage.IsImplicit ? null : line);
        }
    }

    // Two test runs that may be one run twice are not added up, and what failed in one may have passed in the other.
    private static string TestsText(RunTests tests) => tests switch
    {
        { MayHaveReruns: true } => "Tests failed; some of the test runs may be reruns",
        { FailedTotal: { } failed, Total: { } total } => $"{Count(failed)} of {(total == 1 ? "1 test" : $"{Count(total)} tests")} failed",
        { FailedTotal: { } failed } => $"{(failed == 1 ? "1 test" : $"{Count(failed)} tests")} failed",
        _ => "Tests failed",
    };

    private static string Line(string name, string? message) =>
        RunFailure.Clean(message, MaxChars) is { } text ? $"{Name(name)}: {text}" : Name(name);

    // A build gives its stages, jobs and tests any name: one line each, not longer than the pane's rows show.
    private static string Name(string name) => RunFailure.Clean(name, RunFailure.MaxName) ?? "(no name)";

    private static string Count(long number) => number.ToString("N0", CultureInfo.InvariantCulture);

    private static string? Waiting(PipelineRunSnapshot run)
    {
        var waiting = (run.Stages ?? []).Where(s => s.AwaitingApproval).ToList();
        return waiting.Count == 0 ? null
            : run.HasOnlyImplicitStage ? "Waiting for approval"
            : $"{WordText.Join([.. waiting.Select(s => Name(s.Name))])} {(waiting.Count == 1 ? "waits" : "wait")} for approval";
    }
}
