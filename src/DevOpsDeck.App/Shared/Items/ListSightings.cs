using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>One item as a list last read it: the list's own snapshot and when it fetched it.</summary>
public sealed record Sighting(object Snapshot, DateTimeOffset At);

/// <summary>A pull request's run as a run list last saw it.</summary>
/// <param name="Id">The build id.</param>
/// <param name="PullRequestId">The pull request the run validates.</param>
/// <param name="DefinitionId">Its pipeline.</param>
/// <param name="State">What changes when it starts, waits or finishes.</param>
/// <param name="Finished">Whether it has finished.</param>
/// <param name="QueuedAt">When it was queued.</param>
public sealed record SeenRun(int Id, int PullRequestId, int DefinitionId, string State, bool Finished, DateTimeOffset? QueuedAt);

/// <summary>A run a list shows as new or changed; <paramref name="Known"/> is false the first time a list shows it.</summary>
public sealed record RunSighting(SeenRun Run, bool Known);

/// <summary>
/// What the app's lists have seen on this connection, so a view beside them follows without a request of its own: an
/// item's row (a side tab's dot and title) and the runs of pull requests (a pull request beside reads when one of its
/// runs starts or finishes). The lists report on every apply; only the UI thread uses it.
/// </summary>
public sealed class ListSightings
{
    private readonly Dictionary<ItemRef, Sighting> _items = [];
    private readonly Dictionary<int, (SeenRun Run, DateTimeOffset At)> _runs = [];

    public event EventHandler<IReadOnlyCollection<ItemRef>>? ItemsSeen;

    public event EventHandler<IReadOnlyList<RunSighting>>? RunsChanged;

    public static ListSightings For(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Memory.Get(() => new ListSightings());
    }

    public Sighting? Latest(ItemRef item) => _items.GetValueOrDefault(item);

    public IEnumerable<SeenRun> RunsOf(int pullRequestId) => _runs.Values.Select(r => r.Run).Where(r => r.PullRequestId == pullRequestId);

    /// <summary>The rows a list shows, as fetched at <paramref name="at"/>; an older read than the one held is dropped.</summary>
    public void Report(IEnumerable<(ItemRef Item, object Snapshot)> rows, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var seen = new List<ItemRef>();
        foreach (var (item, snapshot) in rows)
        {
            if (!_items.TryGetValue(item, out var held) || held.At <= at)
            {
                _items[item] = new Sighting(snapshot, at);
                seen.Add(item);
            }
        }

        if (seen.Count > 0)
        {
            ItemsSeen?.Invoke(this, seen);
        }
    }

    /// <summary>
    /// The pull request runs a list shows, as fetched at <paramref name="at"/>. An older read than the one held is
    /// dropped; a finished run may run again under the same id (its failed jobs rerun).
    /// </summary>
    public void ReportRuns(IEnumerable<SeenRun> runs, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var changed = new List<RunSighting>();
        foreach (var run in runs)
        {
            var known = _runs.TryGetValue(run.Id, out var held);
            if (known && held.At > at)
            {
                continue;
            }

            _runs[run.Id] = (run, at);
            if (!known || held.Run.State != run.State)
            {
                changed.Add(new RunSighting(run, known));
            }
        }

        if (changed.Count > 0)
        {
            RunsChanged?.Invoke(this, changed);
        }
    }
}
