namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>The sizes a job log's steps column works with, from the tokens (the view reads them).</summary>
/// <param name="Width">The column's width until dragged (<c>Size.LogSteps.Column</c>).</param>
/// <param name="Min">The column's narrowest (<c>Size.LogSteps.Column.Min</c>).</param>
/// <param name="LogMin">The narrowest the log may be beside the column (<c>Size.Log.WithSteps.Min</c>).</param>
/// <param name="Splitter">The divider between them (<c>Size.Splitter</c>).</param>
public sealed record LogStepsLimits(double Width, double Min, double LogMin, double Splitter)
{
    /// <summary>The tokens' values, for tests and before the view has read them.</summary>
    public static LogStepsLimits Standard { get; } = new(320, 200, 480, 4);

    /// <summary>The narrowest pane the column shows beside the log in: its minimum, the divider and the log's minimum.</summary>
    public double PaneMin => Min + Splitter + LogMin;
}

/// <summary>Where a job's steps go, as <see cref="JobLogLayout.Compute"/> lays them out.</summary>
/// <param name="Beside">A full-height column left of the log (wide); false: above the log (narrow).</param>
/// <param name="Width">The column's width while beside.</param>
/// <param name="Max">
/// The widest a drag may make it while beside: what leaves the log its minimum in this pane. Part of the value, so a
/// pane resized wider or narrower lays the column out again (a review finding: the limit set at the last layout stayed,
/// and a drag after narrowing squeezed the log under its minimum).
/// </param>
public readonly record struct LogStepsColumn(bool Beside, double Width, double Max);

/// <summary>
/// Where an open job's steps go, a rule with no Avalonia types: a full-height column left of the log while the log keeps
/// <see cref="LogStepsLimits.LogMin"/> beside the column's minimum (at its saved width, narrowed to leave the log its
/// minimum); in a narrower pane (the side pane, narrow mode's stage) above the log. As the file tree beside a diff
/// (<c>FileTreeLayout</c>), without a toggle: the steps are how a job's log is chosen, so they always show.
/// </summary>
public static class JobLogLayout
{
    public static LogStepsColumn Compute(double pane, double? saved, LogStepsLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        // Not measured yet: above the log, the layout that fits any pane (the view gives the width while measuring, so a
        // wide pane's first frame is laid out wide; a review finding: a 440 px side pane drew wide, then flipped).
        if (double.IsNaN(pane) || double.IsInfinity(pane) || pane <= 0)
        {
            return new LogStepsColumn(false, 0, 0);
        }

        var room = pane - limits.Splitter - limits.LogMin;
        return room < limits.Min
            ? new LogStepsColumn(false, 0, 0)
            : new LogStepsColumn(true, Math.Clamp(saved ?? limits.Width, limits.Min, room), room);
    }
}
