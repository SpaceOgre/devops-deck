using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// The Wiki page's list: the wikis to choose from, the chosen one's tree of pages (a level is read when it is opened) and
/// the pages found by title. The page selected is read by <see cref="Detail"/>. No Avalonia types.
/// </summary>
public sealed partial class WikiBoard : ObservableObject, IWikiPageHost, IDisposable
{
    private readonly AppServices _services;
    private readonly PaneFocus _panes;
    private readonly WikiPages _pages;
    private readonly Dictionary<(string Place, string Path), WikiRowViewModel> _rows = [];
    private readonly Dictionary<string, HashSet<string>> _open = [];
    private ConnectionShared<WikiLists>.Lease? _lease;
    private WikiPlace? _place;
    private bool _isChoosing;
    private readonly WikiEditAccess _access;
    private Task _going = Task.CompletedTask;
    private readonly ConnectionWikiDrafts _drafts;

    public WikiBoard(ActiveConnection connection, AppServices services, PaneFocus panes)
    {
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _panes = panes ?? throw new ArgumentNullException(nameof(panes));
        _pages = WikiPages.For(connection, services.Sync.Time);
        Selection = new RowSelection<WikiRowViewModel>(() => [.. NotSaved, .. Rows], row => row.Ref);
        _access = new WikiEditAccess(connection, services, OnAccessChanged);
        _drafts = services.WikiDrafts.For(connection.CacheKey);
        Editing = new WikiEditing(connection, services, text => panes.Notice = text) { PlaceFor = place => IsListed(place) ? place : Place, StateOf = StateOf };
        Detail = new WikiPageViewModel(this, services);
        NewPageCommand = new AsyncRelayCommand(() => Place is { } place ? Editing.NewPageAsync(place, WikiClient.Root, Detail.Read) : Task.CompletedTask, () => Place is { } place && CanWrite(place).CanRun);
        Editing.Saved += OnSaved;
        Editing.Left += OnSaved;
        _drafts.Changed += OnDraftsChanged;
        Selection.SelectionChanged += (_, _) => ShowSelected();
        TreeLoad.PropertyChanged += OnLoadChanged;
        FindLoad.PropertyChanged += OnLoadChanged;
    }

    public ActiveConnection Connection { get; }

    public IItemOpener? Opener => _panes.Opener;

    /// <summary>The page being read.</summary>
    public WikiPageViewModel Detail { get; }

    /// <summary>The page being written, and what leads there.</summary>
    public WikiEditing Editing { get; }

    /// <summary>A new page, of the first level unless another place is chosen.</summary>
    public IAsyncRelayCommand NewPageCommand { get; }

    public RowSelection<WikiRowViewModel> Selection { get; }

    /// <summary>The tree's rows, or the pages found while <see cref="FindText"/> has text.</summary>
    public ObservableCollection<WikiRowViewModel> Rows { get; } = [];

    /// <summary>The texts written and not saved that have no row among <see cref="Rows"/> now: none is ever out of sight in the tree.</summary>
    public ObservableCollection<WikiRowViewModel> NotSaved { get; } = [];

    public bool HasNotSaved => NotSaved.Count > 0;

    /// <summary>What is wrong with the file of a text, and where it is; null when nothing is.</summary>
    public string? TextsProblem => _drafts.Problem;

    /// <summary>The wikis, one for each branch they show.</summary>
    public ObservableCollection<WikiPlace> Places { get; } = [];

    /// <summary>The wiki shown; remembered for the project.</summary>
    public WikiPlace? Place
    {
        get => _place;
        set
        {
            // The box says null while its items change.
            if (value is null || value == _place)
            {
                return;
            }

            _place = value;
            OnPropertyChanged();
            NewPageCommand.NotifyCanExecuteChanged();
            if (!_isChoosing)
            {
                _services.Settings.Update(s => s with { Wiki = s.WikiOptions.WithChosen(Connection.Key.ToString(), value.Id) });
            }

            ShowPlace();
        }
    }

    /// <summary>What to find in the titles; empty: the tree.</summary>
    public string FindText
    {
        get;
        set
        {
            var text = value ?? string.Empty;
            if (field == text)
            {
                return;
            }

            field = text;
            OnPropertyChanged();
            Find();
        }
    } = string.Empty;

