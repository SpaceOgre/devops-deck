using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>
/// The window's side pane: the items opened beside the selection, one tab each, in the order they were opened, one
/// of them shown (<see cref="Active"/>). One per window, kept when another page is shown and closed on a connection change
/// (the shell calls <see cref="CloseAll"/>). Holds no Avalonia types.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>One item, one tab: opening an item that is open (same kind and id) shows its tab and disposes the new one.</item>
/// <item>At most <see cref="MaxTabs"/>: a ninth closes the tab shown least recently (never the one shown) and says so in the
/// footer's notice.</item>
/// <item>A tab is read when shown (<see cref="IItemTab.OnShown"/>: the first time, and once its answer is a minute old);
/// nothing polls.</item>
/// <item>Opening moves the focus to the side pane (<see cref="PaneFocus.Focus"/>); Esc there goes back to where it came
/// from. Closing the last tab gives the focus back the same way.</item>
/// <item>A closed tab is disposed (its read stopped, its content disposed).</item>
/// </list>
/// It is the side pane's subject for the key router: as an <see cref="IPanePage"/> its subject is the active tab's item,
/// and as an <see cref="ISidePane"/> the router moves between and closes its tabs.
/// <para>
/// In a narrow window (<see cref="IsStage"/>, set by the window from <see cref="PaneLayout"/>) the side pane takes the
/// detail pane's place, the stage, and its strip starts with the list's selection (<see cref="Selection"/>): a tab that
/// is not closable and not counted in <see cref="MaxTabs"/>. Which tab the stage shows follows the focus and nothing
/// else (<see cref="ShowsSelection"/>): the list and the detail pane show the selection's tab, the side pane its active
/// item tab. So the keys always act on the tab shown, and crossing the threshold changes no tab and no focus.
/// </para>
/// <para>
/// A tab can be moved to the main area (<see cref="Main"/>): its item takes the page's place and leaves <see cref="Tabs"/>,
/// and the page's selection is a tab here, after the items that had the main area before and before the others. It is shown
/// like an item tab then (<see cref="IsSelectionShown"/>), whatever has the focus.
/// </para>
/// </remarks>
public sealed partial class SidePaneViewModel : ObservableObject, ISidePane, IPanePage, IDisposable
{
    /// <summary>The most tabs open at once.</summary>
    public const int MaxTabs = 8;

    private readonly Func<IPanePage?> _page;
    private readonly IReadOnlyList<KeyKind> _kinds;
    private long _clock;

    // While an item has the main area: the tab shown is the page's selection, not an item's.
    private bool _showsPage;

    /// <param name="panes">The window's pane focus; the side pane registers itself as its <see cref="PaneFocus.Side"/>.</param>
    /// <param name="page">The page shown, when it has a list and a detail pane (where Esc and closing the last tab go back to).</param>
    /// <param name="kinds">Every registered kind's keys, so a key of another kind is refused with a notice.</param>
    public SidePaneViewModel(PaneFocus panes, Func<IPanePage?> page, IReadOnlyList<KeyKind> kinds)
    {
        Panes = panes ?? throw new ArgumentNullException(nameof(panes));
        _page = page ?? throw new ArgumentNullException(nameof(page));
        _kinds = kinds ?? throw new ArgumentNullException(nameof(kinds));
        Panes.Side = this;
        Panes.PropertyChanged += OnPanesChanged;
        Selection = new SelectionTab(this);
        Main = new MainItemViewModel(this, page);
        Tabs.CollectionChanged += (_, _) =>
        {
            if (!IsArranging)
            {
                RaiseTabs();
            }
        };
        PageShown();
    }

    public PaneFocus Panes { get; }

    /// <summary>The main area while a tab's item has it.</summary>
    public MainItemViewModel Main { get; }

    IPanePage? ISidePane.Main => Main.IsShown ? Main : null;

    /// <summary>A tab was closed, its item not disposed yet (a tab moved to the main area is not).</summary>
    public event EventHandler<IItemTab>? TabClosed;

    /// <summary>A tab went to the main area or came back: the window places the views once, after everything else changed.</summary>
    public event EventHandler? Arranged;

