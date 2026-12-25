using Avalonia.Input;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.Panes;

/// <summary>What the router does with a key.</summary>
public enum KeyRouteKind
{
    /// <summary>Not the router's key: left to the control that has the keyboard focus (and the window's bindings).</summary>
    None,

    /// <summary>Moves the list's selection by <see cref="KeyRoute.Delta"/>.</summary>
    MoveSelection,

    /// <summary>Moves the detail pane's link cursor by <see cref="KeyRoute.Delta"/>.</summary>
    MoveLink,

    /// <summary>Opens the link under the detail pane's cursor.</summary>
    OpenLink,

    /// <summary>
    /// Collapses (<see cref="KeyRoute.Delta"/> -1) or expands (+1) the link under the cursor when the pane's links are a tree
    /// (<see cref="IPaneLinks.Fold"/>: the file tree); otherwise not used, so the focused control keeps the key.
    /// </summary>
    FoldLink,

    /// <summary>
    /// In the list: closes (<see cref="KeyRoute.Delta"/> -1) or opens (+1) the selected row's children where the list folds
    /// (<see cref="IPanePage.FoldSelection"/>: the Backlog view's stories); otherwise not used, so the list keeps the key.
    /// </summary>
    FoldRow,

    /// <summary>Moves the selected row's place in its list by <see cref="KeyRoute.Delta"/> (<see cref="IPanePage.MoveRow"/>).</summary>
    MoveRow,

    /// <summary>Moves the focus to <see cref="KeyRoute.Pane"/>.</summary>
    FocusPane,

    /// <summary>Copies the selection's id or link (<see cref="KeyRoute.Name"/>), unless text is selected.</summary>
    Copy,

    /// <summary>Starts the focused subject's action <see cref="KeyRoute.Name"/> (the selection's, or the side pane's tab's).</summary>
    Action,

    /// <summary>Shows the side pane's tab <see cref="KeyRoute.Delta"/> places on, and focuses the side pane.</summary>
    MoveTab,

    /// <summary>Closes the side pane's active tab.</summary>
    CloseTab,

    /// <summary>
    /// Moves the side pane's shown tab to the main area, or, in the item there or on the page's selection beside it, goes
    /// back (Shift+Z).
    /// </summary>
    ToggleMain,

    /// <summary>Esc in the item in the main area: its links take it back first, then the window goes back one step.</summary>
    BackFromMain,

    /// <summary>Hides or shows the list (Ctrl+B); hiding it while focused moves the focus to <see cref="KeyRoute.Pane"/>.</summary>
    ToggleList,

    /// <summary>Hides or shows the side pane (Ctrl+Alt+B); hiding it while focused moves the focus to <see cref="KeyRoute.Pane"/>.</summary>
    ToggleSide,

    /// <summary>Shows the page's view <see cref="KeyRoute.Delta"/> (from 1; <see cref="IPanePage.Views"/>).</summary>
    ChooseView,

    /// <summary>Shows only one of the page's projects, or all (<see cref="KeyRoute.Delta"/> from 1; <see cref="IPanePage.ChooseProject"/>).</summary>
    ChooseProject,

    /// <summary>Does nothing and says why (<see cref="KeyRoute.Notice"/>).</summary>
    Refused,
}

/// <summary>The router's answer for one key.</summary>
public readonly record struct KeyRoute(KeyRouteKind Kind, int Delta = 0, Pane Pane = Pane.List, string? Name = null, string? Notice = null)
{
    public static KeyRoute None { get; } = new(KeyRouteKind.None);
}

/// <summary>A kind of row and its keys, as the slice maps them (<c>PullRequestKeyboard.ActionFor</c>).</summary>
/// <param name="Name">The kind in words, for a notice: <c>pull request</c>, <c>work item</c>.</param>
/// <param name="ActionFor">The action a key starts on a row of this kind, or null.</param>
public sealed record KeyKind(string Name, Func<Key, KeyModifiers, string?> ActionFor)
{
    /// <summary>
    /// For an action that acts on what the detail pane's cursor shows (Q re-queues the check under it): the notice when its
    /// key comes with the list focused, where that cursor is not the one highlighted; null for every other action. The
    /// router refuses such a key in the list and shows the notice, so nothing starts on a cursor the user does not see.
    /// </summary>
    public Func<string, string?>? ListNotice { get; init; }
}

