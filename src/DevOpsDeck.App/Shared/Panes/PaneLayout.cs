namespace DevOpsDeck.App.Shared.Panes;

/// <summary>How the panes of a page with a list and a detail pane share the window.</summary>
public enum PaneMode
{
    /// <summary>
    /// No side pane shown (no tab, or the side pane hidden with Ctrl+Alt+B): the list and the detail pane, as before the
    /// side pane; with the list hidden (Ctrl+B) the detail pane alone.
    /// </summary>
    TwoColumns,

    /// <summary>Wide enough for every pane shown: list (unless hidden), detail pane and side pane side by side.</summary>
    Wide,

    /// <summary>
    /// Too narrow for three columns (below <see cref="PaneLimits.WideFrom"/>): two columns, the list and the stage. The
    /// stage is the detail pane's place, with the side pane's strip on top whose first tab is the list's selection; it
    /// shows the detail pane under the strip while the list or the detail pane has the focus, and the side pane's active
    /// item tab over it while the side pane has the focus. The saved side pane width is not used (nor changed).
    /// </summary>
    Narrow,
}

/// <summary>The widths <see cref="PaneLayout.Compute"/> gives, in pixels; the dividers are not included.</summary>
/// <param name="Mode">How the panes are laid out.</param>
/// <param name="List">The list pane: 0 while it is hidden.</param>
/// <param name="Detail">The detail pane.</param>
/// <param name="Side">The side pane: 0 in two columns (also while it is hidden), the stage's width in a narrow window (the detail pane's).</param>
public readonly record struct PaneWidths(PaneMode Mode, double List, double Detail, double Side);

/// <summary>The minimums the rule keeps, from the tokens (<c>Size.ListPane.Min</c>, <c>Size.DetailPane.Min</c>, <c>Size.SidePane.Min</c>, <c>Size.Splitter</c>).</summary>
/// <param name="ListMin">The list pane's minimum.</param>
/// <param name="DetailMin">The detail pane's minimum.</param>
/// <param name="SideMin">The side pane's minimum.</param>
/// <param name="Splitter">A divider's width.</param>
public readonly record struct PaneLimits(double ListMin, double DetailMin, double SideMin, double Splitter)
{
    /// <summary>The design's values: list 360, detail 480, side 400, dividers 4.</summary>
    public static PaneLimits Default { get; } = new(360, 480, 400, 4);

    /// <summary>The narrowest page area that holds all three panes at their minimums (1248; a 1296 px window with the rail).</summary>
    public double WideFrom => ListMin + DetailMin + SideMin + (2 * Splitter);

    /// <summary>The narrowest page area that holds the detail pane and the side pane at their minimums, the list hidden (884; a 932 px window).</summary>
    public double WideWithoutListFrom => DetailMin + SideMin + Splitter;
}

/// <summary>Where a part of the window is drawn while an item has the main area (<see cref="PaneLayout.Place"/>).</summary>
public enum PanePlace
{
    /// <summary>Not drawn (kept as it is).</summary>
    Hidden,

    /// <summary>In the page area.</summary>
    Main,

    /// <summary>In the side pane's column.</summary>
    Side,
}

/// <summary>What is drawn where while an item has the main area.</summary>
/// <param name="Item">The item.</param>
/// <param name="Page">The page, its list hidden: its detail pane under the strip while the selection's tab is shown.</param>
/// <param name="Strip">The side pane: its strip, over the whole place with <paramref name="IsStripOnly"/> false.</param>
/// <param name="IsStripOnly">Only the strip: the item or the page shows under it.</param>
public readonly record struct MainPlaces(PanePlace Item, PanePlace Page, PanePlace Strip, bool IsStripOnly);

