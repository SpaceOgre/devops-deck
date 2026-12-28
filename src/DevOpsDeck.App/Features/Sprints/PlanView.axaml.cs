using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// The Plan view: its two sides, their keys (Space tick, S move, H and L switch side, Right and Left open and close,
/// Alt+arrows order, Delete take back, Enter open beside), and dragging stories across, within a side and onto a name in
/// an open chooser. Narrower than two sides need, it shows the side the keys are on.
/// </summary>
public partial class PlanView : UserControl, IRowDragHandler
{
    private SprintsViewModel? _page;
    private IReadOnlyList<int> _dragged = [];
    private PlanSide? _from;
    private PlanDrop? _drop;
    private PlanChoice? _choice;
    private PlanSideView? _area;

    public PlanView()
    {
        InitializeComponent();
        RowDrag.Attach(this, [LeftSide.Stories, RightSide.Stories], this);
        AddHandler(Button.ClickEvent, OnClick);
        AddHandler(DoubleTappedEvent, OnDoubleTapped);
        Sides.SizeChanged += (_, _) => ShowSides();
    }

    private PlanBoard? Board => _page?.Plan;

    /// <summary>Gives the keyboard to the selected row of the side the keys are on.</summary>
    public void FocusRows()
    {
        ShowSides();
        if (Board is not { } board || !IsEffectivelyVisible)
        {
            return;
        }

        var view = board.ActiveSide.IsLeft ? LeftSide : RightSide;
        if (board.Selected is { } row)
        {
            ListKeyboard.FocusRow(view, row);
        }
        else
        {
            view.Stories.Focus();
        }
    }

    public void FocusSearch()
    {
        SearchBox.Focus(NavigationMethod.Tab);
        SearchBox.SelectAll();
    }

    /// <summary>A key of the Plan view, before the pane router sees it.</summary>
    public void HandleKey(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Board is not { } board || _page is not { } page || page.Panes.IsSideFocused || e.Source is TextBox)
        {
            if (e.Key == Key.Escape && ReferenceEquals(e.Source, SearchBox))
            {
                FocusRows();
                e.Handled = true;
            }

            return;
        }

        // A drop-down that has the focus keeps every key.
        if (e.Source is ComboBox or ComboBoxItem)
        {
            return;
        }

        // A held S, Space or Delete acts once, as the other action keys do.
        if (((e.Key is Key.S or Key.Space or Key.Delete && e.KeyModifiers == KeyModifiers.None && e.Source is not Button)
                || (e.Key == Key.C && e.KeyModifiers.HasFlag(KeyModifiers.Control)))
            && KeyRepeat.IsRepeat(this, e))
        {
            e.Handled = true;
            return;
        }