/// <summary>The keys of a page now: what is selected, its kind, and every kind the page shows.</summary>
/// <param name="Subject">The selection's name (<c>!4821</c>), or null when nothing is selected.</param>
/// <param name="Kind">The selection's kind, or null.</param>
/// <param name="Kinds">Every kind of row the page shows, so a key of another kind is refused with a notice.</param>
public sealed record PaneKeyMap(string? Subject, KeyKind? Kind, IReadOnlyList<KeyKind> Kinds)
{
    /// <summary>The side pane's keys: its active tab; null while it has no tab (or the page has no side pane).</summary>
    public SideKeyMap? Side { get; init; }

    /// <summary>The list is hidden (Ctrl+B): no key moves the focus into it.</summary>
    public bool ListHidden { get; init; }

    /// <summary>The side pane is hidden (Ctrl+Alt+B): h, l and F6 skip it; Ctrl+Tab shows it.</summary>
    public bool SideHidden { get; init; }

    /// <summary>
    /// The page has no list (<see cref="IPanePage.HasList"/>: Settings): it is all detail pane, laid out as a page whose
    /// list is hidden, with no Ctrl+B. While it has the focus only the side pane's keys are the router's (l, F6, Ctrl+Tab,
    /// Ctrl+W, Ctrl+Alt+B); every other key stays the page's own controls'. In the side pane every key means what it does on
    /// any page, and Esc, h and F6 come back to the page.
    /// </summary>
    public bool NoList { get; init; }

    /// <summary>How many views the page has (<see cref="IPanePage.Views"/>): Ctrl+1 to Ctrl+3 choose one; 0 without.</summary>
    public int ViewCount { get; init; }

    /// <summary>How many choices of projects the page has (<see cref="IPanePage.ProjectChoices"/>): Alt+1 and up choose one; 0 without.</summary>
    public int ProjectChoices { get; init; }

    /// <summary>A full-page diff covers the page (<see cref="PaneFocus.IsExpanded"/>): the page's project is not chosen under it.</summary>
    public bool IsExpanded { get; init; }

    /// <summary>
    /// A side tab's item has the main area (<see cref="PaneFocus.Main"/>): what going back shows (<c>Sprints</c>). The
    /// subject, kind and kinds are the item's then, and the page's selection is one of the side pane's tabs. Null: the
    /// normal layout.
    /// </summary>
    public string? BackTo { get; init; }
}

/// <summary>The side pane's keys now.</summary>
/// <param name="Subject">The active tab's item as the slice names it (<c>Task 4150</c>).</param>
/// <param name="Kind">The active tab's kind and its keys, or null when its kind maps none.</param>
/// <param name="Kinds">Every kind a tab can be, so a key of another kind is refused with a notice.</param>
/// <param name="ReturnTo">Where Esc goes from the side pane: the pane it was entered from (<see cref="PaneFocus.SideReturn"/>).</param>
public sealed record SideKeyMap(string Subject, KeyKind? Kind, IReadOnlyList<KeyKind> Kinds, Pane ReturnTo = Pane.Detail)
{
    /// <summary>
    /// A narrow window: the side pane takes the detail pane's place and the list's selection is its first tab (Ctrl+Tab
    /// goes round it too; Ctrl+W on it is refused).
    /// </summary>
    public bool Stage { get; init; }

    /// <summary>The tab shown is the page's selection, beside the item in the main area: it cannot be closed.</summary>
    public bool IsSelection { get; init; }

    /// <summary>
    /// The selection shown is a page without a list (Settings): its own controls keep every key but those that move
    /// between the panes, as they do in the normal layout.
    /// </summary>
    public bool KeepsKeys { get; init; }
}

