using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Settings;

/// <summary>Whose runs the Pipelines page lists.</summary>
public enum PipelineRunScope
{
    /// <summary>Every run of the project, whoever requested it (the default).</summary>
    Everyone,

    /// <summary>Only the runs requested for the signed-in user.</summary>
    Mine,
}

/// <summary>Which list the Pipelines page shows.</summary>
public enum PipelinesPageView
{
    /// <summary>The project's recent runs (the default).</summary>
    Runs,

    /// <summary>One row per pipeline, by folder, with its latest run.</summary>
    Pipelines,

    /// <summary>One row per variable group of the project's Library.</summary>
    Library,
}

/// <summary>
/// What the Pipelines page remembers: the scope it showed last, how many days back it reads, and per project the pipelines
/// the user hid. Filters are not kept (as on Pull requests, outside a saved view). Every part is optional, so a file
/// written before a part existed still reads (with its default).
/// </summary>
/// <param name="Scope">Mine or Everyone.</param>
/// <param name="WindowDays">How many days back the list reads (7, 30 or 90; anything else reads as 7).</param>
/// <param name="Hidden">The hidden pipelines of each project, by <see cref="HiddenPipelines.Project"/>; null: none.</param>
/// <param name="LogStepsWidth">
/// The width of a job log's steps column beside the log, once dragged (every run pane: home, this page, a side pane tab);
/// null: <c>Size.LogSteps.Column</c>.
/// </param>
/// <param name="View">The list shown last: Runs or Pipelines.</param>
public sealed record PipelineRunSettings(
    PipelineRunScope Scope = PipelineRunScope.Everyone,
    int WindowDays = PipelineRunSettings.DefaultWindowDays,
    IReadOnlyList<HiddenPipelines>? Hidden = null,
    double? LogStepsWidth = null,
    PipelinesPageView View = PipelinesPageView.Runs,
    int FailedRunDays = PipelineRunSettings.DefaultFailedRunDays,
    IReadOnlyList<HiddenRun>? HiddenRuns = null)
{
    /// <summary>How long a failed run stays on My work unless chosen otherwise.</summary>
    public const int DefaultFailedRunDays = 3;

    /// <summary>The longest a failed run is read back: what "until I hide them" means.</summary>
    public const int MaxFailedRunDays = 30;

    /// <summary>The most hidden runs remembered; the oldest finished go first.</summary>
    public const int MaxHiddenRuns = 200;

    /// <summary>The choices of "Show failed runs for", in days; <see cref="MaxFailedRunDays"/> is "until I hide them".</summary>
    public static IReadOnlyList<int> FailedRunChoices { get; } = [1, 3, 7, MaxFailedRunDays];

    /// <summary><see cref="FailedRunDays"/> when it is one of <see cref="FailedRunChoices"/>, else the default.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int FailedDays => FailedRunChoices.Contains(FailedRunDays) ? FailedRunDays : DefaultFailedRunDays;

    /// <summary>Whether this run of <paramref name="project"/>, as it finished at <paramref name="finished"/>, is hidden.</summary>
    public bool IsRunHidden(ActiveConnection project, int runId, DateTimeOffset? finished)
    {
        ArgumentNullException.ThrowIfNull(project);
        return HiddenRuns?.Any(h => h.FinishedAt == finished && h.Is(project, runId)) == true;
    }

    /// <summary>
    /// These settings with <paramref name="runId"/> hidden. Every change drops the runs finished more than
    /// <see cref="MaxFailedRunDays"/> days before <paramref name="now"/> and keeps at most <see cref="MaxHiddenRuns"/>.
    /// </summary>
    public PipelineRunSettings WithRunHidden(ActiveConnection project, int runId, DateTimeOffset finished, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(project);
        return WithRuns([.. Others(project, runId), new HiddenRun(project.CacheKey, runId, finished, project.ProjectId)], now);
    }

    /// <summary>These settings with <paramref name="runId"/> shown again.</summary>
    public PipelineRunSettings WithRunShown(ActiveConnection project, int runId, DateTimeOffset now) =>
        WithRuns([.. Others(project, runId)], now);

    /// <summary>These settings with nothing hidden for <paramref name="organisation"/> (Clear stored lists, Disconnect).</summary>
    public PipelineRunSettings WithoutHiddenRuns(string organisation)
    {
        var kept = (HiddenRuns ?? []).Where(h => !h.IsOf(organisation)).ToList();
        return this with { HiddenRuns = kept.Count == 0 ? null : kept };
    }

    /// <summary>These settings with nothing hidden for <paramref name="project"/> by name (it is removed).</summary>
    public PipelineRunSettings WithoutHiddenRuns(ProjectKey project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var kept = (HiddenRuns ?? []).Where(h => h.Project != project.ProjectId || !h.IsOf(project.Organisation)).ToList();
        return this with { HiddenRuns = kept.Count == 0 ? null : kept };
    }

    /// <summary>These settings with <paramref name="project"/> beside the runs that name none: it stops being the first.</summary>
    public PipelineRunSettings WithHiddenRunsOf(ProjectKey project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return this with { HiddenRuns = HiddenRuns is null ? null : [.. HiddenRuns.Select(h => h.Project is null && h.IsOf(project.Organisation) ? h with { Project = project.ProjectId } : h)] };
    }

    private IEnumerable<HiddenRun> Others(ActiveConnection project, int runId) => (HiddenRuns ?? []).Where(h => !h.Is(project, runId));

    private PipelineRunSettings WithRuns(List<HiddenRun> runs, DateTimeOffset now)
    {
        var since = now - TimeSpan.FromDays(MaxFailedRunDays);
        var kept = runs.Where(h => h.FinishedAt >= since).OrderByDescending(h => h.FinishedAt).Take(MaxHiddenRuns).ToList();
        return this with { HiddenRuns = kept.Count == 0 ? null : kept };
    }

    /// <summary>The window a new user (or an older file) gets.</summary>
    public const int DefaultWindowDays = 7;

    /// <summary>The windows offered, in days.</summary>
    public static IReadOnlyList<int> Windows { get; } = [7, 30, 90];

    public static PipelineRunSettings Default { get; } = new();

    /// <summary>The window to read: <see cref="WindowDays"/> when it is one of <see cref="Windows"/>, else the default.</summary>
    public int Window => Windows.Contains(WindowDays) ? WindowDays : DefaultWindowDays;

    /// <summary>The pipelines hidden in <paramref name="project"/> (<see cref="Connection.ProjectKey"/>), ascending; empty for none.</summary>
    public IReadOnlyList<int> HiddenIn(string project) =>
        Hidden?.FirstOrDefault(h => string.Equals(h.Project, project, StringComparison.OrdinalIgnoreCase))?.Ids is { } ids
            ? [.. ids.Distinct().Order()]
            : [];

    /// <summary>These settings with <paramref name="ids"/> as the hidden pipelines of <paramref name="project"/> (none: the entry goes).</summary>
    public PipelineRunSettings WithHidden(string project, IEnumerable<int> ids)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(ids);
        var sorted = ids.Distinct().Order().ToList();
        var others = (Hidden ?? []).Where(h => !string.Equals(h.Project, project, StringComparison.OrdinalIgnoreCase));
        var all = sorted.Count == 0 ? others.ToList() : [.. others, new HiddenPipelines(project, sorted)];
        return this with { Hidden = all.Count == 0 ? null : all };
    }
}