    public bool IsFinding => FindText.Trim().Length > 0;

    /// <summary>The first level, or the levels down to a page that a link names.</summary>
    public SelectionLoad TreeLoad { get; } = new();

    /// <summary>Every page's title, the first time one is looked for.</summary>
    public SelectionLoad FindLoad { get; } = new();

    public WikiLists? Lists => _lease?.Value;

    public string Status => Lists?.Status ?? string.Empty;

    /// <summary>Whether there is more than one wiki to choose from.</summary>
    public bool HasChoice => Places.Count > 1;

    /// <summary>The one wiki's name, where there is nothing to choose.</summary>
    public string? OnlyName => Places is [var only] ? only.Name : null;

    public string Heading => IsFinding ? "Pages found" : "Pages";

    public string? Error => Lists?.Error is { } error
        ? Lists.IsRefused && Connection.Http.SignIn.HasScopes ? $"{error} The Wiki page needs the token's scope {TokenScopes.Wiki.Label}." : error
        : TreeLoad.Error ?? FindLoad.Error ?? Rows.Select(r => r.Below.Error).FirstOrDefault(e => e is not null);

    /// <summary>What stands in place of the rows: nothing read yet, no wiki, no page, none found; else null.</summary>
    public string? EmptyText =>
        Rows.Count > 0 || Error is not null ? null
        : Lists is not { Value: { } value } ? "Reading the wikis…"
        : value.Wikis.Count == 0 ? "This project has no wiki. One is made on the project's Wiki page in Azure DevOps."
        : TreeLoad.IsLoading || FindLoad.IsLoading ? "Reading the pages…"
        : IsFinding ? $"No page has \"{FindText.Trim()}\" in its title or in one above it."
        : "This wiki has no pages.";

    /// <summary>Shown when more pages were found than are listed.</summary>
    [ObservableProperty]
    public partial string? CutText { get; private set; }

    /// <summary>Whether the page is shown: only then are the wikis read.</summary>
    public bool IsPageVisible
    {
        get => _lease is not null;
        set
        {
            if (value && _lease is null)
            {
                _lease = WikiLists.Acquire(Connection, _services.Sync);
                _lease.IsPageVisible = true;
                _lease.Value.Changed += OnWikisChanged;
                _lease.Value.PropertyChanged += OnListChanged;
                ShowWikis();
            }
            else if (!value && _lease is { } lease)
            {
                lease.Value.Changed -= OnWikisChanged;
                lease.Value.PropertyChanged -= OnListChanged;
                _lease = null;
                lease.Dispose();
            }

            Told();
        }
    }

    /// <summary>
    /// The Refresh button, F5 and the palette: the wikis, every level that is open, and the page being read. F5 asks the pane
    /// too, which knows then that it was read already.
    /// </summary>
    [RelayCommand]
    public void Refresh()
    {
        Lists?.RefreshAll();
        _access.TryAgain();
        if (Place is not { } place)
        {
            return;
        }

        _pages.Outdate(place);
        Detail.RefreshInPane(SelectionLoad.Mark());
        if (IsFinding)
        {
            // The tree is read when it shows again.
            Find();
            return;
        }

        ReadTree(place);
    }

    // Reads what the tree shows and is old.
    private void ReadTree(WikiPlace place)
    {
        if (NextOld(place, []) is not null)
        {
            TreeLoad.Start(ct => ReadOldAsync(place, ct), _ => ShowRows(), "Could not load the pages", OnTreeRead);
        }
    }

    // Without an answer the texts kept here still show.
    private void OnTreeRead(SelectionLoadEnd end)
    {
        if (end == SelectionLoadEnd.Failed)
        {
            ShowRows();
        }
    }

    // The levels above come first, as they say which of those below are still there. A page that is gone meanwhile takes only
    // its own level away.
    private async Task<WikiPlace> ReadOldAsync(WikiPlace place, CancellationToken cancellationToken)
    {
        var read = new HashSet<string>(StringComparer.Ordinal);
        while (NextOld(place, read) is { } level)
        {
            read.Add(level);
            try
            {
                await _pages.ReadLevelAsync(place, level, cancellationToken);
            }
            catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.NotFound && level != WikiClient.Root)
            {
                _pages.DropLevel(place, level);
                OpenIn(place).Remove(level);
            }
        }

