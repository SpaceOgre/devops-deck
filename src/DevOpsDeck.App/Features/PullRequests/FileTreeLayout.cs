using System.Globalization;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>The sizes the file tree's column works with, from the tokens (the view reads them).</summary>
/// <param name="Width">The tree's width until dragged (<c>Size.FileTree</c>).</param>
/// <param name="Min">The tree's narrowest (<c>Size.FileTree.Min</c>).</param>
/// <param name="DiffMin">The narrowest the diff may be beside the tree (<c>Size.Diff.WithTree.Min</c>).</param>
/// <param name="Splitter">The divider between them (<c>Size.Splitter</c>).</param>
/// <param name="SideBySideMin">What side by side needs for the diff alone (<see cref="FileDiffViewModel.SideBySideMinWidth"/>).</param>
public sealed record FileTreeLimits(double Width, double Min, double DiffMin, double Splitter, double SideBySideMin)
{
    /// <summary>The tokens' values, for tests and before the view has read them.</summary>
    public static FileTreeLimits Standard { get; } = new(240, 180, 480, 4, FileDiffViewModel.SideBySideMinWidth);

    /// <summary>The narrowest pane the tree shows in: its minimum, the divider and the diff's minimum beside it.</summary>
    public double PaneMin => Min + Splitter + DiffMin;
}

/// <summary>The file tree's column beside an open diff, as <see cref="FileTreeLayout.Compute"/> lays it out.</summary>
/// <param name="Shown">Whether the tree shows.</param>
/// <param name="Width">Its width while shown.</param>
/// <param name="CanToggle">Whether B (and the header's button) can show or hide it here.</param>
/// <param name="ToolTip">What the toggle does here, or why it cannot.</param>
/// <param name="GaveWay">The tree is hidden because side by side needs the width (B then pins it).</param>
public readonly record struct FileTreeColumn(bool Shown, double Width, bool CanToggle, string ToolTip, bool GaveWay = false);

/// <summary>
/// Where the file tree goes beside an open diff, a rule with no Avalonia types: it shows while the diff keeps
/// <see cref="FileTreeLimits.DiffMin"/> beside the tree's minimum (else the diff takes the pane, as in the 440 px side pane
/// or narrow mode's stage, and the toggle says why); at its saved width, narrowed to leave the diff its minimum. When
/// side by side is chosen and would fit without the tree but not beside it, the tree narrows first, then gives way
/// (side by side wins), unless the user pinned it (<see cref="FileTreeChoice.Pinned"/>: the diff falls back to unified).
/// </summary>
public static class FileTreeLayout
{
    public static FileTreeColumn Compute(double pane, double? saved, FileTreeChoice choice, bool sideBySideChosen, FileTreeLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (double.IsNaN(pane) || pane <= 0)
        {
            // Not laid out yet: as on a wide pane, so the first layout does not flicker the tree in.
            pane = double.PositiveInfinity;
        }

        var room = pane - limits.Splitter - limits.DiffMin;
        if (room < limits.Min)
        {
            return new FileTreeColumn(false, 0, false, string.Create(
                CultureInfo.InvariantCulture,
                $"The file tree needs a pane of at least {limits.PaneMin:0} px beside the diff; this one is {pane:0} px."));
        }

        if (choice == FileTreeChoice.Hidden)
        {
            return new FileTreeColumn(false, 0, true, "Show the file tree beside the diff (B)");
        }

        var width = Math.Clamp(saved ?? limits.Width, limits.Min, room);
        if (sideBySideChosen && choice == FileTreeChoice.Shown && pane - limits.Splitter - width < limits.SideBySideMin && pane >= limits.SideBySideMin)
        {
            var narrowed = pane - limits.Splitter - limits.SideBySideMin;
            if (narrowed < limits.Min)
            {
                return new FileTreeColumn(false, 0, true, "The file tree gives way to side by side here: B shows it anyway (the diff then shows unified)", GaveWay: true);
            }

            width = narrowed;
        }

        return new FileTreeColumn(true, width, true, "Hide the file tree for a full-width diff (B)");
    }

    /// <summary>What B makes of <paramref name="choice"/> with the column as it is: hides a shown tree, pins one that gave way, shows a hidden one.</summary>
    public static FileTreeChoice Toggle(FileTreeChoice choice, FileTreeColumn column) =>
        column.Shown ? FileTreeChoice.Hidden
        : column.GaveWay ? FileTreeChoice.Pinned
        : FileTreeChoice.Shown;
}
