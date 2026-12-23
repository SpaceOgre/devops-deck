namespace DevOpsDeck.App.Shared.Design.Diff;

/// <summary>How a diff is drawn: one column with removed lines above added ones, or the two sides beside each other.</summary>
public enum DiffMode
{
    Unified,
    SideBySide,
}

/// <summary>What a row of a drawn diff shows.</summary>
public enum DiffRowKind
{
    /// <summary>An unchanged line, on both sides.</summary>
    Context,

    /// <summary>A line of the old side only (unified; side by side: no partner on the new side).</summary>
    Removed,

    /// <summary>A line of the new side only.</summary>
    Added,

    /// <summary>Side by side: an old line beside the new line that replaced it.</summary>
    Changed,

    /// <summary>Unchanged lines left out: "Show N more lines". <see cref="DiffRow.Count"/> lines from both starts.</summary>
    Gap,

    /// <summary>"No newline at end of file" under the last line of the side (or sides) set.</summary>
    NoNewline,
}

/// <summary>Which side of a diff a line is on: the old one (Azure DevOps's left) or the new one (its right).</summary>
public enum DiffSide
{
    Left,
    Right,
}

/// <summary>A line of one side, 1-based as Azure DevOps counts lines in a thread's anchor.</summary>
public readonly record struct DiffPosition(DiffSide Side, int Line);

/// <summary>
/// Text selected in a drawn diff: from a row and character to a row and character (0-based, the end excluded), on one
/// side (side by side) or on the rows' shown lines (unified: null).
/// </summary>
public readonly record struct DiffTextRange(int StartRow, int StartColumn, int EndRow, int EndColumn, DiffSide? Side);

/// <summary>
/// One row: the old and new lines it shows (0-based, -1 for none). A gap's lines are its first hidden ones and
/// <see cref="Count"/> how many are hidden.
/// </summary>
public readonly record struct DiffRow(DiffRowKind Kind, int OldLine, int NewLine, int Count = 1)
{
    public bool HasOld => OldLine >= 0;

    public bool HasNew => NewLine >= 0;
}

/// <summary>
/// The rows a diff is drawn as, for one mode and the gaps opened so far. Unchanged runs keep
/// <see cref="ContextLines"/> lines next to each change and hide the rest in a gap row when that hides at least
/// <see cref="MinHidden"/> lines (else they all show). Opening a gap shows all of it. Also maps a row to the lines it
/// shows and back (<see cref="RowOf"/>), which is what a comment thread's anchor needs, through gaps too. Immutable,
/// no Avalonia types.
/// </summary>
public sealed class DiffLayout
{
    /// <summary>Unchanged lines kept next to a change.</summary>
    public const int ContextLines = 3;

    /// <summary>Fewer hidden lines than this are shown instead (a gap row for two lines saves nothing).</summary>
    public const int MinHidden = 4;

    private readonly int[] _oldRow;
    private readonly int[] _newRow;

    private DiffLayout(FileDiff diff, DiffMode mode, List<DiffRow> rows, List<int> changeRows, int[] oldRow, int[] newRow)
    {
        Diff = diff;
        Mode = mode;
        Rows = rows;
        ChangeRows = changeRows;
        _oldRow = oldRow;
        _newRow = newRow;
    }

    public FileDiff Diff { get; }

    public DiffMode Mode { get; }

    public IReadOnlyList<DiffRow> Rows { get; }

    /// <summary>The first row of each change, in order (F7 and Shift+F7 go between them).</summary>
    public IReadOnlyList<int> ChangeRows { get; }

    public bool HasGaps => Rows.Any(r => r.Kind == DiffRowKind.Gap);