/// <summary>
/// The key router of a page with a list and a detail pane, and the window's side pane beside them: every key is asked of
/// the focused pane only, and never falls through to another pane. The list and the detail pane share one subject, the
/// selection; the side pane's subject is its active tab. j/k, the arrows, Enter, Esc, h and l mean what the focused pane
/// makes of them:
/// <list type="table">
/// <item><term>j / k, Down / Up</term><description>list: move the selection; detail, side: move the link cursor</description></item>
/// <item><term>Alt+Up, Alt+Down, Alt+Home, Alt+End</term><description>list, detail: the selected row one place up or down, or
/// to the top or bottom, where the page orders its rows (<see cref="IPanePage.MoveRow"/>: the Backlog view)</description></item>
/// <item><term>Enter</term><description>list: focus the detail pane; detail, side: open the link under the cursor</description></item>
/// <item><term>Shift+Enter</term><description>detail, side: open the link under the cursor in the browser</description></item>
/// <item><term>Left / Right</term><description>detail, side: collapse / expand the row under the cursor when the links are a tree (the
/// file tree); list: close / open the selected story where the list folds (the Backlog view); otherwise left to the focused
/// control (a diff scrolls sideways, a tab bar moves)</description></item>
/// <item><term>Esc</term><description>detail: back to the list; side: back to the pane it was entered from (in the list, Esc is left to the window);
/// in a pane whose links take it back (an open file diff), that closes first and the focus stays</description></item>
/// <item><term>h / l</term><description>the pane to the left / right (list, detail, side; no wrap)</description></item>
/// <item><term>F6, Shift+F6</term><description>the next / previous pane, round (list, detail while something is selected, side while it has a tab)</description></item>
/// <item><term>Ctrl+Tab, Ctrl+PageDown / Ctrl+Shift+Tab, Ctrl+PageUp</term><description>any pane: the side pane's next / previous tab, focused
/// (narrow window: the list's selection is the first tab of the round, and landing on it focuses the detail pane)</description></item>
/// <item><term>Ctrl+W</term><description>side: close its tab; elsewhere, while it has a tab, refused with a notice (narrow window: the
/// selection's tab cannot be closed)</description></item>
/// <item><term>Ctrl+C, Ctrl+Shift+C</term><description>copy the focused subject's id or link (selected text first)</description></item>
/// <item><term>Ctrl+B</term><description>any pane: hide or show the list (hiding it while focused moves the focus, see <see cref="FocusAfterHide"/>)</description></item>
/// <item><term>Ctrl+Alt+B</term><description>any pane: hide or show the side pane while it has a tab (refused with a notice without one)</description></item>
/// <item><term>Shift+Z</term><description>any pane: the side pane's shown tab to the main area; in the item there, or on the page's
/// selection beside it: back (refused with a notice without a tab, or with the side pane hidden)</description></item>
/// <item><term>Ctrl+1, Ctrl+2, Ctrl+3</term><description>any pane: the page's first, second or third view, where it has that
/// many (<see cref="PaneKeyMap.ViewCount"/>); elsewhere not the router's</description></item>
/// <item><term>Alt+1 to Alt+5</term><description>any pane: all projects, or only the first, second … one, where the page shows
/// several (<see cref="PaneKeyMap.ProjectChoices"/>); elsewhere not the router's</description></item>
/// <item><term>every other key</term><description>the focused subject's kind (O, A, T, R, 1–4, Shift+J, …); a key of
/// another kind only is refused with a notice</description></item>
/// </list>
/// A hidden pane never takes the focus: h, l and F6 skip it, Esc or h from the detail pane with the list hidden is refused
/// with a notice naming Ctrl+B (l with the side pane hidden names Ctrl+Alt+B), and Ctrl+Tab shows a hidden side pane.
/// A page without a list (<see cref="PaneKeyMap.NoList"/>: Settings) routes only the side pane's keys while it has the
/// focus (l, F6, Ctrl+Tab, Ctrl+W, Ctrl+Alt+B), and only while the side pane has a tab; its own controls keep the rest,
/// and it has no Ctrl+B.
/// While an item has the main area (<see cref="PaneKeyMap.BackTo"/>) it is the detail pane: Esc there goes back one step,
/// Ctrl+W goes back and closes it, h and Ctrl+B are refused with the reason, and the page has no view keys.
/// Text boxes, the palette and dialogs keep their keys (Ctrl+B excepted, see <c>ListKeyboard.HandleKey</c>): the views do
/// not ask the router for them. Pure: tests call it.
/// </summary>
public static class PaneKeys
{
    /// <summary>
    /// The name an Esc route carries: before the focus moves, the pane's links may take it back (<see cref="IPaneLinks.Back"/>:
    /// an open diff closes, and the focus stays).
    /// </summary>
    public const string BackName = "back";

    /// <summary>The name Shift+Enter's route carries: the link opens in the browser (<see cref="IPaneLinks.OpenCurrentInBrowser"/>).</summary>
    public const string BrowserName = "browser";

    /// <summary>A <see cref="KeyRouteKind.MoveSelection"/> of the arrows, which goes by lines (<see cref="IPanePage.MoveLine"/>).</summary>
    public const string LineName = "line";

