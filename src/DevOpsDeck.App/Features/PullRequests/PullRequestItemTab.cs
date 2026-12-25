using System.Globalization;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// One pull request beside the selection (kind <see cref="PullRequestsFeature.ItemKind"/>, id the pull request id): its
/// content is the page's own <see cref="PullRequestDetailViewModel"/> with this one pull request selected, so
/// <see cref="PullRequestDetailView"/> shows it. A read takes the row of a list that holds it (my lists, or All active
/// while it is shown: no request), else reads it by id (<see cref="LoadPullRequests.ByIdAsync"/>: four requests, five with a priority label in the profile). Once
/// shown, the detail view model loads what it loads for a selected row (threads when not read with it, linked work items,
/// mentions, a cut description), and a refresh reads it again and reloads those (<see cref="PullRequestDetailViewModel.ReloadOutdated"/>).
/// </summary>
public sealed class PullRequestItemTab : ItemTab<PullRequestItemTab.Read>, IPullRequestDetailHost
{
    private PullRequestRowViewModel? _row;
    private IReadOnlyList<PullRequestRowViewModel> _rows = [];

    public PullRequestItemTab(int id, ActiveConnection connection, AppServices services, IItemOpener? opener = null)
        : base(RefOf(id, connection?.ItemProject), services?.Time!, IdText(id), IdText(id), KindIcons.PullRequest)
    {
        ArgumentNullException.ThrowIfNull(services);
        Opener = opener;
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        Id = id;
        Detail = new PullRequestDetailViewModel(this, services.Actions, services.Launcher, services.Clipboard, () => _rows, services.Settings)
        {
            Local = services.Checkouts,
            Claude = services.Claude,
            Top = { Tagging = TagContext.For(services, connection) },
            DescriptionImages = new DescriptionImages(connection.Http, services.AnonymousHttp, services.Time),
            WorkItemLinks = new LinkedWorkItems(connection, services.Sync.Store, services.Time),
            ViewedFiles = services.ViewedFiles,
            CommentDrafts = services.CommentDrafts.For(connection.CacheKey),
            DetailsReadSince = mark => _readById && ReadStartedSince(mark),
        };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ErrorText))
            {
                Detail.Top.RefreshRead();
            }
        };
        KeepUp(services.Sync.Visibility, () => connection.Http.LastRateLimit, () => services.Actions.IsBusy);
        _details = PullRequestDetailReads.For(connection, services.Sync.Time);
        _sightings = ListSightings.For(connection);
        _sightings.ItemsSeen += OnSeen;
        _sightings.RunsChanged += OnRunsChanged;
    }

    private readonly ListSightings _sightings;
    private readonly PullRequestDetailReads _details;
    private bool _polling;

    // A list showed a run of this pull request start or finish: the next poll reads by id, as a list's row may be older.
    private bool _byIdWanted;

    // While it is shown, the list that holds it reads all of it at every refresh, for this tab too.
    protected override void ShownChanged()
    {
        _details.Shows(this, IsShown ? Id : null);
        base.ShownChanged();
    }

    protected override bool CanChange => _row?.Snapshot is { State: PullRequestState.Active };

    protected override async Task<Read> BeatReadAsync(CancellationToken cancellationToken)
    {
        var byId = _byIdWanted;
        _byIdWanted = false;
        if (byId || !ShownListsHolding().Any())
        {
            return await ReadByIdAsync(cancellationToken);
        }

        // A list's row without its details would leave the checks and threads as old as they are.
        var read = await ReadAsync(cancellationToken);
        return read is { Threads: null, Snapshot: { DetailsLoaded: false } or { ListedThreads: null } } ? await ReadByIdAsync(cancellationToken) : read;
    }

    protected override void ApplyBeat(Read data)
    {
        _polling = true;
        try
        {
            Apply(data);
        }
        finally
        {
            _polling = false;
        }
    }

    private void OnSeen(object? sender, IReadOnlyCollection<ItemRef> items)
    {
        if (IsShown || !items.Contains(Ref) || _row is not { } shown || _sightings.Latest(Ref) is not { Snapshot: PullRequestSnapshot seen } sighting
            || sighting.At <= (shown.FetchedAt ?? DateTimeOffset.MinValue))
        {
            return;
        }

        var row = new PullRequestRowViewModel(Id, Connection.ItemProject);
        row.Update(seen, Now);
        Title = row.Title;

        // A row without its details has no checks to judge the dot by: the next showing reads it.
        if (seen.DetailsLoaded)
        {
            Status = row.Status;
        }

        MarkStale();
    }

    private void OnRunsChanged(object? sender, IReadOnlyList<RunSighting> runs)
    {
        // A run not seen before counts while it runs, or when it was queued after this tab last read.
        if (CanChange && runs.Any(r => r.Run.PullRequestId == Id && (r.Known || !r.Run.Finished || r.Run.QueuedAt > LoadedAt)))
        {
            _byIdWanted = true;
            CatchUp();
        }
    }

    // The read a write started, which the tab's next read by id takes.
    private Task<PullRequestById>? _written;

    // Whether the last read was by id: it brought the details and threads, which F5's pane refresh then does not read again.
    private bool _readById;

    /// <summary>The pull request's id.</summary>
    public int Id { get; }

    public override ActiveConnection Connection { get; }

    /// <summary>Opens the links of this tab's pane beside, right after this tab (the window's navigator); null: in the browser.</summary>
    public IItemOpener? Opener { get; }

    /// <summary>The pull request pane's view model, with this pull request selected once it is read.</summary>
    public PullRequestDetailViewModel Detail { get; }

    public override object Content => Detail;

    /// <summary>The pull request pane's linked work items, on its Overview tab.</summary>
    public override Shared.Panes.IPaneLinks? Links => Detail.PaneLinks;

    protected override bool StartContentAction(string name) => Detail.StartAction(name);

    protected override Task ContentLoaded() => Detail.AllLoaded;

    DateTimeOffset IPullRequestDetailHost.Now => Now;

    /// <summary>The item reference of pull request <paramref name="id"/>.</summary>
    public static ItemRef RefOf(int id, Guid? project = null) => new(PullRequestsFeature.ItemKind, id.ToString(CultureInfo.InvariantCulture)) { Project = project };

    /// <summary>The pull request <paramref name="id"/> when one of my lists or All active (while shown) holds it.</summary>
    public PullRequestSnapshot? Find(int id) => FindListed(Connection, id);

    /// <summary>The pull request <paramref name="id"/> when one of my lists or All active (while shown) holds it: no request.</summary>
    internal static PullRequestSnapshot? FindListed(ActiveConnection connection, int id) =>
        RunningPullRequests.Of(connection).Where(list => !list.IsAbandoned).Select(list => list.Find(id)).FirstOrDefault(pr => pr is not null);

    /// <summary>
    /// After an action on it: it is read by id once, for this tab and for its row in every running list
    /// (<see cref="WrittenPullRequests"/>), also when the tab closes meanwhile.
    /// </summary>
    public void RefreshFor(PullRequestRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        // By id: a list row, also of a list that is not shown and so not refreshed, may be from before the write.
        _details.Written(row.Id);
        _written = WrittenPullRequests.For(Connection).ReadAsync(row);
        ReloadItem();
    }

    /// <summary>This tab's own last read, or that of a shown list that holds it.</summary>
    public (DateTimeOffset? At, bool Failed) LastRead(PullRequestRowViewModel row) => (ShownListReadAt, ErrorText is not null);

    /// <summary>This tab reads it again, and the lists (when shown) move it out of the abandoned ones.</summary>
    public void Reactivated(PullRequestRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        // By id: a list row, also of a list that is not shown and so not refreshed, may be from before the write.
        _details.Written(row.Id);
        ReloadItem();
        if (PullRequestLists.Peek(Connection) is { } lists)
        {
            lists.Reactivate(row.Id);
            return;
        }

        AbandonedPullRequestLists.Peek(Connection, wholeProject: false)?.RefreshNow();
        AbandonedPullRequestLists.Peek(Connection, wholeProject: true)?.RefreshNow();
        AllPullRequestLists.Peek(Connection)?.RefreshNow();
    }

    protected override async Task<Read> ReadAsync(CancellationToken cancellationToken)
    {
        return Newest(Held()) is var (held, at)
            ? new Read(held.Row, null, at, held.Read)
            : await ReadByIdAsync(cancellationToken);
    }

    protected override DateTimeOffset? ShownListReadAt => Held().Where(h => h.Shown).Max(h => h.At);

    // The rows of the running lists that hold it, each with its own list's time.
    private List<((PullRequestSnapshot Row, long Read) Row, DateTimeOffset? At, bool Shown)> Held()
    {
        var held = new List<((PullRequestSnapshot, long), DateTimeOffset?, bool)>();
        foreach (var list in RunningPullRequests.Of(Connection).Where(list => !list.IsAbandoned))
        {
            // Not one whose details the list kept from an earlier read: the tab then reads its own.
            if (list.Find(Id) is { DetailsReadAt: null } snapshot && MayTakeFrom(list.Source, list.Source.LastUpdated))
            {
                held.Add(((snapshot, list.Marks.Applied), list.Source.LastUpdated, list.Source.IsInFront));
            }
        }

        return held;
    }

    protected override IEnumerable<Shared.Sync.ISyncSource> ShownListsHolding()
    {
        if (PullRequestLists.Peek(Connection) is { } mine && mine.Find(Id) is not null)
        {
            foreach (var source in new[] { mine.CreatedSource, mine.ReviewingSource }.Where(s => s.IsInFront))
            {
                yield return source;
            }
        }

        if (AllPullRequestLists.Peek(Connection) is { Source.IsInFront: true } all && all.Rows.Any(r => r.Id == Id))
        {
            yield return all.Source;
        }
    }

    protected override async Task<Read> ReadByIdAsync(CancellationToken cancellationToken)
    {
        var written = _written;
        _written = null;
        var details = written is null
            ? await LoadPullRequests.ByIdAsync(Connection, Id, cancellationToken)
            : (await written.WaitAsync(cancellationToken)).Details;
        return new Read(details.Snapshot, details.Threads, Now, details.Read);
    }

    protected override void Apply(Read data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var now = Now;
        _readById = data.Threads is not null;
        ItemFetchedAt = data.FetchedAt;
        if (_row is not { } row)
        {
            row = new PullRequestRowViewModel(Id, Connection.ItemProject);
            row.Update(data.Snapshot, now);
            row.RecordFetch(data.FetchedAt);
            if (data.Threads is not null)
            {
                // Read by id with its details: the pane loads neither again.
                row.ApplyDetails(data.Snapshot, now, data.Number);
                row.Threads = data.Threads;
            }
            else
            {
                row.ShowListed(data.Snapshot, data.Number);
            }

            _row = row;
            _rows = [row];
            Detail.Selected = row;
        }
        else
        {
            // A new list response can bring fresh threads. A tab refresh alone may find the same snapshot again.
            var newListedThreads = !ReferenceEquals(row.Snapshot?.ListedThreads, data.Snapshot.ListedThreads);
            var commitsOutdated = row.CommitsOutdated;
            var filesOutdated = row.FilesOutdated;
            var sourceMoved = row.Snapshot?.SourceCommit != data.Snapshot.SourceCommit;
            row.Update(data.Snapshot, now);
            row.RecordFetch(data.FetchedAt);
            if (data.Threads is not null)
            {
                row.ApplyDetails(data.Snapshot, now, data.Number);
            }
            else
            {
                row.ShowListed(data.Snapshot, data.Number);
            }

            if (_polling)
            {
                // Linked work items, mentions and people are not read on the beat; commits and files only when the
                // source branch has moved.
                row.ConversationOutdated = false;
                row.CommitsOutdated = commitsOutdated || (sourceMoved && row.CommitsOutdated);
                row.FilesOutdated = filesOutdated || (sourceMoved && row.FilesOutdated);

                // A list's row brings its threads apart.
                Detail.ApplyPolled(data.Threads ?? (newListedThreads ? data.Snapshot.ListedThreads?.Value : null));
            }
            else
            {
                Detail.ReloadOutdated(data.Threads, useListedThreads: newListedThreads);
            }
        }

        Title = row.Title;
        Status = row.Status;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            _details.Shows(this, null);
            _sightings.ItemsSeen -= OnSeen;
            _sightings.RunsChanged -= OnRunsChanged;
            Detail.Dispose();
        }

        base.Dispose(disposing);
    }

    private static string IdText(int id) => "!" + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>What one read gives: the pull request, and its threads when it was read by id (a list's row has none).</summary>
    /// <param name="Snapshot">The pull request.</param>
    /// <param name="Threads">Its threads as the pane shows them; null when it came from a list.</param>
    /// <param name="FetchedAt">When the source fetched this item.</param>
    /// <param name="Number">Which read it is, by id or of that list (<see cref="Shared.Sync.ReadMarks"/>).</param>
    public sealed record Read(PullRequestSnapshot Snapshot, IReadOnlyList<PullRequestThread>? Threads, DateTimeOffset? FetchedAt = null, long Number = 0);
}
