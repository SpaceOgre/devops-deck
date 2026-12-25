using System.Globalization;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Wiki;

/// <summary>
/// A wiki page that a link names, until it is known which it is: the link has the wiki's name, and may have the page's number in
/// place of its path. The project's wikis are read when they are not known yet, and then at most one more request.
/// </summary>
public sealed class WikiLinkPage
{
    private readonly WikiLinkScreen _screen;
    private readonly WikiTreePage _tree;
    private readonly Load<WikiPageScreen> _page;
    private bool _wasAsked;
    private bool _isClosed;

    internal WikiLinkPage(WikiLinkScreen screen, ActiveConnection connection, WikiTreePage tree)
    {
        _screen = screen;
        _tree = tree;
        _page = tree.Stops.New<WikiPageScreen>(ReadSubject.WikiPage);
        Address = AddressOf(connection, screen);
        _page.Changed += Raise;
        tree.Wikis.Changed += Raise;
    }

    public event Action? Changed;

    /// <summary>The page's title, or the wiki's name, as the link has them.</summary>
    public string Title => _screen.Link.NamesPage ? _screen.Link.Title : _screen.Wiki;

    /// <summary>What the link names in the browser.</summary>
    public Uri? Address { get; }

    /// <summary>What it is the link of; null while that is not known, or when it is not here.</summary>
    public WikiPageScreen? Found => _page.Value ?? _tree.Find(_screen);

    public bool IsReading => _page.IsReading || _tree.Wikis.IsReading;

    public bool IsSlow => _page.IsSlow || _tree.Wikis.IsSlow;

    public Trouble? Trouble => IsReading ? null : _page.Trouble ?? (_tree.Wikis.Value is null ? _tree.Trouble : _wasAsked && !_tree.IsElsewhere(_screen) && Found is null ? _tree.Stops.Current : null);

    /// <summary>What it names was looked for and is not there, or the person may not see it.</summary>
    public bool IsNotHere => _wasAsked && !IsReading && Trouble is null && Found is null;

    public Task OpenAsync() => RunAsync(pulled: false);

    public Task RefreshAsync() => RunAsync(pulled: true);

    public void Close()
    {
        _isClosed = true;
        _tree.Wikis.Changed -= Raise;
        _page.Stop();
    }

    private async Task RunAsync(bool pulled)
    {
        // One made or shared since the wikis were read is among them now.
        await (pulled && (_tree.Wikis.Trouble is not null || _tree.IsElsewhere(_screen)) ? _tree.KnowAgainAsync() : _tree.KnowAsync());
        if (!_isClosed && Found is null && !_page.IsReading && _tree.PlaceOf(_screen) is { } place && (pulled || _page.IsDue && _tree.Stops.Current is null))
        {
            await _page.RunAsync(async ct =>
            {
                var path = _screen.PageId is { } number
                    ? await _tree.Pages.ReadPathAsync(place.Wiki, number, ct)
                    : (await _tree.Pages.ReadLevelAsync(place, WikiClient.Root, ct)).Select(p => p.Path).FirstOrDefault();

                // Azure DevOps names no page by that number, or the wiki has none at all.
                return path is { Length: > 1 }
                    ? WikiTreePage.ScreenOf(place, path, _screen.Anchor)
                    : throw new AdoApiException(AdoErrorKind.NotFound, "Azure DevOps named no such page.");
            });
        }

        _wasAsked = true;
        Raise();
    }

    // By the wiki's name and the page's path or number, as Azure DevOps writes them.
    private static Uri? AddressOf(ActiveConnection connection, WikiLinkScreen screen)
    {
        if (screen.Path is { } path)
        {
            return WikiAddress.Page(connection, screen.Wiki, path, screen.Branch, screen.Anchor);
        }

        var number = screen.PageId is { } id ? "/" + id.ToString(CultureInfo.InvariantCulture) : string.Empty;
        return screen.Wiki.Trim().Trim('.').Length == 0 ? null : new Uri($"{connection.ProjectUrl}_wiki/wikis/{AdoPath.Segment(screen.Wiki)}{number}");
    }

    private void Raise() => Changed?.Invoke();
}
