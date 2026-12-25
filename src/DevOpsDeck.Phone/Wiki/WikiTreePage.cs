using System.Text.Json.Serialization;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Code;

namespace DevOpsDeck.Phone.Wiki;

/// <summary>A row of the tree of pages.</summary>
/// <param name="Page">The page.</param>
/// <param name="Depth">How far in it stands: 0 for the first level.</param>
/// <param name="IsOpen">Whether the pages below it are shown.</param>
/// <param name="Below">What is said under it while they are not there; null when they are.</param>
public sealed record WikiPageRow(WikiPageRef Page, int Depth, bool IsOpen, WikiLevelState? Below);

/// <summary>Why the pages below an open one are not there.</summary>
/// <param name="IsSlow">Azure DevOps is slow to answer.</param>
/// <param name="Trouble">They could not be read; null while they are being read.</param>
public sealed record WikiLevelState(bool IsSlow, Trouble? Trouble);

/// <summary>All that is kept on the phone of a wiki: whether there is one, and which of them was chosen. Never a page.</summary>
public sealed record KeptWiki(bool IsThere, Guid? Wiki, string? Branch);

/// <summary>
/// The Wiki tab: the pages of one wiki as a tree, a level read when it is opened. The project's wikis are read once while the app
/// runs, when the Code place is first shown, and again when pulled down. Without a wiki, or for a person who may not see it, there
/// is no tab (<see cref="IsThere"/>).
/// </summary>
public sealed class WikiTreePage
{
    private readonly ActiveConnection _connection;
    private readonly ISnapshotStore _store;
    private readonly TimeProvider _time;
    private readonly WikiPages _pages;
    private readonly Dictionary<(string Place, string Path), Load<IReadOnlyList<WikiPageRef>>> _levels = [];
    private readonly Dictionary<string, HashSet<string>> _open = [];
    private readonly Dictionary<string, Load<IReadOnlyList<WikiPageRef>>> _all = [];
    private KeptWiki? _kept;
    private Task<bool>? _readingWikis;
    private bool _isStopped;

    internal WikiTreePage(ActiveConnection connection, ISnapshotStore store, TimeProvider time)
    {
        _connection = connection;
        _store = store;
        _time = time;
        _pages = WikiPages.For(connection, time);
        Stops = new(time);
        Wikis = New<WikiList>(ReadSubject.Wikis);
    }

    public event Action? Changed;

    /// <summary>The project's wikis. A person who may not see them has none.</summary>
    public Load<WikiList> Wikis { get; }

    /// <summary>
    /// Whether the project has a wiki the person may see. Until that was read once on this phone it is taken to have one. A token
    /// without the permission keeps the tab, which then names it.
    /// </summary>
    public bool IsThere => Wikis.Value is { } read ? read.Wikis.Count > 0 : Wikis.Trouble is { Kind: TroubleKind.MissingScope } || _kept?.IsThere != false;

    /// <summary>Links to its pages go to the browser: it is known that the app cannot show them.</summary>
    internal bool IsRefused => Wikis is { IsReading: false } && (Wikis.Trouble is { Kind: TroubleKind.MissingScope } || Wikis.Value is { Wikis.Count: 0 });

    /// <summary>What can be chosen: each wiki, and each branch of one that is published from several.</summary>
    public IReadOnlyList<WikiPlace> Places => Wikis.Value is { } read ? WikiPlace.All(read) : [];

    /// <summary>The wiki shown, on its branch; null until the wikis are read.</summary>
    public WikiPlace? Place => Places is not [var first, ..] places ? null
        : places.FirstOrDefault(p => p.Wiki.Id == _kept?.Wiki && p.Branch == _kept.Branch) ?? places.FirstOrDefault(p => p.Wiki.Id == _kept?.Wiki) ?? first;

    /// <summary>What a page's title is searched for.</summary>
    public string Filter { get; private set; } = string.Empty;

    public bool IsFinding => Filter.Trim().Length > 0;

