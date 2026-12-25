using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.Phone.Lists;

namespace DevOpsDeck.Phone.Wiki;

/// <summary>A page as it is shown.</summary>
/// <param name="Place">The wiki it is in.</param>
/// <param name="Read">The page as it was read.</param>
/// <param name="Document">Its text and headings.</param>
public sealed record WikiShownPage(WikiPlace Place, WikiPageRead Read, WikiDocument Document);

/// <summary>What a tap on a link in a page does.</summary>
public abstract record WikiStep
{
    private WikiStep()
    {
    }

    /// <summary>It leads to a heading of the page itself.</summary>
    /// <param name="Heading">Which, counted from the first; null when the page has none by that name: nothing moves.</param>
    public sealed record Within(int? Heading) : WikiStep;

    /// <summary>It is the page's own address, as under what the app does not draw: the browser shows it.</summary>
    public sealed record InBrowser : WikiStep;

    /// <summary>It leads to another page.</summary>
    public sealed record ToPage(Screen Screen) : WikiStep;

    /// <summary>It is no page of a wiki: it opens as any other link does.</summary>
    public sealed record Elsewhere : WikiStep;
}

/// <summary>
/// A page of a wiki, to read. One request for its text, then one for who changed it last, and for what it mentions only when it
/// mentions something. A page read less than <see cref="WikiPages.MaxAge"/> ago is shown without a request; an older one shows
/// at once and is read again. Kept in memory only.
/// </summary>
public sealed class WikiReadPage
{
    private readonly WikiPageScreen _screen;
    private readonly ActiveConnection _connection;
    private readonly WikiTreePage _tree;
    private readonly PhoneLists _lists;
    private readonly IMarkdownImages _images;
    private readonly TimeProvider _time;
    private readonly Load<IReadOnlyList<LinkedWorkItem>> _mentioned;

    // Not a part of the page either: who changed it is left out when it cannot be read.
    private readonly Load<ChangeRead> _change;
    private WikiPictures? _pictures;
    private Task? _reading;
    private bool _isClosed;
    private bool _wasAsked;

    internal WikiReadPage(WikiPageScreen screen, ActiveConnection connection, WikiTreePage tree, PhoneLists lists, IMarkdownImages images, TimeProvider time)
    {
        _screen = screen;
        _connection = connection;
        _tree = tree;
        _lists = lists;
        _images = images;
        _time = time;
        Content = tree.Stops.New<WikiShownPage>(ReadSubject.WikiPage);
        Content.Changed += Raise;
        _mentioned = new(ReadSubject.LinkedWorkItems, time);
        _change = new(ReadSubject.WikiPage, time);
        _change.Changed += Raise;
        tree.Wikis.Changed += Raise;
    }

    public event Action? Changed;

    public Load<WikiShownPage> Content { get; }

    /// <summary>The page's title.</summary>
    public string Title => Shown?.Path is { } path ? TitleOf(path) : TitleOf(_screen.Path);

    /// <summary>The title of the page above it, else the wiki's name; null until that is known.</summary>
    public string? Above => WikiPageRef.ParentOf(_screen.Path) is { Length: > 1 } parent ? TitleOf(parent) : Place?.Name;

    /// <summary><c>Noor Sample, 3 days ago</c>; null while it is not known, or the token may not read the wiki's repository.</summary>
    public string? ChangedBy => _change.Value?.Change is { } change ? $"{change.Author}, {TimeText.Ago(change.At, _time.GetUtcNow())}" : null;

    /// <summary>When the text was read, said only while a newer one is not there; else null.</summary>
    public string? OldSince => Content is { Trouble: not null, Value.Read.ReadAt: var at } ? $"As it was read at {Trouble.Clock(at, _time)}." : null;

    /// <summary>The page in the browser; null while its wiki is not known.</summary>
    public Uri? Address => Place is { } place ? WikiAddress.Of(_connection, place, Shown?.Path ?? _screen.Path) : null;