        return place;
    }

    // The first level or an open one that is to be read again, or null. The selected page's own comes with the page.
    private string? NextOld(WikiPlace place, HashSet<string> read) =>
        WikiTree.Rows(path => LevelOf(place, path), OpenIn(place)).Where(r => r.IsOpen).Select(r => r.Page.Path).Prepend(WikiClient.Root)
            .FirstOrDefault(path => !read.Contains(path) && _pages.FreshLevel(place, path) is null && !IsReadWithPage(place, path) && !IsOnlyHere(place, path));

    // Written here and never saved: there is no level below it to read.
    private bool IsOnlyHere(WikiPlace place, string path) =>
        _drafts.Find(WikiEditing.KeyOf(Connection, place, path)) is { IsNew: true } && _pages.HasPage(place, path) != true;

    private bool IsReadWithPage(WikiPlace place, string path) =>
        Detail.PageLoad.IsLoading && Detail.Shown is { } shown && shown.Place == place && shown.Page.Path == path;

    /// <summary>Opens the row, or closes it: the chevron, Left and Right.</summary>
    public void Toggle(WikiRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.CanToggle)
        {
            return;
        }

        var open = OpenIn(row.Place);
        if (row.IsOpen)
        {
            open.Remove(row.Page.Path);
            if (Selection.Selected is { } selected && selected.Page.Path.StartsWith(row.Page.Path + "/", StringComparison.Ordinal))
            {
                // What was read is under it: the selection goes to the row that now stands for it.
                Selection.SelectRow(row);
            }

            ShowRows();
            return;
        }

        open.Add(row.Page.Path);
        ShowRows();
        if (_pages.FreshLevel(row.Place, row.Page.Path) is null && !IsReadWithPage(row.Place, row.Page.Path) && !IsOnlyHere(row.Place, row.Page.Path))
        {
            row.Below.PropertyChanged -= OnLoadChanged;
            row.Below.PropertyChanged += OnLoadChanged;
            row.Below.Start(ct => _pages.ReadLevelAsync(row.Place, row.Page.Path, ct), _ => ShowRows(), $"Could not load the pages below {row.Page.Title}");
        }
    }

    /// <summary>Left (-1) and Right (1) on the selected row, as in any tree.</summary>
    public bool Fold(int direction)
    {
        if (Selection.Selected is not { } row || IsFinding || Rows.IndexOf(row) is not (>= 0 and var at))
        {
            return false;
        }

        if (direction > 0)
        {
            if (row is { CanToggle: true, IsOpen: false })
            {
                Toggle(row);
                return true;
            }

            if (row.IsOpen && at + 1 < Rows.Count && Rows[at + 1].Depth > row.Depth)
            {
                Selection.SelectRow(Rows[at + 1]);
                return true;
            }

            return false;
        }

        if (row.IsOpen)
        {
            Toggle(row);
            return true;
        }

        if (Rows.Take(at).LastOrDefault(r => r.Depth < row.Depth) is { } parent)
        {
            Selection.SelectRow(parent);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Shows the page <paramref name="link"/> names, with the tree open down to it. False when it names a wiki this page
    /// does not show; a page that is not there is said in the footer.
    /// </summary>
    public bool OpenPage(WikiLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (Lists?.Value is not { } wikis || link.PlaceIn(wikis, Place) is not { } place)
        {
            return false;
        }

        FindText = string.Empty;
        if (link is { Path: null, PageId: null })
        {
            Place = place;
            return true;
        }

        TreeLoad.Start(
            async ct =>
            {
                var path = link.Path ?? await _pages.ReadPathAsync(place.Wiki, link.PageId!.Value, ct);
                return path is null ? null : await FindRowAsync(place, path, ct);
            },
            page => Reveal(place, page, link),
            "Could not open the page");
        return true;
    }

    /// <summary>Whether the rows shown hold <paramref name="item"/>.</summary>
    public WikiRowViewModel? RowOf(ItemRef item) => Rows.Concat(NotSaved).FirstOrDefault(r => r.Ref == item);

    private bool IsListed(WikiPlace place) => Places.Contains(place);

    public WikiPlaceState StateOf(WikiPlace place) => WikiPlaceStates.Of(place, Places, Lists);

    public bool OffersElsewhere => true;

    public Task PutElsewhereAsync(WikiShown page) => Editing.PutElsewhereAsync(page);

    public ActionAvailability CanEdit(WikiShown page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return IsUnsaved(page.Place, page.Page.Path) ? ActionAvailability.Available : CanWrite(page.Place);
    }

    public ActionAvailability CanWrite(WikiPlace place) => StateOf(place).Note() is { } why ? ActionAvailability.Unavailable(why.Title + ".") : _access.Problem(place) is { } problem ? ActionAvailability.Unavailable(problem) : ActionAvailability.Available;

    public Task EditAsync(WikiShown page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return Editing.EditAsync(page.Place, page.Page, Detail.Mentions);
    }

    /// <summary>Shows the page <paramref name="link"/> names and opens it to be written in: from a tab beside, on any page.</summary>
    /// <param name="link">The page, by its path.</param>
    /// <param name="newBelow">Asks for a new page below it instead.</param>
    public Task EditAsync(WikiLink link, bool newBelow = false) => _going = GoAndEditAsync(link, newBelow);

    private async Task GoAndEditAsync(WikiLink link, bool newBelow)
    {
        ArgumentNullException.ThrowIfNull(link);
        await (Lists?.WhenLoadedAsync() ?? Task.CompletedTask);
        if (link.Path is not { } path || Lists?.Value is not { } wikis || link.PlaceIn(wikis, Place) is not { } place
            || !(newBelow ? CanWrite(place) : CanEdit(new WikiShown(place, new WikiPageRef(path, null, false)))).CanRun || !OpenPage(link))
        {
            return;
        }

        await (newBelow ? Editing.NewPageAsync(place, path, _pages.Page(place, path)) : Editing.EditAsync(place, new WikiPageRef(path, null, false)));
    }

    public Task NewSubPageAsync(WikiShown page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return Editing.NewPageAsync(page.Place, page.Page.Path, Detail.Read);
    }

    private void OnSaved(object? sender, WikiShown page) =>
        OpenPage(new WikiLink(page.Place.Wiki.Id.ToString("D"), page.Page.Path, null, page.Place.Branch, null));

    // A text was kept for the first time, or is gone.
    private void OnDraftsChanged(object? sender, EventArgs e)
    {
        if (!IsFinding)
        {
            // A new page that was discarded is nowhere any more.
            var isGone = !Editing.IsOpen && Selection.Selected is { IsUnsaved: true } row && !IsUnsaved(row.Place, row.Page.Path) && _pages.HasPage(row.Place, row.Page.Path) != true;
            ShowRows();
            if (isGone)
            {
                Selection.Keep();
            }

            return;
        }

        foreach (var row in Rows)
        {
            row.IsUnsaved = IsUnsaved(row.Place, row.Page.Path);
        }
    }

    private bool IsUnsaved(WikiPlace place, string path) => _drafts.Find(WikiEditing.KeyOf(Connection, place, path)) is not null;

    // The level as read, with the pages written here and never saved.
    private IReadOnlyList<WikiPageRef>? LevelOf(WikiPlace place, string path) => WikiTree.WithUnsaved(
        path,
        _pages.Level(place, path),
        [.. _drafts.All.Where(d => d.IsNew && d.Page == WikiEditing.KeyOf(Connection, place, d.Page.Path)).Select(d => d.Page.Path)]);

    public void PageRead(WikiPlace place, WikiPageRead page)
    {
        if (Selection.Selected is { } row && row.Place == place)
        {
            row.RecordFetch(page.ReadAt);
        }

        if (!IsFinding)
        {
            ShowRows();
        }
    }

    /// <summary>Completes once the wikis, the tree and the selected page are read.</summary>
    public async Task WhenLoadedAsync()
    {
        await (Lists?.WhenLoadedAsync() ?? Task.CompletedTask);
        await Task.Yield();
        await FindLoad.Loaded;

        // Showing another wiki's page starts a read of what is open there.
        while (!TreeLoad.Loaded.IsCompleted)
        {
            await TreeLoad.Loaded;
        }

        foreach (var row in Rows.ToList())
        {
            await row.Below.Loaded;
        }

        await Task.Yield();
        await Detail.WhenReadAsync();
        await _access.Read;
        await Task.WhenAny(_going, _services.Actions.WhenConfirmingAsync());
        await Editing.WhenIdleAsync();
    }

    public void Dispose()
    {
        IsPageVisible = false;
        Editing.Saved -= OnSaved;
        Editing.Left -= OnSaved;
        _drafts.Changed -= OnDraftsChanged;
        Editing.Dispose();
        _access.Dispose();
        TreeLoad.Dispose();
        FindLoad.Dispose();
        foreach (var row in _rows.Values)
        {
            row.Below.Dispose();
        }

        Selection.Dispose();
        Detail.Dispose();
    }

    private HashSet<string> OpenIn(WikiPlace place)
    {
        if (!_open.TryGetValue(place.Id, out var open))
        {
            _open[place.Id] = open = [];
        }

        return open;
    }

    private void OnWikisChanged(object? sender, EventArgs e) => ShowWikis();

    private void OnAccessChanged()
    {
        // The first read may end before the pane is made.
        Detail?.RefreshActions();
        NewPageCommand?.NotifyCanExecuteChanged();
    }

    private void OnListChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Lists?.Value is null)
        {
            ShowRows(); // refused, or no answer: the texts kept here
            Detail.TellText();
        }

        Told();
    }

    private void OnLoadChanged(object? sender, PropertyChangedEventArgs e) => Told();

    private void Told()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(HasNotSaved));
        OnPropertyChanged(nameof(TextsProblem));
    }

    // The wikis read: the box's choices, and the wiki shown when it is another than before.
    private void ShowWikis()
    {
        if (Lists?.Value is not { } wikis)
        {
            return;
        }

        var places = WikiPlace.All(wikis);
        _isChoosing = true;
        if (!places.SequenceEqual(Places) || !places.Select(p => p.Name).SequenceEqual(Places.Select(p => p.Name)))
        {
            Places.Clear();
            foreach (var place in places)
            {
                Places.Add(place);
            }

            OnPropertyChanged(nameof(HasChoice));
            OnPropertyChanged(nameof(OnlyName));
        }

        var chosen = Place?.Id ?? _services.Settings.Current.WikiOptions.ChosenIn(Connection.Key.ToString());
        var next = places.FirstOrDefault(p => p.Id == chosen) ?? (places.Count > 0 ? places[0] : null);
        if (next is null)
        {
            ShowNoPlace();
        }

        Place = next;

        // The box forgot its choice while its items changed.
        OnPropertyChanged(nameof(Place));
        _isChoosing = false;
        Detail.TellText();
        Told();
    }

    // Another wiki: what it shows, read unless it was a moment ago. What was asked for in the one before is not waited for.
    private void ShowPlace()
    {
        LeavePlace();
        ShowRows();
        if (Place is { } place)
        {
            ReadTree(place);
        }
    }

    // The project has no wiki any more.
    private void ShowNoPlace()
    {
        _place = null;
        LeavePlace();
        Rows.Clear();
        ShowRows();
    }

    private void LeavePlace()
    {
        TreeLoad.Stop();
        FindLoad.Stop();
        Selection.Clear();
        FindText = string.Empty;
    }

    private void ShowRows()
    {
        if (Place is not { } place || IsFinding)
        {
            if (!IsFinding)
            {
                ShowNotSaved();
                Selection.Keep();
                Told();
            }

            return;
        }

        CutText = null;
        Set([.. WikiTree.Rows(path => LevelOf(place, path), OpenIn(place)).Select(r =>
        {
            var row = RowOf(place, r.Page);
            row.Show(r);
            return row;
        })]);

        ShowNotSaved();

        // A page that is being read stays, also when its wiki no longer has it: its pane then says so.
        if (Selection.Selected is not { } selected || Rows.Contains(selected) || NotSaved.Contains(selected))
        {
            Selection.Keep();
        }

        // A level that could not be read when it was opened may have come since, with its page or F5.
        foreach (var row in Rows.Where(r => r.Below.Failed && _pages.FreshLevel(place, r.Page.Path) is not null))
        {
            row.Below.Stop();
        }

        Told();
    }

    // Once the tree is there, or cannot be: before that every text would be without a row.
    private void ShowNotSaved()
    {
        var isKnown = Lists switch
        {
            { Value: null } lists => lists.Error is not null,
            _ => Place is not { } place || _pages.Level(place, WikiClient.Root) is not null || TreeLoad.Failed,
        };
        KeyedListDiffer.Apply(
            NotSaved,
            !isKnown || IsFinding ? [] : [.. WikiKeptText.Without(Rows.Select(r => r.Page.Path).ToHashSet(StringComparer.Ordinal), Place, Places, _drafts.All.Where(d => d.Page.ProjectId == Connection.ProjectId)).Select(text =>
            {
                var row = RowOf(text.Place, text.Page);
                row.ShowFound(text.Page, text.Where);
                return row;
            })],
            row => row.Ref);
    }

    private void Find()
    {
        OnPropertyChanged(nameof(IsFinding));
        if (Place is not { } place)
        {
            return;
        }

        if (!IsFinding)
        {
            FindLoad.Stop();
            ShowTreeAgain(place);
            return;
        }

        FindLoad.Start(ct => _pages.AllAsync(place, ct), all => ShowFound(place, all), "Could not read the pages' titles");
        Told();
    }

    private void ShowFound(WikiPlace place, IReadOnlyList<WikiPageRef> all)
    {
        var found = WikiTree.Find(all, FindText);
        CutText = found.Count == WikiTree.MaxFound ? $"The first {WikiTree.MaxFound} are shown. Type more to find the others." : null;
        Set([.. found.Select(p =>
        {
            var row = RowOf(place, p);
            row.ShowFound(p);
            return row;
        })]);

        ShowNotSaved();

        // Nothing is chosen by finding: the page being read stays until one is picked.
        Told();
    }

    // Back from finding: the tree, open down to the page being read.
    private void ShowTreeAgain(WikiPlace place)
    {
        if (Selection.Selected is not { } row)
        {
            ShowRows();
            ReadTree(place);
            return;
        }

        TreeLoad.Start(
            async ct =>
            {
                await FindRowAsync(place, row.Page.Path, ct);
                return await ReadOldAsync(place, ct);
            },
            _ => ShowRows(),
            "Could not load the pages",
            OnTreeRead);
    }

    // The page at a path, whatever case it is written in, once every level down to it is read; null when there is none. A
    // level read some minutes ago may lack a page made since, so it never says alone that there is none.
    private async Task<WikiPageRef?> FindRowAsync(WikiPlace place, string path, CancellationToken cancellationToken)
    {
        var (found, usedKept) = await _pages.WalkAsync(place, path, again: false, cancellationToken);
        if (found is null && usedKept)
        {
            (found, _) = await _pages.WalkAsync(place, path, again: true, cancellationToken);
        }

        // One that is only written here has its row too.
        found ??= IsUnsaved(place, path) ? new WikiPageRef(path, null, false) : null;
        if (found is not null)
        {
            // Its own row shows, so what is above it is open.
            OpenIn(place).UnionWith(WikiTree.Above(found.Path));
        }

        return found;
    }

    private void Reveal(WikiPlace place, WikiPageRef? page, WikiLink link)
    {
        if (page is null)
        {
            _panes.Notice = link.Path is { } path ? $"There is no page {path} in {place.Name}." : $"The page the link names is not in {place.Name}.";
            ShowRows();
            return;
        }

        var row = RowOf(place, page);
        Place = place;
        ShowRows();
        Selection.SelectRow(row);
        Detail.GoTo(link.Anchor);
    }

    private WikiRowViewModel RowOf(WikiPlace place, WikiPageRef page)
    {
        if (!_rows.TryGetValue((place.Id, page.Path), out var row) || row.Place.Name != place.Name)
        {
            _rows[(place.Id, page.Path)] = row = new WikiRowViewModel(Connection, place, page, Toggle);
        }

        row.IsUnsaved = IsUnsaved(place, page.Path);
        return row;
    }

    private void Set(IReadOnlyList<WikiRowViewModel> rows) => KeyedListDiffer.Apply(Rows, rows, row => row.Ref);

    private void ShowSelected()
    {
        // None is selected for a moment while a list is filled again; the page being read stays until another is picked.
        Detail.Show(Selection.Selected?.Place, Selection.Selected?.Page);
    }
}
