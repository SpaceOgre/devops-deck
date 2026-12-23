using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Claude;
using DevOpsDeck.App.Shared.Design.LogText;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// "Send to Claude" on a failed job: its error lines and the end of the shown log, as the pane already holds them (no new
/// request). Nothing is sent to Azure DevOps.
/// </summary>
public sealed partial class PipelineRunDetailViewModel
{
    /// <summary>The <c>--action</c> name that opens the dialog (it only shows it).</summary>
    public const string SendToClaudeAction = "send-to-claude";

    // What one prompt quotes at most: the step's last lines, the error lines, and each line's length.
    private const int ClaudeTailLines = 200;
    private const int ClaudeErrorLines = 20;
    private const int ClaudeLineChars = 500;

    /// <summary>"Send to Claude"; null: the pane does not offer it.</summary>
    public ClaudeHandoff? Claude { get; init; }

    /// <summary>Whether there is a failed job to send.</summary>
    public bool CanSendToClaude => Claude is not null && FailedJob() is not null;

    // The open job when it failed, else the run's first failed job.
    private JobSnapshot? FailedJob() =>
        JobLog is { IsOpen: true, Job.Job: { Result: StageResult.Failed } open } ? open
        : PipelineRunRules.FirstFailedJob(Selected?.Snapshot?.Stages);

    [RelayCommand]
    public void SendToClaude()
    {
        if (Claude is null || Selected?.Snapshot is not { } run || FailedJob() is not { } job)
        {
            return;
        }

        var stage = run.HasOnlyImplicitStage
            ? null
            : run.Stages?.FirstOrDefault(s => s.Jobs?.Any(j => j.Id == job.Id) == true)?.Name;

        // The shown log counts only when it is a failed step's: a green step chosen in the log says nothing of the failure.
        var shown = JobLog is { IsOpen: true, Step.Step.Result: StageResult.Failed } && JobLog.Job?.Job.Id == job.Id;
        var step = shown ? JobLog.Step!.Name : job.Steps.FirstOrDefault(s => s.Result == StageResult.Failed)?.Name;
        var document = shown ? JobLog.Document : null;

        var errorLines = (document?.Lines ?? []).Where(l => l.Kind == LogLineKind.Error).ToList();
        var errors = errorLines.Take(ClaudeErrorLines).Select(l => LineOf(l.Text)).ToList();
        var moreErrors = errorLines.Count - errors.Count;
        if (errors.Count == 0 && job.Error is { Length: > 0 } error)
        {
            errors.Add(LineOf(error));
        }

        var lines = (document?.Lines ?? []).Where(l => l.Kind != LogLineKind.EndGroup).ToList();
        var earlier = Math.Max(0, lines.Count - ClaudeTailLines) + (document?.LeftOut ?? 0);
        var tail = lines.TakeLast(ClaudeTailLines).Select(l => LineOf(l.Text));
        var branch = run.PullRequestId is { } pr
            ? $"pull request !{pr.ToString(CultureInfo.InvariantCulture)}"
            : RunPipelineRules.ShortName(run.SourceBranch);
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pipeline"] = run.Pipeline,
            ["run"] = run.RunName,
            ["branch"] = branch,
            ["stage"] = stage ?? "(none)",
            ["job"] = job.Name,
            ["step"] = step is null ? string.Empty : $", step {step}",
        };
        var blocks = new Dictionary<string, ClaudeBlock>(StringComparer.Ordinal)
        {
            ["errors"] = new ClaudeQuote(string.Join('\n', errors), "the error lines of the job")
            {
                LeftOut = moreErrors > 0 ? Count(moreErrors, "more error line", "more error lines") : null,
            },
            ["logTail"] = shown && document is null
                ? new ClaudeNote("the step's log is not loaded")
                : new ClaudeQuote(string.Join('\n', tail), "the end of the step's log", ClaudeCut.Log)
                {
                    LeftOut = earlier > 0 ? Count(earlier, "earlier line", "earlier lines") : null,
                },
        };

        Claude.Open(new ClaudeMaterial(
            ClaudeKind.FailedJob, $"the failed job {job.Name}", $"job-{run.Id.ToString(CultureInfo.InvariantCulture)}", values, blocks)
        {
            Folders = run.Repository is { Type: "TfsGit" } repository && Guid.TryParse(repository.Id, out var id)
                ? [new ClaudeFolderCandidate(
                    RepositoryRef.Of(_lists.Connection, id, repository.Name ?? string.Empty),
                    // A pull request's run builds a merge, not a branch of the clone.
                    run.PullRequestId is null ? RunPipelineRules.ShortName(run.SourceBranch) : null)]
                : [],
        });
    }

    // A log line, with "..." where it was cut.
    private static string LineOf(string text) =>
        text.Length > ClaudeLineChars ? ClaudeText.Cut(text, ClaudeLineChars) + "..." : text;

    private static string Count(long count, string one, string many) =>
        string.Create(CultureInfo.InvariantCulture, $"{count:N0} {(count == 1 ? one : many)} left out");
}
