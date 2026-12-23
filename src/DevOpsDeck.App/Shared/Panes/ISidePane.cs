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

    /// <summary>Closes the active tab; false without tabs.</summary>
    bool CloseActive();
}
