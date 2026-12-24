namespace DevOpsDeck.App.Shared.Items;

/// <summary>For tests of a polling loop: says when the loop is waiting on its timer, or is over.</summary>
internal sealed class ParkSignal
{
    private readonly Lock _gate = new();
    private long _parks;
    private long _parked;
    private int _loops;
    private TaskCompletionSource<long> _next = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Completes with the number of the first wait numbered above <paramref name="after"/> that the loop is in now or
    /// reaches next. Once it completes the loop's timer is set, so advancing the clock ends that wait. After a wait
    /// (<paramref name="after"/> above 0) it completes with 0 when no loop runs any more: a read answered at once may end the
    /// loop before it waits again.
    /// </summary>
    public async Task<long> ParkedAsync(long after)
    {
        while (true)
        {
            Task<long> next;
            lock (_gate)
            {
                if (_parked > after)
                {
                    return _parked;
                }

                if (after > 0 && _loops == 0)
                {
                    return 0;
                }

                next = _next.Task;
            }

            if (await next is > 0 and var number)
            {
                return number;
            }
        }
    }

    /// <summary>Runs <paramref name="loop"/>, whose waits go through <see cref="WaitAsync"/>, and tells when it is over.</summary>
    public async Task RunAsync(Func<Task> loop)
    {
        ArgumentNullException.ThrowIfNull(loop);
        lock (_gate)
        {
            _loops++;
        }

        try
        {
            await loop();
        }
        finally
        {
            Tell(0, () => _loops--);
        }
    }

    public async Task WaitAsync(Task delay)
    {
        var number = Tell(null, () => _parked = ++_parks);
        try
        {
            await delay;
        }
        finally
        {
            lock (_gate)
            {
                // A loop that was stopped may end its wait after the one started in its place has begun its own.
                if (_parked == number)
                {
                    _parked = 0;
                }
            }
        }
    }

    // Makes the change and tells everyone who waits: of the wait begun, or 0 for a loop that is over.
    private long Tell(long? number, Action change)
    {
        TaskCompletionSource<long> waiting;
        lock (_gate)
        {
            change();
            number ??= _parked;
            waiting = _next;
            _next = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        waiting.TrySetResult(number.Value);
        return number.Value;
    }
}
