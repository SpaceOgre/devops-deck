using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Every active pull request of the connection's project ("All active" on the Pull requests page): one sync source
/// (visible 60 s, background 5 min) diffed in place into <see cref="Rows"/>, newest first. It is apart from
/// <see cref="PullRequestLists"/> so that it runs only while a page shows that view: a page acquires a lease when the
/// view is chosen and disposes it when another is (<see cref="ConnectionShared{T}"/>), so nobody who never opens it polls
/// it. One to three list calls per refresh (100 each, at most <see cref="LoadPullRequests.MaxAllActive"/>) and no detail
/// calls; a selected row loads its own details as an Other row does.
/// </summary>
public sealed partial class AllPullRequestLists : ConnectionList<PullRequestList>
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    private static readonly ConnectionShared<AllPullRequestLists> _shared = new();

    private readonly RepositoryDefaultBranches _defaults;
    private readonly WrittenRows _written = new();

    private AllPullRequestLists(ActiveConnection connection, SyncEngine sync)
        : base(connection, sync, new SyncSourceOptions(LoadPullRequests.AllActiveKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.PullRequests }, PullRequestsJsonContext.Default.PullRequestList)
    {
        _defaults = RepositoryDefaultBranches.For(connection, sync);
    }

    protected override Task<PullRequestList> LoadAsync(CancellationToken cancellationToken) =>
        Marks.Wrap(ct => LoadPullRequests.AllActiveAsync(Connection, _defaults, ct))(cancellationToken);

    /// <summary>Which read the rows show.</summary>
    internal ReadMarks Marks { get; } = new();

    protected override void Apply(PullRequestList value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Marks.OnApplied();
        var items = _written.Over(value.Items);
        PullRequestSightings.Report(Connection, items, Source.LastUpdated);
        PullRequestRows.Apply(Rows, items, Now, Source.LastUpdated, Connection.ItemProject, Marks.Applied, keepOutdated: true);
        LetGoPullRequests.Read(Connection, nameof(AllPullRequestLists), items);
        MayHaveMore = value.MayHaveMore;
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnSourceChanged(PropertyChangedEventArgs e)
    {
        if (!Source.IsRefreshing)
        {
            _written.Clear();
        }

        base.OnSourceChanged(e);
    }

    /// <summary>
    /// Shows a pull request just read by id in its row, when the list has one; one that is closed leaves it. A refresh on its
    /// way leaves that row alone and is followed by another, as in <see cref="PullRequestLists"/>, also when the list does not have
    /// the pull request yet.
    /// </summary>
    internal void Show(PullRequestById read, IReadOnlyList<string>? tags)
    {
        var id = read.PullRequest.PullRequestId;
        var held = Rows.FirstOrDefault(r => r.Id == id);
        var row = read.Details.Snapshot.State == PullRequestState.Active ? read.RowIn(PullRequestGroup.AllActive, held?.Snapshot, tags) : null;
        if (held is not null)
        {
            PullRequestRows.Put(Rows, id, row, Now, Connection.ItemProject, read.Read);
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }

        if (IsRefreshing)
        {
            _written.Add(id, row);
            RefreshNow();
        }
    }

    /// <summary>Raised once a refresh is applied to <see cref="Rows"/>: the moment to keep a selection.</summary>
    public event EventHandler? RowsChanged;

    /// <summary>Every active pull request, newest first.</summary>
    public ObservableCollection<PullRequestRowViewModel> Rows { get; } = [];

    /// <summary>The list stopped at <see cref="LoadPullRequests.MaxAllActive"/>: more may exist.</summary>
    [ObservableProperty]
    public partial bool MayHaveMore { get; private set; }

    /// <summary>The lists of <paramref name="connection"/> while a page shows them, else null; takes no lease (an item tab reads a row from them).</summary>
    public static AllPullRequestLists? Peek(ActiveConnection connection) => _shared.Peek(connection);

    /// <summary>
    /// A lease on the list of <paramref name="connection"/>: the first lease starts the source (call on the UI thread), the
    /// last one disposed stops it.
    /// </summary>
    public static ConnectionShared<AllPullRequestLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.Acquire(connection, () => new AllPullRequestLists(connection, sync));
    }
}
