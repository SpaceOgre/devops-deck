using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// The Wiki page: the list's keys (<see cref="ListKeyboard"/>) with the wiki page kind's, and, as on the other pages with
/// a filter, <c>/</c> (typed, so it works on any keyboard layout) or Ctrl+F focuses the box that finds a page, and Esc
/// there (or in the closed drop-down) gives the keyboard back to the selected row.
/// </summary>
public partial class WikiView : UserControl
{
    private WikiViewModel? _page;

    public WikiView()
    {
        InitializeComponent();
        ListPaneSplitter.Attach(Panes, Splitter, () => Page?.ListPane);
        ListKeyboard.Attach(
            this,
            () => Page,
            () => Page is { } page ? WikiKeyboard.MapFor(page) : new PaneKeyMap(null, null, []),
            ListFrame,
            DetailFrame);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
    }

    private WikiViewModel? Page => DataContext as WikiViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _page?.FindFocusRequested -= OnFindFocusRequested;
        _page = Page;
        _page?.FindFocusRequested += OnFindFocusRequested;
    }

    // The palette closes first; focus the box once it has.
    private void OnFindFocusRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(FocusSearch, DispatcherPriority.Input);

    private void OnToggleClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is WikiRowViewModel row)
        {
            row.Toggle();
            e.Handled = true;
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Page is { HasList: false })
        {
            return; // a page is being written: every key is the editor's
        }

        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control && !FindKeys.IsWithin(e.Source))
        {
            FocusSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && (e.Source == SearchBox || (e.Source == WikiPicker && !WikiPicker.IsDropDownOpen)))
        {
            LeaveSearch();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Down && e.Source == SearchBox && Page is { Board: { IsFinding: true, Rows: [var first, ..] } board })
        {
            // Straight from the box to the first page found.
            if (!board.Rows.Contains(board.Selection.Selected!))
            {
                board.Selection.SelectRow(first);
            }

            LeaveSearch();
            e.Handled = true;
        }
    }

    // "/" is typed text, not a key: on many layouts it needs Shift (Swedish: Shift+7), so it is read as text input.
    private void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (e.Text == "/" && Page is { HasList: true } && e.Source is not TextBox && !FindKeys.IsWithin(e.Source))
        {
            FocusSearch();
            e.Handled = true;
        }
    }

    private void LeaveSearch()
    {
        if (Page?.Board is { Selection.Selected: { } row } board && board.RowOf(row.Ref) is not null)
        {
            ListKeyboard.FocusRow(this, row);
        }
        else
        {
            Focus();
        }
    }

    private void FocusSearch()
    {
        SearchBox.Focus(NavigationMethod.Tab);
        SearchBox.SelectAll();
    }
}
