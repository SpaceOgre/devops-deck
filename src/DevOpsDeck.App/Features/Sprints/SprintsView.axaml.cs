using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// The Sprints page. Keys beyond the list's (the pane key router through <see cref="ListKeyboard"/>): <c>/</c> (typed, so
/// it works on any keyboard layout) or Ctrl+F focuses the filter box, and Esc there gives the keyboard back to the
/// selected row. C in the Backlog view starts a new item of the level shown.
/// </summary>
public partial class SprintsView : UserControl, IRowDragHandler
{
    private SprintsViewModel? _page;
    private BacklogBoard? _board;

    public SprintsView()
    {
        InitializeComponent();

        // Before the router: the Plan view's keys are its own.
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        ListPaneSplitter.Attach(Panes, Splitter, () => Page?.ListPane);
        ListKeyboard.Attach(
            this,
            () => Page,
            () => Page is { } page ? SprintsKeyboard.MapFor(page) : new Shared.Panes.PaneKeyMap(null, null, []),
            ListFrame,
            DetailFrame);
        AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
        RowDrag.Attach(this, [BacklogList], this);
        BacklogList.LayoutUpdated += (_, _) => PlaceDropLine();
        ListFrame.SizeChanged += (_, _) => FitFilterRow();
    }

    private int? _dragged;

    bool IRowDragHandler.CanStart(object item) =>
        Page is { IsBacklogView: true } page && item is WorkItemRowViewModel row && page.Backlog.ReorderOffReason(row) is null;

    void IRowDragHandler.Refused(object item)
    {
        if (Page is { IsBacklogView: true } page && item is WorkItemRowViewModel row)
        {
            page.Panes.Notice = page.Backlog.ReorderOffReason(row);
        }
    }

    RowDragCard? IRowDragHandler.Start(object item)
    {
        _dragged = null;
        if (Page is not { IsBacklogView: true } page || item is not WorkItemRowViewModel row)
        {
            return null;
        }

        page.Panes.Notice = null;
        _dragged = row.Id;
        page.Detail.Selection.SelectRow(row);
        return new RowDragCard(row.Title, row.IconKey, row.TypeColour);
    }

    RowDropKind IRowDragHandler.Over(ListBox list, object overItem, bool lowerHalf)
    {
        if (Page is not { } page || _dragged is not { } dragged)
        {
            return RowDropKind.None;
        }

        var row = overItem as WorkItemRowViewModel;
        page.Backlog.Drop = row is null ? null : page.Backlog.DropAt(dragged, row.Id, lowerHalf);
        return page.Backlog.Drop is not null ? RowDropKind.Reorder
            : row is not null && page.Backlog.IsInGroupOf(dragged, row.Id) ? RowDropKind.Unchanged
            : RowDropKind.None;
    }

    RowDropKind IRowDragHandler.Outside()
    {
        if (Page is { } page)
        {
            page.Backlog.Drop = null;
        }

        return RowDropKind.None;
    }

    void IRowDragHandler.Drop()
    {
        _dragged = null;
        if (Page is { Backlog.Drop: { } drop } page)
        {
            page.Panes.Notice = page.Backlog.DropStory(drop);
            if (page.Detail.Selected is { } row)
            {
                ListKeyboard.FocusRow(this, row);
            }
        }
    }

    void IRowDragHandler.Cancel()
    {
        _dragged = null;
        if (Page is { } page)
        {
            page.Backlog.Drop = null;
        }
    }

    private void PlaceDropLine()
    {
        var drop = Page?.Backlog.Drop;
        var row = drop is null ? null : Page!.Backlog.VisibleRows().FirstOrDefault(r => r.Id == drop.LineRowId);
        RowDrag.PlaceLine(DropLine, BacklogList, row, drop?.Below == true);
    }

    private void OnBacklogChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BacklogBoard.Drop))
        {
            PlaceDropLine();
        }
    }

    private SprintsViewModel? Page => DataContext as SprintsViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _page?.FilterFocusRequested -= OnFilterFocusRequested;
        _page?.PropertyChanged -= OnPageChanged;
        _board?.PropertyChanged -= OnBacklogChanged;
        _page?.Panes.FocusMoved -= OnFocusMoved;
        _page = Page;
        _page?.Panes.FocusMoved += OnFocusMoved;
        _page?.FilterFocusRequested += OnFilterFocusRequested;
        _page?.PropertyChanged += OnPageChanged;
        WatchBoard();
        FitFilterRow();
    }

    // Each level has a board of its own.
    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SprintsViewModel.Backlog))
        {
            WatchBoard();
        }
    }

    private void WatchBoard()
    {
        _board?.PropertyChanged -= OnBacklogChanged;
        _board = _page?.Backlog;
        _board?.PropertyChanged += OnBacklogChanged;
        PlaceDropLine();
    }

    // At the list's default width the New button stands beside the filter; narrower, the filter needs the room.
    private void FitFilterRow()
    {
        if (ListFrame.Bounds.Width > 0 && this.FindResource("Size.ListPane") is double wide)
        {
            Page?.Levels.IsWide = ListFrame.Bounds.Width >= wide;
        }
    }

    // The Plan view's "detail pane" is its two sides: the keys go to the selected row.
    private void OnFocusMoved(object? sender, Shared.Panes.Pane pane)
    {
        if (pane != Shared.Panes.Pane.Side && Page is { IsPlanView: true })
        {
            Dispatcher.UIThread.Post(Plan.FocusRows, DispatcherPriority.Background);
        }
    }

    // The palette closes first; focus the box once it has.
    private void OnFilterFocusRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(FocusSearch, DispatcherPriority.Input);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Page is { IsPlanView: true })
        {
            Plan.HandleKey(e);
            if (e.Handled)
            {
                return;
            }
        }

        // C: a new item, in the Backlog view only, never while something is typed (the filter box, a picker).
        if (e.Key == Key.C && e.KeyModifiers == KeyModifiers.None && e.Source is not TextBox && Page is { IsBacklogView: true } page)
        {
            page.StartAction(NewStory.ActionName);
            e.Handled = true;
        }
        else if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            FocusSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && ReferenceEquals(e.Source, SearchBox))
        {
            if (Page?.Detail.Selection.Selected is { } row)
            {
                ListKeyboard.FocusRow(this, row);
            }
            else
            {
                Focus();
            }

            e.Handled = true;
        }
    }

    // "/" is typed text, not a key: on many layouts it needs Shift (Swedish: Shift+7), so it is read as text input.
    private void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (e.Text == "/" && e.Source is not TextBox)
        {
            FocusSearch();
            e.Handled = true;
        }
    }

    private void FocusSearch()
    {
        if (Page is { IsPlanView: true })
        {
            Plan.FocusSearch();
            return;
        }

        SearchBox.Focus(NavigationMethod.Tab);
        SearchBox.SelectAll();
    }
}
