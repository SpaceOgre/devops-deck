using Avalonia.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// The draggable divider between a page's list pane (column 0) and its detail pane: the list starts at the saved width
/// (<see cref="ListPaneWidth"/>, else <c>Size.ListPane</c>), gives way when the page is too narrow for it and the detail
/// pane's minimum (<see cref="PaneLayout.ListWidth"/>: the side pane beside, a narrow window), never under
/// <c>Size.ListPane.Min</c>, and saves the new width after a drag (which the detail pane's minimum, <c>Size.DetailPane.Min</c>,
/// limits). While the list is hidden (<see cref="PaneStage.ListHiddenProperty"/>, Ctrl+B) its frame and the divider are
/// hidden, not removed (the list keeps its rows, selection and scroll position), and the detail pane takes the width; shown
/// again it is at its saved width.
/// </summary>
public static class ListPaneSplitter
{
    /// <param name="grid">The page's grid: list, splitter, detail.</param>
    /// <param name="splitter">The splitter in its middle column.</param>
    /// <param name="width">The saved width, from the page's view model (null before it is set).</param>
    public static void Attach(Grid grid, GridSplitter splitter, Func<ListPaneWidth?> width)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(splitter);
        ArgumentNullException.ThrowIfNull(width);
        var list = grid.ColumnDefinitions[0];
        var limits = Limits(grid);
        list.MinWidth = limits.ListMin;

        void Apply()
        {
            var hidden = PaneStage.GetListHidden(grid);
            splitter.IsVisible = !hidden;
            foreach (var pane in grid.Children.Where(c => Grid.GetColumn(c) == 0 && Grid.GetColumnSpan(c) == 1))
            {
                pane.IsVisible = !hidden;
            }

            if (hidden)
            {
                list.MinWidth = 0;
                list.MaxWidth = double.PositiveInfinity;
                list.Width = new GridLength(0);
                return;
            }

            list.MinWidth = limits.ListMin;
            var saved = width()?.Value ?? Token(grid, "Size.ListPane");
            var page = grid.Bounds.Width;
            if (page <= 0)
            {
                list.Width = new GridLength(saved);
                return;
            }

            list.MaxWidth = Math.Max(limits.ListMin, page - limits.Splitter - limits.DetailMin);
            list.Width = new GridLength(PaneLayout.ListWidth(page, saved, limits));
        }

        grid.DataContextChanged += (_, _) => Apply();
        grid.SizeChanged += (_, _) => Apply();
        grid.PropertyChanged += (_, e) =>
        {
            if (e.Property == PaneStage.ListHiddenProperty)
            {
                Apply();
            }
        };
        Apply();
        splitter.DragCompleted += (_, _) => width()?.Save(list.ActualWidth);
    }

    /// <summary>The panes' minimums from the tokens (<c>Size.ListPane.Min</c>, <c>Size.DetailPane.Min</c>, <c>Size.SidePane.Min</c>, <c>Size.Splitter</c>).</summary>
    public static PaneLimits Limits(Control control) => new(
        Token(control, "Size.ListPane.Min", PaneLimits.Default.ListMin),
        Token(control, "Size.DetailPane.Min", PaneLimits.Default.DetailMin),
        Token(control, "Size.SidePane.Min", PaneLimits.Default.SideMin),
        Token(control, "Size.Splitter", PaneLimits.Default.Splitter));

    /// <summary>A size token's value, or <paramref name="fallback"/>.</summary>
    public static double Token(Control control, string key, double fallback = 0)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.TryFindResource(key, out var value) && value is double size ? size : fallback;
    }
}
