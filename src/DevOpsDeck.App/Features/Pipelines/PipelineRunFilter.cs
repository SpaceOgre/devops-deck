using System.Globalization;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>How a run stands, as the Pipelines page's result filter sees it.</summary>
public enum RunOutcome
{
    Succeeded,
    Failed,
    Cancelled,
    PartiallySucceeded,

    /// <summary>Not completed (queued, running, cancelling, postponed) and not waiting for an approver.</summary>
    Running,

    /// <summary>Not completed, with a stage waiting for an approver (known only once its timeline is read).</summary>
    WaitingForApproval,
}

/// <summary>Why a run ran, as the Pipelines page's reason filter groups it.</summary>
public enum RunReasonKind
{
    Manual,

    /// <summary>A push (individual or batched CI).</summary>
    CI,
    PullRequest,
    Schedule,
}

/// <summary>One filter of the Pipelines page.</summary>
public enum PipelineRunFilterField
{
    Text,
    Pipeline,
    Branch,
    RequestedBy,
    Result,
    Reason,
}

/// <summary>The Pipelines page's filters, applied in memory to the runs read (never a request). Null: not set.</summary>
/// <param name="Pipeline">The pipeline's name.</param>
/// <param name="Branch">The branch as the row shows it (<c>main</c>, <c>!4821</c>).</param>
/// <param name="RequestedBy">Who it was requested for.</param>
/// <param name="Result">How it stands.</param>
/// <param name="Reason">Why it ran.</param>
/// <param name="Text">Words that must each appear in the pipeline's name, the run number or the build id.</param>
public sealed record PipelineRunFilter(
    string? Pipeline = null,
    string? Branch = null,
    string? RequestedBy = null,
    RunOutcome? Result = null,
    RunReasonKind? Reason = null,
    string? Text = null)
{
    public static PipelineRunFilter None { get; } = new();

    public bool IsEmpty => Pipeline is null && Branch is null && RequestedBy is null && Result is null && Reason is null && string.IsNullOrWhiteSpace(Text);
}

/// <summary>What each filter can be set to: the values the runs read carry.</summary>
public sealed record PipelineRunFilterChoices(IReadOnlyList<string> Pipelines, IReadOnlyList<string> Branches, IReadOnlyList<string> RequestedBy);

/// <summary>
/// What the Pipelines page's filters mean (<see cref="PipelineRunFilter"/>): a run shows when it matches every filter set.
/// Names compare ignoring case. Nothing here reads Azure DevOps.
/// </summary>
public static class PipelineRunFilterRules
{
    /// <summary>Whether <paramref name="run"/> matches <paramref name="filter"/>.</summary>
    public static bool Matches(PipelineRunFilter filter, PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(run);
        return Same(filter.Pipeline, run.Pipeline)
            && Same(filter.Branch, BranchOf(run))
            && Same(filter.RequestedBy, run.RequestedFor)
            && (filter.Result is null || OutcomeOf(run) == filter.Result)
            && (filter.Reason is null || ReasonOf(run) == filter.Reason)
            && TextMatches(filter.Text, run);
    }

    /// <summary>How the run stands: its result when completed, else running or waiting for an approver.</summary>
    public static RunOutcome? OutcomeOf(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.IsActive)
        {
            return run.Stages?.Any(s => s.AwaitingApproval) == true ? RunOutcome.WaitingForApproval : RunOutcome.Running;
        }

