using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// One wiki page beside the selection (kind <see cref="WikiLink.ItemKind"/>): its content is the Wiki page's own
/// <see cref="WikiPageViewModel"/>. A read is one request for the page, with the project's wikis before it (one) when they were
/// not read since the connection, do not hold the link's wiki, or are read again (F5), and the page's path when the link has only
/// its number (one). Shown again within <see cref="WikiPages.MaxAge"/> it asks for nothing; it is never polled.
/// </summary>
public sealed class WikiPageItemTab : ItemTab<(WikiPlace Place, WikiPageRef Page)>, IWikiPageHost
{
    /// <summary>What every wiki tab is labelled; its title says which page.</summary>
    public const string Label = "Wiki";

    private readonly WikiLink _link;
    private readonly WikiPages _pages;
    private readonly AppServices _services;
    private readonly WikiEditAccess _access;

    public WikiPageItemTab(WikiLink link, ActiveConnection connection, AppServices services, IItemOpener? opener = null)
        : base(connection is null || services is null || link is null ? default : WikiAddress.RefOf(connection, WikiPages.For(connection, services.Sync.Time), link), services?.Time!, link?.Title ?? string.Empty, Label, KindIcons.Wiki)
    {
        ArgumentNullException.ThrowIfNull(services);
        _link = link ?? throw new ArgumentNullException(nameof(link));
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        Opener = opener;
        _pages = WikiPages.For(connection, services.Sync.Time);
        _services = services;
        _access = new WikiEditAccess(connection, services, () => Detail?.RefreshActions());
        Detail = new WikiPageViewModel(this, services);
    }

    public override ActiveConnection Connection { get; }

    /// <summary>Opens the links of this tab's page beside; null: in the browser.</summary>
    public IItemOpener? Opener { get; }

    /// <summary>The page.</summary>
    public WikiPageViewModel Detail { get; }

    public override object Content => Detail;

    /// <summary>A page's links are walked in no pane.</summary>
    public override bool HasLinkKeys => false;

    /// <summary>A link to another page opens beside too, at its heading.</summary>
    public bool OpenPage(WikiLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (Opener is null)
        {
            return false;
        }

        var here = _pages.Wikis is { } wikis ? link.PlaceIn(wikis, Detail.Shown?.Place) : null;
        var named = here is null ? link : link with { Wiki = here.Wiki.Id.ToString("D"), Branch = here.Branch };
        var tab = Opener.OpenBeside(WikiAddress.RefOf(Connection, _pages, named));
        if (link.Anchor is { } anchor)
        {
            tab?.StartAction(WikiLink.GoToAction + anchor);
        }

        return true;
    }

    public void PageRead(WikiPlace place, WikiPageRead page)
    {
    }

    // A page is written on the Wiki page, at full width, which shows this page's project then.
    private bool CanGoThere => Opener is INavigator && _services.Connection.Now(Connection) is not null;

    /// <summary>Its page was read from it, or says that it could not be.</summary>
    public WikiPlaceState StateOf(WikiPlace place) => WikiPlaceState.Shown;

    /// <summary>That is done on the Wiki page, which Edit leads to.</summary>
    public bool OffersElsewhere => false;

    public Task PutElsewhereAsync(WikiShown page) => Task.CompletedTask;

    public ActionAvailability CanEdit(WikiShown page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return CanGoThere && _services.WikiDrafts.For(Connection.CacheKey).Find(WikiEditing.KeyOf(Connection, page.Place, page.Page.Path)) is not null
            ? ActionAvailability.Available
            : CanWrite(page.Place);
    }

    public ActionAvailability CanWrite(WikiPlace place) =>
        !CanGoThere ? ActionAvailability.Unavailable($"Pages are written on the Wiki page, which does not show {Connection.Project}.")
        : _access.Problem(place) is { } problem ? ActionAvailability.Unavailable(problem)
        : ActionAvailability.Available;

    public Task EditAsync(WikiShown page) => GoThereAsync(WikiViewModel.EditPageAction, page);

    public Task NewSubPageAsync(WikiShown page) => GoThereAsync(WikiViewModel.NewBelowAction, page);

    private Task GoThereAsync(string action, WikiShown page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (Opener is INavigator navigator && _services.Connection.Now(Connection) is { } project)
        {
            navigator.NavigateTo(WikiFeature.PageKey, project);
            if (navigator.CurrentPage is WikiViewModel { Board: var board } && board.Connection.Key != Connection.Key)
            {
                // Never another project's page of the same name.
                return Task.CompletedTask;
            }

            navigator.StartAction(action + new WikiLink(page.Place.Wiki.Id.ToString("D"), page.Page.Path, null, page.Place.Branch, null).ItemId);
        }

        return Task.CompletedTask;
    }

    protected override bool StartContentAction(string name) => Detail.StartAction(name);

    protected override Task ContentLoaded() => Detail.WhenReadAsync();

    protected override Task<(WikiPlace Place, WikiPageRef Page)> ReadAsync(CancellationToken cancellationToken) => ReadAsync(again: false, cancellationToken);

    protected override Task<(WikiPlace Place, WikiPageRef Page)> ReadByIdAsync(CancellationToken cancellationToken) => ReadAsync(again: true, cancellationToken);

    protected override void Apply((WikiPlace Place, WikiPageRef Page) data)
    {
        var (place, page) = data;
        Name = page.Title;
        Title = page.Title;
        if (Detail.Shown is null)
        {
            Detail.Show(place, page);
        }
        else
        {
            Detail.Update();
        }

        // Last: a tab that turns out to be of a page already open may be closed by it.
        Ref = WikiAddress.RefOf(Connection, place, page.Path);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            Detail.Dispose();
            _access.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task<(WikiPlace Place, WikiPageRef Page)> ReadAsync(bool again, CancellationToken cancellationToken)
    {
        var known = again ? null : _pages.Wikis;
        var place = _link.PlaceIn(known ?? await _pages.ReadWikisAsync(cancellationToken));

        // A wiki made since the list was read, or since it was stored.
        place ??= known is null ? null : _link.PlaceIn(await _pages.ReadWikisAsync(cancellationToken));
        _ = place ?? throw new AdoApiException(AdoErrorKind.NotFound, $"The project shows no wiki {_link.Wiki}{(_link.Branch is { } branch ? $" with the branch {branch}" : string.Empty)}.");
        var path = _link.Path
            ?? await _pages.ReadPathAsync(place.Wiki, _link.PageId!.Value, cancellationToken)
            ?? throw new AdoApiException(AdoErrorKind.NotFound, $"There is no page {_link.PageId} in {place.Name}.");

        // One read some minutes ago is enough to show: the page's own pane reads it again, or says that it cannot.
        var read = (again ? null : _pages.Page(place, path)) ?? await _pages.ReadPageAsync(place, path, cancellationToken);
        return (place, read.Page);
    }
}