    /// <summary>
    /// Lays a diff out. <paramref name="opened"/> holds the gaps opened, each by its first old line
    /// (<see cref="GapKey"/>); <paramref name="openAll"/> opens every one. <paramref name="pinned"/> are lines that must
    /// show (a comment thread's): an unchanged line among them shows with <see cref="ContextLines"/> lines on each side,
    /// and the rest of its run stays in gaps.
    /// </summary>
    public static DiffLayout Build(
        FileDiff diff, DiffMode mode, IReadOnlySet<int>? opened = null, bool openAll = false, IReadOnlyCollection<DiffPosition>? pinned = null)
    {
        ArgumentNullException.ThrowIfNull(diff);
        var rows = new List<DiffRow>();
        var changeRows = new List<int>();
        var oldRow = new int[diff.Old.Lines.Count];
        var newRow = new int[diff.New.Lines.Count];
        var hasChanges = diff.Blocks.Count > 0;
        var spans = diff.Spans;
        var i = 0;
        while (i < spans.Count)
        {
            var span = spans[i];
            if (span.Kind == DiffSpanKind.Equal)
            {
                var keepBefore = i == 0 || !hasChanges ? 0 : ContextLines;
                var keepAfter = i == spans.Count - 1 || !hasChanges ? 0 : ContextLines;
                if (openAll || span.Length - keepBefore - keepAfter < MinHidden)
                {
                    AddContext(rows, oldRow, newRow, span.OldStart, span.NewStart, span.Length);
                }
                else
                {
                    AddEqualSpan(rows, oldRow, newRow, span, keepBefore, keepAfter, opened, pinned);
                }

                i++;
                continue;
            }

            // A change: its deleted and inserted runs together.
            int oldStart = span.OldStart, newStart = span.NewStart, oldCount = 0, newCount = 0;
            while (i < spans.Count && spans[i].Kind != DiffSpanKind.Equal)
            {
                if (spans[i].Kind == DiffSpanKind.Deleted)
                {
                    oldCount += spans[i].Length;
                }
                else
                {
                    newCount += spans[i].Length;
                }

                i++;
            }

            changeRows.Add(rows.Count);
            if (mode == DiffMode.Unified)
            {
                for (var k = 0; k < oldCount; k++)
                {
                    oldRow[oldStart + k] = rows.Count;
                    rows.Add(new DiffRow(DiffRowKind.Removed, oldStart + k, -1));
                }

                for (var k = 0; k < newCount; k++)
                {
                    newRow[newStart + k] = rows.Count;
                    rows.Add(new DiffRow(DiffRowKind.Added, -1, newStart + k));
                }
            }
            else
            {
                for (var k = 0; k < Math.Max(oldCount, newCount); k++)
                {
                    var o = k < oldCount ? oldStart + k : -1;
                    var n = k < newCount ? newStart + k : -1;
                    if (o >= 0)
                    {
                        oldRow[o] = rows.Count;
                    }

                    if (n >= 0)
                    {
                        newRow[n] = rows.Count;
                    }

                    var kind = o >= 0 && n >= 0 ? DiffRowKind.Changed : o >= 0 ? DiffRowKind.Removed : DiffRowKind.Added;
                    rows.Add(new DiffRow(kind, o, n));
                }
            }
        }

        AddNoNewlineRows(diff, rows, changeRows, oldRow, newRow);
        return new DiffLayout(diff, mode, rows, changeRows, oldRow, newRow);
    }

    /// <summary>The key a gap is opened by: its first hidden old line.</summary>
    public static int GapKey(DiffRow gap) => gap.OldLine;

    /// <summary>
    /// The row that shows a line, or the gap row that hides it; -1 for a line the side does not have. Unified shows an
    /// unchanged line once, so both sides' line give the same row.
    /// </summary>
    public int RowOf(DiffPosition position)
    {
        var rows = position.Side == DiffSide.Left ? _oldRow : _newRow;
        var index = position.Line - 1;
        return index >= 0 && index < rows.Length ? rows[index] : -1;
    }

    /// <summary>Whether a line is hidden in a gap (its thread would be placed at the gap until it is opened).</summary>
    public bool IsHidden(DiffPosition position)
    {
        var row = RowOf(position);
        return row >= 0 && Rows[row].Kind == DiffRowKind.Gap;
    }

    /// <summary>
    /// The lines a row shows, 1-based, each side it has: an unchanged line both, a removed line the left, an added line
    /// the right; none for a gap or a note row.
    /// </summary>
    public (DiffPosition? Left, DiffPosition? Right) PositionsOf(int row)
    {
        var r = Rows[row];
        if (r.Kind is DiffRowKind.Gap or DiffRowKind.NoNewline)
        {
            return (null, null);
        }

        return (
            r.HasOld ? new DiffPosition(DiffSide.Left, r.OldLine + 1) : null,
            r.HasNew ? new DiffPosition(DiffSide.Right, r.NewLine + 1) : null);
    }

    /// <summary>The first change row after <paramref name="row"/>, or -1 (F7).</summary>
    public int NextChange(int row)
    {
        foreach (var change in ChangeRows)
        {
            if (change > row)
            {
                return change;
            }
        }

        return -1;
    }

