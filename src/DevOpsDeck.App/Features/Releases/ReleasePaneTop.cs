using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// What a version's pane shows above its contents (<see cref="ReleaseDetailViewModel.Top"/>): when it was tagged, what needs
/// attention first, and More. The actions and their checks are the pane's.
/// </summary>
public sealed class ReleasePaneTop : ObservableObject
{
    private readonly ReleaseDetailViewModel _pane;
    private readonly IReleaseDetailHost _host;

    internal ReleasePaneTop(ReleaseDetailViewModel pane, IReleaseDetailHost host)
    {
        (_pane, _host) = (pane, host);
        pane.ContentsLoad.PropertyChanged += (_, _) => RefreshRead();
    }

    /// <summary><c>Tagged Mon 14 Dec 08:05 UTC</c>; null for a next version.</summary>
    public string? Tagged => _pane.Selected?.Tag is not { } tag ? null
        : tag.Date is { } date ? $"Tagged {ReleaseWords.TimeOf(date)}" : "Tagged (date not read)";

    /// <summary>What kind of tag it is, for the tagged line's tooltip.</summary>
    public string? TagKind => _pane.Selected?.Tag is not { } tag ? null : tag.IsAnnotated ? "An annotated tag" : "A lightweight tag";

    /// <summary>The first eight characters of the tagged commit; null for a next version.</summary>
    public string? Commit => _pane.Selected?.Tag?.CommitId is { } id ? id[..Math.Min(8, id.Length)] : null;

    /// <summary>The last read of the versions, the deployments or the contents failed: the time in the header stands out.</summary>
    public bool IsReadOld => _pane.HasSelection && (_host.IsReadFailed || _pane.ContentsLoad.Failed);

    /// <summary>What needs attention first, or null.</summary>
    public PaneAttention? Attention => _pane.Selected is { } row ? ReleaseAttention.Of(row, _pane.EnvironmentLines, _host.RunsReadSince) : null;

    /// <summary>The run the box tells of first, as its button; null when it tells of no failure.</summary>
    public CursorItem? FailedRun => ReleaseAttention.Failures(_pane.EnvironmentLines) is [var first, ..] ? first.Link : null;

    /// <summary>The row's only content.</summary>
    public IReadOnlyList<MenuEntry> More => _pane.Selected is null ? [] :
    [
        MenuEntry.For(_pane.CopyIdAction),
        MenuEntry.For(_pane.CopyLinkAction),
        MenuEntry.For(_pane.OpenAction),
    ];

    /// <summary>A list or the contents were read again, or could not be.</summary>
    internal void RefreshRead() => OnPropertyChanged(nameof(IsReadOld));

    /// <summary>Another version, or what is known of it changed.</summary>
    internal void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>What a version's pane says first.</summary>
public static class ReleaseAttention
{
    /// <summary>
    /// In this order: where it failed or was stopped, and the furthest environment that runs it now; where it waits for
    /// approval; that it is not tagged yet; what the runs read say when none deployed it. Null when nothing needs attention.
    /// </summary>
    /// <param name="row">The version.</param>
    /// <param name="environments">Its environments, in promotion order.</param>
    /// <param name="runsReadSince">Since when the runs read cover every environment, or null when some has none read.</param>
    public static PaneAttention? Of(ReleaseRowViewModel row, IReadOnlyList<EnvironmentLine> environments, DateTimeOffset? runsReadSince)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(environments);
        if (row.Next is { } next)
        {
            return PaneAttention.Of(StatusKind.Neutral, [NextText(next)]);
        }

        var failed = Failures(environments);
        var waiting = environments.SelectMany(e => e.Runs).Where(r => r is { IsLater: false, State: ReleaseCellState.Waiting }).ToList();
        if (failed.Count == 0 && waiting.Count == 0)
        {
            return PaneAttention.Of(StatusKind.Neutral, [RunNewsText(row.RunNews, runsReadSince)]);
        }

        var waits = waiting.Count == 0 ? null : $"Waits for approval on {Places(waiting)}";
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
        _ => null,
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