        return run.Result switch
        {
            RunResult.Succeeded => RunOutcome.Succeeded,
            RunResult.Failed => RunOutcome.Failed,
            RunResult.Canceled => RunOutcome.Cancelled,
            RunResult.PartiallySucceeded => RunOutcome.PartiallySucceeded,
            RunResult.None or RunResult.Unknown => null,
        };
    }

    /// <summary>Why it ran, grouped as the filter offers it; null for the other reasons (another pipeline, a resource, …).</summary>
    public static RunReasonKind? ReasonOf(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.Reason switch
        {
            "Manual" => RunReasonKind.Manual,
            "Push" => RunReasonKind.CI,
            "Pull request" => RunReasonKind.PullRequest,
            "Schedule" => RunReasonKind.Schedule,
            _ => null,
        };
    }

    /// <summary>The branch as the row shows it, which the branch filter compares.</summary>
    public static string BranchOf(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return PipelineRunRules.BranchText(run.SourceBranch, run.PullRequestId);
    }

    /// <summary>
    /// Whether every word of <paramref name="text"/> appears in the pipeline's name (ignoring case), the run number or the
    /// build id (<c>#</c> before it is allowed); empty matches everything.
    /// </summary>
    public static bool TextMatches(string? text, PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var id = run.Id.ToString(CultureInfo.InvariantCulture);
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bare = word.TrimStart('#');
            var inId = bare.Length > 0 && id.Contains(bare, StringComparison.Ordinal);
            if (!inId && !run.Pipeline.Contains(word, StringComparison.OrdinalIgnoreCase) && !run.RunName.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The filter's choices from the runs read: each list distinct (ignoring case) and sorted.</summary>
    public static PipelineRunFilterChoices Choices(IEnumerable<PipelineRunSnapshot> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var all = runs.ToList();
        return new PipelineRunFilterChoices(
            Distinct(all.Select(r => r.Pipeline)),
            Distinct(all.Select(BranchOf)),
            Distinct(all.Select(r => r.RequestedFor)));
    }

    /// <summary>The filter's chips, in the filter bar's order: <c>Pipeline: orders-api CI</c>.</summary>
    public static IReadOnlyList<(PipelineRunFilterField Field, string Label)> Chips(PipelineRunFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var chips = new List<(PipelineRunFilterField, string)>();
        Add(PipelineRunFilterField.Text, string.IsNullOrWhiteSpace(filter.Text) ? null : $"“{filter.Text.Trim()}”");
        Add(PipelineRunFilterField.Pipeline, filter.Pipeline);
        Add(PipelineRunFilterField.Branch, filter.Branch);
        Add(PipelineRunFilterField.RequestedBy, filter.RequestedBy);
        Add(PipelineRunFilterField.Result, filter.Result is { } result ? OutcomeText(result) : null);
        Add(PipelineRunFilterField.Reason, filter.Reason is { } reason ? ReasonText(reason) : null);
        return chips;

        void Add(PipelineRunFilterField field, string? value)
        {
            if (value is not null)
            {
                chips.Add((field, $"{FieldName(field)}: {value}"));
            }
        }
    }

    public static string FieldName(PipelineRunFilterField field) => field switch
    {
        PipelineRunFilterField.Pipeline => "Pipeline",
        PipelineRunFilterField.Branch => "Branch",
        PipelineRunFilterField.RequestedBy => "Requested by",
        PipelineRunFilterField.Result => "Result",
        PipelineRunFilterField.Reason => "Reason",
        PipelineRunFilterField.Text => "Text",
    };

    /// <summary>A result as the filter box and its chip name it: <c>failed</c>, <c>waiting for approval</c>.</summary>
    public static string OutcomeText(RunOutcome outcome) => outcome switch
    {
        RunOutcome.Succeeded => "succeeded",
        RunOutcome.Failed => "failed",
        RunOutcome.Cancelled => "cancelled",
        RunOutcome.PartiallySucceeded => "partially succeeded",
        RunOutcome.Running => "running",
        RunOutcome.WaitingForApproval => "waiting for approval",
    };

    /// <summary>A reason as the filter box and its chip name it.</summary>
    public static string ReasonText(RunReasonKind reason) => reason switch
    {
        RunReasonKind.Manual => "manual",
        RunReasonKind.CI => "CI",
        RunReasonKind.PullRequest => "pull request",
        RunReasonKind.Schedule => "schedule",
    };

    /// <summary>
    /// Reads a <c>filter:</c> action's <c>field=value</c> into <paramref name="filter"/>: <c>pipeline</c>, <c>branch</c>,
    /// <c>requested-by</c> (or <c>by</c>), <c>result</c> (<c>succeeded</c>, <c>failed</c>, <c>cancelled</c>,
    /// <c>partially-succeeded</c>, <c>running</c>, <c>waiting</c>), <c>reason</c> (<c>manual</c>, <c>ci</c>,
    /// <c>pull-request</c>, <c>schedule</c>) and <c>text</c>. An empty value removes that filter; false when it does not read.
    /// </summary>
    public static bool TryApply(string assignment, PipelineRunFilter filter, out PipelineRunFilter result)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentNullException.ThrowIfNull(filter);
        result = filter;
        var equals = assignment.IndexOf('=', StringComparison.Ordinal);
        if (equals <= 0)
        {
            return false;
        }

        var value = assignment[(equals + 1)..].Trim();
        var set = value.Length == 0 ? null : value;
        var word = value.Replace(" ", "-", StringComparison.Ordinal).ToUpperInvariant();
        switch (assignment[..equals].Trim().ToUpperInvariant())
        {
            case "PIPELINE":
                result = filter with { Pipeline = set };
                return true;
            case "BRANCH":
                result = filter with { Branch = set };
                return true;
            case "REQUESTED-BY" or "REQUESTEDBY" or "BY":
                result = filter with { RequestedBy = set };
                return true;
            case "TEXT":
                result = filter with { Text = set };
                return true;
            case "RESULT":
                RunOutcome? outcome = word switch
                {
                    "SUCCEEDED" => RunOutcome.Succeeded,
                    "FAILED" => RunOutcome.Failed,
                    "CANCELLED" or "CANCELED" => RunOutcome.Cancelled,
                    "PARTIALLY-SUCCEEDED" or "PARTIAL" => RunOutcome.PartiallySucceeded,
                    "RUNNING" => RunOutcome.Running,
                    "WAITING" or "WAITING-FOR-APPROVAL" => RunOutcome.WaitingForApproval,
                    _ => null,
                };
                if (outcome is null && set is not null)
                {
                    return false;
                }

                result = filter with { Result = outcome };
                return true;
            case "REASON":
                RunReasonKind? reason = word switch
                {
                    "MANUAL" => RunReasonKind.Manual,
                    "CI" or "PUSH" => RunReasonKind.CI,
                    "PULL-REQUEST" or "PR" => RunReasonKind.PullRequest,
                    "SCHEDULE" => RunReasonKind.Schedule,
                    _ => null,
                };
                if (reason is null && set is not null)
                {
                    return false;
                }

                result = filter with { Reason = reason };
                return true;
            default:
                return false;
        }
    }

    private static bool Same(string? wanted, string? actual) =>
        wanted is null || string.Equals(wanted, actual, StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> Distinct(IEnumerable<string> values) =>
        [.. values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
}