    /// <summary>What <paramref name="key"/> does with <paramref name="focused"/> focused.</summary>
    public static KeyRoute Route(Pane focused, Key key, KeyModifiers modifiers, PaneKeyMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var selected = map.Subject is not null;
        var side = map.Side;
        if (focused == Pane.Side && side is null)
        {
            // The side pane lost its last tab under the key: nothing to act on, and nothing falls through.
            return KeyRoute.None;
        }

        if (ViewFor(key, modifiers) is var view and not 0)
        {
            return view <= map.ViewCount ? new KeyRoute(KeyRouteKind.ChooseView, Delta: view) : KeyRoute.None;
        }

        if (ProjectFor(key, modifiers) is var project and not 0)
        {
            return project > map.ProjectChoices ? KeyRoute.None
                : map.IsExpanded ? new KeyRoute(KeyRouteKind.Refused, Notice: $"Alt+{project} chooses the page's project, and a diff has the full page: Z leaves it.")
                : map.BackTo is null ? new KeyRoute(KeyRouteKind.ChooseProject, Delta: project)
                : new KeyRoute(KeyRouteKind.Refused, Notice: $"Alt+{project} chooses the page's project, and {map.Subject} has the main area: Esc there goes back to {map.BackTo}.");
        }

        var inSide = focused == Pane.Side;
        var subject = inSide ? side!.Subject : map.Subject;
        if (map.NoList && !inSide && (side is null || !IsSidePaneKey(key, modifiers)))
        {
            // A page without a list keeps its own keys (its tab bar, buttons and fields); only the side pane's are routed,
            // and none while nothing is open beside it (Ctrl+Alt+B too: its notice would go to a footer that is hidden).
            return KeyRoute.None;
        }

        var inMain = map.BackTo is not null && !inSide;
        if (inSide && side!.KeepsKeys && !IsSidePaneKey(key, modifiers) && (key, modifiers) is not ((Key.Escape or Key.H, KeyModifiers.None) or (Key.B, KeyModifiers.Control)))
        {
            return KeyRoute.None;
        }

        if ((key, modifiers) == (Key.Z, KeyModifiers.Shift))
        {
            return inMain || (inSide && side!.IsSelection) ? new KeyRoute(KeyRouteKind.ToggleMain)
                : side is null ? new KeyRoute(KeyRouteKind.Refused, Notice: "Shift+Z moves the side pane's tab to the main area: nothing is open beside.")
                : map.SideHidden ? new KeyRoute(KeyRouteKind.Refused, Notice: $"Shift+Z moves the side pane's tab ({side.Subject}) to the main area, and the side pane is hidden: Ctrl+Alt+B shows it.")
                : side.Stage && !inSide ? new KeyRoute(KeyRouteKind.Refused, Notice: $"Shift+Z moves an item's tab to the main area, not the selection's: Ctrl+Tab or l goes to {side.Subject}.")
                : new KeyRoute(KeyRouteKind.ToggleMain);
        }

        if (CopyFor(key, modifiers) is { } copy)
        {
            return subject is not null ? new KeyRoute(KeyRouteKind.Copy, Name: copy) : KeyRoute.None;
        }

        if (TabMoveFor(key, modifiers) is var tabs and not 0)
        {
            return side is not null ? new KeyRoute(KeyRouteKind.MoveTab, Delta: tabs) : KeyRoute.None;
        }

        if ((key, modifiers) == (Key.W, KeyModifiers.Control))
        {
            return inSide && side!.IsSelection ? new KeyRoute(KeyRouteKind.Refused, Notice: $"Ctrl+W does nothing on the selection's tab ({side.Subject}): it shows the list's selection and stays.")
                : inSide || inMain ? new KeyRoute(KeyRouteKind.CloseTab)
                : side is not null && map.SideHidden ? new KeyRoute(KeyRouteKind.Refused, Notice: $"Ctrl+W closes the side pane's tab ({side.Subject}), and the side pane is hidden: Ctrl+Alt+B shows it.")
                : side is { Stage: true } ? new KeyRoute(KeyRouteKind.Refused, Notice: $"Ctrl+W does nothing on the selection's tab ({map.Subject ?? "nothing selected"}): it shows the list's selection and stays. Ctrl+Tab or l goes to {side.Subject}.")
                : side is not null ? new KeyRoute(KeyRouteKind.Refused, Notice: $"Ctrl+W closes the side pane's tab ({side.Subject}): l or F6 goes there first.")
                : KeyRoute.None;
        }

        var hasSide = side is not null;
        var listHidden = map.ListHidden || map.NoList || map.BackTo is not null;
        var sideShown = hasSide && !map.SideHidden;
        if ((key, modifiers) == (Key.B, KeyModifiers.Control))
        {
            if (map.BackTo is { } page)
            {
                return new KeyRoute(KeyRouteKind.Refused, Notice: $"Ctrl+B does nothing here: {map.Subject} has the main area. Going back (Esc) shows {page} with its list.");
            }

            if (map.NoList)
            {
                return KeyRoute.None;
            }

            return new KeyRoute(
                KeyRouteKind.ToggleList,
                Pane: listHidden ? focused : FocusAfterHide(Pane.List, focused, selected, hasSide, listHidden, map.SideHidden, side?.ReturnTo ?? Pane.Detail));
        }

        if ((key, modifiers) == (Key.B, KeyModifiers.Control | KeyModifiers.Alt))
        {
            return !hasSide ? new KeyRoute(KeyRouteKind.Refused, Notice: "Ctrl+Alt+B hides or shows the side pane: nothing is open beside.")
                : new KeyRoute(
                    KeyRouteKind.ToggleSide,
                    Pane: map.SideHidden ? focused : FocusAfterHide(Pane.Side, focused, selected, hasSide, listHidden, map.SideHidden, side!.ReturnTo));
        }

        if (RowMoveFor(key, modifiers) is var place and not 0 && !inSide)
        {
            return new KeyRoute(KeyRouteKind.MoveRow, Delta: place);
        }

        if (MoveFor(key, modifiers) is var delta and not 0)
        {
            return focused == Pane.List
                ? new KeyRoute(KeyRouteKind.MoveSelection, Delta: delta, Name: key is Key.Up or Key.Down ? LineName : null)
                : new KeyRoute(KeyRouteKind.MoveLink, Delta: delta);
        }

        if (FoldFor(key, modifiers) is var fold and not 0)
        {
            return new KeyRoute(focused == Pane.List ? KeyRouteKind.FoldRow : KeyRouteKind.FoldLink, Delta: fold);
        }

        switch (key, modifiers)
        {
            case (Key.Enter, KeyModifiers.None):
                return focused != Pane.List ? new KeyRoute(KeyRouteKind.OpenLink)
                    : selected ? Focus(Pane.Detail) : KeyRoute.None;
            case (Key.Enter, KeyModifiers.Shift):
                return focused != Pane.List ? new KeyRoute(KeyRouteKind.OpenLink, Name: BrowserName) : KeyRoute.None;
            case (Key.Escape, KeyModifiers.None):
                return focused switch
                {
                    // The list hidden: Esc stays (an open diff still closes first) and says how to bring the list back.
                    Pane.Detail => inMain ? new KeyRoute(KeyRouteKind.BackFromMain, Name: BackName)
                        : map.NoList ? KeyRoute.None
                        : listHidden ? Focus(Pane.Detail) with { Name = BackName, Notice = ListHiddenNotice("Esc") }
                        : Focus(Pane.List) with { Name = BackName },
                    Pane.Side => Focus(SideBack(side!.ReturnTo, selected, listHidden)) with { Name = BackName },
                    Pane.List => KeyRoute.None,
                };
            case (Key.H, KeyModifiers.None):
                return focused switch
                {
                    Pane.Detail => inMain ? new KeyRoute(KeyRouteKind.Refused, Notice: $"h does nothing here: {map.Subject} has the main area and nothing is left of it. Esc goes back to {map.BackTo}.")
                        : listHidden ? new KeyRoute(KeyRouteKind.Refused, Notice: ListHiddenNotice("h"))
                        : Focus(Pane.List),
                    Pane.Side => Focus(selected || listHidden ? Pane.Detail : Pane.List),
                    Pane.List => KeyRoute.None,
                };
            case (Key.L, KeyModifiers.None):
                return focused switch
                {
                    Pane.List => selected ? Focus(Pane.Detail) : sideShown ? Focus(Pane.Side) : KeyRoute.None,
                    Pane.Detail => sideShown ? Focus(Pane.Side)
                        : hasSide ? new KeyRoute(KeyRouteKind.Refused, Notice: $"The side pane is hidden ({side!.Subject} stays open in it): Ctrl+Alt+B shows it.")
                        : KeyRoute.None,
                    Pane.Side => KeyRoute.None,
                };
            case (Key.F6, KeyModifiers.None or KeyModifiers.Shift):
                return Cycle(focused, modifiers == KeyModifiers.Shift ? -1 : 1, selected || listHidden, sideShown, listHidden);
        }

        if (subject is null)
        {
            return KeyRoute.None;
        }

        var kind = inSide ? side!.Kind : map.Kind;
        if (kind?.ActionFor(key, modifiers) is { } action)
        {
            return focused == Pane.List && kind.ListNotice?.Invoke(action) is { } listNotice
                ? new KeyRoute(KeyRouteKind.Refused, Notice: listNotice)
                : new KeyRoute(KeyRouteKind.Action, Name: action);
        }

        var kinds = inSide ? side!.Kinds : map.Kinds;
        if (kinds.FirstOrDefault(k => !ReferenceEquals(k, kind) && k.ActionFor(key, modifiers) is not null) is not { } other)
        {
            return KeyRoute.None;
        }

        var notice = inSide
            ? $"{KeyText(key, modifiers)} does nothing on {subject}: it is a {other.Name} key. Keys act on the side pane's tab only; Esc goes back."
            : inMain ? $"{KeyText(key, modifiers)} does nothing on {subject}: it is a {other.Name} key. Keys act on the item in the main area only."
            : $"{KeyText(key, modifiers)} does nothing on {subject}: it is a {other.Name} key. Keys act on the selection only.";
        return new KeyRoute(KeyRouteKind.Refused, Notice: notice);
    }