    /// <summary>The first level of the shown wiki.</summary>
    public Load<IReadOnlyList<WikiPageRef>>? Root => Place is { } place ? LevelOf(place, WikiClient.Root) : null;

    /// <summary>The tree as far as it is open.</summary>
    public IReadOnlyList<WikiPageRow> Rows
    {
        get
        {
            if (Place is not { } place)
            {
                return [];
            }

            return [.. WikiTree.Rows(path => _pages.Level(place, path), OpenIn(place)).Select(r => new WikiPageRow(
                r.Page, r.Depth, r.IsOpen, r.IsOpen && _pages.Level(place, r.Page.Path) is null ? StateOf(LevelOf(place, r.Page.Path)) : null))];
        }
    }

    /// <summary>All pages of the shown wiki, read for finding one; null before anything was typed.</summary>
    public Load<IReadOnlyList<WikiPageRef>>? All => Place is { } place ? _all.GetValueOrDefault(place.Id) : null;

    /// <summary>The pages that <see cref="Filter"/> finds, by their title or by those above them.</summary>
    public IReadOnlyList<WikiPageRef> Found => IsFinding && All?.Value is { } all ? WikiTree.Find(all, Filter) : [];

    /// <summary>The line under the title.</summary>
    public PlaceLine Line => Root is { } root
        ? new(null, root is { Value: null, IsReading: false, Trouble: not null } ? "Not read" : PlaceLine.ReadText(root.ReadAt, root.IsReading, _time))
        : new(null, Wikis is { IsReading: false, Trouble: not null } ? "Not read" : PlaceLine.ReadText(null, Wikis.IsReading, _time));

    public Trouble? Trouble => Wikis.Value is null ? Wikis.Trouble ?? Stopped(Wikis)
        : Wikis.Trouble ?? ((IsFinding ? All : Root) is { } shown ? shown.Trouble ?? Stopped(shown) : null);

    /// <summary>All pages could not be read for finding one, and another try may be asked for (<see cref="FindAgainAsync"/>).</summary>
    public bool CanFindAgain => IsFinding && All is { Value: null, IsReading: false, Trouble: not null } && Stops.Current is null;

    /// <summary>Being told to wait, or that the token is refused, is about every read of the wiki.</summary>
    internal CodeStops Stops { get; }

    /// <summary>The last write of what is kept, for the tests.</summary>
    internal Task Saving { get; private set; } = Task.CompletedTask;

    internal WikiPages Pages => _pages;

    private string StoreKey => $"phone/wiki/{_connection.ProjectId:N}";

    /// <summary>What the phone kept.</summary>
    public async Task ShowStoredAsync()
    {
        if (await _store.GetAsync(_connection.CacheKey, StoreKey, WikiJsonContext.Default.KeptWiki) is { } stored && _kept is null && Wikis.Value is null)
        {
            _kept = stored.Value;
            Changed?.Invoke();
        }
    }

    /// <summary>Reads the project's wikis when that was not done yet: whether there is a tab depends on them.</summary>
    /// <returns>Whether they are known.</returns>
    public Task<bool> KnowAsync() => Wikis.Value is not null ? Task.FromResult(true)
        : _readingWikis is { IsCompleted: false } running ? running
        : _isStopped || !Wikis.IsDue || Stops.Current is not null ? Task.FromResult(false)
        : _readingWikis = ReadWikisAsync();

    /// <summary>Reads what the tab shows and is not there, or old.</summary>
    public async Task OpenAsync()
    {
        if (await KnowAsync() && Place is { } place)
        {
            await ReadOpenAsync(place, pulled: false);
        }
    }

    /// <summary>Reads it all again (pulled down): the wikis, and every level that is open.</summary>
    public async Task RefreshAsync()
    {
        if (await KnowAgainAsync() && Place is { } place)
        {
            _pages.Outdate(place);
            if (_all.Remove(place.Id, out var all))
            {
                all.Stop();
            }

            await Task.WhenAll(ReadOpenAsync(place, pulled: true), FindAsync());
        }
    }