        // A button keeps its own Space, Enter and arrows.
        var onControl = e.Source is Button or Shared.Design.Controls.TabBarItem;
        var handled = true;
        switch (e.Key, e.KeyModifiers)
        {
            case (Key.Down or Key.J, KeyModifiers.None) when !onControl:
                board.MoveSelection(1);
                FocusRows();
                break;
            case (Key.Up or Key.K, KeyModifiers.None) when !onControl:
                board.MoveSelection(-1);
                FocusRows();
                break;
            case (Key.H, KeyModifiers.None):
                board.SwitchSide(right: false);
                FocusRows();
                break;

            // L on the right side goes on to the side pane, when there is one.
            case (Key.L, KeyModifiers.None):
                handled = board.SwitchSide(right: true);
                if (handled)
                {
                    FocusRows();
                }

                break;
            case (Key.Space, KeyModifiers.None) when !onControl:
                board.Tick(board.Selected);
                break;
            case (Key.S, KeyModifiers.None):
                board.MoveAcross();
                FocusRows();
                break;
            case (Key.Right, KeyModifiers.None) when !onControl:
                board.Fold(1);
                break;
            case (Key.Left, KeyModifiers.None) when !onControl:
                board.Fold(-1);
                FocusRows();
                break;
            case (Key.Up, KeyModifiers.Alt):
                Order(board, BacklogOrder.Up);
                break;
            case (Key.Down, KeyModifiers.Alt):
                Order(board, BacklogOrder.Down);
                break;
            case (Key.Home, KeyModifiers.Alt):
                Order(board, BacklogOrder.Top);
                break;
            case (Key.End, KeyModifiers.Alt):
                Order(board, BacklogOrder.Bottom);
                break;
            case (Key.Delete, KeyModifiers.None) when !onControl:
                handled = board.RemoveSelected();
                break;
            case (Key.Enter, KeyModifiers.None) when !onControl:
                handled = board.OpenSelected(inBrowser: false);
                break;
            case (Key.Enter, KeyModifiers.Shift) when !onControl:
            case (Key.O, KeyModifiers.None):
                handled = board.OpenSelected(inBrowser: true);
                break;
            // Text selected in the last send's report copies itself.
            case (Key.C, KeyModifiers.Control) when e.Source is not SelectableTextBlock:
                handled = board.CopySelected(link: false);
                break;
            case (Key.C, KeyModifiers.Control | KeyModifiers.Shift):
                handled = board.CopySelected(link: true);
                break;
            case (Key.Enter, KeyModifiers.Control):
                _ = board.ReviewAsync();
                break;
            case (Key.Escape, KeyModifiers.None):
                if (board.Left.IsChooserOpen || board.Right.IsChooserOpen)
                {
                    board.Left.IsChooserOpen = board.Right.IsChooserOpen = false;
                    FocusRows();
                }
                else if (board.ActiveSide.Ticked.Count > 0)
                {
                    board.ClearTicks(board.ActiveSide);
                }
                else
                {
                    handled = false;
                }

                break;
            default:
                handled = false;
                break;
        }