    /// <summary>While the tabs and the main area are being changed together: nothing should be laid out from what is half done.</summary>
    public bool IsArranging { get; private set; }

    /// <summary>The open tabs, in the order they were opened (a tab opened from the side pane goes right after the one shown).</summary>
    public ObservableCollection<SidePaneTab> Tabs { get; } = [];

    /// <summary>
    /// What the strip shows, in order: the open tabs, after the list's selection (<see cref="Selection"/>) in a narrow
    /// window while there is an item tab.
    /// </summary>
    public ObservableCollection<StripTab> StripTabs { get; } = [];

    /// <summary>The list's selection as the stage's first tab in a narrow window (not closable, not counted in the cap).</summary>
    public SelectionTab Selection { get; }

    /// <summary>
    /// Whether the window is too narrow for three columns (<see cref="PaneMode.Narrow"/>, set by the window): the side
    /// pane then takes the detail pane's place, with the selection as its first tab.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSelection), nameof(ShowsItem), nameof(ShowsLoading), nameof(ShowsContent), nameof(ShownErrorText), nameof(ShownRefusal))]
    public partial bool IsStage { get; set; }

    /// <summary>
    /// While an item has the main area: the page's selection is the tab chosen beside it, not an item's (<see cref="Active"/>
    /// is null then). Never in the normal layout, nor while nothing is selected.
    /// </summary>
    public bool IsSelectionShown => _showsPage && HasSelectionBeside;

    // The page's selection is a tab beside the item in the main area.
    internal bool HasSelectionBeside => Main.IsShown && Selection.Subject is not null;

    // Whether the side pane's place shows the side pane's tab: always in a wide window; in a narrow one, where the item in
    // the main area shares it, while the side pane has the focus.
    private bool HasPlace => !IsStage || Panes.IsSideFocused;

    /// <summary>
    /// The page's own detail pane is seen under the strip. In the normal layout: a narrow window with an item tab open, and
    /// the list or the detail pane focused (the side pane focused shows its active item tab). While an item has the main
    /// area: the selection is the tab shown.
    /// </summary>
    public bool ShowsSelection => Main.IsShown ? IsSelectionShown && HasPlace : IsStage && HasTabs && !Panes.IsSideFocused;

    /// <summary>The pane shows its active item tab (always in a wide window; in a narrow one while the side pane has the focus).</summary>
    public bool ShowsItem => Main.IsShown ? Active is not null && HasPlace : HasTabs && !ShowsSelection;

    /// <summary>The tab shown, or null without tabs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveTab), nameof(SubjectName), nameof(Content), nameof(ShowsLoading), nameof(LoadingText), nameof(ShowsContent), nameof(ShownErrorText), nameof(ShownRefusal))]
    public partial SidePaneTab? Active { get; private set; }

    /// <summary>The item shown.</summary>
    public IItemTab? ActiveTab => Active?.Tab;

    /// <summary>The shown item's content (the slice's detail view model), which the shell's view map draws.</summary>
    public object? Content => Active?.Tab.Content;

    /// <summary>Whether there is anything to show beside: an item's tab, or the page's selection beside the item in the main area.</summary>
    public bool HasTabs => Tabs.Count > 0 || HasSelectionBeside;

    /// <summary>The shown item is being read for the first time (its content has nothing to show yet).</summary>
    public bool ShowsLoading => ShowsItem && Active?.Tab is { IsLoading: true, LoadedAt: null };

    /// <summary>The line while it is: <c>Loading Task 4150…</c>.</summary>
    public string? LoadingText => Active is { } active ? $"Loading {active.Tab.Name}…" : null;

    /// <summary>The shown item has been read: its content (the slice's detail pane) shows it.</summary>
    public bool ShowsContent => ShowsItem && Active?.Tab.LoadedAt is not null;

    /// <summary>The shown item's error line; none while the stage shows the selection's tab.</summary>
    public string? ShownErrorText => ShowsItem && ShownRefusal is null ? Active?.Tab.ErrorText : null;

    /// <summary>What is shown in place of the shown item when this person may not see it, else null.</summary>
    public ItemRefusal? ShownRefusal => ShowsItem ? Active?.Refusal : null;

