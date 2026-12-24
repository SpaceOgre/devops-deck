using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// The merge queue of one connection: one sync source (<see cref="LoadPullRequests.MergeQueueAsync"/>, the pull request
/// slice's query: the project's active pull requests, then each queued one's statuses), visible every
/// <see cref="VisibleInterval"/>. Shared per connection through <see cref="Acquire"/>; the page holds a lease only while it
/// is shown, so nothing polls it in the background and a hidden page reads nothing. One refresh: 1 to 3 list calls (100
/// each), one statuses call per queued pull request (6 at a time) and one threads call per queued pull request whose join
/// time is not known yet (<see cref="MergeQueueJoinTimes"/>, kept per connection across leases), plus the repositories once
/// a day (shared with the pull request lists).
/// </summary>
public sealed partial class MergeQueueLists : ConnectionList<PullRequestList>, IDisposable
{
    /// <summary>How often the queue is read while the page is shown: a queue moves in minutes, a refresh costs a call per pull request.</summary>
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(60);

    /// <summary>Not used while the page holds its lease only when shown; kept as the other lists' background interval.</summary>
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    private static readonly ConnectionShared<MergeQueueLists> _shared = new();

    private readonly RepositoryDefaultBranches _defaults;
    private readonly WrittenPullRequests _written;

    /// <summary>When each queued pull request joined the queue: the connection's, kept across leases.</summary>
    public MergeQueueJoinTimes JoinTimes { get; }

    private MergeQueueLists(ActiveConnection connection, SyncEngine sync)
        : base(connection, sync, new SyncSourceOptions(LoadPullRequests.MergeQueueKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.PullRequests }, LoadPullRequests.ListType)
    {
        JoinTimes = MergeQueueJoinTimes.For(connection);
        _defaults = RepositoryDefaultBranches.For(connection, sync);
        _written = WrittenPullRequests.For(connection);
        _written.Read += OnWritten;
    }

    /// <summary>Called when the last lease lets go (<see cref="ConnectionShared{T}"/>).</summary>
    public void Dispose() => _written.Read -= OnWritten;

    // A write from a pull request opened beside: only one that is in the queue, was in it or joined it can move the others.
    private void OnWritten(int id, PullRequestSnapshot? pr)
    {
        if (pr is null || MergeQueueState.IsQueuedByAutoComplete(pr) || Items.Any(p => p.Id == id))
        {
            RefreshNow();
        }
    }

    protected override Task<PullRequestList> LoadAsync(CancellationToken cancellationToken) =>
        LoadPullRequests.MergeQueueAsync(Connection, _defaults, JoinTimes, cancellationToken);

    protected override void Apply(PullRequestList value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Items = value.Items;
        LookedAt = value.LookedAt;
        MayHaveMore = value.MayHaveMore;
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnSourceChanged(PropertyChangedEventArgs e)
    {
        base.OnSourceChanged(e);
        OnPropertyChanged(nameof(StaleSince));
    }

    /// <summary>Raised once a refresh is applied to <see cref="Items"/>.</summary>
    public event EventHandler? RowsChanged;

    /// <summary>The pull requests the queue has a status on, as last read (cached between starts).</summary>
    public IReadOnlyList<PullRequestSnapshot> Items { get; private set; } = [];

    /// <summary>How many active pull requests (in how many repositories) the last read looked at; null in an older cache.</summary>
    public PullRequestsLookedAt? LookedAt { get; private set; }

    /// <summary>The project has more active pull requests than the read covers (<see cref="LoadPullRequests.MaxAllActive"/>).</summary>
    [ObservableProperty]
    public partial bool MayHaveMore { get; private set; }

    /// <summary>When the shown value was read (<c>09:41</c>, local time) while the last refresh failed; else null.</summary>
    public string? StaleSince => Error is not null && Source.LastUpdated is { } at
        ? TimeZoneInfo.ConvertTime(at, Time.LocalTimeZone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)
        : null;

    /// <summary>Whether a value (cached or read) has been applied.</summary>
    public bool HasValue => Source.LastUpdated is not null;

    /// <summary>The queue of <paramref name="connection"/> while a page shows it, else null; takes no lease.</summary>
    public static MergeQueueLists? Peek(ActiveConnection connection) => _shared.Peek(connection);

    /// <summary>A lease on the queue of <paramref name="connection"/>: the first starts the source, the last one disposed stops it.</summary>
    public static ConnectionShared<MergeQueueLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.Acquire(connection, () => new MergeQueueLists(connection, sync));
    }
}
