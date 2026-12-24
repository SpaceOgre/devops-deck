using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// The pages of a project's wikis, read when they are asked for and kept in memory while the app runs, one per connection
/// (<see cref="For"/>): a level of the tree, a page with its text, who changed it last. Nothing here is polled or stored.
/// </summary>
public sealed class WikiPages
{
    /// <summary>How long a page read is shown again without a new read.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    /// <summary>The most pages kept with their text.</summary>
    public const int MaxKept = 40;

    private static readonly ConditionalWeakTable<ActiveConnection, WikiPages> _shared = [];

    private readonly ActiveConnection _connection;
    private readonly TimeProvider _time;
    private readonly Dictionary<(string Place, string Path), IReadOnlyList<WikiPageRef>> _levels = [];
    private readonly Dictionary<(string Place, string Path), WikiPageRead> _pages = [];
    private readonly Dictionary<(string Place, string Path), WikiChange?> _changes = [];
    private readonly Dictionary<string, IReadOnlyList<WikiPageRef>> _all = [];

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

    /// <summary>The pages directly below <paramref name="path"/> as last read, or null.</summary>
    public IReadOnlyList<WikiPageRef>? Level(WikiPlace place, string path) => _levels.GetValueOrDefault((place.Id, path));

    /// <summary>The page as last read, or null.</summary>
    public WikiPageRead? Page(WikiPlace place, string path) => _pages.GetValueOrDefault((place.Id, path));

    /// <summary>Whether <paramref name="page"/> is new enough to show without reading it again.</summary>
    public bool IsFresh(WikiPageRead page) => _time.GetUtcNow() - page.ReadAt < MaxAge;

    /// <summary>Lets go of everything read from <paramref name="place"/>, so what is asked for next is read: F5.</summary>
    public void Outdate(WikiPlace place)
    {
        IsCodeRefused = false;
        _all.Remove(place.Id);
        foreach (var key in _changes.Keys.Where(k => k.Place == place.Id).ToList())
        {
            _changes.Remove(key);
        }

        foreach (var key in _pages.Keys.Where(k => k.Place == place.Id).ToList())
        {
            _pages.Remove(key);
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
        var page = await _connection.Wikis.GetPageAsync(_connection.Project, place.Wiki.Id, path, place.Branch, content: false, WikiPagesBelow.OneLevel, cancellationToken);
        return KeepLevel(place, path, page);
    }

    /// <summary>Reads a page with its text and the pages directly below it: one request.</summary>
    public async Task<WikiPageRead> ReadPageAsync(WikiPlace place, string path, CancellationToken cancellationToken)
    {
        var page = await _connection.Wikis.GetPageAsync(_connection.Project, place.Wiki.Id, path, place.Branch, content: true, WikiPagesBelow.OneLevel, cancellationToken);
        var below = KeepLevel(place, path, page);
        var read = new WikiPageRead(Ref(page, path) with { HasSubPages = below.Count > 0 }, page.Id, page.Content ?? string.Empty, below, _time.GetUtcNow());
        _pages[(place.Id, path)] = read;

        // Its text may be another now, and so who wrote it.
        _changes.Remove((place.Id, path));
        while (_pages.Count > MaxKept)
        {
            _pages.Remove(_pages.MinBy(p => p.Value.ReadAt).Key);
        }

        return read;
    }

    /// <summary>The path of the page with the number <paramref name="pageId"/>, or null when Azure DevOps names none: one request.</summary>
    public async Task<string?> ReadPathAsync(WikiSource wiki, int pageId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wiki);
        return (await _connection.Wikis.GetPageByIdAsync(_connection.Project, wiki.Id, pageId, cancellationToken)).Path;
    }

    /// <summary>Every page of the wiki, for finding one by its title: one request for the first who asks, kept until <see cref="Outdate"/>.</summary>
    public async Task<IReadOnlyList<WikiPageRef>> AllAsync(WikiPlace place, CancellationToken cancellationToken)
    {
        if (_all.TryGetValue(place.Id, out var known))
        {
            return known;
        }

        var root = await _connection.Wikis.GetPageAsync(_connection.Project, place.Wiki.Id, WikiClient.Root, place.Branch, content: false, WikiPagesBelow.All, cancellationToken);
        var all = new List<WikiPageRef>();
        Add(root);
        return _all[place.Id] = all;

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

    private IReadOnlyList<WikiPageRef> KeepLevel(WikiPlace place, string path, WikiPage page) =>
        _levels[(place.Id, path)] = [.. Ordered(page).Select(p => Ref(p, p.Path!))];

    // Azure DevOps does not send them in their order.
    private static IEnumerable<WikiPage> Ordered(WikiPage page) =>
        (page.SubPages ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Path)).OrderBy(p => p.Order ?? int.MaxValue);

    private static WikiPageRef Ref(WikiPage page, string path) =>
        new(string.IsNullOrWhiteSpace(page.Path) ? path : page.Path, page.GitItemPath, page.IsParentPage || page.SubPages is { Count: > 0 });
}
