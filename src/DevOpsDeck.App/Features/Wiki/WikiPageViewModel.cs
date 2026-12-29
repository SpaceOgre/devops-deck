using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>What a wiki page's pane needs from where it is shown.</summary>
public interface IWikiPageHost
{
    ActiveConnection Connection { get; }

    /// <summary>Opens work items beside; null: in the browser.</summary>
    IItemOpener? Opener { get; }

    /// <summary>Shows the wiki page a link in the text leads to. False when this is not the place for it: it opens in the browser.</summary>
    bool OpenPage(WikiLink link);

    /// <summary>A page was read, with the level below it.</summary>
    void PageRead(WikiPlace place, WikiPageRead page);

    /// <summary>Whether <paramref name="place"/> can be written in from here.</summary>
    ActionAvailability CanWrite(WikiPlace place);

    /// <summary>Whether <paramref name="page"/> can be opened to be written in: also one that can not, while a text of it is kept here.</summary>
    ActionAvailability CanEdit(WikiShown page);

    /// <summary>Whether the project still shows that wiki on that branch, as far as it is known.</summary>
    WikiPlaceState StateOf(WikiPlace place);

    /// <summary>Whether a text kept here can be put on another page from here (<see cref="PutElsewhereAsync"/>).</summary>
    bool OffersElsewhere { get; }

    /// <summary>Asks which other page the text kept for <paramref name="page"/> is to be put on.</summary>
    Task PutElsewhereAsync(WikiShown page);

    /// <summary>Opens the page to be written in, on the Wiki page.</summary>
    Task EditAsync(WikiShown page);

    /// <summary>Asks for a new page below <paramref name="page"/>.</summary>
    Task NewSubPageAsync(WikiShown page);
}

/// <summary>One line of "On this page".</summary>
/// <param name="Text">The heading.</param>
/// <param name="Depth">How far in it stands: 0 for the page's highest level.</param>
/// <param name="GoTo">Scrolls to it.</param>
public sealed record WikiHeadingLine(string Text, int Depth, IRelayCommand GoTo);

/// <summary>
/// A wiki page being read: its text (one request, with the pages below it), who changed it last (one more, when the token
/// may read code), and the work items and people it names (a request each, when there are any). A page read a moment ago is
/// shown again without a read (<see cref="WikiPages.MaxAge"/>). How wide it is and whether "On this page" shows is one
/// choice for every wiki page (<see cref="Shared.Settings.WikiPageSettings"/>).
/// </summary>
public sealed partial class WikiPageViewModel : ObservableObject, IPaneRefresh, IDisposable
{
    private readonly IWikiPageHost _host;
    private readonly AppServices _services;
    private readonly WikiPages _pages;
    private readonly BoundActions<WikiShown> _bound;
    private readonly WorkItemMentions _mentions = new();
    private readonly DescriptionImages _images;
    private readonly ConnectionWikiDrafts _drafts;
    private WikiPictures? _pictures;
    private string? _anchor;
    private int? _waiting;

    public WikiPageViewModel(IWikiPageHost host, AppServices services)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _pages = WikiPages.For(host.Connection, services.Sync.Time);
        _images = new DescriptionImages(host.Connection.Http, services.AnonymousHttp, services.Time);
        _drafts = services.WikiDrafts.For(host.Connection.CacheKey);
        _bound = new BoundActions<WikiShown>(services.Actions, () => Shown, connection: () => _host.Connection);

