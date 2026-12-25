using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// The pages of a project's wikis, read when they are asked for and kept in memory while the app runs, one per connection
/// (<see cref="For"/>): a level of the tree, a page with its text, who changed it last. Nothing here is polled or stored.
/// </summary>
public sealed class WikiPages
{
    /// <summary>How long a page or a level read is used again without a new read.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    /// <summary>The most pages kept with their text.</summary>
    public const int MaxKept = 40;

    private static readonly ConditionalWeakTable<ActiveConnection, WikiPages> _shared = [];

    private readonly ActiveConnection _connection;
    private readonly TimeProvider _time;
    private readonly Dictionary<(string Place, string Path), Kept<IReadOnlyList<WikiPageRef>>> _levels = [];
    private readonly Dictionary<(string Place, string Path), Kept<WikiPageRead>> _pages = [];
    private readonly Dictionary<(string Place, string Path), WikiChange?> _changes = [];
    private readonly Dictionary<string, IReadOnlyList<WikiPageRef>> _all = [];
    private readonly Dictionary<string, (long Read, Task<IReadOnlyList<WikiPageRef>> Task)> _allReads = [];
    private readonly ConditionalWeakTable<WikiPageRead, WikiPictures> _pictures = [];

    // Every read has a number, given when it starts: what F5 outdated is every read up to the last one then.
    private readonly Dictionary<string, long> _outdated = [];
    private long _reads;

    private WikiPages(ActiveConnection connection, TimeProvider time) => (_connection, _time) = (connection, time);

    /// <summary>The instance of <paramref name="connection"/>, created on first use. Used on the UI thread.</summary>
    public static WikiPages For(ActiveConnection connection, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(time);
        return _shared.GetValue(connection, c => new WikiPages(c, time));
    }

    /// <summary>
    /// Whether Azure DevOps refused the wiki's repository (scope Code): who changed a page is then not asked for again until F5.
    /// </summary>
    public bool IsCodeRefused { get; private set; }

    /// <summary>
    /// The pages directly below <paramref name="path"/> as last read, however long ago, or null: for drawing the tree. What
    /// is there is decided by <see cref="FreshLevel"/>.
    /// </summary>
    public IReadOnlyList<WikiPageRef>? Level(WikiPlace place, string path) => _levels.GetValueOrDefault((place.Id, path))?.Value;

    /// <summary>The same when it was read less than <see cref="MaxAge"/> ago and not outdated since; else null: read it.</summary>
    public IReadOnlyList<WikiPageRef>? FreshLevel(WikiPlace place, string path) => Fresh(_levels, place, path);

    /// <summary>Forgets the pages below <paramref name="path"/>: that page is gone.</summary>
    public void DropLevel(WikiPlace place, string path) => _levels.Remove((place.Id, path));

    /// <summary>Raised when a page is another than was read, so whoever shows it reads it again.</summary>
    public event EventHandler<WikiPageChanged>? PageChanged;

    /// <summary>
    /// The page at <paramref name="path"/> was saved, or was seen to be another now: its text, who wrote it and the lists it may
    /// be in are read again. A read that is on its way does not count.
    /// </summary>
    public void Forget(WikiPlace place, string path)
    {
        ArgumentNullException.ThrowIfNull(place);
        var isRefused = IsCodeRefused;
        Outdate(place);
        IsCodeRefused = isRefused;
        _pages.Remove((place.Id, path));
        PageChanged?.Invoke(this, new WikiPageChanged(place, path));
    }

    /// <summary>The page as last read, however long ago, or null.</summary>
    public WikiPageRead? Page(WikiPlace place, string path) => _pages.GetValueOrDefault((place.Id, path))?.Value;

    /// <summary>The page when it is new enough to show without reading it again, else null.</summary>
    public WikiPageRead? FreshPage(WikiPlace place, string path) => Fresh(_pages, place, path);

