using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// The Merge queue page: the list's keys (<see cref="ListKeyboard"/>) with the pull request kind's, and, as on the other
/// pages with a filter, <c>/</c> (typed, so it works on any keyboard layout) or Ctrl+F focuses the filter box, and Esc
/// there (or in the closed queue drop-down) gives the keyboard back to the selected row. Neither is taken from the pull
/// request pane's file tree or diff (<see cref="FindKeys"/>). The page has no dialog of its own (the confirm dialog is
/// the window's overlay, which holds the keyboard focus while open).
/// </summary>
public partial class MergeQueueView : UserControl
{
    private MergeQueueViewModel? _page;

    public MergeQueueView()
    {
        InitializeComponent();
        ListPaneSplitter.Attach(Panes, Splitter, () => Page?.ListPane);
        ListKeyboard.Attach(
            this,
            () => Page,
            () => Page is { } page ? MergeQueueKeyboard.MapFor(page) : new PaneKeyMap(null, null, []),
            ListFrame,
            DetailFrame);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
    }

    private MergeQueueViewModel? Page => DataContext as MergeQueueViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _page?.FilterFocusRequested -= OnFilterFocusRequested;
        _page = Page;
        _page?.FilterFocusRequested += OnFilterFocusRequested;
    }

    // The palette closes first; focus the box once it has.
    private void OnFilterFocusRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(FocusSearch, DispatcherPriority.Input);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            if (PullRequestPaneFind.Takes(e.Source, Page?.Panes.IsDetailFocused == true, Page?.Panel.Detail.PullRequest, out var started))
            {
                // Ctrl+F in the pull request pane: its file tree, a diff shown, or the detail pane focused on a diff shown.
                e.Handled |= started;
                return;
            }

            FocusSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && (e.Source == SearchBox || (e.Source == QueuePicker && !QueuePicker.IsDropDownOpen)))
        {
            if (Page?.Panel.Detail.Selected is { } row)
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
        if (e.Text == "/" && e.Source is not TextBox && !FindKeys.IsWithin(e.Source))
        {
            FocusSearch();
            e.Handled = true;
        }
    }

    private void FocusSearch()
    {
        SearchBox.Focus(NavigationMethod.Tab);
        SearchBox.SelectAll();
    }
}
