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
/// </remarks>
public sealed partial class SidePaneViewModel : ObservableObject, ISidePane, IPanePage, IDisposable
{
    /// <summary>The most tabs open at once.</summary>
    public const int MaxTabs = 8;

    private readonly Func<IPanePage?> _page;
    private readonly IReadOnlyList<KeyKind> _kinds;
    private long _clock;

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
        Tabs.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasTabs));
            OnPropertyChanged(nameof(Count));
            UpdateStrip();
        };
        PageShown();
    }

    public PaneFocus Panes { get; }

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
    /// The stage shows the selection's tab, so the page's detail pane is seen under the strip: a narrow window with an
    /// item tab open, and the list or the detail pane focused (the side pane focused shows its active item tab).
    /// </summary>
    public bool ShowsSelection => IsStage && HasTabs && !Panes.IsSideFocused;

    /// <summary>The pane shows its active item tab (always in a wide window; in a narrow one while the side pane has the focus).</summary>
    public bool ShowsItem => HasTabs && !ShowsSelection;

    /// <summary>The tab shown, or null without tabs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveTab), nameof(SubjectName), nameof(Content), nameof(ShowsLoading), nameof(LoadingText), nameof(ShowsContent), nameof(ShownErrorText), nameof(ShownRefusal))]
    public partial SidePaneTab? Active { get; private set; }

    /// <summary>The item shown.</summary>
    public IItemTab? ActiveTab => Active?.Tab;

    /// <summary>The shown item's content (the slice's detail view model), which the shell's view map draws.</summary>
    public object? Content => Active?.Tab.Content;

    public bool HasTabs => Tabs.Count > 0;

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
        if (Tabs.FirstOrDefault(t => ReferenceEquals(t.Tab, tab)) is { } open)
        {
            open.Explains = explain;
            open.InBrowser = inBrowser ?? open.InBrowser;
            open.RaiseTitle();
            OnPropertyChanged(nameof(ShownRefusal));
            OnPropertyChanged(nameof(ShownErrorText));
        }
    }

    public int Count => Tabs.Count;

    /// <summary>Whether the side pane has the focus (its active tab's bar is drawn in the accent then).</summary>
    public bool IsFocused => Panes.IsSideFocused;

    /// <summary>The shown item as the footer and the notices name it (<c>Task 4150</c>).</summary>
    public string? SubjectName => Active?.Tab.Name;

    public IPaneLinks? Links => Active?.Tab.Links;

    public SideKeyMap? Keys => Active is { } active ? new SideKeyMap(active.Tab.Name, active.Keys, _kinds, Panes.SideReturn) { Stage = IsStage } : null;

    /// <summary>
    /// The router's map while the side pane has the focus: the page's selection (whether there is one to go back to) and
    /// the side pane's keys.
    /// </summary>
    public PaneKeyMap KeyMap() => new(_page()?.SubjectName, null, [])
    {
        Side = Keys,
        ListHidden = Panes.IsListHidden,
        SideHidden = Panes.IsSideHidden,
        NoList = _page() is { HasList: false },
        ViewCount = _page()?.Views?.Tabs.Count ?? 0,
    };

    /// <summary>The shown page's views: Ctrl+1 to Ctrl+3 choose them from the side pane too.</summary>
    public PageViews? Views => _page()?.Views;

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
        Panes.SetSideHidden(false, Panes.Focused);
        string? closed = null;
        if (Tabs.FirstOrDefault(t => t.Tab.Ref == tab.Ref) is not { } entry)
        {
            if (Tabs.Count >= MaxTabs && Tabs.Where(t => t != Active).MinBy(t => t.LastShown) is { } oldest)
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
    /// nothing is selected. In a wide window the selection is the detail pane itself, so it is the same move.
    /// </summary>
    public void ShowSelection() => Panes.Focus(_page()?.SubjectName is null ? Pane.List : Pane.Detail);

    /// <summary>The side pane is shown again (another page with a side pane): the tab shown is read if stale.</summary>
    public void OnShown() => Active?.Tab.OnShown();

    /// <summary>The side pane is hidden (Ctrl+B, or a page without it is shown): the tab shown stops following anything live.</summary>
    public void OnHidden() => Active?.Tab.OnHidden();

    /// <summary>
    /// Shows the tab <paramref name="delta"/> places on, wrapping round, and says which pane takes the focus: the side
    /// pane for an item tab, or, in a narrow window where the selection's tab is the first of the cycle, the detail pane
    /// (the list while nothing is selected) for it. Null without tabs.
    /// </summary>
    public Pane? MoveTab(int delta)
    {
        if (Tabs.Count == 0)
        {
            return null;
        }

        if (!IsStage)
        {
            var at = Active is { } active ? Tabs.IndexOf(active) : 0;
            Activate(Tabs[Wrap(at + delta, Tabs.Count)]);
            return Pane.Side;
        }

        // The cycle is the strip: the selection (0), then the item tabs.
        var from = ShowsSelection ? 0 : (Active is { } shown ? Tabs.IndexOf(shown) : 0) + 1;
        var to = Wrap(from + delta, Tabs.Count + 1);
        if (to == 0)
        {
            return _page()?.SubjectName is null ? Pane.List : Pane.Detail;
        }

        Activate(Tabs[to - 1]);
        return Pane.Side;
    }

    private static int Wrap(int index, int count) => ((index % count) + count) % count;

    public bool CloseActive()
    {
        if (Active is not { } active)
        {
            return false;
        }

        Close(active);
        return true;
    }

    /// <summary>
    /// Closes <paramref name="tab"/> and disposes its item. Closing the one shown shows the tab to its right, else to its
    /// left; closing the last gives the focus back to the pane the side pane was entered from.
    /// </summary>
    public void Close(SidePaneTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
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
            }
        }

        LeaveIfEmpty();
    }

    /// <summary>Closes every tab but <paramref name="tab"/>, and shows it.</summary>
    public void CloseOthers(SidePaneTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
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
    /// stays in the background; the one shown stays shown.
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

        if (Active is null && Tabs.Count > 0)
        {
            Activate(Tabs[0]);
        }

        LeaveIfEmpty();
    }

    /// <summary>A key or the palette on the shown item: its kind's action.</summary>
    public bool StartAction(string name) => Active?.Tab.StartAction(name) ?? false;

    /// <summary>The side pane has no selection to move: j/k move its link cursor instead.</summary>
    public object? MoveSelection(int delta) => null;

    public void Dispose()
    {
        Panes.PropertyChanged -= OnPanesChanged;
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
        Panes.SideSubject = newValue?.Tab.Name;
        Panes.SideKeys = newValue?.Tab.FooterKeys ?? [];
        Panes.SideEsc = newValue?.Tab.EscHint;
        Panes.SideHasLinks = newValue?.Tab.HasLinkKeys ?? true;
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
        Tabs.Remove(tab);
        tab.IsActive = false;
        tab.Tab.Dispose();
    }

    // With no tab left the side pane cannot keep the focus: back where it came from (the detail pane only while it shows
    // something).
    private void LeaveIfEmpty()
    {
        if (Tabs.Count > 0 || !Panes.IsSideFocused)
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
            OnPropertyChanged(nameof(IsFocused));
            foreach (var tab in Tabs)
            {
                tab.IsPaneFocused = Panes.IsSideFocused;
            }

            Selection.IsPaneFocused = Panes.IsDetailFocused;
            UpdateShown();
        }
    }

    partial void OnIsStageChanged(bool value)
    {
        OnPropertyChanged(nameof(Keys));
        UpdateStrip();
        UpdateShown();
    }

    // The strip: the selection's tab first in a narrow window while there is an item tab; the item tabs.
    private void UpdateStrip()
    {
        var wanted = new List<StripTab>(Tabs.Count + 1);
        if (IsStage && Tabs.Count > 0)
        {
            wanted.Add(Selection);
        }

        wanted.AddRange(Tabs);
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
            tab.IsShown = tab.IsActive && !selection;
        }

        OnPropertyChanged(nameof(ShowsSelection));
        OnPropertyChanged(nameof(ShowsItem));
        OnPropertyChanged(nameof(ShowsLoading));
        OnPropertyChanged(nameof(ShowsContent));
        OnPropertyChanged(nameof(ShownErrorText));
        OnPropertyChanged(nameof(ShownRefusal));
    }
}