    /// <summary>
    /// Whether the wiki has a page at <paramref name="path"/>, from what was read already: null when that does not say.
    /// </summary>
    public bool? HasPage(WikiPlace place, string path)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(path);
        bool Holds(IReadOnlyList<WikiPageRef>? pages) => pages?.Any(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase)) == true;
        var all = _all.GetValueOrDefault(place.Id);
        var parent = WikiPageRef.ParentOf(path);
        return Page(place, path) is not null || Holds(all) || Holds(Level(place, parent)) ? true
            : all is not null || FreshLevel(place, parent) is not null ? false
            : null;
    }

    /// <summary>The path of a page as the wiki writes it, whatever case <paramref name="path"/> is in, when it was read; else as given.</summary>
    public string Written(WikiPlace place, string path)
    {
        ArgumentNullException.ThrowIfNull(place);
        var known = _pages.Where(p => p.Key.Place == place.Id).Select(p => p.Value.Value.Page.Path)
            .Concat(_levels.Where(l => l.Key.Place == place.Id).SelectMany(l => l.Value.Value).Select(p => p.Path))
            .Where(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return known.Count == 0 || known.Contains(path) ? path : known[0];
    }

    /// <summary>The path of the page with the number <paramref name="pageId"/> among those read, or null.</summary>
    public string? PathOf(WikiPlace place, int pageId)
    {
        ArgumentNullException.ThrowIfNull(place);
        return _pages.Where(p => p.Key.Place == place.Id && p.Value.Value.Id == pageId).Select(p => p.Value.Value.Page.Path).FirstOrDefault();
    }

    /// <summary>
    /// Loads the pictures of <paramref name="page"/>: the same loader for as long as that read of the page is shown, so they
    /// are read once for it, and all again after a new read.
    /// </summary>
    public WikiPictures PicturesOf(WikiPlace place, WikiPageRead page, IMarkdownImages others) =>
        _pictures.GetValue(page, _ => new WikiPictures(_connection, place, others));

    /// <summary>
    /// F5: everything read from <paramref name="place"/> until now is old, open or not, so what is asked for next is read. The
    /// tree still shows the levels as they were until then, and a page shows as it was read when no new answer comes.
    /// </summary>
    public void Outdate(WikiPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        IsCodeRefused = false;
        _outdated[place.Id] = _reads;
        _all.Remove(place.Id);
        _allReads.Remove(place.Id);
        foreach (var key in _changes.Keys.Where(k => k.Place == place.Id).ToList())
        {
            _changes.Remove(key);
        }
    }

    /// <summary>The project's wikis as last read; null before.</summary>
    public WikiList? Wikis { get; set; }

    /// <summary>Reads the project's wikis: one request.</summary>
    public async Task<WikiList> ReadWikisAsync(CancellationToken cancellationToken)
    {
        var wikis = await LoadWikis.RunAsync(_connection, cancellationToken);
        return Wikis = wikis;
    }

    /// <summary>Reads the pages directly below <paramref name="path"/>: one request.</summary>
    public async Task<IReadOnlyList<WikiPageRef>> ReadLevelAsync(WikiPlace place, string path, CancellationToken cancellationToken)
    {
        var read = ++_reads;
        var page = await _connection.Wikis.GetPageAsync(_connection.Project, place.Wiki.Id, path, place.Branch, content: false, WikiPagesBelow.OneLevel, cancellationToken);
        return KeepLevel(place, path, page, read);
    }

    /// <summary>Reads a page with its text and the pages directly below it: one request.</summary>
    public async Task<WikiPageRead> ReadPageAsync(WikiPlace place, string path, CancellationToken cancellationToken)
    {
        var number = ++_reads;
        WikiPage page;
        try
        {
            page = await _connection.Wikis.GetPageAsync(_connection.Project, place.Wiki.Id, path, place.Branch, content: true, WikiPagesBelow.OneLevel, cancellationToken);
        }
        catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.NotFound)
        {
            _pages.Remove((place.Id, path));
            DropLevel(place, path);
            throw;
        }

        var below = KeepLevel(place, path, page, number);
        var read = new WikiPageRead(Ref(page, path) with { HasSubPages = below.Count > 0 }, page.Id, page.Content ?? string.Empty, below, _time.GetUtcNow());

        // A link may write its path in another case than the wiki: it is kept as both write it.
        foreach (var name in new HashSet<string>(StringComparer.Ordinal) { path, read.Page.Path })
        {
            Keep(_pages, place, name, read, number);

            // Its text may be another now, and so who wrote it.
            _changes.Remove((place.Id, name));
        }

        while (_pages.Count > MaxKept)
        {
            _pages.Remove(_pages.MinBy(p => p.Value.At).Key);
        }

        return read;
    }

    /// <summary>
    /// The page at <paramref name="path"/>, whatever case it is written in, once every level down to it is read; null when there is
    /// none. The levels read some minutes ago are used unless <paramref name="again"/>, and the answer says whether one was.
    /// </summary>
    public async Task<(WikiPageRef? Found, bool UsedKept)> WalkAsync(WikiPlace place, string path, bool again, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        var at = WikiClient.Root;
        var usedKept = false;
        WikiPageRef? found = null;
        foreach (var step in WikiTree.Above(path).Append(path))
        {
            var title = step[(step.LastIndexOf('/') + 1)..];
            var level = again ? null : FreshLevel(place, at);
            usedKept |= level is not null;
            try
            {
                level ??= await ReadLevelAsync(place, at, cancellationToken);
            }
            catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.NotFound && at != WikiClient.Root)
            {
                DropLevel(place, at);
                return (null, usedKept);
            }

            found = level.FirstOrDefault(p => p.Title == title) ?? level.FirstOrDefault(p => string.Equals(p.Title, title, StringComparison.OrdinalIgnoreCase));
            if (found is null)
            {
                return (null, usedKept);
            }

            at = found.Path;
        }

        return (found, usedKept);
    }

    /// <summary>The path of the page with the number <paramref name="pageId"/>, or null when Azure DevOps names none: one request.</summary>
    public async Task<string?> ReadPathAsync(WikiSource wiki, int pageId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wiki);
        return (await _connection.Wikis.GetPageByIdAsync(_connection.Project, wiki.Id, pageId, cancellationToken)).Path;
    }

    /// <summary>
    /// Every page of the wiki, for finding one by its title: one request, kept until <see cref="Outdate"/>. Who asks while it is
    /// under way waits for the same one, and who stops waiting does not stop it.
    /// </summary>
    public Task<IReadOnlyList<WikiPageRef>> AllAsync(WikiPlace place, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        if (_all.TryGetValue(place.Id, out var known))
        {
            return Task.FromResult(known);
        }

        if (!_allReads.TryGetValue(place.Id, out var under))
        {
            var number = ++_reads;
            under = (number, ReadAllAsync(place, number));
            if (!under.Task.IsCompleted)
            {
                _allReads[place.Id] = under;

                // Nobody may be waiting any more when it fails.
                _ = under.Task.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }

        return under.Task.WaitAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<WikiPageRef>> ReadAllAsync(WikiPlace place, long number)
    {
        var all = new List<WikiPageRef>();
        try
        {
            Add(await _connection.Wikis.GetPageAsync(_connection.Project, place.Wiki.Id, WikiClient.Root, place.Branch, content: false, WikiPagesBelow.All, CancellationToken.None));
            if (number > _outdated.GetValueOrDefault(place.Id))
            {
                _all[place.Id] = all;
            }

            return all;
        }
        finally
        {
            if (_allReads.TryGetValue(place.Id, out var under) && under.Read == number)
            {
                _allReads.Remove(place.Id);
            }
        }

        void Add(WikiPage parent)
        {
            foreach (var page in Ordered(parent))
            {
                all.Add(Ref(page, page.Path!));
                Add(page);
            }
        }
    }

    /// <summary>
    /// Who changed <paramref name="page"/> last: the newest commit of its file (one request, scope Code), kept until
    /// <see cref="Outdate"/>. Null when there is none, or when the token may not read the code: the page then says nothing.
    /// </summary>
    public async Task<WikiChange?> LastChangeAsync(WikiPlace place, WikiPageRef page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(page);
        if (_changes.TryGetValue((place.Id, page.Path), out var known))
        {
            return known;
        }

        if (IsCodeRefused || page.File is null || place.Branch is null || place.Wiki.RepositoryId == Guid.Empty)
        {
            return null;
        }

        try
        {
            var commit = await _connection.Git.GetLastCommitAsync(
                _connection.Project, place.Wiki.RepositoryId.ToString("D"), WikiFiles.InRepository(place.Wiki, page.File), place.Branch, cancellationToken);
            var change = commit?.Author is { Name: { Length: > 0 } name, Date: { } at } ? new WikiChange(name, at) : null;
            return _changes[(place.Id, page.Path)] = change;
        }
        catch (AdoApiException ex)
        {
            // Already logged by the client. Only what will be refused again is remembered.
            IsCodeRefused = ex.Kind is AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized;
            return null;
        }
    }

    private IReadOnlyList<WikiPageRef> KeepLevel(WikiPlace place, string path, WikiPage page, long number)
    {
        IReadOnlyList<WikiPageRef> level = [.. Ordered(page).Select(p => Ref(p, p.Path!))];
        foreach (var name in new HashSet<string>(StringComparer.Ordinal) { path, Ref(page, path).Path })
        {
            Keep(_levels, place, name, level, number);
        }

        return level;
    }

    // An answer that comes after a later read's does not replace it.
    private void Keep<T>(Dictionary<(string Place, string Path), Kept<T>> kept, WikiPlace place, string path, T value, long number)
        where T : class
    {
        if (kept.GetValueOrDefault((place.Id, path)) is not { } known || known.Read < number)
        {
            kept[(place.Id, path)] = new Kept<T>(value, _time.GetUtcNow(), number);
        }
    }

    private T? Fresh<T>(Dictionary<(string Place, string Path), Kept<T>> kept, WikiPlace place, string path)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(place);
        return kept.GetValueOrDefault((place.Id, path)) is { } known && _time.GetUtcNow() - known.At < MaxAge && known.Read > _outdated.GetValueOrDefault(place.Id)
            ? known.Value
            : null;
    }

    private sealed record Kept<T>(T Value, DateTimeOffset At, long Read)
        where T : class;

    // Azure DevOps does not send them in their order.
    private static IEnumerable<WikiPage> Ordered(WikiPage page) =>
        (page.SubPages ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Path)).OrderBy(p => p.Order ?? int.MaxValue);

    private static WikiPageRef Ref(WikiPage page, string path) =>
        new(string.IsNullOrWhiteSpace(page.Path) ? path : page.Path, page.GitItemPath, page.IsParentPage || page.SubPages is { Count: > 0 });
}
