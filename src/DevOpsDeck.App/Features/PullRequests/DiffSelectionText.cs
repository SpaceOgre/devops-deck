using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Lines of a diff for "Send to Claude": their numbers, which version they are of, and their text.</summary>
public sealed record DiffSelectionText(int From, int To, string Version, string Text)
{
    /// <summary>
    /// The lines selected (whole lines), else the cursor's, else the first change's, as "Send to Claude" quotes them; null
    /// without a diff. Side by side the selection's side is taken; in unified, lines both removed and added are marked.
    /// </summary>
    public static DiffSelectionText? Of(DiffLayout? shown, DiffTextRange? selected, int cursorRow, DiffSide? cursorSide)
    {
        if (shown is not { Rows.Count: > 0 } layout)
        {
            return null;
        }

        var (start, end, side) = selected is { } range
            ? (range.StartRow, range.EndColumn == 0 && range.EndRow > range.StartRow ? range.EndRow - 1 : range.EndRow, range.Side)
            : cursorRow >= 0 ? (cursorRow, cursorRow, cursorSide)
            : layout.ChangeRows.Count > 0 ? (layout.ChangeRows[0], layout.ChangeRows[0], null)
            : (0, 0, (DiffSide?)null);
        start = Math.Clamp(start, 0, layout.Rows.Count - 1);
        end = Math.Clamp(end, start, layout.Rows.Count - 1);
        var rows = layout.Rows.Skip(start).Take(end - start + 1).Where(r => r.Kind != DiffRowKind.NoNewline).ToList();
        var old = side == DiffSide.Left || !rows.Any(r => r.HasNew);
        var mixed = side is null && !old && rows.Any(r => r.HasOld && !r.HasNew);
        var lines = new List<string>();
        var numbers = new List<int>();
        foreach (var row in rows)
        {
            if (row.Kind == DiffRowKind.Gap)
            {
                lines.Add("⋯");
            }
            else if (mixed)
            {
                if (row.HasNew)
                {
                    numbers.Add(row.NewLine + 1);
                    lines.Add((row.HasOld ? "  " : "+ ") + layout.Diff.New.Lines[row.NewLine]);
                }
                else
                {
                    lines.Add("- " + layout.Diff.Old.Lines[row.OldLine]);
                }
            }
            else if (old ? row.HasOld : row.HasNew)
            {
                numbers.Add((old ? row.OldLine : row.NewLine) + 1);
                lines.Add(old ? layout.Diff.Old.Lines[row.OldLine] : layout.Diff.New.Lines[row.NewLine]);
            }
        }

        if (numbers.Count == 0)
        {
            return null;
        }

        var version = mixed ? "the diff (lines marked - were removed) of" : old ? "the old version before" : "the new version of";
        return new DiffSelectionText(numbers[0], numbers[^1], version, string.Join('\n', lines));
    }

    /// <summary>The text selected on one line of the diff (the find box's first text), or null.</summary>
    public static string? OneLine(DiffLayout? shown, DiffTextRange? selected)
    {
        if (selected is not { } range || range.StartRow != range.EndRow || shown is not { } layout
            || range.StartRow < 0 || range.StartRow >= layout.Rows.Count)
        {
            return null;
        }

        var row = layout.Rows[range.StartRow];
        var side = range.Side ?? (row.HasNew ? DiffSide.Right : DiffSide.Left);
        var line = side == DiffSide.Left ? row.HasOld ? layout.Diff.Old.Lines[row.OldLine] : null : row.HasNew ? layout.Diff.New.Lines[row.NewLine] : null;
        if (line is null || row.Kind is DiffRowKind.Gap or DiffRowKind.NoNewline)
        {
            return null;
        }

        var from = Math.Clamp(Math.Min(range.StartColumn, range.EndColumn), 0, line.Length);
        var to = Math.Clamp(Math.Max(range.StartColumn, range.EndColumn), 0, line.Length);
        return to > from ? line[from..to] : null;
    }
}