/// <summary>
/// A tab on the side pane's strip as the strip draws it: the list's selection (<see cref="SelectionTab"/>, narrow windows
/// only) or an item (<see cref="SidePaneTab"/>).
/// </summary>
public abstract partial class StripTab : ObservableObject
{
    /// <summary>The id as people write it (<c>!4821</c>, <c>4102</c>).</summary>
    public abstract string Label { get; }

    /// <summary>The title shown after the id.</summary>
    public abstract string? DisplayTitle { get; }

    /// <summary>The kind's icon in <c>Icons.axaml</c>.</summary>
    public abstract string IconKey { get; }

    /// <summary>The icon's colour from data, or null.</summary>
    public abstract HexColour? IconColour { get; }

    /// <summary>The state's dot.</summary>
    public abstract StatusKind Status { get; }

    /// <summary>The tab's tooltip and accessible name.</summary>
    public abstract string ToolTip { get; }

    /// <summary>Shows the tab (a click, Enter or Space).</summary>
    public abstract IRelayCommand ActivateCommand { get; }

    /// <summary>Closes the tab; null for one that cannot be closed (the selection's), which then has no close button.</summary>
    public abstract IRelayCommand? CloseCommand { get; }

    /// <summary>Whether the tab takes the keyboard focus (the selection's does not: showing it focuses the detail pane).</summary>
    public virtual bool IsFocusable => true;