    /// <summary>
    /// Does what <paramref name="route"/> says on <paramref name="page"/> (the focused subject's: the page for the list and
    /// the detail pane, the side pane for its tab); returns whether the key was used, and the row the selection moved to
    /// (for the view to focus). Copy is the view's (selected text comes first). Every key clears the last notice; a
    /// refused one, a link move without links or Enter without a link sets a new one.
    /// </summary>
    public static bool Apply(KeyRoute route, IPanePage page, out object? movedTo)
    {
        ArgumentNullException.ThrowIfNull(page);
        movedTo = null;
        var panes = page.Panes;
        if (route.Kind == KeyRouteKind.None)
        {
            return false;
        }

        if (route.Kind == KeyRouteKind.FoldRow)
        {
            // Only a list that folds takes them; anywhere else Left and Right stay the list's (and clear no notice).
            if (!page.FoldSelection(route.Delta))
            {
                return false;
            }

            movedTo = page.Subject;
            panes.Notice = null;
            return true;
        }

        if (route.Kind == KeyRouteKind.MoveRow)
        {
            var before = panes.Notice;
            panes.Notice = null;
            if (!page.MoveRow(route.Delta))
            {
                panes.Notice = before;
                return false;
            }

            // From the list the keyboard stays on the row where it went; from the detail pane it stays there.
            movedTo = panes.Focused == Pane.List ? page.Subject : null;
            return true;
        }

        if (route.Kind == KeyRouteKind.FoldLink)
        {
            // Only a tree's links fold; anywhere else Left and Right stay the focused control's (and clear no notice).
            if (page.Links?.Fold(route.Delta) != true)
            {
                return false;
            }

            panes.Notice = null;
            return true;
        }

        panes.Notice = null;
        var where = panes.Focused == Pane.Side ? "side pane's tab" : panes.IsItemInMain ? "main area" : "detail pane";
        switch (route.Kind)
        {
            case KeyRouteKind.MoveSelection:
                movedTo = route.Name == LineName ? page.MoveLine(route.Delta) : page.MoveSelection(route.Delta);
                break;
            case KeyRouteKind.MoveLink:
                if (page.Links is not { Count: > 0 } links || !links.Move(route.Delta))
                {
                    panes.Notice = $"The {where} of {page.SubjectName ?? "this item"} has no links here to move between. "
                        + (panes.Focused == Pane.Side || panes.IsItemInMain ? "Esc goes back." : "h or Esc goes back to the list.");
                }

                break;
            case KeyRouteKind.OpenLink:
                if ((route.Name == BrowserName ? page.Links?.OpenCurrentInBrowser() : page.Links?.OpenCurrent()) != true)
                {
                    panes.Notice = page.Links is { Count: > 0 } rows
                        ? $"No {rows.Noun} is under the cursor: j and k move it. O opens " + (page.SubjectName ?? "the item") + " in the browser."
                        : $"Nothing to open here. O opens {page.SubjectName ?? "the item"} in the browser.";
                }

                break;
            case KeyRouteKind.FocusPane:
                if (route.Name != BackName || page.Links?.Back() != true)
                {
                    if (route.Notice is not null && route.Pane == panes.Focused)
                    {
                        // A move to the pane it is in (Esc with the list hidden): says why it stays.
                        panes.Notice = route.Notice;
                    }
                    else
                    {
                        panes.Focus(route.Pane);
                    }
                }

                break;
            case KeyRouteKind.MoveTab:
                if (panes.IsSideHidden && panes.Side?.Keys is not null)
                {
                    // The user asked for a tab: the hidden side pane shows again on the tab it showed.
                    panes.SetSideHidden(false, panes.Focused);
                    panes.Focus(Pane.Side);
                }
                else if (panes.Side?.MoveTab(route.Delta) is { } to)
                {
                    panes.Focus(to);
                }

                break;
            case KeyRouteKind.ChooseView:
                page.Views?.Choose(route.Delta);
                break;
            case KeyRouteKind.ChooseProject:
                page.ChooseProject(route.Delta);
                break;
            case KeyRouteKind.ToggleList:
                panes.SetListHidden(!panes.IsListHidden, route.Pane);
                break;
            case KeyRouteKind.ToggleSide:
                panes.SetSideHidden(!panes.IsSideHidden, route.Pane);
                break;
            case KeyRouteKind.ToggleMain:
                panes.Side?.ToggleMain();
                break;
            case KeyRouteKind.BackFromMain:
                if (page.Links?.Back() != true)
                {
                    panes.Side?.BackFromMain();
                }

                break;
            case KeyRouteKind.CloseTab:
                panes.Side?.CloseActive();
                break;
            case KeyRouteKind.Copy:
            case KeyRouteKind.Action:
                page.StartAction(route.Name!);
                break;
            case KeyRouteKind.Refused:
                panes.Notice = route.Notice;
                break;
        }

        return true;
    }

