using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>The Pipelines view's rules: what a row says, how the list is grouped and filtered.</summary>
public static class PipelineListRules
{
    /// <summary>How many recent runs the pane reads for the selected pipeline.</summary>
    public const int RecentRuns = 12;

    /// <summary>The root folder's group title: it starts with a backslash, which a folder's title never does, so no folder can be named the same.</summary>
    public const string RootTitle = "\\ (root)";

    /// <summary>The title of a folder's group: its path as Azure DevOps shows it (<c>Services</c>, <c>Deploy\Prod</c>), or <see cref="RootTitle"/>.</summary>
    public static string FolderTitle(string folder) => string.IsNullOrEmpty(folder) ? RootTitle : folder;

    /// <summary>A folder as the view groups it: Azure DevOps folders are case-insensitive, so <c>Services</c> and <c>services</c> are one.</summary>
    public static string FolderKey(string folder) => (folder ?? string.Empty).ToUpperInvariant();

    /// <summary>
    /// How many of <paramref name="pipeline"/>'s runs are at least running and queued: those of the runs the app already
    /// holds (my runs, the project's runs; no request of its own), and its latest run when that is active. Definitions -
    /// List gives only the latest run, so a count beyond what the app holds is not known: the row says "at least". A held
    /// run that the list shows completed (its latest or latest completed run, read later) is not counted.
    /// </summary>
    public static (int Running, int Queued) ActiveCounts(PipelineSummary pipeline, IEnumerable<PipelineRunSnapshot> held)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(held);
        var completed = new[] { pipeline.Latest, pipeline.LatestCompleted }.Where(r => r is { IsActive: false }).Select(r => r!.Id).ToHashSet();
        var runs = held.Where(r => r.PipelineId == pipeline.Id && r.IsActive && !completed.Contains(r.Id)).DistinctBy(r => r.Id).ToDictionary(r => r.Id);
        if (pipeline.Latest is { IsActive: true } latest)
        {
            runs[latest.Id] = latest;
        }

        var queued = runs.Values.Count(r => r.State is RunState.Queued or RunState.Postponed);
        return (runs.Count - queued, queued);
    }

    /// <summary>The runs <paramref name="connection"/>'s lists hold now (my runs and the project's runs), without reading.</summary>
    public static IReadOnlyList<PipelineRunSnapshot> HeldRuns(ActiveConnection connection) =>
    [
        .. PipelineRunLists.Peek(connection)?.Value?.Runs ?? [],
        .. ProjectPipelineRunLists.Peek(connection)?.Value?.Runs ?? [],
    ];

    /// <summary>"2 running", "1 queued", "1 running · 1 queued", or empty.</summary>
    public static string ActiveText(int running, int queued)
    {
        var parts = new List<string>(2);
        if (running > 0)
        {
            parts.Add($"{running.ToString(CultureInfo.InvariantCulture)} running");
        }

        if (queued > 0)
        {
            parts.Add($"{queued.ToString(CultureInfo.InvariantCulture)} queued");
        }

        return string.Join(" · ", parts);
    }

    /// <summary>
    /// The count badge's tooltip: "At least 2 running and 1 queued: …", since only the runs the app has read are counted;
    /// empty without a count.
    /// </summary>
    public static string ActiveToolTip(int running, int queued)
    {
        var text = ActiveText(running, queued).Replace(" · ", " and ", StringComparison.Ordinal);
        return text.Length == 0
            ? string.Empty
            : $"At least {text}: counted from the runs the app has read (home's and the Runs view's lists, and the latest run), not every run of the pipeline.";
    }

    /// <summary>A row's tooltip: the pipeline, its folder and id, its queue state, and its last completed run.</summary>
    public static string ToolTip(PipelineSummary pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        var lines = new List<string>
        {
            $"{pipeline.Name} · {FolderTitle(pipeline.Folder)} · pipeline {pipeline.Id.ToString(CultureInfo.InvariantCulture)}",
        };
        if (QueueStateText(pipeline.QueueState) is { } state)
        {
            lines.Add(state);
        }

        if (pipeline.LatestCompleted is { } completed && completed.Id != pipeline.Latest?.Id)
        {
            lines.Add($"Last completed: {completed.RunName}, {PipelineRunRules.StateText(completed).ToLowerInvariant()}");
        }

        return string.Join('\n', lines);
    }

    /// <summary>What the pane says of a paused or disabled pipeline; null for an enabled one.</summary>
    public static string? QueueStateText(PipelineQueueState state) => state switch
    {
        PipelineQueueState.Paused => "Paused: new runs are queued but do not start until the pipeline is resumed.",
        PipelineQueueState.Disabled => "Disabled: Azure DevOps queues no run of it.",
        _ => null,
    };

    /// <summary>Under Run new on a paused pipeline.</summary>
    public const string PausedRunNewWarning = "Paused: a new run is queued but does not start until the pipeline is resumed in Azure DevOps.";

    /// <summary>
    /// Whether Run new applies to <paramref name="pipeline"/>, before anything is read: not for a deploy pipeline
    /// (<see cref="RunPipelineRules.Check"/>), nor for a disabled one (Azure DevOps queues no run of it); a paused one may run,
    /// with <see cref="PausedRunNewWarning"/>.
    /// </summary>
    public static ActionAvailability CheckRunNew(PipelineSummary pipeline, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        var check = RunPipelineRules.Check(pipeline.Id, profile);
        return !check.CanRun || pipeline.QueueState != PipelineQueueState.Disabled
            ? check
            : ActionAvailability.Unavailable("Disabled in Azure DevOps: it queues no run until the pipeline is enabled again there.");
    }

    /// <summary>Whether <paramref name="pipeline"/> matches the filter box: its name or folder contains every word, or its id is typed.</summary>
    public static bool Matches(PipelineSummary pipeline, string? filter)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        var text = $"{pipeline.Name} {pipeline.Folder}";
        return filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, pipeline.Id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }
}
