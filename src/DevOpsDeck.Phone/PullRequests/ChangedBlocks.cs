namespace DevOpsDeck.Phone.PullRequests;

/// <summary>The blocks of changed lines of a file as it is drawn, and where "Next change" goes among them.</summary>
public static class ChangedBlocks
{
    /// <summary>
    /// The row each block begins at. Comments and notes inside a block do not end it, so they are passed and never stopped
    /// at; an unchanged line or a gap does. An added file is one block.
    /// </summary>
    public static IReadOnlyList<int> In(IReadOnlyList<FileRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        List<int> blocks = [];
        var isInOne = false;
        for (var i = 0; i < rows.Count; i++)
        {
            switch (rows[i])
            {
                case CodeRow { Change: not LineChange.None }:
                    if (!isInOne)
                    {
                        blocks.Add(i);
                        isInOne = true;
                    }

                    break;
                case CodeRow or GapRow:
                    isInOne = false;
                    break;
                case NoteRow or ThreadRow:
                    break;
            }
        }

        return blocks;
    }

    /// <summary>Which block to go to, and whether that began over from the first.</summary>
    /// <param name="tops">Where each block begins, at least one.</param>
    /// <param name="screenTop">What is at the top of the screen.</param>
    /// <param name="last">
    /// The block gone to last, while the screen has not been moved since; else null. It is what keeps the next tap from
    /// finding the same one, which lies a little below the top, and the last ones of a file that cannot be scrolled to the top.
    /// </param>
    public static (int Block, bool BeganOver) Next(IReadOnlyList<double> tops, double screenTop, int? last)
    {
        ArgumentNullException.ThrowIfNull(tops);
        if (last is { } from)
        {
            return from + 1 < tops.Count ? (from + 1, false) : (0, true);
        }

        for (var i = 0; i < tops.Count; i++)
        {
            if (tops[i] > screenTop + 1)
            {
                return (i, false);
            }
        }

        return (0, true);
    }

    /// <summary>
    /// The row of <paramref name="after"/> that keeps the place of the line at <paramref name="index"/> of
    /// <paramref name="before"/>: that line, else the nearest one further down that is still shown, else the nearest above;
    /// null when there is no line. <c>From</c> is the row of <paramref name="before"/> that was found.
    /// </summary>
    public static (int Row, int From)? Kept(IReadOnlyList<FileRow> before, int index, IReadOnlyList<FileRow> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        Dictionary<LineKey, int> shown = [];
        for (var i = 0; i < after.Count; i++)
        {
            if (after[i] is CodeRow line)
            {
                shown.TryAdd(new LineKey(line.Number, line.Change), i);
            }
        }

        for (var i = Math.Max(0, index); i < before.Count; i++)
        {
            if (Find(i) is { } row)
            {
                return (row, i);
            }
        }

        for (var i = Math.Min(index, before.Count) - 1; i >= 0; i--)
        {
            if (Find(i) is { } row)
            {
                return (row, i);
            }
        }

        return null;

        int? Find(int i) => before[i] is CodeRow line && shown.TryGetValue(new LineKey(line.Number, line.Change), out var row) ? row : null;
    }
}
