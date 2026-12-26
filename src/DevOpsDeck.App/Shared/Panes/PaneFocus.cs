using CommunityToolkit.Mvvm.ComponentModel;

namespace DevOpsDeck.App.Shared.Panes;

/// <summary>A pane of a page with a list and a detail pane, and the window's side pane beside them.</summary>
public enum Pane
{
    /// <summary>The list: its keys move the selection.</summary>
    List,

    /// <summary>The detail pane of the selection: its keys move the link cursor.</summary>
    Detail,

    /// <summary>The side pane: its keys act on its active tab's item (<see cref="ISidePane"/>).</summary>
    Side,
}

/// <summary>
/// Which pane has the focus, one per window (the shell's <c>MainWindowViewModel.Panes</c>, given to pages through
/// <c>FeatureContext.Panes</c>): the pane whose keys the router asks (<see cref="PaneKeys"/>), drawn with the focus
/// frame and named by the footer's subject chip. It is the app's own state, kept in step with the keyboard focus by
/// the page's view (a click or a focused control in a pane follows it; moving it moves the keyboard focus). Holds no
/// Avalonia types. Also holds the router's notice (a key refused), shown in the footer until the next key.
/// </summary>
public sealed partial class PaneFocus : ObservableObject
{
    /// <summary>The pane the keys go to.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListFocused), nameof(IsDetailFocused), nameof(IsMainFocused), nameof(IsSideFocused), nameof(PaneName))]
    public partial Pane Focused { get; private set; }

    /// <summary>Why the last key did nothing ("T does nothing on !4821: …"), or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string? Notice { get; set; }

    public bool HasNotice => Notice is not null;

    /// <summary>The side pane's subject, its active tab's item (<c>Task 4150</c>), for the footer's chip; null without tabs.</summary>
    [ObservableProperty]
    public partial string? SideSubject { get; set; }

    /// <summary>The side pane's active tab's own keys (<see cref="Items.IItemTab.FooterKeys"/>), for the footer while the side pane has the focus.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<FooterKey> SideKeys { get; set; } = [];

    /// <summary>What Esc does first in the side pane's active tab (<c>stages</c> while a run's job log is open), or null: back.</summary>
    [ObservableProperty]
    public partial string? SideEsc { get; set; }

    /// <summary>Whether the side pane's active tab walks links with j/k (<see cref="Items.IItemTab.HasLinkKeys"/>): the footer's J K links.</summary>
    [ObservableProperty]
    public partial bool SideHasLinks { get; set; } = true;

    /// <summary>Whether the side pane's active tab has a page for O (<see cref="Items.IItemTab.HasBrowserPage"/>).</summary>
    [ObservableProperty]
    public partial bool SideHasBrowserPage { get; set; } = true;

    public bool IsListFocused => Focused == Pane.List;

    /// <summary>
    /// Whether the page's own detail pane has the focus: the detail pane, or, while an item has the main area
    /// (<see cref="Main"/>), the side pane showing the page's selection (<see cref="IsPageBeside"/>).
    /// </summary>
    public bool IsDetailFocused => IsItemInMain ? Focused == Pane.Side && IsPageBeside : Focused == Pane.Detail;

    /// <summary>Whether the item in the main area has the focus: it is the window's detail pane then.</summary>
    public bool IsMainFocused => IsItemInMain && Focused == Pane.Detail;

    public bool IsSideFocused => Focused == Pane.Side;

    /// <summary>
    /// The item a side tab was moved to the main area as (<see cref="Items.MainItemViewModel"/>), for the footer, or null
    /// in the normal layout. While there is one it is the window's detail pane, the list never takes the focus, and the
    /// page's selection is a tab of the side pane.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsItemInMain), nameof(IsDetailFocused), nameof(IsMainFocused), nameof(PaneName))]
    public partial MainItemFacts? Main { get; set; }

    public bool IsItemInMain => Main is not null;

    /// <summary>While an item has the main area: the side pane shows the page's selection (its own detail pane), not an item tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailFocused))]
    public partial bool IsPageBeside { get; set; }

    /// <summary>The window's pane that shows the page's own <paramref name="pane"/>: the side pane while an item has the main area.</summary>
    public Pane WindowPaneOf(Pane pane) => IsItemInMain ? Pane.Side : pane;

    /// <summary>
    /// The shown page's own keys now (its selection and that kind's keys), set by the page's view while it is shown
    /// (<c>ListKeyboard</c>): the side pane's keys while it shows the page's selection. Null: the page's keys are off.
    /// </summary>
    public Func<PaneKeyMap?>? PageKeys { get; set; }

    /// <summary>
    /// The window's side pane (its tabs, the active one's keys), or null where there is none (tests of a page alone). The
    /// router asks it for the side pane's subject and moves between its tabs.
    /// </summary>
    public ISidePane? Side { get; set; }

