using System.Globalization;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>What the lists and panes of versions say in a word or a line, so that they say the same of the same data.</summary>
public static class ReleaseWords
{
    /// <summary><c>deployed</c>, <c>waiting for approval</c>, …</summary>
    public static string TextOf(ReleaseCellState state) => state switch
    {
        ReleaseCellState.Succeeded => "deployed",
        ReleaseCellState.Failed => "failed",
        ReleaseCellState.Canceled => "cancelled",
        ReleaseCellState.Running => "deploying",
        ReleaseCellState.Queued => "queued",
        ReleaseCellState.MayCome => "queued, and may go there",
        ReleaseCellState.Waiting => "waiting for approval",
        ReleaseCellState.Superseded => "superseded",
        ReleaseCellState.Skipped => "skipped (hotfix): the environment went from a lower patch of its line straight to a higher one",
        ReleaseCellState.NotInRunsRead => "not in the runs read (an older one, or one that could not be read, may have deployed it)",
        ReleaseCellState.NotRun => "not deployed",
    };

    /// <summary>A state as a status colour; what a failure was is its deployment's to say (<see cref="RunLine.Status"/>).</summary>
    public static StatusKind StatusOf(ReleaseCellState state) => state switch
    {
        ReleaseCellState.Succeeded => StatusKind.Succeeded,
        ReleaseCellState.Failed => StatusKind.Failed,
        ReleaseCellState.Running or ReleaseCellState.Queued => StatusKind.Running,
        ReleaseCellState.Waiting => StatusKind.Waiting,
        ReleaseCellState.NotRun or ReleaseCellState.Canceled or ReleaseCellState.MayCome or ReleaseCellState.Superseded or ReleaseCellState.Skipped or ReleaseCellState.NotInRunsRead => StatusKind.Neutral,
    };

    /// <summary>The colour of the cell that needs attention most (<see cref="RunLine.Weight"/>'s order).</summary>
    public static StatusKind StatusOf(IReadOnlyCollection<EnvironmentLine> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        return cells.MinBy(c => c.Weight)?.Status ?? StatusKind.Neutral;
    }

    /// <summary>
    /// The row's word on its runs: <c> · no deploy run</c> only when the runs read reach back to its tag, <c> · no deploy
    /// run yet</c> for a tag younger than <see cref="LineReleases.NotYetFor"/>, and nothing otherwise (its runs may be older
    /// than those read).
    /// </summary>
    public static string RunNewsText(RunNews news) => news switch
    {
        RunNews.Never => " · no deploy run",
        RunNews.NotYet => " · no deploy run yet",
        RunNews.Ran or RunNews.OutsideRunsRead => string.Empty,
    };

    /// <summary>
    /// A next row's line: <c>next · release/2.8 since v2.8.0, not tagged yet</c>, <c>next · main since v2.8.0 · expected Mon 28
    /// Dec · w53</c>, or without a range <c>next · expected Mon 11 Jan · w2, after v2.9.0</c>.
    /// </summary>
    /// <param name="next">The version.</param>
    /// <param name="last">The version its branch is known to have no commits since: <c>next · release/2.8, no new commits since v2.8.1</c>.</param>
    public static string NextText(NextVersion next, string? last = null)
    {
        ArgumentNullException.ThrowIfNull(next);
        var expected = next.ExpectedOn is { } day ? $"expected {ReleaseGroups.DayWithWeek(day)}" : null;
        if (next.Range is not null && last is not null)
        {
            return $"next · {next.Branch}, no new commits since {last}" + (expected is null ? string.Empty : $" · {expected}");
        }

        if (next.Range is { } range)
        {
            return expected is null
                ? $"next · {next.Branch} since {range.From.Name}, not tagged yet"
                : $"next · {next.Branch} since {range.From.Name} · {expected}";
        }

        return $"next · {expected ?? "not tagged yet"}" + (next.After is { } after ? $", after {after}" : string.Empty);
    }

    /// <summary>UTC, as the tag dates and sprint days are read.</summary>
    public static string TimeOf(DateTimeOffset time) =>
        time.ToUniversalTime().ToString("ddd d MMM HH:mm 'UTC'", CultureInfo.InvariantCulture);
}