    /// <summary>
    /// Has <paramref name="explain"/> say when <paramref name="tab"/>'s item may not be seen; <paramref name="inBrowser"/>
    /// is the link it was opened by, which an open tab keeps when it is opened again without one.
    /// </summary>
    public void Explain(IItemTab tab, Func<IItemTab, Func<Task>?, ItemRefusal?> explain, Func<Task>? inBrowser)
    {
        Tabs.Append(Main.Active).FirstOrDefault(t => ReferenceEquals(t?.Tab, tab))?.Explain(explain, inBrowser);
        Main.RaiseItem();
        OnPropertyChanged(nameof(ShownRefusal));
        OnPropertyChanged(nameof(ShownErrorText));
    }

    public int Count => Tabs.Count;

    /// <summary>Whether the pane draws the focus: not while it shows the page's selection, whose own frame does.</summary>
    public bool IsFocused => Panes.IsSideFocused && !IsSelectionShown;

    /// <summary>The shown item as the footer and the notices name it (<c>Task 4150</c>).</summary>
    public string? SubjectName => IsSelectionShown ? _page()?.SubjectName : Active?.Tab.Name;

    public IPaneLinks? Links => IsSelectionShown ? _page()?.Links : Active?.Tab.Links;

    public SideKeyMap? Keys => IsSelectionShown ? SelectionKeys() : Active is { } active ? new SideKeyMap(active.Tab.Name, active.Keys, _kinds, Panes.SideReturn) { Stage = IsStage } : null;

    // The page's selection beside the item in the main area: the page's own keys on it.
    private SideKeyMap SelectionKeys()
    {
        var keys = Panes.PageKeys?.Invoke();
        return new SideKeyMap(SubjectName ?? Selection.Label, keys?.Kind, keys?.Kinds ?? [])
        {
            Stage = IsStage,
            IsSelection = true,
            KeepsKeys = _page() is { HasList: false },
        };
    }

    /// <summary>
    /// The router's map while the side pane has the focus: the page's selection or the main area's item, and the side pane's keys.
    /// </summary>
    public PaneKeyMap KeyMap() => Main.Active is { } main
        ? new(main.Tab.Name, main.Keys, _kinds) { Side = Keys, SideHidden = Panes.IsSideHidden, BackTo = Main.BackText, ProjectChoices = ProjectChoices, IsExpanded = Panes.IsExpanded }
        : new(_page()?.SubjectName, null, [])
        {
            Side = Keys,
            ListHidden = Panes.IsListHidden,
            SideHidden = Panes.IsSideHidden,
            IsExpanded = Panes.IsExpanded,
            NoList = _page() is { HasList: false },
            ViewCount = _page()?.Views?.Tabs.Count ?? 0,
            ProjectChoices = ProjectChoices,
        };

    /// <summary>The shown page's views: Ctrl+1 to Ctrl+3 choose them from the side pane too.</summary>
    public PageViews? Views => _page()?.Views;

    /// <summary>The shown page's choices of projects: Alt+1 and up make them from the side pane too.</summary>
    public int ProjectChoices => _page()?.ProjectChoices ?? 0;

    /// <inheritdoc />
    public bool ChooseProject(int number) => _page()?.ChooseProject(number) == true;

    /// <summary>
    /// Shows <paramref name="tab"/> in a tab of its own, or the tab already open for the same item (then
    /// <paramref name="tab"/> is disposed). Moves the focus to the side pane when <paramref name="focus"/>. Returns the
    /// item tab shown.
    /// </summary>
    /// <param name="tab">The item, built by its kind and not read yet.</param>
    /// <param name="keys">The kind's keys.</param>
    /// <param name="focus">Whether the side pane takes the focus (it does whenever a page with a side pane is shown).</param>
    /// <remarks>A hidden side pane (Ctrl+Alt+B) shows again: the user asked to see an item beside.</remarks>
    public IItemTab Open(IItemTab tab, KeyKind? keys, bool focus = true)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (Main.Tab is { } main && main.Ref == tab.Ref)
        {
            // It has the main area.
            if (!ReferenceEquals(main, tab))
            {
                tab.Dispose();
            }

            main.OnShown();
            if (focus)
            {
                Panes.Focus(Pane.Detail);
            }

            return main;
        }

