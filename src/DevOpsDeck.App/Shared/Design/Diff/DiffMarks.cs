namespace DevOpsDeck.App.Shared.Design.Diff;

/// <summary>What a mark beside the diff's scroll bar stands for; each kind has its lane and colour.</summary>
public enum DiffMarkKind
{
    /// <summary>An added line (the change lane, right half).</summary>
    Added,

    /// <summary>A removed line (the change lane, left half).</summary>
    Removed,

    /// <summary>A comment thread's line (the middle lane).</summary>
    Thread,

    /// <summary>A place of the matching word (the right lane).</summary>
    Word,

    /// <summary>A place the find box found (the right lane, its own colour).</summary>
    Find,

    /// <summary>The current place the find box found.</summary>
    CurrentFind,
}

/// <summary>
/// A mark beside the scroll bar: the row it is drawn at in the current layout (a place in a collapsed region is drawn
/// at its gap row; -1 for the threads above the first row, the file's and an earlier version's), its kind, and the line
/// it stands for (1-based), which a click goes to, opening its region.
/// </summary>
public readonly record struct DiffMark(int Row, DiffMarkKind Kind, DiffPosition? At);

/// <summary>
/// The marks beside a diff's scroll bar, for the whole file: its changed lines, its threads' lines, the matching word's
/// places and the find box's, each at the row that shows it now (or the gap that hides it). No Avalonia types.
/// </summary>
public static class DiffMarks
{
    /// <summary>
    /// The marks of <paramref name="layout"/>: changes, then threads, then words, then found places. A thread is its row
    /// and the line a click goes to (its last line, so a region hiding it opens), or row -1 for the block above the first
    /// row; one mark per row.
    /// </summary>
    public static IReadOnlyList<DiffMark> Of(
        DiffLayout layout, IEnumerable<(int Row, DiffPosition? At)> threads, DiffMatches words, DiffMatches found, int currentFound)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(threads);
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(found);
        var marks = new List<DiffMark>();
        for (var row = 0; row < layout.Rows.Count; row++)
        {
            var r = layout.Rows[row];
            if (r.Kind is DiffRowKind.Removed or DiffRowKind.Changed)
            {
                marks.Add(new DiffMark(row, DiffMarkKind.Removed, new DiffPosition(DiffSide.Left, r.OldLine + 1)));
            }

            if (r.Kind is DiffRowKind.Added or DiffRowKind.Changed)
            {
                marks.Add(new DiffMark(row, DiffMarkKind.Added, new DiffPosition(DiffSide.Right, r.NewLine + 1)));
            }
        }

        var threadRows = new HashSet<int>();
        foreach (var (row, at) in threads)
        {
            if (row < -1 || row >= layout.Rows.Count || !threadRows.Add(row))
            {
                continue;
            }

            DiffPosition? line = row < 0 ? null : at ?? (layout.PositionsOf(row) is var (left, right) ? right ?? left : null);
            marks.Add(new DiffMark(row, DiffMarkKind.Thread, line));
        }

        foreach (var match in words.All)
        {
            marks.Add(new DiffMark(layout.RowOf(match.Position), DiffMarkKind.Word, match.Position));
        }

        for (var i = 0; i < found.All.Count; i++)
        {
            var match = found.All[i];
            marks.Add(new DiffMark(layout.RowOf(match.Position), i == currentFound ? DiffMarkKind.CurrentFind : DiffMarkKind.Find, match.Position));
        }

        return marks;
    }
}