    /// <summary>The lines of "On this page"; none with fewer than two headings.</summary>
    public IReadOnlyList<WikiOutlineLine> Outline => Content.Value is { } shown ? WikiHeadings.Outline(shown.Document.Headings) : [];

    /// <summary>The pages directly below it; none when its text has the list of them.</summary>
    public IReadOnlyList<WikiPageRef> Below => Content.Value is { Document.ListsSubPages: false, Read: var read } ? read.SubPages : [];

    /// <summary>What its text mentions.</summary>
    public WorkItemMentions Mentions { get; } = new();

    /// <summary>What the addresses in its text mean; null until it is read.</summary>
    public IMarkdownAddresses? Addresses => Content.Value is { } shown
        ? new WikiLinks(_connection, shown.Place, shown.Read.Page, path => _tree.Pages.HasPage(shown.Place, path))
        : null;

    /// <summary>Loads its pictures; null until it is read.</summary>
    public IMarkdownImages? Pictures => _pictures;

    /// <summary>Why its pictures do not show, or null.</summary>
    public string? PicturesTrouble => _pictures?.IsRefused == true ? WikiPictures.RefusedText : null;

    /// <summary>The project's wikis were read, and the one it is in is not among them.</summary>
    public bool IsNotHere => _wasAsked && _tree.Wikis is { Value: not null, IsReading: false } && Place is null;

    public Trouble? Trouble => Content.IsReading || _tree.Wikis.IsReading ? null
        : Content.Trouble ?? (Content.Value is not null ? null : _tree.Wikis.Value is null ? _tree.Trouble : _tree.Stops.Current);

    public bool IsReading => Content.IsReading || Place is null && _tree.Wikis.IsReading;

    public bool IsSlow => Content.IsSlow || Place is null && _tree.Wikis.IsSlow;

    private WikiPlace? Place => _tree.PlaceOf(_screen.Wiki, _screen.Branch);

    private WikiPageRef? Shown => Content.Value?.Read.Page;

    public Task OpenAsync() => ReadAsync(pulled: false);

    /// <summary>Reads it again (pulled down).</summary>
    public Task RefreshAsync() => ReadAsync(pulled: true);

    /// <summary>The heading an address names, counted from the first, or null.</summary>
    public int? HeadingOf(string? anchor) => anchor is null || Content.Value is not { } shown ? null : WikiHeadings.IndexOf(shown.Document.Headings, anchor);

    /// <summary>The screen of a page below it.</summary>
    public Screen ScreenOf(WikiPageRef below)
    {
        ArgumentNullException.ThrowIfNull(below);
        return new WikiPageScreen(_screen.Wiki, _screen.Branch, below.Path);
    }

    /// <summary>What a tap on <paramref name="link"/> in its text does. One that names no branch stays on the one that is read.</summary>
    public WikiStep Follow(Uri link)
    {
        if (Content.Value is not { Place: var here } || WikiAddress.Read(_connection, link) is not { NamesPage: true } named)
        {
            return new WikiStep.Elsewhere();
        }

        var screen = WikiLinkScreen.Of(named with { Branch = named.Branch ?? (named.Names(here.Wiki) ? here.Branch : null) });
        if (_tree.Find(screen) is not { } page)
        {
            return _tree.IsElsewhere(screen) ? new WikiStep.InBrowser() : new WikiStep.ToPage(screen);
        }

        return !page.IsPageOf(_screen) && !page.IsPageOf(_screen with { Path = Shown?.Path ?? _screen.Path }) ? new WikiStep.ToPage(page)
            : named.Anchor is { } anchor ? new WikiStep.Within(HeadingOf(anchor))
            : new WikiStep.InBrowser();
    }

    internal void Close()
    {
        _isClosed = true;
        _tree.Wikis.Changed -= Raise;
        Watch(null);
        Content.Stop();
        _mentioned.Stop();
        _change.Stop();
    }

