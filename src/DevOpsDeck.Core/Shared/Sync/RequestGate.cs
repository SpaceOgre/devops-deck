namespace DevOpsDeck.App.Shared.Sync;

/// <summary>
/// Lets at most a set number of a refresh's requests run at once (a pull request's threads, a run's timeline), so a
/// long list never floods Azure DevOps. One gate per refresh; dispose it when the refresh is done.
/// </summary>
/// <param name="limit">How many requests run at once.</param>
public sealed class RequestGate(int limit) : IDisposable
{
    /// <summary>How many of one refresh's detail requests run at once (each loader's threads, timelines, checks, dates).</summary>
    public const int PerRefresh = 6;

    private readonly SemaphoreSlim _gate = new(limit);

    /// <summary>Runs <paramref name="call"/> once a place is free, and frees it when the call ends.</summary>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await call(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
