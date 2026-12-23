using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The Pull requests page. Keys beyond the list's: <c>/</c> (typed, so it works on any keyboard layout) or Ctrl+F
/// focuses the filter box, and Esc there gives the keyboard back to the selected row. While the view dialog is open the
/// list's keys do nothing, Esc cancels it, and it takes the focus (the name box, else its primary button).
/// </summary>
public partial class PullRequestsView : UserControl
{
    private PullRequestViews? _views;
    private PullRequestsViewModel? _page;

    public PullRequestsView()
    {
        InitializeComponent();
        ListPaneSplitter.Attach(Panes, Splitter, () => Page?.ListPane);
        ListKeyboard.Attach(
            this,
            () => IsDialogOpen ? null : Page,
            () => Page is { } page ? PullRequestKeyboard.MapFor(page) : new PaneKeyMap(null, null, []),
            ListFrame,
            DetailFrame);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
    }

    private PullRequestsViewModel? Page => DataContext as PullRequestsViewModel;

    private bool IsDialogOpen => Page?.Views.IsDialogOpen == true;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _views?.PropertyChanged -= OnViewsChanged;
        _views = Page?.Views;
        _views?.PropertyChanged += OnViewsChanged;
        _page?.FilterFocusRequested -= OnFilterFocusRequested;
        _page = Page;
        _page?.FilterFocusRequested += OnFilterFocusRequested;
    }

    // The palette closes first; focus the box once it has.
    private void OnFilterFocusRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(FocusSearch, DispatcherPriority.Input);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (IsDialogOpen)
        {
            if (e.Key == Key.Escape)
            {
                Page!.Views.CancelDialog();
                e.Handled = true;
            }

            return;
        }

        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            if (PullRequestPaneFind.Takes(e.Source, Page?.Panes.IsDetailFocused == true, Page?.Panel.Detail, out var started))
            {
                // The pane has Ctrl+F (its file tree, a diff shown, the find row; or the detail pane focused on a diff
                // shown): elsewhere, and while a diff loads or failed, it filters the list.
                e.Handled |= started;
                return;
            }

            FocusSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && e.Source == SearchBox)
        {
            if (Page?.Panel.Detail.Selection.Selected is { } row)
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
        if (e.Text == "/" && !IsDialogOpen && e.Source is not TextBox && !FindKeys.IsWithin(e.Source))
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

    // The dialog takes the keyboard while it is open: the name box when it has one, else its primary button.
    private void OnViewsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PullRequestViews.IsDialogOpen) || !IsDialogOpen)
        {
            return;
        }

        Dispatcher.UIThread.Post(
            () =>
            {
                var target = (Control?)ViewDialog.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.IsEffectivelyVisible)
                    ?? ViewDialog.GetVisualDescendants().OfType<Button>().LastOrDefault(b => b.IsEffectivelyVisible);
                target?.Focus(NavigationMethod.Tab);
                (target as TextBox)?.SelectAll();
            },
            DispatcherPriority.Loaded);
    }
}