    /// <summary>Another wiki, or another branch of one.</summary>
    public Task ChooseAsync(WikiPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        if (_isStopped || place == Place)
        {
            return Task.CompletedTask;
        }

        Filter = string.Empty;
        Keep(new(true, place.Wiki.Id, place.Branch));
        return OpenAsync();
    }

    /// <summary>Opens the pages below <paramref name="page"/>, or closes them.</summary>
    public Task ToggleAsync(WikiPageRef page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (Place is not { } place)
        {
            return Task.CompletedTask;
        }

        var open = OpenIn(place);
        if (!open.Remove(page.Path))
        {
            open.Add(page.Path);
        }

        Changed?.Invoke();
        return open.Contains(page.Path) ? ReadLevelAsync(place, page.Path, pulled: false) : Task.CompletedTask;
    }

    /// <summary>The person typed a title: all pages are read once for it, and found on the phone.</summary>
    public Task ShowAsync(string filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter == Filter)
        {
            return Task.CompletedTask;
        }

        Filter = filter;
        Changed?.Invoke();
        return FindAsync();
    }

    /// <summary>Reads all pages once more, which failed.</summary>
    public Task FindAgainAsync() => FindAsync(isAsked: true);

    /// <summary>Reads the list of wikis again, and nothing of them.</summary>
    /// <returns>Whether they were read.</returns>
    internal Task<bool> KnowAgainAsync() => _isStopped ? Task.FromResult(false)
        : _readingWikis is { IsCompleted: false } running ? running
        : _readingWikis = ReadWikisAsync();

    /// <summary>A wiki on a branch, by what a screen keeps of it; null when it is not among those read.</summary>
    internal WikiPlace? PlaceOf(Guid wiki, string? branch) => Places.FirstOrDefault(p => p.Wiki.Id == wiki && (branch is null || p.Branch == branch));

    /// <summary>The page a link names, as far as that is known without a request; else null.</summary>
    internal WikiPageScreen? Find(WikiLinkScreen link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (PlaceOf(link) is not { } place)
        {
            return null;
        }

        var path = link.Path ?? (link.PageId is { } number ? _pages.PathOf(place, number) : FirstIn(place));
        return path is null ? null : ScreenOf(place, _pages.Written(place, path), link.Anchor);
    }

    /// <summary>The wiki a link names is not one the app can show: its wikis are known, and it is none of them.</summary>
    internal bool IsElsewhere(WikiLinkScreen link) => Wikis.Value is not null && PlaceOf(link) is null;

    internal WikiPlace? PlaceOf(WikiLinkScreen link) => Wikis.Value is { } wikis ? link.Link.PlaceIn(wikis) : null;

    /// <summary>The first page of a wiki, when its first level was read.</summary>
    internal string? FirstIn(WikiPlace place) => _pages.Level(place, WikiClient.Root) is [var first, ..] ? first.Path : null;

    internal static WikiPageScreen ScreenOf(WikiPlace place, string path, string? anchor = null) => new(place.Wiki.Id, place.Branch, path, anchor);

    /// <summary>A read of the wiki, which stops with the others.</summary>
    internal Load<T> New<T>(ReadSubject subject)
        where T : class
    {
        var load = Stops.New<T>(subject);
        load.Changed += () => Changed?.Invoke();
        return load;
    }

    internal void Stop()
    {
        _isStopped = true;
        Wikis.Stop();
        foreach (var load in _levels.Values.Concat(_all.Values))
        {
            load.Stop();
        }
    }

    private Trouble? Stopped<T>(Load<T> load)
        where T : class => load is { Value: null, IsReading: false } ? Stops.Current : null;

    private HashSet<string> OpenIn(WikiPlace place)
    {
        if (!_open.TryGetValue(place.Id, out var open))
        {
            _open[place.Id] = open = new(StringComparer.Ordinal);
        }

        return open;
    }

    private Load<IReadOnlyList<WikiPageRef>> LevelOf(WikiPlace place, string path)
    {
        if (!_levels.TryGetValue((place.Id, path), out var load))
        {
            _levels[(place.Id, path)] = load = New<IReadOnlyList<WikiPageRef>>(ReadSubject.WikiPages);
        }

        return load;
    }

    private WikiLevelState StateOf(Load<IReadOnlyList<WikiPageRef>> level) => new(level.IsSlow, level.IsReading ? null : level.Trouble ?? Stopped(level));

    private async Task<bool> ReadWikisAsync()
    {
        var isRead = await Wikis.RunAsync(async ct =>
        {
            try
            {
                return await _pages.ReadWikisAsync(ct);
            }
            catch (AdoApiException ex) when (ex.Kind is AdoErrorKind.Forbidden or AdoErrorKind.NotFound)
            {
                // The person may not see them, which is the same as that there are none.
                return new WikiList([]);
            }
        });
        if (isRead && !_isStopped)
        {
            Keep(new(IsThere, Place?.Wiki.Id, Place?.Branch));
        }

        return isRead;
    }

    private Task ReadOpenAsync(WikiPlace place, bool pulled)
    {
        // Those in sight: one that is open below a closed page is read when that is opened.
        var paths = WikiTree.Rows(path => _pages.Level(place, path), OpenIn(place)).Where(r => r.IsOpen).Select(r => r.Page.Path);
        return Task.WhenAll([ReadLevelAsync(place, WikiClient.Root, pulled), .. paths.ToList().Select(p => ReadLevelAsync(place, p, pulled))]);
    }

    private async Task ReadLevelAsync(WikiPlace place, string path, bool pulled)
    {
        var level = LevelOf(place, path);
        if (_isStopped || level.IsReading)
        {
            return;
        }

        if (!pulled)
        {
            // A page that was read brought the ones below it. The first level says when it was read, so that one is read here.
            if (_pages.FreshLevel(place, path) is { } known && (level.Value is not null || path != WikiClient.Root))
            {
                if (level.Value is null)
                {
                    level.Take(known, _time.GetUtcNow());
                }

                return;
            }

            if (Stops.Current is not null || level.Trouble is not null && !level.IsDue)
            {
                return;
            }
        }

        await level.RunAsync(async ct =>
        {
            try
            {
                return await _pages.ReadLevelAsync(place, path, ct);
            }
            catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.NotFound && path != WikiClient.Root)
            {
                // The page was moved or removed since the level above it was read.
                _pages.DropLevel(place, path);
                throw;
            }
        });
    }

    // One that failed is not read again at each letter: the person asks for it, or the time to wait is over.
    private async Task FindAsync(bool isAsked = false)
    {
        if (_isStopped || !IsFinding || Place is not { } place)
        {
            return;
        }

        if (!_all.TryGetValue(place.Id, out var all))
        {
            _all[place.Id] = all = New<IReadOnlyList<WikiPageRef>>(ReadSubject.WikiPages);
        }

        if (all is { Value: null, IsReading: false } && Stops.Current is null && (isAsked || all.Trouble is null or { Kind: TroubleKind.AskedToWait }))
        {
            await all.RunAsync(ct => _pages.AllAsync(place, ct));
        }
    }

    private void Keep(KeptWiki kept)
    {
        if (kept == _kept)
        {
            return;
        }

        _kept = kept;
        Saving = SaveAsync(Saving);
        Changed?.Invoke();

        async Task SaveAsync(Task before)
        {
            await before;
            if (!_isStopped)
            {
                await _store.SetAsync(_connection.CacheKey, StoreKey, kept, _time.GetUtcNow(), WikiJsonContext.Default.KeptWiki);
            }
        }
    }
}

[JsonSerializable(typeof(KeptWiki))]
internal sealed partial class WikiJsonContext : JsonSerializerContext;