    /// <summary>
    /// What opens an item beside (the window's navigator), which a page hands to its panels for their detail panes' links;
    /// null where there is none (tests of a page alone): links then open in the browser.
    /// </summary>
    public Items.IItemOpener? Opener { get; set; }

    /// <summary>The window's row of projects, for the pages that show one at a time (<see cref="IPanePage.Projects"/>); empty with one project.</summary>
    public ProjectSwitch Projects { get; } = new();

    /// <summary>The keys of the row of projects of the page shown, for the footer; null without a row.</summary>
    [ObservableProperty]
    public partial ProjectKeys? ProjectKeys { get; set; }

    /// <summary>
    /// The pane the focus came from when it last went into the side pane: Esc there goes back to it. The detail pane until
    /// the side pane is first entered.
    /// </summary>
    public Pane SideReturn { get; private set; } = Pane.Detail;

    /// <summary>The focused pane as the footer's chip names it (<c>Page</c> for a page without a list, see <see cref="HasList"/>).</summary>
    public string PaneName => Focused == Pane.Detail && !HasList && !IsItemInMain ? "Page" : NameOf(Focused);

    /// <summary>
    /// Whether the page shown has a list (set by the shell on every navigation, <see cref="IPanePage.HasList"/>). A page
    /// without one (Settings) is all detail pane: the list never takes the focus, and the side pane opens beside the page.
    /// </summary>
    public bool HasList
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(PaneName));
            }
        }
    } = true;

    /// <summary>
    /// Raised when the focus was moved by a key, an action or the page (not by the keyboard focus itself), so the view
    /// moves the keyboard focus into that pane.
    /// </summary>
    public event EventHandler<Pane>? FocusMoved;

    /// <summary>
    /// The list pane is hidden (Ctrl+B): only hidden, its rows, selection, filters and sources stay as they are. The
    /// window's, kept across pages for the run and not saved (a start with no list would look broken).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListToggleText))]
    public partial bool IsListHidden { get; private set; }

    /// <summary>
    /// The side pane is hidden (Ctrl+Alt+B): only hidden, its tabs, the active one and their contents stay. The window's,
    /// kept across pages for the run and not saved.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SideToggleText))]
    public partial bool IsSideHidden { get; private set; }

    // What ends the full-page mode a pane is in.
    private Action? _endExpansion;

    /// <summary>
    /// One pane has the whole content area (a pull request's full-page diff): the others are not on screen, so nothing
    /// lists or moves to them without ending it first (<see cref="EndExpansion"/>).
    /// </summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; private set; }

    /// <summary>The window: a pane took the content area (<paramref name="end"/> gives it back), or gave it back (null).</summary>
    public void SetExpanded(Action? end)
    {
        _endExpansion = end;
        IsExpanded = end is not null;
    }

    /// <summary>Gives the content area back to the panes, before something opens or needs another one. No-op otherwise.</summary>
    public void EndExpansion() => _endExpansion?.Invoke();

    /// <summary>What Ctrl+B does now, for the footer: <c>hide list</c> or <c>show list</c>.</summary>
    public string ListToggleText => IsListHidden ? "show list" : "hide list";

    /// <summary>What Ctrl+Alt+B does now, for the footer: <c>hide side</c> or <c>show side</c>.</summary>
    public string SideToggleText => IsSideHidden ? "show side" : "hide side";

    /// <summary>
    /// Moves the focus to <paramref name="pane"/> and asks the view to move the keyboard focus there; clears the notice. A
    /// hidden pane never takes the focus: the detail pane does instead.
    /// </summary>
    public void Focus(Pane pane) => Focus(pane, withoutRing: false);

    /// <summary>
    /// As <see cref="Focus(Pane)"/>; <paramref name="withoutRing"/> says no key started it (a click on the rail, or the app
    /// showing a page by itself), so the view moves the keyboard focus without showing its ring (<see cref="MovedWithoutRing"/>).
    /// </summary>
    public void Focus(Pane pane, bool withoutRing)
    {
        pane = Shown(pane);
        Notice = null;
        Remember(pane);
        Focused = pane;
        MovedWithoutRing = withoutRing;
        try
        {
            FocusMoved?.Invoke(this, pane);
        }
        finally
        {
            MovedWithoutRing = false;
        }
    }

    /// <summary>
    /// Moves the focus to the list and asks the view to move the keyboard focus to its selected row, also when the
    /// keyboard focus is in the list pane already (a view's tab, a filter box of the view just left).
    /// </summary>
    public void FocusRows(bool withoutRing = false)
    {
        MovesToRows = true;
        try
        {
            Focus(Pane.List, withoutRing);
        }
        finally
        {
            MovesToRows = false;
        }
    }

    /// <summary>While <see cref="FocusMoved"/> is raised by <see cref="FocusRows"/>.</summary>
    public bool MovesToRows { get; private set; }

    /// <summary>
    /// While <see cref="FocusMoved"/> is raised: no key started the move (a click, or the app showing a page by itself), so
    /// the keyboard focus moves without its ring (a row the user never touched shows no focus ring after a click on the rail
    /// or at start; after a key it does).
    /// </summary>
    public bool MovedWithoutRing { get; private set; }

    /// <summary>
    /// The keyboard focus went into <paramref name="pane"/> (a click, Tab, a text box): the focus follows it, and the
    /// view is not asked to move anything.
    /// </summary>
    public void Follow(Pane pane)
    {
        pane = Shown(pane);
        if (Focused != pane)
        {
            Notice = null;
            Remember(pane);
            Focused = pane;
        }
    }

    /// <summary>
    /// Puts the focus back as it was (an item left the main area): on <paramref name="pane"/>, with Esc in the side pane
    /// going to <paramref name="sideReturn"/> again.
    /// </summary>
    public void Restore(Pane pane, Pane sideReturn)
    {
        Focus(pane);
        SideReturn = sideReturn;
    }

    /// <summary>Back to the list with no notice (the detail pane while the list is hidden): another page was shown.</summary>
    public void Reset()
    {
        Notice = null;
        Focused = Shown(Pane.List);
    }

    /// <summary>
    /// Hides or shows the list. Hiding it while it has the focus moves the focus to <paramref name="focusAfter"/> (see
    /// <see cref="PaneKeys.FocusAfterHide"/>); showing it leaves the focus where it is. Nothing else changes.
    /// </summary>
    public void SetListHidden(bool hidden, Pane focusAfter)
    {
        if (hidden == IsListHidden)
        {
            return;
        }

        IsListHidden = hidden;
        if (hidden && focusAfter != Focused)
        {
            Focus(focusAfter);
        }
    }

    /// <summary>
    /// Hides or shows the side pane. Hiding it while it has the focus moves the focus to <paramref name="focusAfter"/>
    /// (where it came from, as closing its last tab does); showing it leaves the focus where it is. Nothing else changes.
    /// </summary>
    public void SetSideHidden(bool hidden, Pane focusAfter)
    {
        if (hidden == IsSideHidden)
        {
            return;
        }

        IsSideHidden = hidden;
        if (hidden && focusAfter != Focused)
        {
            Focus(focusAfter);
        }
    }

    /// <summary>
    /// Where the focus goes when <paramref name="hiding"/> is hidden now, from this focus's state (see
    /// <see cref="PaneKeys.FocusAfterHide"/>); <paramref name="selected"/>: the page has a selection.
    /// </summary>
    public Pane FocusAfterHide(Pane hiding, bool selected) =>
        PaneKeys.FocusAfterHide(hiding, Focused, selected, Side?.Keys is not null, IsListHidden || !HasList || IsItemInMain, IsSideHidden, SideReturn);

    // A hidden pane cannot have the focus, nor the list of a page without one or behind an item in the main area: the
    // detail pane takes it.
    private Pane Shown(Pane pane) =>
        (pane == Pane.List && (IsListHidden || !HasList || IsItemInMain)) || (pane == Pane.Side && IsSideHidden) ? Pane.Detail : pane;

    /// <summary>A pane's name for the footer's chip and the screen reader: <c>List</c>, <c>Detail</c>, <c>Side</c>.</summary>
    public static string NameOf(Pane pane) => pane switch
    {
        Pane.Detail => "Detail",
        Pane.Side => "Side",
        Pane.List => "List",
    };

    // Going into the side pane from another pane: Esc there comes back here.
    private void Remember(Pane target)
    {
        if (target == Pane.Side && Focused != Pane.Side)
        {
            SideReturn = Focused;
        }
    }
}

/// <summary>What the footer shows of the item in the main area (<see cref="PaneFocus.Main"/>).</summary>
/// <param name="Name">The item, for the chip (<c>Task 4150</c>).</param>
/// <param name="Keys">Its own keys (<see cref="Items.IItemTab.FooterKeys"/>).</param>
/// <param name="Esc">What Esc does first in it (<see cref="Items.IItemTab.EscHint"/>), or null: back.</param>
/// <param name="HasLinks">Whether it walks links with j/k (<see cref="Items.IItemTab.HasLinkKeys"/>).</param>
/// <param name="HasBrowserPage">Whether O opens a page for it (<see cref="Items.IItemTab.HasBrowserPage"/>).</param>
public sealed record MainItemFacts(string Name, IReadOnlyList<FooterKey> Keys, string? Esc, bool HasLinks, bool HasBrowserPage = true);
