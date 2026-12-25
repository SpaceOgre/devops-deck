using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The pull request lists of one connection: part of the slice's public contract. Two sync sources ("created by
/// me" and "I review"; visible 45 s, background 5 min) diffed in place into three collections. Pages share one
/// instance per connection through <see cref="Acquire"/> (a <see cref="ConnectionShared{T}"/> lease), so the Pull
/// requests page and the home page never poll the same data twice.
/// </summary>
public sealed partial class PullRequestLists : ObservableObject, ISharedSources, IPullRequestDetailHost, IDisposable
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(45);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    private static readonly ConnectionShared<PullRequestLists> _shared = new();

    private readonly TimeProvider _time;
    private readonly PullRequestDetailReads _details;
    private readonly ListSightings _sightings;
    private readonly WrittenRows _createdWritten = new();
    private readonly WrittenRows _reviewingWritten = new();

    private PullRequestLists(ActiveConnection connection, SyncEngine sync)
    {
        Connection = connection;
        _time = sync.Time;
        _details = PullRequestDetailReads.For(connection, sync.Time);
        _sightings = ListSightings.For(connection);
        _sightings.RunsChanged += OnRunsChanged;
        var defaults = RepositoryDefaultBranches.For(connection, sync);
        CreatedSource = sync.Create(
            new SyncSourceOptions(LoadPullRequests.CreatedByMeKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.PullRequests },
            connection.CacheKey,
            PullRequestsJsonContext.Default.PullRequestList,
            CreatedMarks.Wrap(ct => LoadPullRequests.CreatedByMeAsync(connection, defaults, notificationOnly: false, ct, _details)),
            () => connection.Http.LastRateLimit,
            ct => LoadPullRequests.CreatedByMeAsync(connection, null, notificationOnly: true, ct),
            connection.Pace);
        ReviewingSource = sync.Create(
            new SyncSourceOptions(LoadPullRequests.ReviewingKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.PullRequests },
            connection.CacheKey,
            PullRequestsJsonContext.Default.PullRequestList,
            ReviewingMarks.Wrap(ct => LoadPullRequests.ReviewingAsync(connection, defaults, ct)),
            () => connection.Http.LastRateLimit,
            ct => LoadPullRequests.ReviewingAsync(connection, null, notificationOnly: true, ct),
            connection.Pace);
        CreatedSource.ValueChanged += (_, list) =>
        {
            CreatedMarks.OnApplied();
            var items = _createdWritten.Over(list.Items);
            PullRequestRows.Apply(CreatedByMe, items, _time.GetUtcNow(), CreatedSource.LastUpdated, connection.ItemProject, CreatedMarks.Applied, keepOutdated: true);
            PullRequestSightings.Report(connection, items, CreatedSource.LastUpdated);
            LetGoPullRequests.Read(connection, nameof(CreatedSource), items);
            RowsChanged?.Invoke(this, EventArgs.Empty);
        };
        ReviewingSource.ValueChanged += (_, list) =>
        {
            ReviewingMarks.OnApplied();
            var items = _reviewingWritten.Over(list.Items);
            PullRequestRows.Apply(NeedsMyReview, [.. items.Where(p => p.Group == PullRequestGroup.NeedsMyReview)], _time.GetUtcNow(), ReviewingSource.LastUpdated, connection.ItemProject, ReviewingMarks.Applied, keepOutdated: true);
            PullRequestRows.Apply(Other, [.. items.Where(p => p.Group != PullRequestGroup.NeedsMyReview)], _time.GetUtcNow(), ReviewingSource.LastUpdated, connection.ItemProject, ReviewingMarks.Applied, keepOutdated: true);
            PullRequestSightings.Report(connection, items, ReviewingSource.LastUpdated);
            LetGoPullRequests.Read(connection, nameof(ReviewingSource), items);
            RowsChanged?.Invoke(this, EventArgs.Empty);
        };
        CreatedSource.PropertyChanged += OnSourceChanged;
        ReviewingSource.PropertyChanged += OnSourceChanged;
        Sources = [CreatedSource, ReviewingSource];
    }

    /// <summary>
    /// Raised once a list's refresh is applied to its groups (a pull request may have left one group and entered
    /// another): the moment to keep a selection, never on each collection change in between.
    /// </summary>
    public event EventHandler? RowsChanged;

    public ActiveConnection Connection { get; }

    public SyncSource<PullRequestList> CreatedSource { get; }

    public SyncSource<PullRequestList> ReviewingSource { get; }

    /// <summary>Which read each list shows.</summary>
    internal ReadMarks CreatedMarks { get; } = new();

    internal ReadMarks ReviewingMarks { get; } = new();

    public IReadOnlyList<ISyncSource> Sources { get; }

    public ObservableCollection<PullRequestRowViewModel> CreatedByMe { get; } = [];

    public ObservableCollection<PullRequestRowViewModel> NeedsMyReview { get; } = [];

    /// <summary>Pull requests I review that are drafts or that I already voted on (no detail calls).</summary>
    public ObservableCollection<PullRequestRowViewModel> Other { get; } = [];

    public bool IsRefreshing => CreatedSource.IsRefreshing || ReviewingSource.IsRefreshing;

    /// <summary>Why the last refresh of either list failed, or null.</summary>
    public string? Error => CreatedSource.LastError ?? ReviewingSource.LastError;

    /// <summary>"Updated 09:41", "Loading…" or nothing.</summary>
    public string Status
    {
        get
        {
            var updated = new[] { CreatedSource.LastUpdated, ReviewingSource.LastUpdated }.Where(d => d is not null).Min();
            return TimeText.Status(updated, IsRefreshing, _time);
        }
    }

    /// <summary>The lists of <paramref name="connection"/> while a page shows them, else null; takes no lease (an item tab reads a row from them).</summary>
    public static PullRequestLists? Peek(ActiveConnection connection) => _shared.Peek(connection);

    /// <summary>
    /// A lease on the lists of <paramref name="connection"/>: the first lease starts the sources (call on the UI
    /// thread), the last one disposed stops them. Show or hide the page with the lease's <c>IsPageVisible</c>.
    /// </summary>
    public static ConnectionShared<PullRequestLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.Acquire(connection, () => new PullRequestLists(connection, sync));
    }

    /// <summary>Refreshes both lists with everything they show, also what is kept of my own pull requests: F5 and Refresh.</summary>
    public void RefreshAll()
    {
        _details.OutdateAll();
        RefreshNow();
    }

    public void Shows(object pane, int? id) => _details.Shows(pane, id);

    /// <summary>
    /// Shows a pull request just read by id in the group it belongs in now (<see cref="PullRequestById.Group"/>), and in no
    /// other. The other rows wait for the next refresh. One on its way may have read the pull request from before: its answer
    /// leaves this row as it is shown here, and that list is read again after it.
    /// </summary>
    internal void Show(PullRequestById read, IReadOnlyList<string>? tags)
    {
        var id = read.PullRequest.PullRequestId;
        _details.Outdate(id);
        var held = Find(id);
        // One in the reviewing list without me as a reviewer by name (a team is) stays there.
        var group = read.Group ?? (held is { Group: not PullRequestGroup.CreatedByMe } ? read.ReviewGroup : null);
        var row = group is { } mine ? read.RowIn(mine, held, tags) : null;
        var changes = false;
        foreach (var (source, rows, own) in new[]
        {
            (CreatedSource, CreatedByMe, PullRequestGroup.CreatedByMe),
            (ReviewingSource, NeedsMyReview, PullRequestGroup.NeedsMyReview),
            (ReviewingSource, Other, PullRequestGroup.Other),
        })
        {
            // A list not read yet has no rows to stand among: its first read brings the pull request.
            if (source.LastUpdated is not null && (row?.Group == own || rows.Any(r => r.Id == id)))
            {
                PullRequestRows.Put(rows, id, row?.Group == own ? row : null, Now, Connection.ItemProject, read.Read);
                changes = true;
            }
        }

        if (changes)
        {
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }

        if (CreatedSource.IsRefreshing)
        {
            _createdWritten.Add(id, row is { Group: PullRequestGroup.CreatedByMe } ? row : null);
            CreatedSource.RefreshNow();
        }

        if (ReviewingSource.IsRefreshing)
        {
            // Active and in no group: it may be mine to review through a team, which only the list's answer says.
            if (row is not null || read.Details.Snapshot.State != PullRequestState.Active)
            {
                _reviewingWritten.Add(id, row is { Group: not PullRequestGroup.CreatedByMe } ? row : null);
            }

            ReviewingSource.RefreshNow();
        }
    }

    /// <summary>Called when the last lease lets go (<see cref="ConnectionShared{T}"/>).</summary>
    public void Dispose() => _sightings.RunsChanged -= OnRunsChanged;

    // A run of a pull request started or finished in a run list: its checks are read again with the next refresh.
    private void OnRunsChanged(object? sender, IReadOnlyList<RunSighting> runs)
    {
        foreach (var run in runs.Where(r => r.Known || !r.Run.Finished))
        {
            _details.Outdate(run.Run.PullRequestId);
        }
    }

    /// <summary>Refreshes both lists now.</summary>
    public void RefreshNow()
    {
        CreatedSource.RefreshNow();
        ReviewingSource.RefreshNow();
    }

    /// <summary>
    /// Refreshes the list <paramref name="row"/> came from (after an action changed it). A row of All active may be in my
    /// lists too, so both refresh, and <see cref="AllActiveRefreshRequested"/> asks All active to.
    /// </summary>
    public void RefreshFor(PullRequestRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        _details.Written(row.Id);
        // A row read by id (a tab beside) is in the group Other whichever list holds it, so every list is asked.
        if (row.Group is PullRequestGroup.AllActive or PullRequestGroup.Other)
        {
            RefreshNow();
            AllActiveRefreshRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (row.Group == PullRequestGroup.Abandoned)
        {
            // Read by the abandoned lists, not by these: whichever of the connection's two is held now.
            AbandonedPullRequestLists.Peek(Connection, wholeProject: false)?.RefreshNow();
            AbandonedPullRequestLists.Peek(Connection, wholeProject: true)?.RefreshNow();
            return;
        }

        (row.Group == PullRequestGroup.CreatedByMe ? CreatedSource : ReviewingSource).RefreshNow();
    }

    /// <summary>The read of the list <paramref name="row"/> is in, also of All active's and the abandoned ones.</summary>
    public (DateTimeOffset? At, bool Failed) LastRead(PullRequestRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var source = row.Group switch
        {
            PullRequestGroup.CreatedByMe => CreatedSource,
            PullRequestGroup.AllActive => AllPullRequestLists.Peek(Connection)?.Source,
            PullRequestGroup.Abandoned => (AbandonedPullRequestLists.Peek(Connection, wholeProject: false) ?? AbandonedPullRequestLists.Peek(Connection, wholeProject: true))?.Source,
            PullRequestGroup.NeedsMyReview or PullRequestGroup.Other => ReviewingSource,
        };
        return (source?.LastUpdated, source?.LastError is not null);
    }

    public void Reactivated(PullRequestRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        _details.Written(row.Id);
        Reactivate(row.Id);
    }

    /// <summary>
    /// Reads every list again after <paramref name="id"/> was reactivated: a page showing these lists does it (and keeps
    /// its selection while they are out of step), else they are asked here.
    /// </summary>
    public void Reactivate(int id)
    {
        if (ReactivationRequested is { } page)
        {
            page(this, id);
            return;
        }

        RefreshNow();
        AllActiveRefreshRequested?.Invoke(this, EventArgs.Empty);
        AbandonedPullRequestLists.Peek(Connection, wholeProject: false)?.RefreshNow();
        AbandonedPullRequestLists.Peek(Connection, wholeProject: true)?.RefreshNow();
    }

    /// <summary>A pull request was reactivated: the pages showing these lists read them again and keep it selected.</summary>
    public event EventHandler<int>? ReactivationRequested;

    /// <summary>Raised when an action changed a row of All active: the page showing it refreshes that list.</summary>
    public event EventHandler? AllActiveRefreshRequested;

    /// <summary>The time rows are aged against (the sync engine's clock).</summary>
    public DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>The pull request <paramref name="id"/> when one of the lists holds it, else null.</summary>
    public PullRequestSnapshot? Find(int id) =>
        CreatedByMe.Concat(NeedsMyReview).Concat(Other).FirstOrDefault(r => r.Id == id)?.Snapshot;

    /// <summary>
    /// The pull request <paramref name="id"/> as last read, for a check made later than its row was (a direct write's
    /// Undo): every list of <paramref name="connection"/> held now (mine, All active, both abandoned lists) and
    /// <paramref name="known"/> (the row's snapshot now) are looked at, and one that says it is completed or abandoned wins.
    /// A pull request closed since but not read again as closed (the Abandoned tick off: it only left the active lists) is
    /// not known closed; Azure DevOps then answers for it.
    /// </summary>
    public static PullRequestSnapshot? Latest(ActiveConnection connection, int id, PullRequestSnapshot? known)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return RunningPullRequests.Of(connection).Select(list => list.Find(id)).Prepend(known)
            .FirstOrDefault(pr => pr is not null && PullRequestRules.Closed(pr) is not null) ?? known;
    }

    /// <summary>
    /// The pull request <paramref name="id"/> as a list of <paramref name="connection"/> held now has it, and when that
    /// list was read (one that says it is closed wins), or null when none holds it. Only a list that has refreshed since
    /// the app started, and whose last refresh did not fail, is asked: one shown from disk may be out of date. For
    /// another slice that needs the state without a request.
    /// </summary>
    public static (PullRequestSnapshot Pull, DateTimeOffset ReadAt)? Held(ActiveConnection connection, int id)
    {
        ArgumentNullException.ThrowIfNull(connection);
        List<(PullRequestSnapshot Pull, DateTimeOffset ReadAt)> found = [];
        foreach (var list in RunningPullRequests.Of(connection))
        {
            if (list.Source is { HasRefreshed: true, LastError: null, LastUpdated: { } at } && list.Find(id) is { } pull)
            {
                found.Add((pull, at));
            }
        }

        if (found.Count == 0)
        {
            return null;
        }

        var closed = found.FindIndex(f => PullRequestRules.Closed(f.Pull) is not null);
        return found[Math.Max(closed, 0)];
    }
    /// <summary>Why a direct write's Undo on <paramref name="id"/> may no longer be sent (<see cref="Latest"/> is closed), or null.</summary>
    public static Func<string?> UndoBlocked(ActiveConnection connection, int id, Func<PullRequestSnapshot?> known) =>
        () => Latest(connection, id, known()) is { } pr ? PullRequestRules.Closed(pr)?.Reason : null;

    /// <summary>Completes once both lists have finished their first refresh.</summary>
    public Task WhenLoadedAsync() => Task.WhenAll(CreatedSource.FirstLoad, ReviewingSource.FirstLoad);

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!CreatedSource.IsRefreshing)
        {
            _createdWritten.Clear();
        }

        if (!ReviewingSource.IsRefreshing)
        {
            _reviewingWritten.Clear();
        }

        OnPropertyChanged(nameof(IsRefreshing));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(Status));
    }
}
