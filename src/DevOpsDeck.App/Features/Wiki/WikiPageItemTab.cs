using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// One wiki page beside the selection (kind <see cref="WikiLink.ItemKind"/>): its content is the Wiki page's own
/// <see cref="WikiPageViewModel"/>. A read is one request for the page, with the project's wikis before it when they were not
/// read since the connection (one), and the page's path when the link has only its number (one). Shown again within
/// <see cref="WikiPages.MaxAge"/> it asks for nothing; it is never polled.
/// </summary>
public sealed class WikiPageItemTab : ItemTab<(WikiPlace Place, WikiPageRef Page)>, IWikiPageHost
{
    private readonly WikiLink _link;
    private readonly WikiPages _pages;

    public WikiPageItemTab(WikiLink link, ActiveConnection connection, AppServices services, IItemOpener? opener = null)
        : base(connection?.Item(WikiLink.ItemKind, link?.ItemId!) ?? default, services?.Time!, WordText(link), link!.Title, KindIcons.Wiki)
    {
        ArgumentNullException.ThrowIfNull(services);
        _link = link;
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        Opener = opener;
        _pages = WikiPages.For(connection, services.Sync.Time);
        Detail = new WikiPageViewModel(this, services);
        Status = StatusKind.Neutral;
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

        var place = _pages.Wikis is { } wikis ? link.PlaceIn(wikis) : null;
        var item = place is not null && link.Path is { } path
            ? WikiAddress.RefOf(Connection, place, path)
            : Connection.Item(WikiLink.ItemKind, link.ItemId);
        var tab = Opener.OpenBeside(item);
        if (link.Anchor is { } anchor)
        {
            tab?.StartAction(WikiLink.GoToAction + anchor);
        }

        return true;
    }

    public void PageRead(WikiPlace place, WikiPageRead page)
    {
    }

    protected override bool StartContentAction(string name) => Detail.StartAction(name);

    protected override Task ContentLoaded() => Detail.WhenReadAsync();

    protected override Task<(WikiPlace Place, WikiPageRef Page)> ReadAsync(CancellationToken cancellationToken) => ReadAsync(again: false, cancellationToken);

    protected override Task<(WikiPlace Place, WikiPageRef Page)> ReadByIdAsync(CancellationToken cancellationToken) => ReadAsync(again: true, cancellationToken);

    protected override void Apply((WikiPlace Place, WikiPageRef Page) data)
    {
        var (place, page) = data;
        Name = page.Title;
        ShortLabel = page.Title;
        Title = page.Title;
        if (Detail.Shown is null)
        {
            Detail.Show(place, page);
        }
        else
        {
            Detail.Update();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            Detail.Dispose();
        }

        base.Dispose(disposing);
    }

    private static string WordText(WikiLink? link) => link?.Title ?? string.Empty;

    private async Task<(WikiPlace Place, WikiPageRef Page)> ReadAsync(bool again, CancellationToken cancellationToken)
    {
        var wikis = _pages.Wikis ?? await _pages.ReadWikisAsync(cancellationToken);
        var place = _link.PlaceIn(wikis) ?? throw new AdoApiException(AdoErrorKind.NotFound, $"The project shows no wiki {_link.Wiki}{(_link.Branch is { } branch ? $" with the branch {branch}" : string.Empty)}.");
        var path = _link.Path
            ?? await _pages.ReadPathAsync(place.Wiki, _link.PageId!.Value, cancellationToken)
            ?? throw new AdoApiException(AdoErrorKind.NotFound, $"There is no page {_link.PageId} in {place.Name}.");
        var read = !again && _pages.Page(place, path) is { } kept && _pages.IsFresh(kept) ? kept : await _pages.ReadPageAsync(place, path, cancellationToken);
        return (place, read.Page);
    }
}
