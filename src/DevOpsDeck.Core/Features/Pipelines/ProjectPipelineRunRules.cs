using System.Globalization;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The Pipelines page's rules: which of the project's runs it reads (one list call: the runs queued in the window, 7, 30
/// or 90 days back from midnight UTC, newest queued first, at most <see cref="MaxRuns"/>, of the pipelines not hidden),
/// how it groups them (Running, then Completed newest finished first), whose they are (the scope), how many rows each
/// group shows (<see cref="FirstShown"/>, then <see cref="MoreStep"/> more at a time), and which runs get their timeline
/// with the list (<see cref="TimelinesToRead"/>). Unlike home it hides no failure: one a later success replaced still shows.
/// </summary>
public static class ProjectPipelineRunRules
{
    /// <summary>How many rows each group shows at first (and after a filter, scope, window or hide-list change).</summary>
    public const int FirstShown = 50;

    /// <summary>How many more rows "Show more" adds to a group.</summary>
    public const int MoreStep = 50;

    /// <summary>
    /// The longest <c>definitions</c> value sent, escaped as the request writes it (each comma is <c>%2C</c>): with the
    /// path and the other parameters the address stays under 2,048 characters, the limit common servers and proxies
    /// keep. About 220 pipelines of five-digit ids; with more kept, the call reads every pipeline and the hidden ones are
    /// left out after reading (<see cref="PipelineHiding.InMemory"/>).
    /// </summary>
    public const int MaxDefinitionsLength = 1800;

    /// <summary>The most runs read (<c>$top</c>); when that many come back, the page says it shows only these.</summary>
    public const int MaxRuns = 200;

    /// <summary>How many runs not completed get their timeline with each refresh (their stage badge moves).</summary>
    public const int MaxActiveTimelines = 10;

    /// <summary>
    /// How many of the newest completed runs that did not succeed get their timeline with the list (their failed stage on
    /// the row). A completed run's timeline does not change, so it is read once and kept while its finish time is the same.
    /// </summary>
    public const int MaxCompletedTimelines = 8;

    /// <summary>The runs not completed (queued, running, cancelling, postponed), newest queued first.</summary>
    public static IReadOnlyList<PipelineRunSnapshot> Running(IEnumerable<PipelineRunSnapshot> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        return [.. runs.Where(r => r.IsActive).OrderByDescending(r => r.QueuedAt ?? DateTimeOffset.MinValue).ThenByDescending(r => r.Id)];
    }

    /// <summary>The completed runs, whatever their result, newest finished first.</summary>
    public static IReadOnlyList<PipelineRunSnapshot> Completed(IEnumerable<PipelineRunSnapshot> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        return [.. runs.Where(r => !r.IsActive)
            .OrderByDescending(r => r.FinishedAt ?? r.StartedAt ?? r.QueuedAt ?? DateTimeOffset.MinValue)
            .ThenByDescending(r => r.Id)];
    }

    /// <summary>
    /// The runs whose timeline a refresh reads (or keeps): the newest <see cref="MaxActiveTimelines"/> not completed and
    /// the newest <see cref="MaxCompletedTimelines"/> completed that did not succeed. The other rows show without a stage
    /// badge; selecting one reads its timeline.
    /// </summary>
    public static IReadOnlyList<PipelineRunSnapshot> TimelinesToRead(IEnumerable<PipelineRunSnapshot> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var all = runs.ToList();
        return [.. Running(all).Take(MaxActiveTimelines), .. Completed(all).Where(r => r.Result != RunResult.Succeeded).Take(MaxCompletedTimelines)];
    }

    /// <summary>Whether <paramref name="run"/> belongs in <paramref name="scope"/>: everyone's, or requested for <paramref name="me"/>.</summary>
    public static bool InScope(PipelineRunScope scope, PipelineRunSnapshot run, string? me)
    {
        ArgumentNullException.ThrowIfNull(run);
        return scope == PipelineRunScope.Everyone
            || (me is not null && string.Equals(run.RequestedForId, me, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The scope's name, as the switcher shows it.</summary>
    public static string ScopeName(PipelineRunScope scope) => scope == PipelineRunScope.Mine ? "Mine" : "Everyone";

    /// <summary>The window's name, as the picker shows it: <c>Last 30 days</c>.</summary>
    public static string WindowName(int days) => $"Last {days.ToString(CultureInfo.InvariantCulture)} days";

    /// <summary>The window picker's own words ("30 days"), short so the three pickers share the list pane at its minimum.</summary>
    public static string WindowShortName(int days) => $"{days.ToString(CultureInfo.InvariantCulture)} days";

    /// <summary>
    /// Where the window starts: <paramref name="days"/> days before <paramref name="now"/>, at midnight UTC that day, so the
    /// call is the same all day (and a fixture can answer it).
    /// </summary>
    public static DateTimeOffset Since(DateTimeOffset now, int days) =>
        new(now.UtcDateTime.Date.AddDays(-days), TimeSpan.Zero);

    /// <summary>
    /// The runs call's <c>definitions</c>: every known pipeline but the hidden ones (ascending), or null when the call
    /// must read every pipeline: nothing hidden, no pipeline known (the list could not be read), or too many kept for one
    /// address (<see cref="MaxDefinitionsLength"/>). An empty list means every known pipeline is hidden.
    /// </summary>
    public static IReadOnlyList<int>? DefinitionsToRead(IEnumerable<int> known, IReadOnlyCollection<int> hidden, out PipelineHiding hiding)
    {
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(hidden);
        if (hidden.Count == 0)
        {
            hiding = PipelineHiding.None;
            return null;
        }

        var all = known.Distinct().Order().ToList();
        if (all.Count == 0)
        {
            hiding = PipelineHiding.InMemory;
            return null;
        }

        var kept = all.Where(id => !hidden.Contains(id)).ToList();
        if (kept.Count == 0)
        {
            hiding = PipelineHiding.AllHidden;
            return kept;
        }

        if (Uri.EscapeDataString(BuildClient.DefinitionsText(kept)!).Length > MaxDefinitionsLength)
        {
            hiding = PipelineHiding.TooMany;
            return null;
        }

        hiding = PipelineHiding.Sent;
        return kept;
    }

    /// <summary>The line under the list when the read stopped at <see cref="MaxRuns"/>, else null.</summary>
    public static string? CutText(int read, int days, bool hiding = false) => read >= MaxRuns
        ? $"Showing the newest {MaxRuns} runs of the last {days.ToString(CultureInfo.InvariantCulture)} days{(hiding ? " of the pipelines shown" : string.Empty)}. Filters apply to these."
        : null;

    /// <summary>The line saying how hidden pipelines were left out, when that was not by the request; else null.</summary>
    public static string? HidingText(PipelineHiding hiding) => hiding switch
    {
        PipelineHiding.InMemory => "The project's pipelines could not be read, so the hidden ones are left out after reading: fewer runs may show than the window holds.",
        PipelineHiding.TooMany => "Too many pipelines to name in one request, so the hidden ones are left out after reading: fewer runs may show than the window holds.",
        PipelineHiding.AllHidden => "Every pipeline is hidden. Show all pipelines to see their runs.",
        PipelineHiding.None or PipelineHiding.Sent => null,
    };
}

/// <summary>How the hidden pipelines were left out of a read.</summary>
public enum PipelineHiding
{
    /// <summary>Nothing is hidden: the call read every pipeline.</summary>
    None,

    /// <summary>The call named the pipelines kept (<c>definitions</c>), so the cap applies to them.</summary>
    Sent,

    /// <summary>The project's pipelines could not be read: every pipeline was read and the hidden ones dropped after.</summary>
    InMemory,

    /// <summary>Too many pipelines kept for one address: every pipeline was read and the hidden ones dropped after.</summary>
    TooMany,

    /// <summary>Every known pipeline is hidden: nothing was read.</summary>
    AllHidden,
}

/// <summary>What the Pipelines page reads: the window and the hidden pipelines. A list read for another query is not shown.</summary>
/// <param name="WindowDays">How many days back.</param>
/// <param name="Hidden">The hidden pipelines' ids, ascending.</param>
public sealed record PipelineRunQuery(int WindowDays, IReadOnlyList<int> Hidden)
{
    public static PipelineRunQuery Default { get; } = new(PipelineRunSettings.DefaultWindowDays, []);

    /// <summary>What a list read for this query carries (<see cref="ProjectPipelineRunList.Query"/>): <c>30d</c>, <c>7d;hide=46,52</c>.</summary>
    public string Key => Hidden.Count == 0
        ? $"{WindowDays.ToString(CultureInfo.InvariantCulture)}d"
        : $"{WindowDays.ToString(CultureInfo.InvariantCulture)}d;hide={string.Join(',', Hidden.Select(id => id.ToString(CultureInfo.InvariantCulture)))}";
}
