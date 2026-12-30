namespace DevOpsDeck.Phone.PullRequests;

/// <summary>One of the things to do with a file or a log that has a button.</summary>
public enum CodeTool
{
    /// <summary>The arrows to the files beside this one, and which of them it is, which opens them all.</summary>
    Files,
    NextChange,
    WholeFile,
    Wrap,
    Find,

    /// <summary>A changed file's viewed mark, where there is one row; else it is a button of its own under the file.</summary>
    Viewed,
}

/// <param name="IsOneRow">The tools are beside the name; else in a row of their own at the bottom.</param>
/// <param name="InRow">The tools that have a button, in the order they are shown.</param>
/// <param name="UnderDots">Those that have no room: they are in the sheet of the dots.</param>
public sealed record CodeBarPlan(bool IsOneRow, IReadOnlyList<CodeTool> InRow, IReadOnlyList<CodeTool> UnderDots);

/// <summary>
/// Which buttons stand where over and under a file or a log: one row when the screen is wide enough, as a phone on its side,
/// else the name above and the tools below. What has no room is under the dots.
/// </summary>
public static class CodeBarRules
{
    /// <summary>The least a finger hits, which is every button's width.</summary>
    public const double Touch = 48;

    /// <summary>The line between the files and the rest.</summary>
    public const double Separator = 9;

    /// <summary>The narrowest screen with everything in one row: a phone on its side, not one held upright.</summary>
    public const double OneRowFrom = 560;

    /// <summary>The room the name keeps beside the tools, at the normal text size.</summary>
    public const double Name = 160;

    /// <summary>What goes under the dots first when there is no room.</summary>
    private static readonly CodeTool[] _givesWay = [CodeTool.Wrap, CodeTool.NextChange, CodeTool.WholeFile];

    /// <param name="width">The screen's width in dp.</param>
    /// <param name="textFactor">Android's font size setting, 1 when not changed.</param>
    /// <param name="filesLabel">How wide "1 of 45" is drawn.</param>
    /// <param name="tools">The tools this file or log has, in their order.</param>
    public static CodeBarPlan Of(double width, double textFactor, double filesLabel, IReadOnlyList<CodeTool> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        var isOneRow = IsOneRow(width);

        // Beside back, the name and the dots; or a row of their own.
        var room = isOneRow ? width - (2 * Touch) - (Name * Math.Clamp(textFactor, 1, 1.3)) : width;
        List<CodeTool> inRow = [.. tools];
        List<CodeTool> under = [];
        foreach (var tool in _givesWay)
        {
            if (Width(inRow, filesLabel) > room && inRow.Remove(tool))
            {
                under.Add(tool);
            }
        }

        return new CodeBarPlan(isOneRow, inRow, under);
    }

    public static bool IsOneRow(double width) => width >= OneRowFrom;

    /// <summary>What the buttons of <paramref name="tools"/> need beside each other.</summary>
    public static double Width(IReadOnlyList<CodeTool> tools, double filesLabel)
    {
        ArgumentNullException.ThrowIfNull(tools);
        var width = tools.Sum(t => t == CodeTool.Files ? (2 * Touch) + Math.Max(Touch, filesLabel) : Touch);
        return tools.Count > 1 && tools.Contains(CodeTool.Files) ? width + Separator : width;
    }
}
