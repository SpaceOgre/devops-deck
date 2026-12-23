using System.Globalization;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The pull request's threads placed in the diff of one file (<see cref="DiffThreads"/>): which are on the file, one item
/// each, kept by id (a reload keeps a fold and its control), the lines they must keep out of gaps, and where each shows.
/// </summary>
internal sealed class DiffThreadPlacement
{
    private readonly Dictionary<int, DiffThreadItem> _items = [];
    private IReadOnlyList<ThreadRow> _threads = [];
    private DiffPosition[] _pins = [];
    private bool _linesUnknown;

    /// <summary>The drafts on a file; none where there are no drafts (a commit's changes).</summary>
    public Func<ChangedFile, IReadOnlyList<DiffDraft>>? Drafts { get; set; }

    /// <summary>Where the threads show now.</summary>
    public DiffThreadLayout Placed { get; private set; } = DiffThreadLayout.Empty;

    public int LatestIteration { get; private set; }

    public ThreadRow? Selected { get; set; }

    /// <summary>The file's resolved threads, shown or not.</summary>
    public int ResolvedCount { get; private set; }

    /// <summary><c>3 threads, 1 unresolved</c>, or null without a thread on the file.</summary>
    public string? Text { get; private set; }

    public void Set(IReadOnlyList<ThreadRow> threads, int latestIteration, ThreadRow? selected, bool linesUnknown)
    {
        _threads = threads;
        LatestIteration = latestIteration;
        _linesUnknown = linesUnknown;
        Selected = selected;
    }

    /// <summary>Lets the items (and the controls they hold) go.</summary>
    public void Clear()
    {
        _items.Clear();
        PlaceNone();
    }

    /// <summary>Nothing shows; the items stay for the next layout.</summary>
    public void PlaceNone() => Placed = DiffThreadLayout.Empty;

    public DiffThreadItem? ItemOf(int threadId) => _items.GetValueOrDefault(threadId);

    /// <summary>The thread <paramref name="delta"/> places on from the selected one, in the order they show; null when none shows.</summary>
    public ThreadRow? Next(int delta)
    {
        var order = Placed.Order;
        if (order.Count == 0)
        {
            return null;
        }

        var at = Selected is { } selected ? IndexOfThread(order, selected.Id) : -1;
        var next = at < 0 ? delta > 0 ? 0 : order.Count - 1 : Math.Clamp(at + delta, 0, order.Count - 1);
        return order[next].Thread;
    }

    /// <summary>The lines of <paramref name="file"/> that must show for its threads; kept, for <see cref="PinsChanged"/>.</summary>
    public DiffPosition[] TakePins(ChangedFile? file, bool showResolved) => _pins = Pins(file, showResolved);

    /// <summary>Whether those lines are others than when they were taken last; takes them.</summary>
    public bool PinsChanged(ChangedFile? file, bool showResolved)
    {
        var pins = Pins(file, showResolved);
        if (pins.SequenceEqual(_pins))
        {
            return false;
        }

        _pins = pins;
        return true;
    }

    public void Place(DiffLayout layout, ChangedFile file, bool showResolved)
    {
        var onFile = _threads.Where(t => DiffThreads.IsOn(t.Thread, file)).ToList();
        foreach (var gone in _items.Keys.Where(id => !onFile.Any(t => t.Id == id)).ToList())
        {
            _items.Remove(gone);
        }

        var items = new List<DiffThreadItem>();
        foreach (var thread in onFile)
        {
            if (!_items.TryGetValue(thread.Id, out var item) || !ReferenceEquals(item.Thread, thread))
            {
                item = new DiffThreadItem(thread);
                _items[thread.Id] = item;
            }

            if (showResolved || thread.IsUnresolved)
            {
                items.Add(item);
            }
        }

        Placed = DiffThreadLayout.Place(layout, file, LatestIteration, items, Selected, _linesUnknown);
        PlaceDrafts(layout, file);
        ResolvedCount = onFile.Count(t => !t.IsUnresolved);
        var unresolved = onFile.Count - ResolvedCount;
        Text = onFile.Count == 0 ? null
            : $"{(onFile.Count == 1 ? "1 thread" : $"{onFile.Count.ToString(CultureInfo.InvariantCulture)} threads")}, {unresolved.ToString(CultureInfo.InvariantCulture)} unresolved";
    }

    // Under the threads of its line; above the rows, before the threads there, when its line is not known here.
    private void PlaceDrafts(DiffLayout layout, ChangedFile file)
    {
        if (Drafts?.Invoke(file) is not { Count: > 0 } drafts)
        {
            return;
        }

        var placed = drafts.Select(d => new DiffAnnotation(d.Row, d.At is { } at ? layout.RowOf(at) : -1, d.At?.Side)).ToList();
        Placed = Placed with
        {
            Annotations =
            [
                .. placed.Where(d => d.Row < 0).Select(d => d with { Side = null }),
                .. Placed.Annotations.Concat(placed.Where(d => d.Row >= 0)).OrderBy(a => a.Row),
            ],
        };
    }

    /// <summary>Each thread's row (-1: the block above the first row) and the line a click goes to (a region hiding it opens).</summary>
    public IEnumerable<(int Row, DiffPosition? At)> Marks() =>
        Placed.Order.Select(item => (
            Placed.Rows.GetValueOrDefault(item.Thread.Id, -1),
            item.Place == DiffThreadPlace.Line && item.Thread.Thread.Anchor is { } anchor ? new DiffPosition(anchor.Side, anchor.EndLine) : (DiffPosition?)null));

    private DiffPosition[] Pins(ChangedFile? shown, bool showResolved) => shown is not { } file
        ? []
        : [.. DiffThreads.Pins(_threads.Where(t => DiffThreads.IsOn(t.Thread, file) && (showResolved || t.IsUnresolved)).Select(t => t.Thread), file, LatestIteration, _linesUnknown)
            .Concat((Drafts?.Invoke(file) ?? []).Where(d => d.At is not null).Select(d => d.At!.Value))
            .Distinct().OrderBy(p => p.Side).ThenBy(p => p.Line)];

    private static int IndexOfThread(IReadOnlyList<DiffThreadItem> order, int id)
    {
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i].Thread.Id == id)
            {
                return i;
            }
        }

        return -1;
    }
}