    private static string TitleOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    private void Raise() => Changed?.Invoke();

    private Task ReadAsync(bool pulled)
    {
        return _isClosed ? Task.CompletedTask
            : _reading is { IsCompleted: false } running ? running
            : _reading = RunAsync();

        async Task RunAsync()
        {
            await _tree.KnowAsync();
            if (pulled && Place is null)
            {
                await _tree.RefreshAsync();
            }

            _wasAsked = true;
            if (_isClosed || Place is not { } place)
            {
                Raise();
                return;
            }

            if (!await ReadTextAsync(place, pulled) || _isClosed || Content.Value is not { } shown)
            {
                return;
            }

            await Task.WhenAll(
                _change.RunAsync(async ct => new ChangeRead(await _tree.Pages.LastChangeAsync(shown.Place, shown.Read.Page, ct))),
                ReadMentionsAsync(shown));
        }
    }

    // True when what is shown is another text than before, or was not looked at yet.
    private async Task<bool> ReadTextAsync(WikiPlace place, bool pulled)
    {
        var path = _screen.Path;
        if (!pulled)
        {
            if (_tree.Pages.FreshPage(place, path) is { } known)
            {
                if (Content.Value?.Read == known)
                {
                    return false;
                }

                var taken = await DocumentAsync(place, known, CancellationToken.None);
                if (!_isClosed)
                {
                    Content.Take(taken, known.ReadAt);
                    Watch(taken);
                }

                return true;
            }

            if (Content.Value is null && _tree.Pages.Page(place, path) is { } old)
            {
                var before = await DocumentAsync(place, old, CancellationToken.None);
                if (_isClosed)
                {
                    return false;
                }

                Watch(before);
                Content.Show(before, old.ReadAt);
            }

            if (_tree.Stops.Current is not null || Content.Trouble is not null && !Content.IsDue)
            {
                return false;
            }
        }

        var isRead = await Content.RunAsync(async ct => await DocumentAsync(place, await _tree.Pages.ReadPageAsync(place, path, ct), ct));
        if (isRead && !_isClosed)
        {
            Watch(Content.Value);
            Raise();
        }

        return isRead;
    }

    private Task<WikiShownPage> DocumentAsync(WikiPlace place, WikiPageRead read, CancellationToken cancellationToken) =>
        Task.Run(() => new WikiShownPage(place, read, WikiText.Of(_connection, place, read)), cancellationToken);

    private void Watch(WikiShownPage? shown)
    {
        _pictures?.Refused -= OnRefused;
        _pictures = shown is null ? null : _tree.Pages.PicturesOf(shown.Place, shown.Read, _images);
        _pictures?.Refused += OnRefused;
    }

    private void OnRefused(object? sender, EventArgs e) => Raise();

    // A mention that cannot be read stays as it is written.
    private async Task ReadMentionsAsync(WikiShownPage shown)
    {
        var markdown = shown.Document.Markdown;
        if (!MarkdownMentions.MayHaveMentions(markdown))
        {
            return;
        }

        var (items, people) = await Task.Run(() => WorkItemMentions.Ids([markdown]));
        if (_isClosed || items.Count + people.Count == 0)
        {
            return;
        }

        await _mentioned.RunAsync(async ct =>
        {
            await MentionedPeople.ReadAsync(_connection, people, [], NullAppLog.Instance, ct);
            var found = items.Count == 0 ? [] : await new LinkedWorkItems(_connection, _lists.States).LoadWithStatesAsync([.. items], ct);
            return [.. found.Select(i => LinkedWorkItem.Create(i.Item, i.Type))];
        });
        if (!_isClosed)
        {
            Mentions.Show(_mentioned.Value ?? [], new MentionedPeople().ToList(_connection));
        }
    }

    private sealed record ChangeRead(WikiChange? Change);
}