    /// <summary>Drawn without a close button: a tab that cannot be closed (the selection's).</summary>
    public bool IsPinned => CloseCommand is null;

    /// <summary>Drawn as the tab shown (raised, with its bar).</summary>
    [ObservableProperty]
    public partial bool IsShown { get; internal set; }

    /// <summary>The pane the tab stands for has the focus (its bar is in the accent).</summary>
    [ObservableProperty]
    public partial bool IsPaneFocused { get; internal set; }
}

/// <summary>
/// The list's selection as the stage's first tab in a narrow window: named, iconed and coloured as the selected row
/// (<see cref="IPaneSubject"/>), following the selection as it changes. Not closable and not counted in
/// <see cref="SidePaneViewModel.MaxTabs"/>; showing it focuses the detail pane, where the page's own detail pane shows the
/// selection under the strip.
/// </summary>
public sealed class SelectionTab : StripTab
{
    private INotifyPropertyChanged? _page;

    internal SelectionTab(SidePaneViewModel pane)
    {
        ActivateCommand = new RelayCommand(pane.ShowSelection);
    }

    /// <summary>The selected row, or null when nothing is selected (or the page shown has no list).</summary>
    public IPaneSubject? Subject { get; private set; }

    public override string Label => Subject?.ShortLabel ?? "None";

    public override string? DisplayTitle => Subject is { } subject ? subject.Title : "Nothing selected";

    public override string IconKey => Subject?.IconKey ?? "Icon.Neutral";

    public override HexColour? IconColour => Subject?.IconColour;

    public override StatusKind Status => Subject?.Status ?? StatusKind.Neutral;

    public override string ToolTip => Subject is { } subject
        ? (subject.Title is { Length: > 0 } title ? $"{subject.SubjectName} · {title}" : subject.SubjectName) + " (the list's selection)"
        : "The list's selection: nothing is selected";

    public override IRelayCommand ActivateCommand { get; }

    public override IRelayCommand? CloseCommand => null;

    public override bool IsFocusable => false;

    /// <summary>Follows <paramref name="page"/>'s selection (null: none).</summary>
    internal void Watch(IPanePage? page)
    {
        _page?.PropertyChanged -= OnPageChanged;
        _page = page as INotifyPropertyChanged;
        _page?.PropertyChanged += OnPageChanged;
        SetSubject(page?.Subject);
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IPanePage.Subject) or null or "")
        {
            SetSubject((sender as IPanePage)?.Subject);
        }
    }

    private void SetSubject(IPaneSubject? subject)
    {
        if (ReferenceEquals(subject, Subject))
        {
            return;
        }

        Subject?.PropertyChanged -= OnSubjectChanged;
        Subject = subject;
        Subject?.PropertyChanged += OnSubjectChanged;
        OnPropertyChanged(nameof(Subject));
        RaiseFace();
    }

    // The row's data changed (a refresh, its details): read every part of the tab again.
    private void OnSubjectChanged(object? sender, PropertyChangedEventArgs e) => RaiseFace();

    private void RaiseFace()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(DisplayTitle));
        OnPropertyChanged(nameof(IconKey));
        OnPropertyChanged(nameof(IconColour));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(ToolTip));
    }
}

