using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The pull requests abandoned in the last 30 days, for the Pull requests page's "Abandoned" group: one sync source
/// (visible 60 s, background 5 min) diffed in place into <see cref="Rows"/>, newest closed first. There are two per
/// connection, mine (created by me or with me as a reviewer: two list calls a refresh) and the whole project's (one call),
/// each shared through its own <see cref="ConnectionShared{T}"/>. A page holds a lease only while the filter's tick is on and
/// the page is shown, so nothing reads them otherwise (<see cref="LoadPullRequests.AbandonedAsync"/>). No detail calls; a
/// selected row loads its own details as an Other row does.
/// </summary>
public sealed partial class AbandonedPullRequestLists : ConnectionList<PullRequestList>
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    private static readonly ConnectionShared<AbandonedPullRequestLists> _mine = new();
    private static readonly ConnectionShared<AbandonedPullRequestLists> _project = new();

    private readonly RepositoryDefaultBranches _defaults;

    private AbandonedPullRequestLists(ActiveConnection connection, SyncEngine sync, bool wholeProject)
        : base(connection, sync, new SyncSourceOptions(LoadPullRequests.AbandonedKey(connection, wholeProject), VisibleInterval, BackgroundInterval) { Area = AccessArea.PullRequests }, PullRequestsJsonContext.Default.PullRequestList)
    {
        WholeProject = wholeProject;
        _defaults = RepositoryDefaultBranches.For(connection, sync);
    }

    protected override Task<PullRequestList> LoadAsync(CancellationToken cancellationToken) =>
        Marks.Wrap(ct => LoadPullRequests.AbandonedAsync(Connection, WholeProject, Now, _defaults, ct))(cancellationToken);

    /// <summary>Which read the rows show.</summary>
    internal ReadMarks Marks { get; } = new();

    protected override void Apply(PullRequestList value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Marks.OnApplied();
        // The 30-day cut again here, not only when read: a cached list shown after days away holds older ones.
        var now = Now;
        var from = now - LoadPullRequests.AbandonedWindow;
        PullRequestRows.Apply(Rows, [.. value.Items.Where(pr => pr.ClosedAt is not { } closed || closed >= from)], now, Source.LastUpdated, Connection.ItemProject, Marks.Applied, keepOutdated: true);
        MayHaveMore = value.MayHaveMore;
        IsApplied = true;
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised once a refresh is applied to <see cref="Rows"/>: the moment to keep a selection.</summary>
    public event EventHandler? RowsChanged;

    /// <summary>A list was applied to <see cref="Rows"/> (the source says it was read a moment before they hold it).</summary>
    public bool IsApplied { get; private set; }

    /// <summary>The whole project's (true) or mine (false).</summary>
    public bool WholeProject { get; }

    /// <summary>The abandoned pull requests, newest closed first.</summary>
    public ObservableCollection<PullRequestRowViewModel> Rows { get; } = [];

    /// <summary>A list call came back full (<see cref="LoadPullRequests.MaxAbandoned"/>): older ones may be left out.</summary>
    [ObservableProperty]
    public partial bool MayHaveMore { get; private set; }

    /// <summary>The lists of <paramref name="connection"/> while a page shows them, else null; takes no lease.</summary>
    public static AbandonedPullRequestLists? Peek(ActiveConnection connection, bool wholeProject) =>
        (wholeProject ? _project : _mine).Peek(connection);

    /// <summary>
    /// A lease on the list of <paramref name="connection"/> (the whole project's or mine): the first lease starts the source
    /// (call on the UI thread), the last one disposed stops it.
    /// </summary>
    public static ConnectionShared<AbandonedPullRequestLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync, bool wholeProject)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return (wholeProject ? _project : _mine).Acquire(connection, () => new AbandonedPullRequestLists(connection, sync, wholeProject));
    }

    /// <summary>
    /// Refreshes and completes once a read that started after this call has ended: true when it fetched (its rows applied
    /// and <see cref="RowsChanged"/> raised), false when it failed or the source stopped. A read already in flight does not
    /// count (<see cref="SyncSource{T}.RefreshNowAsync"/>).
    /// </summary>
    public Task<bool> RefreshNowAsync() => Source.RefreshNowAsync();
}