/// <summary>
/// The column widths of a page with a list and a detail pane and the window's side pane:
/// the user's saved widths (<c>listPaneWidth</c>, <c>sidePaneWidth</c>) where they fit; as the window narrows the list
/// gives way first (to its minimum), then the side pane (to its minimum), then the detail pane, which the user works in,
/// keeps its minimum; below <see cref="PaneLimits.WideFrom"/> the layout is <see cref="PaneMode.Narrow"/>. Pure: the
/// shell applies <see cref="Compute"/>'s side width, and a page applies <see cref="ListWidth"/> to the room the shell
/// leaves it, which gives the same list width.
/// </summary>
public static class PaneLayout
{
    /// <summary>The widths for a page area <paramref name="available"/> wide (the window less the rail).</summary>
    /// <param name="available">The page area's width, the side pane included.</param>
    /// <param name="savedList">The list's saved (or default) width.</param>
    /// <param name="savedSide">The side pane's saved (or default) width.</param>
    /// <param name="hasSide">Whether the side pane has a tab to show.</param>
    /// <param name="limits">The minimums.</param>
    /// <param name="listHidden">
    /// The list is hidden (Ctrl+B): it gets 0 and its divider goes, the detail pane (and the side pane) take its width,
    /// and wide or narrow is decided from the detail pane and the side pane alone (<see cref="PaneLimits.WideWithoutListFrom"/>).
    /// </param>
    /// <param name="sideHidden">The side pane is hidden (Ctrl+Alt+B): laid out as if it had no tab (its tabs are kept).</param>
    public static PaneWidths Compute(
        double available, double savedList, double savedSide, bool hasSide, PaneLimits limits, bool listHidden = false, bool sideHidden = false)
    {
        available = Math.Max(0, available);
        var showsSide = hasSide && !sideHidden;
        if (listHidden)
        {
            if (!showsSide)
            {
                return new PaneWidths(PaneMode.TwoColumns, 0, available, 0);
            }

            if (available < limits.WideWithoutListFrom)
            {
                // The stage takes the whole page.
                return new PaneWidths(PaneMode.Narrow, 0, available, available);
            }

            var alone = SideWidth(available, savedSide, limits, listHidden: true);
            return new PaneWidths(PaneMode.Wide, 0, available - limits.Splitter - alone, alone);
        }

        if (!showsSide)
        {
            var list = ListWidth(available, savedList, limits);
            return new PaneWidths(PaneMode.TwoColumns, list, Math.Max(0, available - limits.Splitter - list), 0);
        }

        if (available < limits.WideFrom)
        {
            var list = ListWidth(available, savedList, limits);
            var stage = Math.Max(0, available - limits.Splitter - list);
            return new PaneWidths(PaneMode.Narrow, list, stage, stage);
        }

        var side = SideWidth(available, savedSide, limits);
        var page = available - limits.Splitter - side;
        var shownList = ListWidth(page, savedList, limits);
        return new PaneWidths(PaneMode.Wide, shownList, page - limits.Splitter - shownList, side);
    }

    /// <summary>
    /// Where the item in the main area, the page and the side pane are drawn. Wide: the item in the page area, beside it
    /// the side pane, or its strip with the page's detail pane under it. Narrow: one of them at a time in the page area, all
    /// under the strip. Without a side pane shown: the item alone.
    /// </summary>
    /// <param name="mode">How the panes are laid out (<see cref="Compute"/> with the list hidden).</param>
    /// <param name="showsSelection">The side pane shows the page's selection.</param>
    /// <param name="showsTab">The side pane shows an item's tab.</param>
    public static MainPlaces Place(PaneMode mode, bool showsSelection, bool showsTab) => mode switch
    {
        PaneMode.Wide => new MainPlaces(PanePlace.Main, showsSelection ? PanePlace.Side : PanePlace.Hidden, PanePlace.Side, !showsTab),
        PaneMode.Narrow => new MainPlaces(
            showsSelection || showsTab ? PanePlace.Hidden : PanePlace.Main,
            showsSelection ? PanePlace.Main : PanePlace.Hidden,
            PanePlace.Main,
            !showsTab),
        PaneMode.TwoColumns => new MainPlaces(PanePlace.Main, PanePlace.Hidden, PanePlace.Hidden, false),
    };

    /// <summary>
    /// The list's width in a page area <paramref name="page"/> wide (the side pane left out): the saved width, less what
    /// the detail pane needs for its minimum, never under the list's minimum.
    /// </summary>
    public static double ListWidth(double page, double savedList, PaneLimits limits) =>
        Math.Max(limits.ListMin, Math.Min(savedList, page - limits.Splitter - limits.DetailMin));

    /// <summary>
    /// The widest the side pane may be in a wide page area <paramref name="available"/> wide: the list and the detail pane
    /// at their minimums (the detail pane alone while the list is hidden).
    /// </summary>
    public static double SideMax(double available, PaneLimits limits, bool listHidden = false) => listHidden
        ? Math.Max(limits.SideMin, available - limits.Splitter - limits.DetailMin)
        : Math.Max(limits.SideMin, available - (2 * limits.Splitter) - limits.ListMin - limits.DetailMin);

    /// <summary>The side pane's width in a wide page area: the saved width within its minimum and <see cref="SideMax"/>.</summary>
    public static double SideWidth(double available, double savedSide, PaneLimits limits, bool listHidden = false) =>
        Math.Clamp(savedSide, limits.SideMin, SideMax(available, limits, listHidden));
}
