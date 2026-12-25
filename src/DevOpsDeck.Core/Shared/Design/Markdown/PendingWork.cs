namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>Counts work in flight and says when there is none (what <c>--screenshot</c> waits for).</summary>
internal sealed class PendingWork
{
    private readonly Lock _gate = new();
    private int _count;
    private TaskCompletionSource _idle = Idle();

    /// <summary>How many pieces of work have started and not finished.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _count;
            }
        }
    }

    /// <summary>Completes once nothing is in flight (at once when nothing is).</summary>
    public Task WhenIdleAsync()
    {
        lock (_gate)
        {
            return _idle.Task;
        }
    }

    /// <summary>Counts <paramref name="work"/> as in flight until it ends, however it ends.</summary>
    public async Task<T> TrackAsync<T>(Func<Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (_gate)
        {
            if (_count++ == 0)
            {
                _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        try
        {
            // Not back on the UI thread: the count goes down even when that one is busy, or waits for it.
            return await work().ConfigureAwait(false);
        }
        finally
        {
            TaskCompletionSource? done = null;
            lock (_gate)
            {
                if (--_count == 0)
                {
                    done = _idle;
                }
            }

            done?.TrySetResult();
        }
    }

    private static TaskCompletionSource Idle()
    {
        var idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        idle.SetResult();
        return idle;
    }
}
