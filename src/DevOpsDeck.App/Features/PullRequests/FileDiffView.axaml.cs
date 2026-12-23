using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Features.PullRequests;

public partial class FileDiffView : UserControl
{
    /// <summary>Shows the sideways scroll bar only when a line is wider than the text column.</summary>
    public static readonly IValueConverter IsPositive = new FuncValueConverter<double, bool>(v => v > 0.5);

    private FileDiffViewModel? _diff;

    public FileDiffView()
    {
        InitializeComponent();

        // The text selected in the diff is what Comment on line comments on (a range of lines).
        Diff.SelectionChanged += (_, _) => _diff?.SelectedRange = Diff.SelectedRange;

        // The find box's keys: Enter / F3 next, Shift+Enter / Shift+F3 previous, Esc closes it.
        Find.NextRequested += (_, _) => _diff?.Find.MoveFind(1);
        Find.PreviousRequested += (_, _) => _diff?.Find.MoveFind(-1);
        Find.Escaped += (_, _) => _diff?.Find.CloseFind();

        // Ctrl+F and F3 anywhere in the diff (as in the job log): the router leaves them, and no kind maps them, so F3 stays
        // the job log's on home.
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>Puts the keyboard in the find box, its text selected (Ctrl+F).</summary>
    public void FocusFind() => Dispatcher.UIThread.Post(Find.FocusText, DispatcherPriority.Loaded);

    /// <summary>Gives the keyboard to the diff (F from the tree beside it).</summary>
    public void FocusDiff() => Diff.Focus(Avalonia.Input.NavigationMethod.Tab);

    // Unified and side by side can give the same line different row indexes. Hold the top line through a page resize.
    internal Action RememberScroll()
    {
        var offset = DiffScroll.Offset;
        var horizontal = Diff.HorizontalOffset;
        var file = _diff?.File;
        DiffPosition? line = null;
        var displacement = 0d;
        if (offset.Y > 0 && Diff.Layout is { Rows.Count: > 0 } layout)
        {
            var first = Diff.VisibleRows().First;
            var (left, right) = layout.PositionsOf(first);
            line = right ?? left;
            if (layout.Rows[first] is { Kind: DiffRowKind.Gap } gap)
            {
                line = new DiffPosition(DiffSide.Left, DiffLayout.GapKey(gap) + 1);
            }

            displacement = offset.Y - Diff.RowTop(first);
        }

        return () =>
        {
            if (!ReferenceEquals(file, _diff?.File))
            {
                return;
            }

            var row = line is { } position ? Diff.Layout?.RowOf(position) ?? -1 : -1;
            var top = row >= 0 ? Diff.RowTop(row) + displacement : offset.Y;
            DiffScroll.Offset = new Vector(offset.X, top);
            Diff.HorizontalOffset = horizontal;
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_diff is not null)
        {
            _diff.ScrollRequested -= OnScrollRequested;
            _diff.CursorMoved -= OnCursorMoved;
            _diff.ThreadScrollRequested -= OnThreadScrollRequested;
            _diff.Find.MatchScrollRequested -= OnMatchScrollRequested;
            _diff.Find.FindFocusRequested -= OnFindFocusRequested;
            _diff.Find.FindClosed -= OnFindClosed;
            _diff.PropertyChanged -= OnDiffChanged;
        }

        _diff = DataContext as FileDiffViewModel;
        if (_diff is not null)
        {
            _diff.ScrollRequested += OnScrollRequested;
            _diff.CursorMoved += OnCursorMoved;
            _diff.ThreadScrollRequested += OnThreadScrollRequested;
            _diff.Find.MatchScrollRequested += OnMatchScrollRequested;
            _diff.Find.FindFocusRequested += OnFindFocusRequested;
            _diff.Find.FindClosed += OnFindClosed;
            _diff.PropertyChanged += OnDiffChanged;
            _diff.AvailableWidth = Bounds.Width > 0 ? Bounds.Width : double.PositiveInfinity;
        }
    }

    // Side by side needs the pane's width; narrower, the view model falls back to unified.
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        _diff?.AvailableWidth = e.NewSize.Width;
    }

    // Another file: back to its top, sideways too.
    private void OnDiffChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FileDiffViewModel.File))
        {
            DiffScroll.Offset = default;
            Diff.HorizontalOffset = 0;
        }
    }

    private void OnScrollRequested(object? sender, int row) =>
        Dispatcher.UIThread.Post(() => Diff.ScrollToRow(row), DispatcherPriority.Loaded);

    // The line cursor (j/k) stays in view, without scrolling while it is.
    private void OnCursorMoved(object? sender, int row) =>
        Dispatcher.UIThread.Post(() => Diff.BringRowIntoView(row), DispatcherPriority.Loaded);

    // A thread (Shift+J / Shift+K, Show in diff): its line and the thread under it, once the bands are measured.
    private void OnThreadScrollRequested(object? sender, int row) =>
        Dispatcher.UIThread.Post(() => Diff.ScrollToBand(row), DispatcherPriority.Loaded);

    // A found place or a word's place: its row, and sideways to its characters, once laid out (its region may just have opened).
    private void OnMatchScrollRequested(object? sender, DiffMatchTarget target) =>
        Dispatcher.UIThread.Post(() => Diff.ScrollToRange(target.Row, target.Side, target.Start, target.Length), DispatcherPriority.Loaded);

    private void OnFindFocusRequested(object? sender, EventArgs e) => FocusFind();

    // Esc in the find box (or on the diff with it open): the keyboard goes back to the diff.
    private void OnFindClosed(object? sender, EventArgs e) => Dispatcher.UIThread.Post(FocusDiff, DispatcherPriority.Loaded);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || _diff is not { IsShown: true } diff)
        {
            return;
        }

        // A comment being written in the diff keeps its keys: Ctrl+F and F3 there are the text box's, not the find's.
        var inFind = Find.IsKeyboardFocusWithin;
        if (e.Source is TextBox && !inFind)
        {
            return;
        }

        switch (e.Key, e.KeyModifiers)
        {
            case (Key.F, KeyModifiers.Control) when inFind:
                // Already in the box: its text is selected, what was typed is kept.
                Find.FocusText();
                break;
            case (Key.F, KeyModifiers.Control):
                diff.Find.OpenFind();
                break;
            case (Key.F3, KeyModifiers.None) when !Find.IsKeyboardFocusWithin:
                diff.Find.MoveFind(1);
                break;
            case (Key.F3, KeyModifiers.Shift) when !Find.IsKeyboardFocusWithin:
                diff.Find.MoveFind(-1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}