/// <summary>One tab of the side pane: its item, its kind's keys, and whether it is the one shown.</summary>
public sealed partial class SidePaneTab : StripTab
{
    internal SidePaneTab(IItemTab tab, KeyKind? keys, SidePaneViewModel pane)
    {
        Tab = tab;
        Keys = keys;
        IsPaneFocused = pane.Panes.IsSideFocused;
        ActivateCommand = new RelayCommand(() =>
        {
            pane.Activate(this);
            pane.Panes.Focus(Pane.Side);
        });
        CloseCommand = new RelayCommand(() => pane.Close(this));
        CloseOthersCommand = new RelayCommand(() => pane.CloseOthers(this));
        CloseAllCommand = new RelayCommand(() => pane.CloseAll());
        tab.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(IItemTab.ShortLabel):
                    OnPropertyChanged(nameof(Label));
                    break;
                case nameof(IItemTab.IconKey):
                    OnPropertyChanged(nameof(IconKey));
                    break;
                case nameof(IItemTab.IconColour):
                    OnPropertyChanged(nameof(IconColour));
                    break;
                case nameof(IItemTab.Status):
                    OnPropertyChanged(nameof(Status));
                    break;
            }

            if (e.PropertyName is nameof(IItemTab.Title) or nameof(IItemTab.Name))
            {
                OnPropertyChanged(nameof(ToolTip));
            }

            if (e.PropertyName is nameof(IItemTab.Title) or nameof(IItemTab.IsLoading) or nameof(IItemTab.ErrorText))
            {
                OnPropertyChanged(nameof(DisplayTitle));
            }
        };
    }

    /// <summary>The item.</summary>
    public IItemTab Tab { get; }

    /// <summary>The kind's keys, or null.</summary>
    public KeyKind? Keys { get; }

    internal Func<IItemTab, Func<Task>?, ItemRefusal?>? Explains { get; set; }

    /// <summary>Opens the link the item was opened by in the browser; null when it was opened by its id.</summary>
    internal Func<Task>? InBrowser { get; set; }

    internal void RaiseTitle() => OnPropertyChanged(nameof(DisplayTitle));

    /// <summary>Why the item may not be seen, or null.</summary>
    internal ItemRefusal? Refusal => Explains?.Invoke(Tab, InBrowser);

    /// <summary>The side pane's active tab: the one it shows (in a narrow window, while the side pane has the focus).</summary>
    [ObservableProperty]
    public partial bool IsActive { get; internal set; }

    /// <summary>When it was last shown, by the side pane's own count (the cap closes the smallest).</summary>
    internal long LastShown { get; set; }

    public override string Label => Tab.ShortLabel;

    public override string IconKey => Tab.IconKey;

    public override HexColour? IconColour => Tab.IconColour;

    public override StatusKind Status => Tab.Status;

    /// <summary>The tab's tooltip: <c>Task 4150 · Add retry budget…</c>.</summary>
    public override string ToolTip => Tab.Title is { Length: > 0 } title ? $"{Tab.Name} · {title}" : Tab.Name;

    /// <summary>What the tab shows as its title: the item's, else "Loading…" while it is read, else "Could not load".</summary>
    public override string? DisplayTitle => Tab.Title is { Length: > 0 } title ? title
        : Tab.IsLoading ? "Loading…"
        : Refusal is not null ? "No access"
        : Tab.ErrorText is not null ? "Could not load"
        : null;

    /// <summary>Shows the tab and focuses the side pane (a click).</summary>
    public override IRelayCommand ActivateCommand { get; }

    /// <summary>Closes the tab (its button, a middle click, Ctrl+W on the shown one).</summary>
    public override IRelayCommand CloseCommand { get; }

    public IRelayCommand CloseOthersCommand { get; }

    public IRelayCommand CloseAllCommand { get; }
}
