using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>What a version's pane, and its screen on the phone, says first.</summary>
public static class ReleaseAttention
{
    /// <summary>
    /// In this order: where it failed or was stopped, and the furthest environment that runs it now; where it waits for
    /// approval; that it is not tagged yet; what the runs read say when none deployed it. Null when nothing needs attention.
    /// </summary>
    /// <param name="next">The version when it is not tagged yet, else null.</param>
    /// <param name="news">What the runs read say when none deployed it.</param>
    /// <param name="environments">Its environments, in promotion order.</param>
    /// <param name="runsReadSince">Since when the runs read cover every environment, or null when some has none read.</param>
    /// <param name="whose">Whose approval a waiting run waits for; null says only that it waits.</param>
    public static PaneAttention? Of(NextVersion? next, RunNews news, IReadOnlyList<EnvironmentLine> environments, DateTimeOffset? runsReadSince, Func<RunLine, ApprovalWaitsFor>? whose = null)
    {
        ArgumentNullException.ThrowIfNull(environments);
        if (next is not null)
        {
            return PaneAttention.Of(StatusKind.Neutral, [NextText(next)]);
        }

        var failed = Failures(environments);
        var waiting = Waiting(environments);
        if (failed.Count == 0 && waiting.Count == 0)
        {
            return PaneAttention.Of(StatusKind.Neutral, [RunNewsText(news, runsReadSince)]);
        }

        var waits = waiting.Count == 0 ? null : WaitText(waiting, whose);
        if (failed.Count == 0)
        {
            return new PaneAttention(StatusKind.Waiting, waits!, waiting.Select(r => r.When).Distinct().ToList() is [var queued] ? WordText.Capital(queued) : null);
        }

        // "failed on A and B, rejected on C"; a date alone says enough of one.
        var what = string.Join(", ", failed.GroupBy(r => r.Word).Select(g => $"{g.Key} on {Places([.. g])}"));
        var times = failed.Select(r => failed.Count == 1 ? r.When : $"{r.Place}: {r.When}");
        return new PaneAttention(
            failed[0].Status == StatusKind.Neutral && waits is not null ? StatusKind.Waiting : failed[0].Status,
            environments.LastOrDefault(e => e.RunsNow && e.State == ReleaseCellState.Succeeded) is { } reached
                ? $"In {reached.Environment}, but {what}"
                : WordText.Capital(what),
            string.Join('\n', waits is null ? times : times.Append(waits)));
    }

    /// <summary>The runs of it that wait for an approval.</summary>
    public static IReadOnlyList<RunLine> Waiting(IReadOnlyList<EnvironmentLine> environments) =>
        [.. environments.SelectMany(e => e.Runs).Where(r => r is { IsLater: false, State: ReleaseCellState.Waiting })];

    // "Waits for your approval on Test, for others on Demo". A place whose approval is not known to be anyone's is only waited for.
    private static string WaitText(IReadOnlyList<RunLine> waiting, Func<RunLine, ApprovalWaitsFor>? whose)
    {
        var parts = waiting
            .GroupBy(r => whose?.Invoke(r) ?? ApprovalWaitsFor.NotKnown)
            .OrderBy(g => g.Key switch { ApprovalWaitsFor.Me => 0, ApprovalWaitsFor.Others => 1, ApprovalWaitsFor.NotKnown => 2 })
            .Select(g => (g.Key switch
            {
                ApprovalWaitsFor.Me => "for your approval",
                ApprovalWaitsFor.Others => "for others",
                ApprovalWaitsFor.NotKnown => "for approval",
            }) + $" on {Places([.. g])}");
        return $"Waits {string.Join(", ", parts)}";
    }

    /// <summary>
    /// Where it failed or was stopped and that still matters (its target has had no higher version since), what is broken
    /// first, then what a timeout or a check stopped, then what someone rejected.
    /// </summary>
    public static IReadOnlyList<RunLine> Failures(IReadOnlyList<EnvironmentLine> environments) =>
    [
        .. environments
            .SelectMany(e => e.Runs)
            .Where(r => r is { IsLater: false, State: ReleaseCellState.Failed, IsPassed: false })
            .OrderBy(r => r.Weight),
    ];

    // "Test and Demo", "Demo (api and web)".
    private static string Places(IReadOnlyList<RunLine> runs) => WordText.Join(
        [.. runs.GroupBy(r => r.Environment).Select(g => g.Any(r => r.App is null) ? g.Key : $"{g.Key} ({WordText.Join([.. g.Select(r => r.App!)])})")]);

    // What the runs read say when none of them deployed the tag.
    private static string? RunNewsText(RunNews news, DateTimeOffset? since) => news switch
    {
        RunNews.Never => "No deploy run went out from it\nThe runs read reach back to its tag.",
        RunNews.NotYet => "No deploy run yet",
        RunNews.OutsideRunsRead => "No deploy run among the runs read\n" + (since is { } at
            ? $"They reach back to {ReleaseGroups.DayWithWeek(DateOnly.FromDateTime(at.UtcDateTime))} only."
            : "On some environment none was read, or one could not be."),
        RunNews.Ran => null,
    };

    // A next version: what its branch has since the last tag, or when it is expected.
    private static string NextText(NextVersion next)
    {
        var expected = next.ExpectedOn is { } day ? $"Expected {ReleaseGroups.DayWithWeek(day)}, at its sprint's freeze." : null;
        return "Not tagged yet"
            + (expected is null ? string.Empty : $"\n{expected}")
            + (next.Range is { } range
                ? $"\nBelow is what {next.Branch} has since {range.From.Name}."
                : $"\nIts commits are counted from {next.After ?? "the version before it"} once that is tagged.");
    }
}
