namespace DevOpsDeck.App.Shared.Panes;

/// <summary>
/// The window's side pane as the key router sees it (<see cref="PaneKeys"/>): whether it has a tab, the active tab's
/// subject and keys, and moving between or closing its tabs. The shell's <c>SidePaneViewModel</c> implements it; the page
/// and side pane views reach it through <see cref="PaneFocus.Side"/>. Holds no Avalonia types.
/// </summary>
public interface ISidePane
{
    /// <summary>The side pane's keys now: its active tab's subject and kind; null when it has no tab, or the page shown has no side pane.</summary>
    SideKeyMap? Keys { get; }

    /// <summary>
    /// Shows the tab <paramref name="delta"/> places on (wrapping round) and gives the pane that takes the focus: the side
    /// pane, or in a narrow window, where the list's selection is the strip's first tab, the detail pane (the list while
    /// nothing is selected) when the move lands on it. Null without tabs.
    /// </summary>
    Pane? MoveTab(int delta);

    /// <summary>
    /// Closes the active tab, or, while the item in the main area has the focus, goes back one step and closes that; false
    /// without tabs.
    /// </summary>
    bool CloseActive();

    /// <summary>The item in the main area as the router sees it, or null in the normal layout.</summary>
    IPanePage? Main => null;

    /// <summary>
    /// The router's keys while an item has the main area: the item as the selection, the side pane's shown tab (the page's
    /// selection or an item) beside it. Only asked while <see cref="Main"/> is not null.
    /// </summary>
    PaneKeyMap KeyMap();

    /// <summary>
    /// Shift+Z: moves the shown tab to the main area; while the item there or the page's selection beside it has the focus,
    /// goes back (one step from the item; to the page from its selection).
    /// </summary>
    void ToggleMain() { }

    /// <summary>Esc in the item in the main area: goes back one step.</summary>
    void BackFromMain() { }

    /// <summary>Whether <paramref name="item"/>'s tab is shown and has the focus, beside or in the main area.</summary>
    bool HasFocus(Items.ItemRef item) => false;
}
