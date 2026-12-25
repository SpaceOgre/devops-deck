namespace DevOpsDeck.App.Shared.Sync;

/// <summary>
/// Numbers a sync source's reads, so a list that shows a write before the next read confirms it (Move to sprint's
/// moved items) drops that overlay only when a read that <em>started after</em> the write was applied: a read already
/// under way when the write was sent may answer with the old value. Wrap the source's load with <see cref="Wrap{T}"/>,
/// call <see cref="OnApplied"/> when its value is applied, and compare <see cref="Applied"/> with the
/// <see cref="Started"/> taken when the write was answered. A value from the cache (before any read) applies as 0.
/// The numbers go up over all sources, so a write that several lists show compares each with one of its own (<see cref="Take"/>).
/// Used by the Sprints view's team list and the Backlog view's list.
/// </summary>
public sealed class ReadMarks
{
    private static long _all;
    private long _started;
    private long _loaded;

    /// <summary>
    /// The number of something that begins (a read by id) or is known (a write's answer) now: higher than every read already on its
    /// way, lower than every later one.
    /// </summary>
    public static long Take() => Interlocked.Increment(ref _all);

    /// <summary>The number of the last read started here (0 for none).</summary>
    public long Started => Interlocked.Read(ref _started);

    /// <summary>The number of the read whose value was applied last (0 for a cached value).</summary>
    public long Applied { get; private set; }

    /// <summary>The load, numbered: its number is kept when it completes, for <see cref="OnApplied"/>.</summary>
    public Func<CancellationToken, Task<T>> Wrap<T>(Func<CancellationToken, Task<T>> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        return async cancellationToken =>
        {
            var mark = Take();
            Interlocked.Exchange(ref _started, mark);
            var value = await load(cancellationToken);
            Interlocked.Exchange(ref _loaded, mark);
            return value;
        };
    }

    /// <summary>Called when a value is applied: it came from the read that completed last.</summary>
    public void OnApplied() => Applied = Interlocked.Read(ref _loaded);
}