/// <summary>The pipelines hidden on the Pipelines page for one project of one organisation.</summary>
/// <param name="Project">The organisation's address and the project's id (<see cref="Connection.ProjectKey"/>), so two projects never share a list.</param>
/// <param name="Ids">The hidden pipelines' (definitions') ids.</param>
public sealed record HiddenPipelines(string Project, IReadOnlyList<int> Ids);

/// <summary>A failed run hidden from My work on this computer: ids and a time only, never a name.</summary>
/// <param name="Organization">The organisation's base address.</param>
/// <param name="RunId">The build id.</param>
/// <param name="FinishedAt">When it had finished: a run retried finishes again and comes back.</param>
/// <param name="Project">Its project's id. Null: written by a version from before there could be several, and the first project's.</param>
public sealed record HiddenRun(string Organization, int RunId, DateTimeOffset FinishedAt, Guid? Project = null)
{
    /// <summary>Whether it is run <paramref name="runId"/> of <paramref name="project"/>.</summary>
    public bool Is(ActiveConnection project, int runId)
    {
        ArgumentNullException.ThrowIfNull(project);
        return RunId == runId && IsOf(project.CacheKey) && (Project is { } id ? id == project.ProjectId : project.IsFirst);
    }

    internal bool IsOf(string organisation) => string.Equals(Organization, organisation, StringComparison.OrdinalIgnoreCase);
}
