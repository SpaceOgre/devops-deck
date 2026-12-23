using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Shared.Settings;

/// <summary>Whether the file tree shows beside an open diff (the pull request pane's column; B switches it).</summary>
public enum FileTreeChoice
{
    /// <summary>Shown when the pane has room for it, giving way to side by side when both cannot fit (the default).</summary>
    Shown,

    /// <summary>Shown when the pane has room, also when side by side then falls back to unified (B on a tree that gave way).</summary>
    Pinned,

    /// <summary>Hidden: the diff takes the whole pane.</summary>
    Hidden,
}

/// <summary>
/// What the diff viewer remembers, per user: unified or side by side (used whenever the pane is wide enough for it),
/// Whole file, and the file tree beside it: shown or hidden and its width once dragged.
/// </summary>
/// <param name="Mode">The mode chosen last.</param>
/// <param name="FileTree">Whether the file tree shows beside the diff.</param>
/// <param name="FileTreeWidth">The file tree's width once dragged; null: <c>Size.FileTree</c>.</param>
/// <param name="WholeFile">Whole file: every line shows, not only the changes with their context (an older file reads off).</param>
public sealed record DiffSettings(
    DiffMode Mode = DiffMode.Unified, FileTreeChoice FileTree = FileTreeChoice.Shown, double? FileTreeWidth = null, bool WholeFile = false)
{
    public static DiffSettings Default { get; } = new();
}
