namespace DevOpsDeck.App.Shared.Items;

/// <summary>For tests of a polling loop: says when the loop is waiting on its timer.</summary>
internal sealed class ParkSignal
{
    private readonly Lock _gate = new();
    private long _parks;
    private long _parked;
    private TaskCompletionSource<long> _next = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Completes with the number of the first wait numbered above <paramref name="after"/> that the loop is in now or
    /// reaches next. Once it completes the loop's timer is set, so advancing the clock ends that wait.
    /// </summary>
    public Task<long> ParkedAsync(long after)
    {
        lock (_gate)
        {
            return _parked > after ? Task.FromResult(_parked) : _next.Task;
        }
    }

    public async Task WaitAsync(Task delay)
    {
        TaskCompletionSource<long> parked;
        long number;
        lock (_gate)
        {
            number = _parked = ++_parks;
            parked = _next;
            _next = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        parked.TrySetResult(number);
        try
        {
            await delay;
        }
        finally
        {
            lock (_gate)
            {
                _parked = 0;
            }
        }
    }
}
