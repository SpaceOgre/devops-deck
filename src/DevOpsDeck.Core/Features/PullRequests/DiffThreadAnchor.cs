using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Where a comment thread sits in a file's diff, as Azure DevOps anchors one: the file, the side (its
/// <c>threadContext.rightFileStart</c>/<c>rightFileEnd</c> for the new side, <c>leftFileStart</c>/<c>leftFileEnd</c> for
/// the old), the first and last line and character (all from 1), and the <c>pullRequestThreadContext</c>: the file's
/// <c>changeTrackingId</c> and the iterations compared (<c>iterationContext</c>: the first and the latest, "All changes").
/// Threads are placed by <see cref="DiffThreads"/>; a new one on a line or a selection is made by <see cref="ForRow"/> or
/// <see cref="ForRange"/> and sent by <see cref="AddPullRequestLineComment"/>.
/// </summary>
/// <param name="FilePath">The file's path with its leading <c>/</c>.</param>
/// <param name="Side">Left: the old side; right: the new side.</param>
/// <param name="StartLine">The first line, from 1.</param>
/// <param name="StartOffset">The first character on it, from 1.</param>
/// <param name="EndLine">The last line.</param>
/// <param name="EndOffset">The character after the last one on it (a whole line: its length plus 1).</param>
/// <param name="ChangeTrackingId">The file's id across iterations.</param>
/// <param name="FirstIteration">The first iteration compared (1: the pull request's base).</param>
/// <param name="SecondIteration">The iteration whose files are shown (the latest).</param>
public sealed record DiffThreadAnchor(
    string FilePath,
    DiffSide Side,
    int StartLine,
    int StartOffset,
    int EndLine,
    int EndOffset,
    int ChangeTrackingId,
    int FirstIteration,
    int SecondIteration)
{
    /// <summary>
    /// The anchor of a new thread on a row ("comment on this line"): an unchanged line is anchored on the new
    /// side, as the web does; a removed line on the old side; an added one on the new side. Side by side, the side
    /// clicked decides. A gap or note row has none (null). The whole line unless a character range is given.
    /// </summary>
    public static DiffThreadAnchor? ForRow(
        DiffLayout layout, int row, DiffSide? side, ChangedFile file, int latestIteration, (int Start, int End)? characters = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(file);
        if (row < 0 || row >= layout.Rows.Count)
        {
            return null;
        }

        var (left, right) = layout.PositionsOf(row);
        var position = side switch
        {
            DiffSide.Left => left,
            DiffSide.Right => right,
            null => right ?? left,
        };
        if (position is not { } p)
        {
            return null;
        }

        var text = p.Side == DiffSide.Left ? layout.Diff.Old.Lines[p.Line - 1] : layout.Diff.New.Lines[p.Line - 1];
        var (start, end) = characters ?? (0, text.Length);
        start = Math.Clamp(start, 0, text.Length);
        end = Math.Clamp(end, start, text.Length);
        return new DiffThreadAnchor(file.Path, p.Side, p.Line, start + 1, p.Line, end + 1, file.ChangeTrackingId, 1, latestIteration);
    }

    /// <summary>
    /// The anchor of a new thread on selected text (a range comment): from its first character to the character after
    /// its last, on one side. Side by side, the side selected; unified, the new side when every row selected has a new
    /// line (an unchanged or added one), else the old side when every row has an old line; a selection over both removed
    /// and added lines, or over a gap or note row only, has none (null), and the comment goes on the cursor's line.
    /// </summary>
    public static DiffThreadAnchor? ForRange(DiffLayout layout, DiffTextRange range, ChangedFile file, int latestIteration)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(file);
        var (startRow, startColumn, endRow, endColumn) = (range.StartRow, range.StartColumn, range.EndRow, range.EndColumn);

        // A drag that ends at the start of a line ends on the line before it.
        if (endRow > startRow && endColumn == 0)
        {
            endRow--;
            endColumn = int.MaxValue;
        }

        if (startRow < 0 || endRow >= layout.Rows.Count || endRow < startRow)
        {
            return null;
        }

        var rows = Enumerable.Range(startRow, endRow - startRow + 1).Select(r => layout.Rows[r]).ToList();
        if (rows.Any(r => r.Kind is DiffRowKind.Gap or DiffRowKind.NoNewline))
        {
            return null;
        }

        DiffSide side;
        if (range.Side is { } chosen)
        {
            side = chosen;
            if (rows.Any(r => chosen == DiffSide.Left ? !r.HasOld : !r.HasNew))
            {
                return null;
            }
        }
        else if (rows.All(r => r.HasNew))
        {
            side = DiffSide.Right;
        }
        else if (rows.All(r => r.HasOld))
        {
            side = DiffSide.Left;
        }
        else
        {
            return null;
        }

        var lines = side == DiffSide.Left ? layout.Diff.Old.Lines : layout.Diff.New.Lines;
        int LineOf(DiffRow r) => side == DiffSide.Left ? r.OldLine : r.NewLine;
        var first = LineOf(layout.Rows[startRow]);
        var last = LineOf(layout.Rows[endRow]);
        var start = Math.Clamp(startColumn, 0, lines[first].Length);
        var end = Math.Clamp(endColumn, 0, lines[last].Length);
        if (first == last && end <= start)
        {
            return null;
        }

        return new DiffThreadAnchor(file.Path, side, first + 1, start + 1, last + 1, end + 1, file.ChangeTrackingId, 1, latestIteration);
    }

    /// <summary>
    /// An existing thread's anchor read from its <c>threadContext</c>: on the new side when it has a right start, else on
    /// the old side; null for a thread on the pull request itself or one without a line.
    /// </summary>
    public static DiffThreadAnchor? FromContext(
        string? filePath, (int Line, int Offset)? rightStart, (int Line, int Offset)? rightEnd, (int Line, int Offset)? leftStart, (int Line, int Offset)? leftEnd)
    {
        if (filePath is null)
        {
            return null;
        }

        if (rightStart is { } rs)
        {
            var re = rightEnd ?? rs;
            return new DiffThreadAnchor(filePath, DiffSide.Right, rs.Line, rs.Offset, re.Line, re.Offset, 0, 0, 0);
        }

        if (leftStart is { } ls)
        {
            var le = leftEnd ?? ls;
            return new DiffThreadAnchor(filePath, DiffSide.Left, ls.Line, ls.Offset, le.Line, le.Offset, 0, 0, 0);
        }

        return null;
    }
}