    // The keys a page without a list leaves to the router: those that go to the side pane or act on it.
    private static bool IsSidePaneKey(Key key, KeyModifiers modifiers) =>
        TabMoveFor(key, modifiers) != 0
        || (key, modifiers) is (Key.W, KeyModifiers.Control) or (Key.B, KeyModifiers.Control | KeyModifiers.Alt) or (Key.L, KeyModifiers.None)
            or (Key.F6, KeyModifiers.None) or (Key.F6, KeyModifiers.Shift) or (Key.Z, KeyModifiers.Shift);

    /// <summary>How far a key moves a cursor (the selection or the link cursor): j or Down one on, k or Up one back, else 0.</summary>
    public static int MoveFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.J or Key.Down, KeyModifiers.None) => 1,
        (Key.K or Key.Up, KeyModifiers.None) => -1,
        _ => 0,
    };

    /// <summary>
    /// How Alt with an arrow, Home or End moves the selected row's place: one up (-1) or down (+1), to the top
    /// (<see cref="int.MinValue"/>) or the bottom (<see cref="int.MaxValue"/>), else 0.
    /// </summary>
    public static int RowMoveFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.Up, KeyModifiers.Alt) => -1,
        (Key.Down, KeyModifiers.Alt) => 1,
        (Key.Home, KeyModifiers.Alt) => int.MinValue,
        (Key.End, KeyModifiers.Alt) => int.MaxValue,
        _ => 0,
    };

    /// <summary>Left folds (-1), Right unfolds (+1) the link under the cursor in a tree of links, else 0.</summary>
    public static int FoldFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.Left, KeyModifiers.None) => -1,
        (Key.Right, KeyModifiers.None) => 1,
        _ => 0,
    };

    /// <summary>
    /// How far a key moves between the side pane's tabs: Ctrl+Tab or Ctrl+PageDown one on, Ctrl+Shift+Tab or Ctrl+PageUp one
    /// back (a browser's keys), else 0.
    /// </summary>
    public static int TabMoveFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.Tab, KeyModifiers.Control) or (Key.PageDown, KeyModifiers.Control) => 1,
        (Key.Tab, KeyModifiers.Control | KeyModifiers.Shift) or (Key.PageUp, KeyModifiers.Control) => -1,
        _ => 0,
    };

    /// <summary>The view a key chooses: Ctrl+1, Ctrl+2 or Ctrl+3 (also on the number pad), else 0.</summary>
    public static int ViewFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.D1 or Key.NumPad1, KeyModifiers.Control) => 1,
        (Key.D2 or Key.NumPad2, KeyModifiers.Control) => 2,
        (Key.D3 or Key.NumPad3, KeyModifiers.Control) => 3,
        _ => 0,
    };

    /// <summary>
    /// The choice of projects a key makes, from 1: Alt with a digit of the row above the letters, and nothing else held.
    /// AltGr is Ctrl and Alt, and types (@ is AltGr+2 on a Swedish keyboard); Alt with the number pad types a character by
    /// its number.
    /// </summary>
    public static int ProjectFor(Key key, KeyModifiers modifiers) =>
        modifiers == KeyModifiers.Alt && key is >= Key.D1 and <= Key.D5 ? key - Key.D0 : 0;

    /// <summary>The copy action a key starts: Ctrl+C copies the id, Ctrl+Shift+C the link; else null.</summary>
    public static string? CopyFor(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.C, KeyModifiers.Control) => CopyActions.IdName,
        (Key.C, KeyModifiers.Control | KeyModifiers.Shift) => CopyActions.LinkName,
        _ => null,
    };

    /// <summary>A key as the notices write it: <c>T</c>, <c>Shift+X</c>, <c>2</c>.</summary>
    public static string KeyText(Key key, KeyModifiers modifiers)
    {
        var name = key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            >= Key.NumPad0 and <= Key.NumPad9 => ((int)(key - Key.NumPad0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => key.ToString(),
        };
        var prefix = (modifiers.HasFlag(KeyModifiers.Control) ? "Ctrl+" : string.Empty)
            + (modifiers.HasFlag(KeyModifiers.Alt) ? "Alt+" : string.Empty)
            + (modifiers.HasFlag(KeyModifiers.Shift) ? "Shift+" : string.Empty);
        return prefix + name;
    }

    /// <summary>
    /// Where the focus goes when <paramref name="hiding"/> is hidden (Ctrl+B, Ctrl+Alt+B, the palette, <c>--action</c>): it
    /// stays where it is unless it is in the pane hidden. From the list: the detail pane, or the side pane when nothing is
    /// selected and it is shown. From the side pane: where it came from (<paramref name="sideReturn"/>), as closing its
    /// last tab does (the list instead of an empty detail pane), but never into the list while it is hidden.
    /// </summary>
    public static Pane FocusAfterHide(Pane hiding, Pane focused, bool selected, bool hasSide, bool listHidden, bool sideHidden, Pane sideReturn)
    {
        if (focused != hiding)
        {
            return focused;
        }

        return hiding switch
        {
            Pane.List => selected || !hasSide || sideHidden ? Pane.Detail : Pane.Side,
            Pane.Side => SideBack(sideReturn, selected, listHidden),
            Pane.Detail => focused,
        };
    }

    // Back from the side pane: the pane it was entered from; the detail pane only while it shows something, unless the list
    // is hidden (then the detail pane anyway).
    private static Pane SideBack(Pane sideReturn, bool selected, bool listHidden)
    {
        var back = sideReturn == Pane.Detail && !selected ? Pane.List : sideReturn;
        return back == Pane.Side || (back == Pane.List && listHidden) ? (listHidden ? Pane.Detail : Pane.List) : back;
    }

    private static string ListHiddenNotice(string key) => $"{key} does nothing here: the list is hidden. Ctrl+B shows it.";

    // F6 and Shift+F6 go round the panes that can take the focus: the list unless hidden, the detail pane while something
    // is selected (always while the list is hidden), the side pane while it has a tab and is shown.
    private static KeyRoute Cycle(Pane focused, int step, bool selected, bool hasSide, bool listHidden)
    {
        var panes = new List<Pane>();
        if (!listHidden)
        {
            panes.Add(Pane.List);
        }

        if (selected)
        {
            panes.Add(Pane.Detail);
        }

        if (hasSide)
        {
            panes.Add(Pane.Side);
        }

        var at = panes.IndexOf(focused);
        if (at < 0)
        {
            // A pane with nothing in it any more (the detail pane once nothing is selected): back to the first pane shown.
            return panes[0] == focused ? KeyRoute.None : Focus(panes[0]);
        }

        if (panes.Count < 2)
        {
            return KeyRoute.None;
        }

        var next = panes[(at + step + panes.Count) % panes.Count];
        return next == focused ? KeyRoute.None : Focus(next);
    }

    private static KeyRoute Focus(Pane pane) => new(KeyRouteKind.FocusPane, Pane: pane);
}
