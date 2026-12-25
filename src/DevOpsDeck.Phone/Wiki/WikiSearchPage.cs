using DevOpsDeck.App.Features.Search;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.Phone.Search;

namespace DevOpsDeck.Phone.Wiki;

/// <summary>A page that the search found.</summary>
/// <param name="Title">Its title.</param>
/// <param name="Where">The pages above it (<c>How we work / On call</c>), and its wiki when that is not the one shown; empty when there is nothing to say.</param>
/// <param name="Text">The part of its text with the words, or null: they are in its title alone.</param>
/// <param name="Words">Where in <paramref name="Text"/> they are.</param>
/// <param name="Opens">Its screen.</param>
public sealed record WikiHit(string Title, string Where, string? Text, IReadOnlyList<CharRange> Words, Screen Opens);

/// <summary>What the search in the wiki found.</summary>
/// <param name="Pages">The pages, in Azure DevOps' order.</param>
/// <param name="Total">How many there are in all.</param>
/// <param name="Note">What to say under them, or instead of them; null when there is nothing to add.</param>
/// <param name="HasMore">A second request brings more.</param>
public sealed record WikiHits(IReadOnlyList<WikiHit> Pages, int Total, string? Note, bool HasMore);

/// <summary>
/// The search in the texts of the project's wikis. Azure DevOps is asked only when the person asks, one request each time. The
/// text is in this object and in that request, and nowhere else.
/// </summary>
public sealed class WikiSearchPage
{
    private readonly ActiveConnection _connection;
    private readonly WikiTreePage _tree;
    private readonly TimeProvider _time;
    private bool _isClosed;

    internal WikiSearchPage(ActiveConnection connection, WikiTreePage tree, TimeProvider time)
    {
        _connection = connection;
        _tree = tree;
        _time = time;
        Found = new(ReadSubject.WikiSearch, time);
        Found.Changed += () => Changed?.Invoke();
    }

    public event Action? Changed;

    public string Text { get; private set; } = string.Empty;

    /// <summary>What Azure DevOps answered for <see cref="Text"/>; nothing until it is asked.</summary>
    public Load<WikiHits> Found { get; }

    public bool CanAsk => SearchText.Searched(Text).Length > 0;

    /// <summary>The person typed: no request, and what was found for another text is gone.</summary>
    public void Type(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!_isClosed && text != Text)
        {
            Text = text;
            Found.Clear();
        }
    }

    public Task AskAsync() => RunAsync(SearchPage.First);

    /// <summary>Asks once more, for more of them.</summary>
    public Task AskMoreAsync() => RunAsync(SearchPage.More);

    internal void Close()
    {
        _isClosed = true;
        Text = string.Empty;
        Found.Stop();
    }

    private async Task RunAsync(int top)
    {
        if (_isClosed || !CanAsk || Found.IsReading || Found.Trouble?.StopsReading(_time) == true)
        {
            return;
        }

        var text = SearchText.Searched(Text);
        await Found.RunAsync(async ct =>
        {
            var found = await SearchWikiPages.RunAsync(_connection, text, top, ct);
            var hits = found.Pages.Select(HitOf).ToList();
            var hasMore = top < SearchPage.More && found.Total > found.Received;
            return new WikiHits(hits, found.Total, HitText.WordsFor(found.Note ?? "No pages found.", found.Total, found.Received, hits.Count, hasMore), hasMore);
        });
    }

    private WikiHit HitOf(FoundWikiPage page)
    {
        var link = new WikiLinkScreen(page.WikiId?.ToString("D") ?? page.Wiki, page.Path, null, page.Branch, null);
        var place = _tree.PlaceOf(link);
        var above = string.Join(" / ", new WikiPageRef(page.Path, null, false).Above);
        var other = place is not null && place == _tree.Place ? null : place?.Name ?? page.Wiki;
        var (text, words) = HitText.Near(page.Text, page.Words);
        return new WikiHit(page.Title, string.Join(", ", new[] { other, above }.Where(w => !string.IsNullOrEmpty(w))), text, words, (Screen?)_tree.Find(link) ?? link);
    }
}
