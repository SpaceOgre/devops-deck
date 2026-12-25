using System.ComponentModel;
using System.Text.Json.Serialization.Metadata;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>
/// One list of a connection that is read again and again: its one <see cref="SyncSource{T}"/> and what every page shows of
/// it (refreshing, why the last read failed, "Updated 09:41"). A slice's list derives from it, says how it is read
/// (<see cref="LoadAsync"/>) and what a value read or cached changes (<see cref="Apply"/>), and is shared through its own
/// <see cref="ConnectionShared{T}"/>, whose first lease starts the source. A derived constructor may set what the two use
/// after this one has run: nothing is read or applied before that lease.
/// </summary>
/// <typeparam name="TValue">What one read gives, as it is cached.</typeparam>
public abstract class ConnectionList<TValue> : ObservableObject, ISharedSources
    where TValue : class
{
    /// <param name="connection">The connection it is read from.</param>
    /// <param name="sync">The engine whose clock and cache it uses.</param>
    /// <param name="options">Its cache key and intervals.</param>
    /// <param name="type">How the value is cached; null: never, it stays in memory only (what may be sensitive).</param>
    /// <param name="readsWhileHidden">Whether a hidden window reads less, with <see cref="LoadWhileHiddenAsync"/>.</param>
    protected ConnectionList(
        ActiveConnection connection,
        SyncEngine sync,
        SyncSourceOptions options,
        JsonTypeInfo<TValue>? type,
        bool readsWhileHidden = false)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        Connection = connection;
        Time = sync.Time;
        Source = sync.Create(
            options,
            connection.CacheKey,
            type,
            LoadAsync,
            () => connection.Http.LastRateLimit,
            readsWhileHidden ? LoadWhileHiddenAsync : null,
            connection.Pace);
        Source.ValueChanged += (_, value) => Apply(value);
        Source.PropertyChanged += (_, e) => OnSourceChanged(e);
        Source.RefreshAsked += (_, _) => OnRefreshAsked();
        Sources = [Source];
    }

    public ActiveConnection Connection { get; }

    public SyncSource<TValue> Source { get; }

    public IReadOnlyList<ISyncSource> Sources { get; }

    public bool IsRefreshing => Source.IsRefreshing;

    /// <summary>Why the last refresh failed, or null.</summary>
    public string? Error => Source.LastError;

    /// <summary>"Updated 09:41", "Loading…" or nothing.</summary>
    public string Status => TimeText.Status(Source.LastUpdated, IsRefreshing, Time);

    /// <summary>The time rows are aged against (the sync engine's clock).</summary>
    public DateTimeOffset Now => Time.GetUtcNow();

    /// <summary>The sync engine's clock.</summary>
    protected TimeProvider Time { get; }

    /// <summary>Reads the list again: after a write, which changes nothing of what it shares with other lists and keeps.</summary>
    public void RefreshNow() => Source.RefreshNow();

    /// <summary>Reads everything the list shows again, also what it shares with other lists and keeps: F5 and Refresh.</summary>
    public void RefreshAll()
    {
        OutdateKept();
        RefreshNow();
    }

    /// <summary>Lets go of what the list keeps between its refreshes, so the next one reads it.</summary>
    protected virtual void OutdateKept()
    {
    }

    /// <summary>Completes once the list has finished its first refresh.</summary>
    public virtual Task WhenLoadedAsync() => Source.FirstLoad;

    /// <summary>Reads the list from Azure DevOps.</summary>
    protected abstract Task<TValue> LoadAsync(CancellationToken cancellationToken);

    /// <summary>What a refresh reads instead while the window is hidden, for notifications alone; its value is not applied.</summary>
    protected virtual Task<TValue> LoadWhileHiddenAsync(CancellationToken cancellationToken) => LoadAsync(cancellationToken);

    /// <summary>
    /// A refresh was asked for (not a poll): a list that takes a part of its value from another list's read lets go of it here.
    /// </summary>
    protected virtual void OnRefreshAsked()
    {
    }

    /// <summary>Shows a value read or cached. <see cref="Source"/> already says when it was read.</summary>
    protected abstract void Apply(TValue value);

    /// <summary>Says what changed after the source did; an override says its own members too.</summary>
    protected virtual void OnSourceChanged(PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(IsRefreshing));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(Status));
    }
}