        // These two show their own dialogs, and say themselves what goes wrong.
        EditAction = _bound.Add(WikiActions.Edit, host.CanEdit, async page =>
        {
            await host.EditAsync(page);
            return null;
        });
        NewSubPageAction = _bound.Add(WikiActions.NewSubPage, page => host.CanWrite(page.Place), async page =>
        {
            await host.NewSubPageAsync(page);
            return null;
        });
        DiscardAction = _bound.Add(
            WikiActions.Discard,
            _ => Draft is null ? ActionAvailability.Unavailable("There is no text of yours here that is not saved.") : ActionAvailability.Available,
            page => WikiActions.DiscardText(_drafts, WikiEditing.KeyOf(host.Connection, page.Place, page.Page.Path)));
        PutElsewhereAction = _bound.Add(
            WikiActions.PutElsewhere,
            _ => Draft is null || !host.OffersElsewhere ? ActionAvailability.Unavailable("There is no text of yours here that is not saved.") : ActionAvailability.Available,
            async page =>
            {
                await host.PutElsewhereAsync(page);
                return null;
            });
        RearrangeAction = _bound.Add(WikiActions.Rearrange, null, page => WikiActions.OpenPage(_host.Connection, page, _services.Launcher) with { Name = WikiActions.Rearrange.Name });
        OpenAction = _bound.Add(WikiActions.Open, null, page => WikiActions.OpenPage(_host.Connection, page, _services.Launcher));
        CopyLinkAction = _bound.Add(WikiActions.CopyLink, null, page => WikiActions.CopyPageLink(_host.Connection, page, _services.Clipboard));
        CopyPathAction = _bound.Add(WikiActions.CopyPath, null, page => WikiActions.CopyPagePath(page, _services.Clipboard));
        OpenLinkCommand = new AsyncRelayCommand<Uri?>(OpenLinkAsync);
        OpenLinkInBrowserCommand = new AsyncRelayCommand<Uri?>(OpenLinkInBrowserAsync);
        OpenMentionCommand = new AsyncRelayCommand<MarkdownMention?>(OpenMentionAsync);
        OpenMentionInBrowserCommand = new AsyncRelayCommand<MarkdownMention?>(OpenMentionInBrowserAsync);
        ToggleWidthCommand = new RelayCommand(() => ToggleWidth());
        ToggleOutlineCommand = new RelayCommand(() => ToggleOutline());
        _layout = Layout;
        _services.Settings.Changed += OnSettingsChanged;
        _drafts.Changed += OnDraftsChanged;
        _pages.PageChanged += OnPageChanged;
    }

    /// <summary>Raised when another page's text is shown: the view begins at its top.</summary>
    public event EventHandler? TextShown;

    /// <summary>Raised when the text is the same and its pictures are to be read again: the view draws it once more.</summary>
    public event EventHandler? PicturesAgain;

    /// <summary>Raised to scroll to the heading with that id.</summary>
    public event EventHandler<int>? GoToHeading;

    /// <summary>The page the pane is about, also while it is read; null: none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPage), nameof(Title), nameof(Above), nameof(Where), nameof(More), nameof(WebAddress), nameof(UnsavedTitle), nameof(UnsavedDetail), nameof(IsHomeless), nameof(OffersWidth))]
    public partial WikiShown? Shown { get; private set; }

    /// <summary>The page as read; null until then.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadAt), nameof(IsEmpty))]
    public partial WikiPageRead? Read { get; private set; }

    /// <summary>The text for the Markdown view; null until read.</summary>
    [ObservableProperty]
    public partial string? Markdown { get; private set; }

    /// <summary>What the addresses in the text mean.</summary>
    [ObservableProperty]
    public partial IMarkdownAddresses? Addresses { get; private set; }

    /// <summary>Loads the text's pictures.</summary>
    [ObservableProperty]
    public partial IMarkdownImages? Images { get; private set; }

    /// <summary>The headings, for "On this page"; empty when there are fewer than two.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHeadings), nameof(OffersOutline), nameof(ShowsOutline))]
    public partial IReadOnlyList<WikiHeadingLine> Headings { get; private set; } = [];

    /// <summary><c>Noor Sample changed it 3d ago</c>, or null when that is not known.</summary>
    [ObservableProperty]
    public partial string? ChangedText { get; private set; }

    /// <summary>The day and time of the last change, for the line's tooltip.</summary>
    [ObservableProperty]
    public partial string? ChangedAt { get; private set; }

    /// <summary>Says why the text's pictures do not show, or null.</summary>
    [ObservableProperty]
    public partial string? PicturesText { get; private set; }

    public bool HasPage => Shown is not null;

    public bool HasHeadings => Headings.Count > 0;

    /// <summary>Whether the pane has the room for "On this page" beside the text; the view says.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersOutline), nameof(ShowsOutline))]
    public partial bool HasOutlineRoom { get; set; }

    /// <summary>Whether the pane is wider than the readable width; the view says.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersWidth))]
    public partial bool IsWiderThanReadable { get; set; }

    public bool IsFullWidth => Layout.FullWidth;

    public bool IsOutlineHidden => Layout.HideOutline;

    /// <summary>Whether the width can be chosen here: there is room to fill, or full width is chosen.</summary>
    public bool OffersWidth => HasPage && (IsWiderThanReadable || IsFullWidth);

    /// <summary>Whether "On this page" can be hidden or shown here: the page has headings and the pane has the room.</summary>
    public bool OffersOutline => HasHeadings && HasOutlineRoom;

    public bool ShowsOutline => OffersOutline && !IsOutlineHidden;

    public string WidthText => WikiActions.Width(IsFullWidth).Label;

    public string OutlineText => WikiActions.Outline(IsOutlineHidden).Label;

    /// <summary>The footer's words for W, short as its other hints are.</summary>
    public string FooterWidthText => IsFullWidth ? "readable width" : "full width";

    public string FooterOutlineText => IsOutlineHidden ? "show “On this page”" : "hide “On this page”";

    public IRelayCommand ToggleWidthCommand { get; }

    public IRelayCommand ToggleOutlineCommand { get; }

    /// <summary>The width and "On this page" commands that apply here now, in the words of what each does.</summary>
    internal IEnumerable<ActionDescriptor> LayoutActions
    {
        get
        {
            if (OffersWidth)
            {
                yield return WikiActions.Width(IsFullWidth);
            }

            if (OffersOutline)
            {
                yield return WikiActions.Outline(IsOutlineHidden);
            }
        }
    }

    private (bool FullWidth, bool HideOutline) Layout => _services.Settings.Current.WikiOptions is var options ? (options.FullWidth, options.HideOutline) : default;

    private (bool FullWidth, bool HideOutline) _layout;

    private bool ToggleWidth()
    {
        if (!OffersWidth)
        {
            return false;
        }

        _services.Settings.Update(s => s with { Wiki = s.WikiOptions with { FullWidth = !s.WikiOptions.FullWidth } });
        return true;
    }

    private bool ToggleOutline()
    {
        if (!OffersOutline)
        {
            return false;
        }

        _services.Settings.Update(s => s with { Wiki = s.WikiOptions with { HideOutline = !s.WikiOptions.HideOutline } });
        return true;
    }

    // Also a choice made in another open wiki page.
    private void OnSettingsChanged(object? sender, Shared.Settings.AppSettings settings)
    {
        var (old, now) = (_layout, Layout);
        if (old == now)
        {
            return;
        }

        _layout = now;
        if (old.FullWidth != now.FullWidth)
        {
            OnPropertyChanged(nameof(IsFullWidth));
            OnPropertyChanged(nameof(WidthText));
            OnPropertyChanged(nameof(FooterWidthText));
            OnPropertyChanged(nameof(OffersWidth));
        }

        if (old.HideOutline != now.HideOutline)
        {
            OnPropertyChanged(nameof(IsOutlineHidden));
            OnPropertyChanged(nameof(OutlineText));
            OnPropertyChanged(nameof(FooterOutlineText));
            OnPropertyChanged(nameof(ShowsOutline));
        }
    }

    public string? Title => Shown?.Page.Title;

    /// <summary>The pages above it: <c>How we work / On call</c>; null for one of the first level.</summary>
    public string? Above => Shown is { Page.Above: { Count: > 0 } above } ? string.Join(" / ", above) : null;

    /// <summary>Where the page is: the pages above it, else the wiki's name.</summary>
    public string? Where => Above ?? Shown?.Place.Name;

    /// <summary>When it was read: <c>10:30</c>.</summary>
    public string? ReadAt => Read is { } read ? TimeZoneInfo.ConvertTime(read.ReadAt, TimeZoneInfo.Local).ToString("HH:mm", CultureInfo.InvariantCulture) : null;

    /// <summary>Whether the page was read and has no text.</summary>
    public bool IsEmpty => Read is { } read && string.IsNullOrWhiteSpace(read.Content);

    public IReadOnlyList<MenuEntry> More => Shown is null ? [] :
    [
        MenuEntry.For(CopyPathAction),
        .. Draft is null || !_host.OffersElsewhere ? Array.Empty<MenuEntry>() : [MenuEntry.For(PutElsewhereAction)],
        .. Draft is null ? Array.Empty<MenuEntry>() : [MenuEntry.For(DiscardAction)],
        MenuEntry.For(RearrangeAction) with { StartsGroup = true },
        MenuEntry.For(OpenAction),
    ];

    // The text on this computer that was not saved, or null.
    private WikiDraft? Draft => Shown is { } shown ? _drafts.Find(WikiEditing.KeyOf(_host.Connection, shown.Place, shown.Page.Path)) : null;

    /// <summary>Whether the page was written here and never saved: there is none to read.</summary>
    private bool IsOnlyHere => Draft is { IsNew: true } && Shown is { } shown && _pages.HasPage(shown.Place, shown.Page.Path) != true;

    /// <summary>Said over the page while a text of it is not saved; null: none.</summary>
    public string? UnsavedTitle => Draft is null ? null
        : NotShown is { } why ? why.Title
        : IsOnlyHere ? "This page is not in the wiki yet"
        : IsGone ? "Your text is of a page that is no longer in the wiki"
        : "You have changes here that are not saved";

    public string? UnsavedDetail => Draft is null ? null
        : NotShown is not null || IsGone ? "It is kept on this computer only. Edit opens it."
        : "They are kept on this computer only. Edit goes on with them.";

    /// <summary>Whether there is a text here whose page is not in the wiki: it may go on another.</summary>
    public bool IsHomeless => Draft is not null && _host.OffersElsewhere && State switch
    {
        WikiPlaceState.Shown => IsOnlyHere || IsGone,
        WikiPlaceState.Gone => true,
        WikiPlaceState.Refused or WikiPlaceState.Unread => false, // no wiki is known that it could go to
    };

    private WikiPlaceState State => Shown is { } shown ? _host.StateOf(shown.Place) : WikiPlaceState.Shown;

    private WikiEditorNote? NotShown => State.Note();

    private bool IsGone => PageLoad.FailureKind == AdoErrorKind.NotFound;

    public IMarkdownMentions Mentions => _mentions;

    /// <summary>The page's own read.</summary>
    public SelectionLoad PageLoad { get; } = new();

    /// <summary>Who changed it last.</summary>
    public SelectionLoad ChangeLoad { get; } = new();

    /// <summary>The work items it names.</summary>
    public SelectionLoad WorkItemsLoad { get; } = new();

    /// <summary>The people it names.</summary>
    public SelectionLoad PeopleLoad { get; } = new();

    public BoundAction EditAction { get; }

    public BoundAction NewSubPageAction { get; }

    /// <summary>Deletes the text kept here.</summary>
    public BoundAction DiscardAction { get; }

    /// <summary>Puts the text kept here on another page.</summary>
    public BoundAction PutElsewhereAction { get; }

    /// <summary>The browser, for what the app does not do.</summary>
    public BoundAction RearrangeAction { get; }

    public BoundAction OpenAction { get; }

    public BoundAction CopyLinkAction { get; }

    /// <summary>The page on the web, for a diagram that is not drawn.</summary>
    public string? WebAddress => Shown?.WebAddress(_host.Connection).AbsoluteUri;

    public BoundAction CopyPathAction { get; }

    public IAsyncRelayCommand<Uri?> OpenLinkCommand { get; }

    public IAsyncRelayCommand<Uri?> OpenLinkInBrowserCommand { get; }

    public IAsyncRelayCommand<MarkdownMention?> OpenMentionCommand { get; }

    public IAsyncRelayCommand<MarkdownMention?> OpenMentionInBrowserCommand { get; }

    private SelectionLoad[] AllLoads => [PageLoad, ChangeLoad, WorkItemsLoad, PeopleLoad];

    /// <summary>Shows <paramref name="page"/>, at the heading <paramref name="anchor"/> names when given; null: nothing.</summary>
    public void Show(WikiPlace? place, WikiPageRef? page, string? anchor = null)
    {
        if (place is null || page is null)
        {
            Clear();
            Shown = null;
            _bound.Refresh();
            return;
        }

        if (Shown is { } shown && shown.Place == place && shown.Page.Path == page.Path)
        {
            // The same page: what its row knows of it may have changed; its text stays.
            Shown = shown with { Page = page };
            GoTo(anchor);
            return;
        }

        // A tab is asked for a heading before it knows its page.
        var asked = anchor ?? (Shown is null ? _anchor : null);
        Clear();
        _anchor = asked;
        Shown = new WikiShown(place, page);
        _bound.Refresh();
        Load(again: false);
    }

    /// <summary>Whether it can be written in may be another than before.</summary>
    internal void RefreshActions() => _bound.Refresh();

    private void OnDraftsChanged(object? sender, EventArgs e) => TellText();

    internal void TellText()
    {
        OnPropertyChanged(nameof(UnsavedTitle));
        OnPropertyChanged(nameof(UnsavedDetail));
        OnPropertyChanged(nameof(IsHomeless));
        OnPropertyChanged(nameof(More));
        _bound.Refresh();
    }

    private void OnPageChanged(object? sender, WikiPageChanged e)
    {
        if (Shown is { } shown && shown.Place.Id == e.Place.Id && shown.Page.Path == e.Path)
        {
            Load(again: false);
        }
    }

    /// <summary>Scrolls to the heading <paramref name="anchor"/> names, now or once the text is there.</summary>
    public void GoTo(string? anchor)
    {
        if (anchor is null)
        {
            return;
        }

        if (Markdown is null)
        {
            _anchor = anchor;
        }
        else if (WikiHeadings.IndexOf(_headings, anchor) is { } index)
        {
            Reach(index);
        }
    }

    /// <summary>The heading asked for before a view listened, once: a view asks when it starts to show the page.</summary>
    public int? TakeWaitingHeading()
    {
        var heading = _waiting;
        _waiting = null;
        return heading;
    }

    private void Reach(int heading)
    {
        if (GoToHeading is { } reach)
        {
            reach(this, heading);
        }
        else
        {
            _waiting = heading;
        }
    }

    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(WikiLink.GoToAction, StringComparison.Ordinal))
        {
            GoTo(name[WikiLink.GoToAction.Length..]);
            return true;
        }

        return name.Equals(WikiActions.WidthName, StringComparison.OrdinalIgnoreCase) ? ToggleWidth()
            : name.Equals(WikiActions.OutlineName, StringComparison.OrdinalIgnoreCase) ? ToggleOutline()
            : _bound.Start(name);
    }

    /// <summary>Shows the page again as <see cref="WikiPages"/> now has it, when its tab has read it.</summary>
    internal void Update()
    {
        if (Shown is not null)
        {
            Load(again: false);
        }
    }

    internal bool CanStart(string name) => _bound.CanRun(name);

    /// <summary>F5: the page, who changed it and what it names again; the text stays until the new one is there.</summary>
    public bool RefreshInPane(long since)
    {
        if (Shown is null || PageLoad.StartedSince(since))
        {
            return false;
        }

        Load(again: true);
        return true;
    }

    /// <summary>Completes once everything the page needs is read.</summary>
    public async Task WhenReadAsync()
    {
        await PageLoad.Loaded;
        await Task.Yield();
        await Task.WhenAll(ChangeLoad.Loaded, WorkItemsLoad.Loaded, PeopleLoad.Loaded);
    }

    public void Dispose()
    {
        _services.Settings.Changed -= OnSettingsChanged;
        _drafts.Changed -= OnDraftsChanged;
        _pages.PageChanged -= OnPageChanged;
        Watch(null);
        foreach (var load in AllLoads)
        {
            load.Dispose();
        }
    }

    private IReadOnlyList<WikiHeading> _headings = [];

    private void Clear()
    {
        foreach (var load in AllLoads)
        {
            load.Stop();
        }

        Watch(null);
        (_anchor, _waiting) = (null, null);
        _headings = [];
        (Read, Markdown, Headings, ChangedText, ChangedAt) = (null, null, [], null, null);
        _mentions.Show([], []);
    }

    private void Load(bool again)
    {
        if (IsOnlyHere || NotShown is not null)
        {
            return;
        }

        var (place, page) = Shown!;
        var old = Read is null ? _pages.Page(place, page.Path) : null;
        WikiDocument? oldText = null;
        PageLoad.Start(
            async ct =>
            {
                try
                {
                    var read = (again ? null : _pages.FreshPage(place, page.Path)) ?? await _pages.ReadPageAsync(place, page.Path, ct);
                    return (read, document: await ReadTextAsync(place, read, ct));
                }
                catch (AdoApiException ex) when (old is not null && ex.Kind is AdoErrorKind.Network or AdoErrorKind.Server or AdoErrorKind.RateLimited)
                {
                    oldText = await ReadTextAsync(place, old!, ct);
                    throw;
                }
            },
            result =>
            {
                ShowText(place, result.read, result.document);
                ReadChange(place, result.read.Page);
                ReadMentions(result.document.Markdown);
                _host.PageRead(place, result.read);
            },
            "Could not load the page",
            end =>
            {
                // Azure DevOps cannot be reached: the text read before, under the error and with the time it was read.
                if (end == SelectionLoadEnd.Failed && oldText is not null)
                {
                    ShowText(place, old!, oldText);
                }

                TellText();
            });
    }

    private Task<WikiDocument> ReadTextAsync(WikiPlace place, WikiPageRead read, CancellationToken cancellationToken)
    {
        var connection = _host.Connection;
        return Task.Run(() => WikiText.Of(connection, place, read), cancellationToken);
    }

    private void ShowText(WikiPlace place, WikiPageRead read, WikiDocument document)
    {
        var isFirst = Markdown is null;
        var before = (Markdown, Images);
        Shown = new WikiShown(place, read.Page);
        Read = read;
        _headings = document.Headings;
        var pictures = _pages.PicturesOf(place, read, _images);
        Watch(pictures);
        Addresses = new WikiLinks(_host.Connection, place, read.Page, path => _pages.HasPage(place, path));
        Images = pictures;
        Markdown = document.Markdown;
        Headings = [.. WikiHeadings.Outline(_headings).Select(h => new WikiHeadingLine(h.Text, h.Depth, new RelayCommand(() => Reach(h.Index))))];
        if (isFirst)
        {
            TextShown?.Invoke(this, EventArgs.Empty);
        }
        else if (before.Markdown == Markdown && !ReferenceEquals(before.Images, pictures) && document.Markdown.Contains("![", StringComparison.Ordinal))
        {
            PicturesAgain?.Invoke(this, EventArgs.Empty);
        }

        GoTo(_anchor);
        _anchor = null;
    }

    private void ReadChange(WikiPlace place, WikiPageRef page) => ChangeLoad.Start(
        ct => _pages.LastChangeAsync(place, page, ct),
        change =>
        {
            ChangedText = change is null ? null : $"{change.Author} changed it {TimeText.Ago(change.At, _services.Time.GetUtcNow())}";
            ChangedAt = change is null ? null : change.At.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        },
        "Could not read who changed the page");

    private void ReadMentions(string markdown)
    {
        if (!MarkdownMentions.MayHaveMentions(markdown))
        {
            return;
        }

        var connection = _host.Connection;
        IReadOnlyList<LinkedWorkItem> items = [];
        IReadOnlyList<MarkdownPerson> people = [];
        WorkItemsLoad.Start(
            async ct =>
            {
                var ids = (await Task.Run(() => WorkItemMentions.Ids([markdown]), ct)).WorkItems;
                return ids.Count == 0 ? [] : await new LinkedWorkItems(connection, _services.Sync.Store, _services.Time).LoadAsync([.. ids], ct);
            },
            read => _mentions.Show(items = read, people),
            "Could not load the mentioned work items");
        PeopleLoad.Start(
            async ct =>
            {
                var ids = (await Task.Run(() => WorkItemMentions.Ids([markdown]), ct)).People;
                await Shared.People.MentionedPeople.ReadAsync(connection, ids, [], _services.Actions.Log, ct);
                return new Shared.People.MentionedPeople().ToList(connection);
            },
            read => _mentions.Show(items, people = read),
            "Could not load the names of the mentioned people");
    }

    private void Watch(WikiPictures? pictures)
    {
        _pictures?.Refused -= OnPicturesRefused;
        _pictures = pictures;
        _pictures?.Refused += OnPicturesRefused;
        PicturesText = pictures?.IsRefused == true ? WikiPictures.RefusedText : null;
    }

    private void OnPicturesRefused(object? sender, EventArgs e) => PicturesText = WikiPictures.RefusedText;

    private Task OpenLinkAsync(Uri? uri)
    {
        var connection = _host.Connection;
        if (WikiAddress.Read(connection, uri) is { NamesPage: true } link)
        {
            // The page itself: one of its headings, or a box's "Open in browser".
            if (Shown is { } shown && link.IsPage(shown.Place, shown.Page.Path))
            {
                if (link.Anchor is null)
                {
                    return OpenLinkInBrowserAsync(uri);
                }

                GoTo(link.Anchor);
                return Task.CompletedTask;
            }

            if (_host.OpenPage(link))
            {
                return Task.CompletedTask;
            }
        }

        return WorkItemTextLinks.OpenAsync(connection, _host.Opener, uri, () => OpenLinkInBrowserAsync(uri));
    }

    private Task OpenLinkInBrowserAsync(Uri? uri) =>
        MarkdownLinks.IsWeb(uri) ? _services.Launcher.OpenAsync(uri!) : Task.CompletedTask;

    private Task OpenMentionAsync(MarkdownMention? mention) =>
        mention is { Kind: MentionKind.WorkItem } && _mentions.WorkItem(mention.Id) is { } item
            ? ItemLinks.OpenAsync(_host.Opener, item.RefIn(_host.Connection), () => OpenMentionInBrowserAsync(mention))
            : Task.CompletedTask;

    private Task OpenMentionInBrowserAsync(MarkdownMention? mention) =>
        mention is { Kind: MentionKind.WorkItem } && _mentions.WorkItem(mention.Id) is { } item
            ? _services.Actions.RunAsync(OpenWorkItemInBrowser.Create(_host.Connection, item.Snapshot, _services.Launcher))
            : Task.CompletedTask;
}
