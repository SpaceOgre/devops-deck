using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;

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
        : tag.Date is { } date ? $"Tagged {ReleaseDetailViewModel.TimeOf(date)}" : "Tagged (date not read)";

    /// <summary>What kind of tag it is, for the tagged line's tooltip.</summary>
    public string? TagKind => _pane.Selected?.Tag is not { } tag ? null : tag.IsAnnotated ? "An annotated tag" : "A lightweight tag";

    /// <summary>The first eight characters of the tagged commit; null for a next version.</summary>
    public string? Commit => _pane.Selected?.Tag?.CommitId is { } id ? id[..Math.Min(8, id.Length)] : null;

    /// <summary>The last read of the versions, the deployments or the contents failed: the time in the header stands out.</summary>
    public bool IsReadOld => _pane.HasSelection && (_host.IsReadFailed || _pane.ContentsLoad.Failed);

    /// <summary>What needs attention first, or null.</summary>
    public PaneAttention? Attention => _pane.Selected is { } row ? ReleaseAttention.Of(row, _pane.EnvironmentLines, _host.RunsReadSince) : null;

    /// <summary>The run the box tells of, as its button: the first environment's where it failed; null when none did.</summary>
    public CursorItem? FailedRun => _pane.EnvironmentLines.FirstOrDefault(l => l.State == ReleaseCellState.Failed)?.Run;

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
    /// In this order: where it failed (and the furthest environment it did reach), where it waits for approval, that it is
    /// not tagged yet, what the runs read say when none deployed it. Null when nothing needs attention.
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

        var failed = environments.Where(e => e.State == ReleaseCellState.Failed).ToList();
        var waiting = environments.Where(e => e.State == ReleaseCellState.Waiting).ToList();
        if (failed.Count == 0 && waiting.Count == 0)
        {
            return PaneAttention.Of(StatusKind.Neutral, [RunNewsText(row.RunNews, runsReadSince)]);
        }

        // A date alone says enough of one environment.
        var waits = waiting.Count == 0 ? null : $"Waits for approval on {WordText.Join([.. waiting.Select(e => e.Environment)])}";
        if (failed.Count == 0)
        {
            return new PaneAttention(StatusKind.Waiting, waits!, waiting is [{ When: { } since }] ? $"Since {since}" : null);
        }

        var names = WordText.Join([.. failed.Select(e => e.Environment)]);
        var times = failed.Where(e => e.When is not null).Select(e => failed.Count == 1 ? e.When! : $"{e.Environment}: {e.When}");
        var under = string.Join('\n', waits is null ? times : times.Append(waits));
        return new PaneAttention(
            StatusKind.Failed,
            environments.LastOrDefault(e => e.State == ReleaseCellState.Succeeded) is { } reached ? $"In {reached.Environment}, but failed on {names}" : $"Failed on {names}",
            under.Length == 0 ? null : under);
    }

    // What the runs read say when none of them deployed the tag.
    private static string? RunNewsText(RunNews news, DateTimeOffset? since) => news switch
    {
        RunNews.Never => "No deploy run went out from it\nThe runs read reach back to its tag.",
        RunNews.NotYet => "No deploy run yet",
        RunNews.OutsideRunsRead => "No deploy run among the runs read\n" + (since is { } at
            ? $"They reach back to {ReleaseGroups.DayWithWeek(DateOnly.FromDateTime(at.UtcDateTime))} only."
            : "On some environment none was read."),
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

/// <summary>One environment's fact in the version pane.</summary>
/// <param name="Environment">The environment's name.</param>
/// <param name="State">The version's state there.</param>
/// <param name="Status">The same as a status colour.</param>
/// <param name="When">When its latest deployment there was, in words; null without one.</param>
/// <param name="Run">That deployment's run, which a click opens beside; null without one.</param>
public sealed record EnvironmentLine(string Environment, ReleaseCellState State, StatusKind Status, string? When, CursorItem? Run = null)
{
    /// <summary>Whether a deployment of it was read there.</summary>
    public bool Ran => Run is not null;

    /// <summary>The state in words.</summary>
    public string Text => State switch
    {
        ReleaseCellState.Superseded => "superseded",
        ReleaseCellState.Skipped => "skipped",
        ReleaseCellState.NotInRunsRead => "not in the runs read",
        _ => ReleaseCellViewModel.TextOf(State),
    };

    /// <summary>When, or why where the state alone does not say it; null for neither.</summary>
    public string? Note => State switch
    {
        ReleaseCellState.Superseded => $"{(When is null ? string.Empty : When + "\n")}a higher version is already deployed",
        ReleaseCellState.Skipped => "it went straight to a higher patch",
        _ => When,
    };
}
