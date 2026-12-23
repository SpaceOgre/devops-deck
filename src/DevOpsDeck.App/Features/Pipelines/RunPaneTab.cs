using System.Globalization;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>The tabs of the pipeline run pane, in the order of their keys (1 to 3).</summary>
public enum RunPaneTab
{
    /// <summary>The run's stages and jobs, each failed job with its first error.</summary>
    Stages,

    /// <summary>The run's test results: totals, test runs, failed tests.</summary>
    Tests,

    /// <summary>The run's code coverage: totals and the least covered modules.</summary>
    Coverage,
}

/// <summary>
/// What a run pane tab shows after its title: <see cref="Count"/> (empty for none), in the failed tone when
/// <see cref="IsFailed"/>, and <see cref="Description"/> in words for the tooltip.
/// </summary>
public sealed record TabLabel(string Count, bool IsFailed, string? Description)
{
    /// <summary>The plain title: nothing after it.</summary>
    public static TabLabel None { get; } = new(string.Empty, false, null);
}

/// <summary>The run pane tabs' names (<c>--action tab:tests</c>, the palette, the keys) and their labels.</summary>
public static class RunPaneTabs
{
    /// <summary>The prefix of the action that shows a tab: <c>tab:stages</c>, <c>tab:tests</c>, <c>tab:coverage</c>.</summary>
    public const string ActionPrefix = "tab:";

    public static IReadOnlyList<RunPaneTab> All { get; } = [RunPaneTab.Stages, RunPaneTab.Tests, RunPaneTab.Coverage];

    /// <summary>The tab's name: <c>tests</c>.</summary>
    public static string Name(RunPaneTab tab) => tab.ToString().ToLowerInvariant();

    /// <summary>The tab's action name: <c>tab:tests</c>.</summary>
    public static string ActionName(RunPaneTab tab) => ActionPrefix + Name(tab);

    /// <summary>The key that shows the tab: <c>1</c> to <c>3</c>.</summary>
    public static string Shortcut(RunPaneTab tab) => ((int)tab + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>Reads <c>tab:tests</c> (or <c>tab:2</c>), ignoring case.</summary>
    public static bool TryParseAction(string name, out RunPaneTab tab)
    {
        ArgumentNullException.ThrowIfNull(name);
        tab = RunPaneTab.Stages;
        if (!name.StartsWith(ActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var value = name[ActionPrefix.Length..].Trim();
        foreach (var candidate in All)
        {
            if (string.Equals(Name(candidate), value, StringComparison.OrdinalIgnoreCase) || value == Shortcut(candidate))
            {
                tab = candidate;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The Tests tab's label. Plain (<see cref="TabLabel.None"/>) while the results are unread, while the run is
    /// running and when nothing was published. Then, when some failed: how many, in the failed tone (<c>6 failed</c>; plain
    /// <c>failed</c> when the count cannot be told, as with test runs that may be reruns); else the tests in all
    /// (<c>1,102</c>), or nothing when that is not known.
    /// </summary>
    public static TabLabel TestsLabel(RunTests? tests, bool runIsActive)
    {
        if (tests is null || tests.IsEmpty || runIsActive)
        {
            return TabLabel.None;
        }

        if (tests.HasFailures)
        {
            return tests.FailedTotal is { } failed and > 0
                ? new TabLabel($"{RunTestRules.Count(failed)} failed", true,
                    failed == 1 ? "1 test failed" : $"{RunTestRules.Count(failed)} tests failed")
                : new TabLabel("failed", true, "Some tests failed");
        }

        return tests.Total is { } total and > 0
            ? new TabLabel(RunTestRules.Count(total), false, total == 1 ? "1 test, none failed" : $"{RunTestRules.Count(total)} tests, none failed")
            : TabLabel.None;
    }

    /// <summary>
    /// The Coverage tab's label: the headline's percent (<see cref="RunCoverage.Headline"/>: lines when given, the lowest
    /// flavour when there are several, as a pull request's check says it), <c>77.3 %</c>. Plain while unread, while the run
    /// is running and when no totals were published.
    /// </summary>
    public static TabLabel CoverageLabel(RunCoverage? coverage, bool runIsActive)
    {
        if (coverage is null || runIsActive || coverage.Headline is not { } headline)
        {
            return TabLabel.None;
        }

        var kind = headline.Kind.ToLowerInvariant();
        var flavours = coverage.Flavours;
        return new TabLabel(headline.PercentText, false,
            flavours > 1 ? $"{headline.PercentText} {kind} (lowest of {RunTestRules.Count(flavours)})" : $"{headline.PercentText} {kind}");
    }
}

/// <summary>
/// Where the run pane was left on each run looked at: its tab and each tab's scroll offset, by run id, for as long as
/// the pane lives. Going back to a run shows it as it was left; one not looked at yet starts on Stages at the top. Holds
/// the <see cref="Capacity"/> most recently looked at.
/// </summary>
public sealed class RunPaneMemory
{
    /// <summary>How many runs are remembered; the least recently looked at goes first.</summary>
    public const int Capacity = 50;

    private readonly Dictionary<int, LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _order = [];

    /// <summary>How many runs are remembered.</summary>
    public int Count => _entries.Count;

    /// <summary>The tab <paramref name="id"/> was left on, or Stages when it was not looked at (or was forgotten).</summary>
    public RunPaneTab TabOf(int id) => _entries.TryGetValue(id, out var node) ? Touch(node).Tab : RunPaneTab.Stages;

    /// <summary>The scroll offset of <paramref name="tab"/> on <paramref name="id"/>: 0 when not remembered.</summary>
    public double OffsetOf(int id, RunPaneTab tab) =>
        _entries.TryGetValue(id, out var node) && node.Value.Offsets.TryGetValue(tab, out var offset) ? offset : 0;

    /// <summary>Records the tab shown on <paramref name="id"/>.</summary>
    public void SetTab(int id, RunPaneTab tab) => Touched(id).Tab = tab;

    /// <summary>Records where <paramref name="tab"/> of <paramref name="id"/> is scrolled to.</summary>
    public void SetOffset(int id, RunPaneTab tab, double offset) => Touched(id).Offsets[tab] = offset;

    private Entry Touched(int id)
    {
        if (_entries.TryGetValue(id, out var node))
        {
            return Touch(node);
        }

        if (_entries.Count >= Capacity && _order.Last is { } oldest)
        {
            _entries.Remove(oldest.Value.Id);
            _order.RemoveLast();
        }

        node = _order.AddFirst(new Entry(id));
        _entries[id] = node;
        return node.Value;
    }

    private Entry Touch(LinkedListNode<Entry> node)
    {
        if (!ReferenceEquals(_order.First, node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
        }

        return node.Value;
    }

    private sealed class Entry(int id)
    {
        public int Id { get; } = id;

        public RunPaneTab Tab { get; set; } = RunPaneTab.Stages;

        public Dictionary<RunPaneTab, double> Offsets { get; } = [];
    }
}