    /// <summary>The last change row before <paramref name="row"/>, or -1 (Shift+F7).</summary>
    public int PreviousChange(int row)
    {
        for (var i = ChangeRows.Count - 1; i >= 0; i--)
        {
            if (ChangeRows[i] < row)
            {
                return ChangeRows[i];
            }
        }

        return -1;
    }

    /// <summary>Which change (0-based) a row belongs to: the last change starting at or before it, or -1.</summary>
    public int ChangeIndexOf(int row)
    {
        var index = -1;
        for (var i = 0; i < ChangeRows.Count && ChangeRows[i] <= row; i++)
        {
            index = i;
        }

        return index;
    }

    // An unchanged run long enough to hide: its first keepBefore and last keepAfter lines show, and each pinned line with
    // its context; what is left between them is a gap when it hides at least MinHidden lines and was not opened.
    private static void AddEqualSpan(
        List<DiffRow> rows, int[] oldRow, int[] newRow, DiffSpan span, int keepBefore, int keepAfter, IReadOnlySet<int>? opened, IReadOnlyCollection<DiffPosition>? pinned)
    {
        var shown = new List<(int From, int To)> { (0, keepBefore), (span.Length - keepAfter, span.Length) };
        foreach (var position in pinned ?? [])
        {
            var at = position.Side == DiffSide.Left ? position.Line - 1 - span.OldStart : position.Line - 1 - span.NewStart;
            if (at >= 0 && at < span.Length)
            {
                shown.Add((Math.Max(0, at - ContextLines), Math.Min(span.Length, at + ContextLines + 1)));
            }
        }

        shown.Sort();
        var next = 0;
        foreach (var (from, to) in shown)
        {
            if (from > next)
            {
                AddHidden(rows, oldRow, newRow, span, next, from - next, opened);
            }

            if (to > next)
            {
                AddContext(rows, oldRow, newRow, span.OldStart + Math.Max(next, from), span.NewStart + Math.Max(next, from), to - Math.Max(next, from));
                next = to;
            }
        }

        if (next < span.Length)
        {
            AddHidden(rows, oldRow, newRow, span, next, span.Length - next, opened);
        }
    }

    private static void AddHidden(List<DiffRow> rows, int[] oldRow, int[] newRow, DiffSpan span, int from, int count, IReadOnlySet<int>? opened)
    {
        var key = span.OldStart + from;
        if (count < MinHidden || opened?.Contains(key) == true)
        {
            AddContext(rows, oldRow, newRow, span.OldStart + from, span.NewStart + from, count);
            return;
        }

        var gap = rows.Count;
        rows.Add(new DiffRow(DiffRowKind.Gap, key, span.NewStart + from, count));
        for (var k = 0; k < count; k++)
        {
            oldRow[key + k] = gap;
            newRow[span.NewStart + from + k] = gap;
        }
    }

    private static void AddContext(List<DiffRow> rows, int[] oldRow, int[] newRow, int oldStart, int newStart, int count)
    {
        for (var k = 0; k < count; k++)
        {
            oldRow[oldStart + k] = rows.Count;
            newRow[newStart + k] = rows.Count;
            rows.Add(new DiffRow(DiffRowKind.Context, oldStart + k, newStart + k));
        }
    }

    // "No newline at end of file" under the last line of a side that lacks one, when the other side has one (so the
    // last lines differ and the reason should show).
    private static void AddNoNewlineRows(FileDiff diff, List<DiffRow> rows, List<int> changeRows, int[] oldRow, int[] newRow)
    {
        if (!diff.NewlineAtEndChanged)
        {
            return;
        }

        var side = !diff.Old.EndsWithNewline ? DiffSide.Left : DiffSide.Right;
        var last = side == DiffSide.Left ? diff.Old.Lines.Count - 1 : diff.New.Lines.Count - 1;
        var map = side == DiffSide.Left ? oldRow : newRow;
        var after = map[last];
        if (after < 0 || rows[after].Kind == DiffRowKind.Gap)
        {
            return;
        }

        var at = after + 1;
        rows.Insert(at, new DiffRow(DiffRowKind.NoNewline, side == DiffSide.Left ? last : -1, side == DiffSide.Right ? last : -1));
        Shift(oldRow, at);
        Shift(newRow, at);
        for (var i = 0; i < changeRows.Count; i++)
        {
            if (changeRows[i] >= at)
            {
                changeRows[i]++;
            }
        }
    }

    private static void Shift(int[] map, int from)
    {
        for (var i = 0; i < map.Length; i++)
        {
            if (map[i] >= from)
            {
                map[i]++;
            }
        }
    }
}