        Panes.SetSideHidden(false, Panes.Focused);
        string? closed = null;
        if (Tabs.FirstOrDefault(t => t.Tab.Ref == tab.Ref) is not { } entry)
        {
            if (Tabs.Count + (Main.IsShown ? 1 : 0) >= MaxTabs && Tabs.Where(t => t != Active).MinBy(t => t.LastShown) is { } oldest)
            {
                closed = oldest.Tab.Name;
                Remove(oldest);
            }

            entry = new SidePaneTab(tab, keys, this);
            var at = Panes.IsSideFocused && Active is { } active ? Tabs.IndexOf(active) + 1 : Tabs.Count;
            Tabs.Insert(at, entry);
        }
        else if (!ReferenceEquals(entry.Tab, tab))
        {
            tab.Dispose();
        }

        Activate(entry);
        if (focus)
        {
            Panes.Focus(Pane.Side);
        }

        if (closed is not null)
        {
            Panes.Notice = $"Closed {closed}: at most {MaxTabs} tabs stay open beside, so the one shown least recently went.";
        }

        return entry.Tab;
    }

    /// <summary>Shows <paramref name="tab"/> (a click on it): it is read if it was never read or its answer is a minute old.</summary>
    public void Activate(SidePaneTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (!Tabs.Contains(tab))
        {
            return;
        }

        if (Active is { } previous && previous != tab)
        {
            previous.IsActive = false;
            previous.Tab.OnHidden();
        }

        _showsPage = false;
        tab.IsActive = true;
        tab.LastShown = ++_clock;
        Active = tab;
        UpdateShown();
        tab.Tab.OnShown();
    }

    /// <summary>
    /// The page shown changed (or its view model was recreated): the selection's tab follows that page's selection. The
    /// shell calls it after every navigation.
    /// </summary>
    public void PageShown() => Selection.Watch(_page());

    /// <summary>
    /// Shows the selection's tab (a click on it, Ctrl+Tab onto it): the focus goes to the detail pane, or to the list while
    /// nothing is selected. In a wide window the selection is the detail pane itself, so it is the same move. While an item
    /// has the main area the selection is shown beside it, and the side pane takes the focus.
    /// </summary>
    public void ShowSelection()
    {
        if (!Main.IsShown)
        {
            Panes.Focus(_page()?.SubjectName is null ? Pane.List : Pane.Detail);
        }
        else if (ShowPage())
        {
            Panes.Focus(Pane.Side);
        }
    }

    // The page's selection as the tab shown beside the item in the main area; false when nothing is selected.
    private bool ShowPage()
    {
        if (!HasSelectionBeside)
        {
            return false;
        }

        if (Active is { } active)
        {
            active.IsActive = false;
            active.Tab.OnHidden();
        }

        _showsPage = true;
        Active = null;
        UpdateShown();
        return true;
    }

    /// <summary>Shows <paramref name="tab"/> and focuses it (a click), beside or in the main area.</summary>
    internal void Show(SidePaneTab tab)
    {
        if (tab == Main.Active)
        {
            Panes.Focus(Pane.Detail);
            return;
        }

        Activate(tab);
        Panes.Focus(Pane.Side);
    }

    /// <summary>Moves <paramref name="tab"/>'s item to the main area; the item there goes back one step.</summary>
    internal void ToggleMain(SidePaneTab tab)
    {
        if (tab == Main.Active)
        {
            Main.Back();
        }
        else
        {
            Main.Move(tab);
        }
    }

    /// <inheritdoc />
    [RelayCommand]
    public void ToggleMain()
    {
        if (Panes.IsMainFocused)
        {
            Main.Back();
        }
        else if (IsSelectionShown)
        {
            // The page's selection goes to the main area: that is the page as it was.
            Main.Leave();
        }
        else if (Active is { } active)
        {
            Main.Move(active);
        }
    }

    public void BackFromMain() => Main.Back();

    public bool HasFocus(ItemRef item) =>
        Panes.IsMainFocused ? Main.Tab?.Ref == item : Panes.IsSideFocused && Active?.Tab.Ref == item;

    /// <summary>Whether <paramref name="tab"/> is on screen as far as the tabs go: the one shown beside, or the one in the main area.</summary>
    public bool IsShowing(IItemTab tab) => ReferenceEquals(Active?.Tab, tab) || ReferenceEquals(Main.Tab, tab);

    /// <summary>The side pane is shown again (another page with a side pane): the tab shown is read if stale.</summary>
    public void OnShown() => Active?.Tab.OnShown();

    /// <summary>The side pane is hidden (Ctrl+B, or a page without it is shown): the tab shown stops following anything live.</summary>
    public void OnHidden() => Active?.Tab.OnHidden();

    /// <summary>
    /// Shows the tab <paramref name="delta"/> places on, wrapping round, and says which pane takes the focus: the side
    /// pane for an item tab, or, in a narrow window where the selection's tab is the first of the cycle, the detail pane
    /// (the list while nothing is selected) for it. While an item has the main area the selection's tab is the side pane's,
    /// and in a narrow window that item is the first of the cycle, the detail pane. Null without tabs.
    /// </summary>
    public Pane? MoveTab(int delta)
    {
        if (!HasTabs)
        {
            return null;
        }

        // The cycle is the strip: in a narrow window with the selection's tab, and the item in the main area first.
        var from = StripTabs.ToList().FindIndex(t => t.IsShown);
        switch (StripTabs[Wrap(Math.Max(0, from) + delta, StripTabs.Count)])
        {
            case SidePaneTab main when main == Main.Active:
                return Pane.Detail;
            case SidePaneTab item:
                Activate(item);
                return Pane.Side;
            default:
                return ShowPage() ? Pane.Side : _page()?.SubjectName is null ? Pane.List : Pane.Detail;
        }
    }

    private static int Wrap(int index, int count) => ((index % count) + count) % count;

    public bool CloseActive()
    {
        if (Panes.IsMainFocused)
        {
            Main.Close();
            return true;
        }

        if (Active is not { } active)
        {
            return false;
        }

        Close(active);
        return true;
    }

    /// <summary>
    /// Closes <paramref name="tab"/> and disposes its item. Closing the one shown shows the tab to its right, else to its
    /// left; closing the last gives the focus back to the pane the side pane was entered from (beside an item in the main
    /// area it shows the page's selection). Closing the item in the main area goes back one step first.
    /// </summary>
    public void Close(SidePaneTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (tab == Main.Active)
        {
            Main.Close();
            return;
        }

        var at = Tabs.IndexOf(tab);
        if (at < 0)
        {
            return;
        }

        Remove(tab);
        if (tab == Active)
        {
            if (Tabs.Count > 0)
            {
                Activate(Tabs[Math.Min(at, Tabs.Count - 1)]);
            }
            else
            {
                Active = null;
                _showsPage = true;
                UpdateShown();
            }
        }

        LeaveIfEmpty();
    }

    /// <summary>
    /// Closes every tab beside but <paramref name="tab"/>, and shows it. An item in the main area stays; its own tab (a
    /// narrow window's) closes all those beside.
    /// </summary>
    public void CloseOthers(SidePaneTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (tab == Main.Active)
        {
            CloseAll();
            Panes.Focus(Pane.Detail);
            return;
        }

        if (!Tabs.Contains(tab))
        {
            return;
        }

        foreach (var other in Tabs.Where(t => t != tab).ToList())
        {
            Remove(other);
        }

        Activate(tab);
    }

    /// <summary>
    /// Closes every tab, or every tab but those <paramref name="keep"/> keeps (a connection change closes the tabs whose ids
    /// belong to the old organisation and project, and keeps the app's own: help topics). A kept tab that was not shown
    /// stays in the background; the one shown stays shown. An item in the main area stays: a connection change leaves the
    /// main area first (<see cref="MainItemViewModel.Leave"/>).
    /// </summary>
    public void CloseAll(Func<SidePaneTab, bool>? keep = null)
    {
        foreach (var tab in Tabs.Where(t => keep?.Invoke(t) != true).ToList())
        {
            Remove(tab);
        }

        if (Active is { } active && !Tabs.Contains(active))
        {
            Active = null;
        }

        if (Active is null && !IsSelectionShown)
        {
            if (Tabs.Count > 0)
            {
                Activate(Tabs[0]);
            }
            else
            {
                _showsPage = true;
                UpdateShown();
            }
        }

        LeaveIfEmpty();
    }

    /// <summary>A key or the palette on the shown item: its kind's action.</summary>
    public bool StartAction(string name) =>
        IsSelectionShown ? _page()?.StartAction(name) == true : Active?.Tab.StartAction(name) ?? false;

    /// <summary>The side pane has no selection to move: j/k move its link cursor instead.</summary>
    public object? MoveSelection(int delta) => null;

    public void Dispose()
    {
        Panes.PropertyChanged -= OnPanesChanged;
        Main.Leave(show: false);
        Selection.Watch(null);
        foreach (var tab in Tabs.ToList())
        {
            Remove(tab);
        }

        Active = null;
        if (ReferenceEquals(Panes.Side, this))
        {
            Panes.Side = null;
        }
    }

    partial void OnActiveChanged(SidePaneTab? oldValue, SidePaneTab? newValue)
    {
        oldValue?.Tab.PropertyChanged -= OnActiveTabChanged;
        newValue?.Tab.PropertyChanged += OnActiveTabChanged;
        if (!IsArranging)
        {
            UpdateFacts();
        }
    }

    // What the footer and the pages read of the side pane and the main area.
    private void UpdateFacts()
    {
        var page = IsSelectionShown ? _page() : null;
        Panes.Main = Main.Facts();
        Panes.IsPageBeside = page is not null;
        Panes.SideSubject = page is not null ? page.SubjectName ?? Selection.Label : Active?.Tab.Name;
        Panes.SideKeys = Active?.Tab.FooterKeys ?? [];
        Panes.SideEsc = Active?.Tab.EscHint;
        (Panes.SideHasLinks, Panes.SideHasBrowserPage) = (page?.HasList ?? Active?.Tab.HasLinkKeys ?? true, page is not null || (Active?.Tab.HasBrowserPage ?? true));
    }

    /// <summary>
    /// Gives the main area to <paramref name="main"/> (null: the page) with <paramref name="order"/> beside it, all at once,
    /// and shows <paramref name="shown"/> there, or the page's selection (<paramref name="showsPage"/>). A tab that stays on
    /// screen is not shown again, so it reads nothing; one that comes on screen is read if stale (<paramref name="show"/>).
    /// </summary>
    internal void Arrange(SidePaneTab? main, IReadOnlyList<SidePaneTab> order, SidePaneTab? shown, bool showsPage, bool show)
    {
        var before = new[] { Main.Active, Active }.OfType<SidePaneTab>().ToList();
        IsArranging = true;
        Main.Set(main);
        for (var i = 0; i < order.Count; i++)
        {
            var at = Tabs.IndexOf(order[i]);
            if (at < 0)
            {
                Tabs.Insert(i, order[i]);
            }
            else if (at != i)
            {
                Tabs.Move(at, i);
            }
        }

        while (Tabs.Count > order.Count)
        {
            Tabs.RemoveAt(Tabs.Count - 1);
        }

        foreach (var tab in Tabs.Append(main).OfType<SidePaneTab>())
        {
            tab.IsActive = tab == shown;
        }

        shown?.LastShown = ++_clock;
        _showsPage = showsPage;
        Active = shown;
        UpdateFacts();
        MarkFocus();
        RaiseTabs();
        IsArranging = false;
        Main.RaiseBar();
        Arranged?.Invoke(this, EventArgs.Empty);

        var after = new[] { main, shown }.OfType<SidePaneTab>().ToList();
        foreach (var hidden in before.Except(after))
        {
            hidden.Tab.OnHidden();
        }

        foreach (var tab in show ? after.Except(before) : [])
        {
            tab.Tab.OnShown();
        }
    }

    private void RaiseTabs()
    {
        OnPropertyChanged(nameof(HasTabs));
        OnPropertyChanged(nameof(Count));
        UpdateStrip();
    }

    /// <summary>The page's selection changed (another row, its name, or nothing selected any more).</summary>
    internal void OnSelectionChanged(bool cameOrWent)
    {
        if (!Main.IsShown || IsArranging)
        {
            return;
        }

        if (cameOrWent)
        {
            if (_showsPage && !HasSelectionBeside && Tabs.Count > 0)
            {
                // Its tab is gone with it: the first item's instead.
                Activate(Tabs[0]);
            }

            RaiseTabs();
            LeaveIfEmpty();
        }

        UpdateFacts();
    }

    // The item's name and content change once it is read (a placeholder until then).
    private void OnActiveTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IItemTab.Name):
                OnPropertyChanged(nameof(SubjectName));
                OnPropertyChanged(nameof(LoadingText));
                Panes.SideSubject = SubjectName;
                break;
            case nameof(IItemTab.FooterKeys) or nameof(IItemTab.EscHint):
                Panes.SideKeys = Active?.Tab.FooterKeys ?? [];
                Panes.SideEsc = Active?.Tab.EscHint;
                break;
            case nameof(IItemTab.IsLoading) or nameof(IItemTab.LoadedAt):
                OnPropertyChanged(nameof(ShowsLoading));
                OnPropertyChanged(nameof(ShowsContent));
                break;
            case nameof(IItemTab.ErrorText):
                OnPropertyChanged(nameof(ShownErrorText));
                OnPropertyChanged(nameof(ShownRefusal));
                break;
        }
    }

    private void Remove(SidePaneTab tab)
    {
        Main.Forget(tab);
        Tabs.Remove(tab);
        tab.IsActive = false;
        TabClosed?.Invoke(this, tab.Tab);
        tab.Tab.Dispose();
    }

    // With no tab left the side pane cannot keep the focus: back where it came from (the detail pane only while it shows
    // something).
    private void LeaveIfEmpty()
    {
        if (HasTabs || !Panes.IsSideFocused)
        {
            return;
        }

        var back = Panes.SideReturn == Pane.Detail && _page()?.SubjectName is null ? Pane.List : Panes.SideReturn;
        Panes.Focus(back == Pane.Side ? Pane.List : back);
    }

    private void OnPanesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PaneFocus.Focused))
        {
            MarkFocus();
            UpdateShown();
        }
    }

    private void MarkFocus()
    {
        foreach (var tab in Tabs)
        {
            tab.IsPaneFocused = Panes.IsSideFocused;
        }

        Main.Active?.IsPaneFocused = Panes.IsMainFocused;
        Selection.IsPaneFocused = Panes.IsDetailFocused;
    }

    partial void OnIsStageChanged(bool value)
    {
        OnPropertyChanged(nameof(Keys));
        UpdateStrip();
        UpdateShown();
    }

    private void UpdateStrip()
    {
        var wanted = Main.Strip().ToList();
        if (!StripTabs.SequenceEqual(wanted))
        {
            StripTabs.Clear();
            foreach (var tab in wanted)
            {
                StripTabs.Add(tab);
            }
        }

        UpdateShown();
    }

    // Which tab is drawn as the shown one: the selection's while the stage shows it, else the active item tab.
    private void UpdateShown()
    {
        var selection = ShowsSelection;
        Selection.IsShown = selection;
        foreach (var tab in Tabs)
        {
            tab.IsShown = tab.IsActive && ShowsItem;
        }

        Main.Active?.IsShown = !HasPlace || !HasTabs;
        if (!IsArranging)
        {
            UpdateFacts();
        }

        OnPropertyChanged(nameof(IsFocused));
        OnPropertyChanged(nameof(ShowsSelection));
        OnPropertyChanged(nameof(ShowsItem));
        OnPropertyChanged(nameof(ShowsLoading));
        OnPropertyChanged(nameof(ShowsContent));
        OnPropertyChanged(nameof(ShownErrorText));
        OnPropertyChanged(nameof(ShownRefusal));
    }
}
