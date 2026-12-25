using Avalonia.Input;
using DevOpsDeck.App.Features.Pipelines.Library;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The pipeline run keys, for a page that shows a <see cref="PipelineRunPanel"/>: 1–3 show the run pane's tabs (Stages,
/// Tests, Coverage), R reruns the failed jobs, Shift+X cancels, O opens in the browser, F (while a job's log is open)
/// moves the keyboard between its steps and its lines. j/k and the arrows move the selection through the page's
/// <c>ListKeyboard</c>, since the page mixes runs with other rows. None of them means something else for a run: the pull
/// request keys (A, S, W, X, U, C) and the work item keys (T, M) only act on their own kind.
/// </summary>
public static class PipelineKeyboard
{
    /// <summary>The kind's keys for the router (<see cref="PaneKeys"/>): Enter is the router's (focus the detail pane).</summary>
    public static KeyKind Kind { get; } = new("pipeline run", ActionFor);

    /// <summary>My work's run keys: the run's own, and Del to hide a failed one from the page.</summary>
    public static KeyKind HomeKind { get; } = new("pipeline run", (key, modifiers) =>
        (key, modifiers) == (Key.Delete, KeyModifiers.None) ? PipelineRunPanel.HideAction : ActionFor(key, modifiers));

    /// <summary>
    /// The Pipelines view's keys (a pipeline, not a run): O opens it in the browser; Run new has none, since it starts a
    /// build.
    /// </summary>
    public static KeyKind PipelineKind { get; } = new("pipeline", PipelineActionFor);

    /// <summary>The Library's keys (a variable group): Shift+E edits it, O opens it in the browser.</summary>
    public static KeyKind LibraryKind { get; } = new("variable group", (key, modifiers) => (key, modifiers) switch
    {
        (Key.E, KeyModifiers.Shift) => LibraryActions.Edit.Name,
        (Key.O, KeyModifiers.None) => LibraryActions.Open.Name,
        _ => null,
    });

    /// <summary>The Pipelines page's keys now: those of the view shown.</summary>
    public static PaneKeyMap MapFor(PipelinesViewModel page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var subject = page.SubjectName;
        var kind = page.IsLibraryView ? LibraryKind : page.IsPipelinesView ? PipelineKind : Kind;
        return new PaneKeyMap(subject, subject is null ? null : kind, [kind]);
    }

    /// <summary>The action a key starts on a pipeline, or null: the names <see cref="PipelineDetailViewModel.StartAction"/> takes.</summary>
    public static string? PipelineActionFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.O, KeyModifiers.None) => PipelineListActions.Open.Name,
        _ => null,
    };

    /// <summary>The action a key starts, or null: the names <see cref="PipelineRunDetailViewModel.StartAction"/> takes.</summary>
    public static string? ActionFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.D1 or Key.NumPad1, KeyModifiers.None) => RunPaneTabs.ActionName(RunPaneTab.Stages),
        (Key.D2 or Key.NumPad2, KeyModifiers.None) => RunPaneTabs.ActionName(RunPaneTab.Tests),
        (Key.D3 or Key.NumPad3, KeyModifiers.None) => RunPaneTabs.ActionName(RunPaneTab.Coverage),
        (Key.R, KeyModifiers.None) => PipelineActions.RerunFailedJobs.Name,
        (Key.X, KeyModifiers.Shift) => PipelineActions.Cancel.Name,
        (Key.O, KeyModifiers.None) => PipelineActions.Open.Name,
        (Key.F, KeyModifiers.None) => PipelineRunDetailViewModel.FocusLogStepsAction,
        _ => null,
    };
}