        e.Handled = handled;
    }

    bool IRowDragHandler.CanStart(object item) => item is PlanRow { IsStory: true } && Board is { IsSending: false };

    void IRowDragHandler.Refused(object item)
    {
        if (item is PlanRow { IsChild: true } && _page is { } page)
        {
            page.Panes.Notice = OrderReasons.ChildReason;
        }
    }

    RowDragCard? IRowDragHandler.Start(object item)
    {
        if (Board is not { } board || item is not PlanRow row || board.SideOf(row) is not { } side)
        {
            return null;
        }

        _page!.Panes.Notice = null;
        side.Selection.SelectRow(row);
        board.Activate(side);
        _from = side;
        _dragged = board.Dragged(row);
        return _dragged.Count > 1
            ? new RowDragCard($"{_dragged.Count.ToString(CultureInfo.InvariantCulture)} stories")
            : new RowDragCard(row.Item.Title, row.Item.IconKey, row.Item.TypeColour);
    }

    RowDropKind IRowDragHandler.Over(ListBox list, object overItem, bool lowerHalf)
    {
        ClearTargets();
        if (Board is not { } board || _from is not { } from || overItem is not PlanRow row)
        {
            return RowDropKind.None;
        }

        if (board.DropAt(_dragged, from, row, lowerHalf) is not { } drop)
        {
            return board.LeavesAsIs(_dragged, from, row) ? RowDropKind.Unchanged : RowDropKind.None;
        }

        _drop = drop;
        var view = drop.Side.IsLeft ? LeftSide : RightSide;
        view.Drop = drop;
        if (ReferenceEquals(drop.Side, from))
        {
            return RowDropKind.Reorder;
        }

        view.SetDropTarget(true);
        return RowDropKind.Move;
    }

    RowDropKind IRowDragHandler.Outside()
    {
        ClearTargets();
        return RowDropKind.None;
    }

    // An open chooser lies over its side's rows: only its names take a drop there.
    bool IRowDragHandler.Covers(PointerEventArgs at) =>
        new[] { LeftSide, RightSide }.Any(v => v.Side is { IsChooserOpen: true } && v.IsOver(at));

    RowDropKind IRowDragHandler.OutsideAt(PointerEventArgs at)
    {
        ClearTargets();
        if (_from is not { } from)
        {
            return RowDropKind.None;
        }

        foreach (var view in new[] { LeftSide, RightSide })
        {
            if (view.Side is not { } side || !view.IsOver(at))
            {
                continue;
            }

            if (view.ChoiceUnder(at) is { } choice)
            {
                if (choice.Place.IsFinished || choice.Place.Key == from.Place?.Key)
                {
                    return RowDropKind.None;
                }

                _choice = choice;
                choice.IsDropTarget = true;
                return RowDropKind.Move;
            }

            if (view.IsOverChooserButton(at))
            {
                side.IsChooserOpen = true;
                return RowDropKind.Unchanged;
            }

            if (ReferenceEquals(side, from))
            {
                return RowDropKind.Unchanged;
            }

            if (!side.IsChooserOpen && side.Place is { IsFinished: false })
            {
                _area = view;
                view.SetDropTarget(true);
                return RowDropKind.Move;
            }

            return RowDropKind.None;
        }

        return RowDropKind.None;
    }

    void IRowDragHandler.Drop()
    {
        var (dragged, from, drop, choice, area) = (_dragged, _from, _drop, _choice, _area);
        ((IRowDragHandler)this).Cancel();
        if (Board is not { } board || from is null)
        {
            return;
        }

        if (choice is not null)
        {
            board.MoveTo(dragged, from, choice.Place);
        }
        else if (drop is not null)
        {
            board.Drop(dragged, from, drop);
        }
        else if (area?.Side?.Place is { } place)
        {
            board.MoveTo(dragged, from, place);
        }

        board.Left.IsChooserOpen = board.Right.IsChooserOpen = false;
        FocusRows();
    }

    void IRowDragHandler.Cancel()
    {
        ClearTargets();
        _from = null;
        _dragged = [];
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_page is { } old)
        {
            old.Plan.SelectionChanged -= OnSelectionChanged;
            old.Plan.Notice -= OnNotice;
        }

        _page = DataContext as SprintsViewModel;
        if (_page is { } page)
        {
            page.Plan.SelectionChanged += OnSelectionChanged;
            page.Plan.Notice += OnNotice;
        }

        ShowSides();
    }

    private void OnSelectionChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(ShowSides);

    private void OnNotice(object? sender, string message)
    {
        if (_page is { } page)
        {
            page.Panes.Notice = message;
        }
    }

    private void Order(PlanBoard board, int step)
    {
        board.Reorder(step);
        FocusRows();
    }

    private void ClearTargets()
    {
        _drop = null;
        _area = null;
        _choice?.IsDropTarget = false;
        _choice = null;
        foreach (var view in new[] { LeftSide, RightSide })
        {
            view.Drop = null;
            view.SetDropTarget(false);
        }
    }

    // A double click on a row opens it beside, as Enter does; not on its tick box or chevron.
    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Board is not { } board || e.Source is not Visual source
            || source.GetSelfAndVisualAncestors().TakeWhile(v => v is not ListBoxItem).Any(v => v is Button)
            || source.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not PlanRow row
            || board.SideOf(row) is not { } side)
        {
            return;
        }

        side.Selection.SelectRow(row);
        board.Activate(side);
        e.Handled = board.OpenSelected(inBrowser: false);
    }

    // The Clear and move buttons of the sides: their commands are the board's, which a side does not know.
    private void OnClick(object? sender, RoutedEventArgs e)
    {
        if (Board is not { } board || e.Source is not Button { Name: "ClearButton" or "MoveButton" } button
            || button.DataContext is not PlanSide side)
        {
            return;
        }

        board.Activate(side);
        if (button.Name == "ClearButton")
        {
            board.ClearTicks(side);
        }
        else
        {
            board.MoveAcross();
        }

        FocusRows();
    }

    // Two sides while each gets its smallest width; else the one the keys are on, over the whole width.
    private void ShowSides()
    {
        var min = this.TryFindResource("Size.PlanSide.Min", out var value) && value is double width ? width : 360;
        var both = Sides.Bounds.Width <= 0 || Sides.Bounds.Width >= (2 * min) + Sides.ColumnSpacing;
        var right = Board?.Right.IsActive == true;
        LeftSide.IsVisible = both || !right;
        RightSide.IsVisible = both || right;
        Grid.SetColumnSpan(LeftSide, both ? 1 : 2);
        Grid.SetColumn(RightSide, both ? 1 : 0);
        Grid.SetColumnSpan(RightSide, both ? 1 : 2);
    }
}
