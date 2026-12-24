using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>How long a <see cref="DailyList{TStored, TKnown, TKey}"/> is used.</summary>
public static class DailyList
{
    /// <summary>How long what was read is used before it is read again.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    /// <summary>The least time between two reads caused by a key the last read did not have (or a failed read).</summary>
    public static readonly TimeSpan MissingRetry = TimeSpan.FromHours(1);
}

/// <summary>
/// Something of a project that hardly changes (its pipelines, its repositories), read with one request only when it is
/// asked for and kept in the snapshot store for <see cref="DailyList.MaxAge"/> (a day). A key asked for that it lacks (created since)
/// reads it again, at most once per <see cref="DailyList.MissingRetry"/> (an hour). One read at a time, shared by everyone asking
/// meanwhile and not cancelled with the caller that started it. A failed read is no error here: it keeps what was known,
/// else nothing, and waits <see cref="DailyList.MissingRetry"/> before the next. A slice keeps one per connection.
/// </summary>
/// <typeparam name="TStored">What is stored.</typeparam>
/// <typeparam name="TKnown">What a caller gets of it.</typeparam>
/// <typeparam name="TKey">What a caller asks for in it.</typeparam>
/// <param name="connection">The connection it is of.</param>
/// <param name="store">Where it is kept.</param>
/// <param name="time">The clock.</param>
/// <param name="sourceKey">Its key in the store.</param>
/// <param name="type">How it is stored.</param>
/// <param name="read">The one request.</param>
/// <param name="open">What a caller gets of a stored value.</param>
/// <param name="has">Whether it holds a key.</param>
/// <param name="none">What a caller gets when nothing could ever be read.</param>
public sealed class DailyList<TStored, TKnown, TKey>(
    ActiveConnection connection,
    ISnapshotStore store,
    TimeProvider time,
    string sourceKey,
    JsonTypeInfo<TStored> type,
    Func<Task<TStored>> read,
    Func<TStored, TKnown> open,
    Func<TKnown, TKey, bool> has,
    TKnown none)
    where TStored : class
    where TKnown : class
{
    private readonly ActiveConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));
    private readonly ISnapshotStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));
    private readonly Lock _lock = new();
    private TKnown? _known;
    private DateTimeOffset _knownAt;
    private Task<TKnown>? _reading;
    private string? _lastFailure;

    /// <summary>What is known now (stored or read), without reading; null before the first.</summary>
    public TKnown? Known
    {
        get
        {
            lock (_lock)
            {
                return _known;
            }
        }
    }

    /// <summary>
    /// Why the last read failed (a safe message, <see cref="AdoApiException.Message"/>), or null after a read that worked or
    /// a stored value that was fresh.
    /// </summary>
    public string? LastFailure
    {
        get
        {
            lock (_lock)
            {
                return _lastFailure;
            }
        }
    }

    /// <summary>
    /// The stored or last read value while fresh (younger than a day, and holding every key of <paramref name="needed"/> or
    /// younger than an hour), else read again.
    /// </summary>
    public async Task<TKnown> GetAsync(IReadOnlySet<TKey> needed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(needed);
        Task<TKnown> reading;
        lock (_lock)
        {
            if (_known is not null && IsFresh(_known, _knownAt, needed, _time.GetUtcNow()))
            {
                return _known;
            }

            reading = _reading ??= ReadAsync(needed);
        }

        return await reading.WaitAsync(cancellationToken);
    }

    private async Task<TKnown> ReadAsync(IReadOnlySet<TKey> needed)
    {
        await Task.Yield();
        try
        {
            var now = _time.GetUtcNow();
            var stored = await _store.GetAsync(_connection.CacheKey, sourceKey, type);
            var kept = stored is null ? null : open(stored.Value);
            if (kept is not null && IsFresh(kept, stored!.FetchedAt, needed, now))
            {
                return Keep(kept, stored.FetchedAt, null);
            }

            try
            {
                var value = await read();
                await StoreAsync(value, now);
                return Keep(open(value), now, null);
            }
            catch (AdoApiException ex)
            {
                // Already logged by the client's failure hook.
                return Keep(kept ?? Known ?? none, now, ex.Message);
            }
        }
        finally
        {
            lock (_lock)
            {
                _reading = null;
            }
        }
    }

    private async Task StoreAsync(TStored value, DateTimeOffset now)
    {
        try
        {
            await _store.SetAsync(_connection.CacheKey, sourceKey, value, now, type, _connection.Ended);
        }
        catch (OperationCanceledException) when (_connection.Ended.IsCancellationRequested)
        {
            // What is stored for the project was deleted meanwhile: who asked still gets the answer.
        }
    }

    private TKnown Keep(TKnown known, DateTimeOffset at, string? failure)
    {
        lock (_lock)
        {
            (_known, _knownAt, _lastFailure) = (known, at, failure);
        }

        return known;
    }

    private bool IsFresh(TKnown known, DateTimeOffset fetchedAt, IReadOnlySet<TKey> needed, DateTimeOffset now)
    {
        var age = now - fetchedAt;
        return age < DailyList.MaxAge && (age < DailyList.MissingRetry || needed.All(key => has(known, key)));
    }
}
