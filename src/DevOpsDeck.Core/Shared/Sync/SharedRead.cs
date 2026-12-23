namespace DevOpsDeck.App.Shared.Sync;

/// <summary>
/// One answer several pages use: everyone who asks while it is being read waits for that one read, and the answer is kept
/// until it is <paramref name="maxAge"/> old (counted from when its read started) or <see cref="Outdate"/> says a newer one
/// is wanted. A failed read reaches everyone who waited for it and is never kept: the next one who asks reads again. A
/// caller that stops waiting does not stop the read for the others. Kept in memory only, by an object of one connection.
/// </summary>
/// <param name="read">The read.</param>
/// <param name="time">The clock the answer's age is worked out from.</param>
/// <param name="maxAge">How old a kept answer may be; null keeps it until <see cref="Outdate"/>.</param>
public sealed class SharedRead<T>(Func<Task<T>> read, TimeProvider time, TimeSpan? maxAge = null)
    where T : class
{
    private readonly Func<Task<T>> _read = read ?? throw new ArgumentNullException(nameof(read));
    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));
    private readonly Lock _lock = new();
    private Task<T>? _latest;
    private DateTimeOffset _startedAt;

    /// <summary>The kept answer, else the read already running, else a new read.</summary>
    public Task<T> GetAsync(CancellationToken cancellationToken)
    {
        Task<T> reading;
        TaskCompletionSource<T>? mine = null;
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            if (_latest is null || _latest.IsFaulted || _latest.IsCanceled || (maxAge is { } age && now - _startedAt >= age))
            {
                mine = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
                (_latest, _startedAt) = (mine.Task, now);
            }

            reading = _latest;
        }

        if (mine is not null)
        {
            // Outside the lock: the read runs until its first wait on this thread.
            _ = CompleteAsync(mine);
        }

        return reading.WaitAsync(cancellationToken);
    }

    /// <summary>A new read, whatever is kept; the others get its answer from now on.</summary>
    public Task<T> ReadAsync(CancellationToken cancellationToken)
    {
        Outdate();
        return GetAsync(cancellationToken);
    }

    /// <summary>
    /// Whoever asks from now on gets an answer whose read starts after this call. One read before, or still running, goes
    /// only to those who already wait for it.
    /// </summary>
    public void Outdate()
    {
        lock (_lock)
        {
            _latest = null;
        }
    }

    private async Task CompleteAsync(TaskCompletionSource<T> answer)
    {
        try
        {
            answer.SetResult(await _read());
        }
        catch (OperationCanceledException)
        {
            answer.SetCanceled();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            answer.SetException(ex);

            // Seen here: everyone who waited may have stopped waiting.
            _ = answer.Task.Exception;
        }
    }
}
