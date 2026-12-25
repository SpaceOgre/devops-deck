using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The Pipelines page. Keys beyond the list's, as on the Pull requests page: <c>/</c> (typed, so it works on any keyboard
/// layout) or Ctrl+F focuses the filter box, and Esc there gives the keyboard back to the selected row.
/// </summary>
public partial class PipelinesView : UserControl
{
    private PipelinesViewModel? _page;

    public PipelinesView()
    {
        InitializeComponent();
        ListPaneSplitter.Attach(Panes, Splitter, () => Page?.ListPane);
        ListKeyboard.Attach(
            this,
            () => Page,
            () => Page is { } page ? PipelineKeyboard.MapFor(page) : new PaneKeyMap(null, null, []),
            ListFrame,
            DetailFrame);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
    }

    private PipelinesViewModel? Page => DataContext as PipelinesViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _page?.FilterFocusRequested -= OnFilterFocusRequested;
        _page?.OneProjectRuns?.PropertyChanged -= OnPanelChanged;
        _page = Page;
        _page?.FilterFocusRequested += OnFilterFocusRequested;
        _page?.OneProjectRuns?.PropertyChanged += OnPanelChanged;
    }

    // j/k stopped on a "Show more" row: the keyboard goes there (Enter on it shows more, as a click).
    private void OnPanelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProjectPipelineRunPanel.MoreStop) && _page?.OneProjectRuns?.MoreStop is { } stop)
        {
            var button = stop.Group == ShowMoreGroup.Running ? RunningMoreButton : CompletedMoreButton;
            button.Focus(NavigationMethod.Directional);
            button.BringIntoView();
        }
    }

    // The palette closes first; focus the box once it has.
    private void OnFilterFocusRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(FocusSearch, DispatcherPriority.Input);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control && e.Source is Visual source
            && (source as LogView ?? source.FindAncestorOfType<LogView>()) is not null)
        {
            // Ctrl+F inside an open job log finds in the log (the LogView handles it); elsewhere it filters the runs.
            return;
        }

        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            FocusSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && e.Source == PipelineSearchBox)
        {
            if (Page?.PipelineList.Detail.Selection.Selected is { } pipeline)
            {
                ListKeyboard.FocusRow(this, pipeline);
            }
            else
            {
                Focus();
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape && e.Source == LibrarySearchBox)
        {
            if (Page?.Library.Detail.Selection.Selected is { } group)
            {
                ListKeyboard.FocusRow(this, group);
            }
            else
            {
                Focus();
            }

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
        if (e.Text == "/" && e.Source is not TextBox)
        {
            FocusSearch();
            e.Handled = true;
        }
    }

    private void FocusSearch()
    {
        var box = Page?.IsLibraryView == true ? LibrarySearchBox : Page?.IsPipelinesView == true ? PipelineSearchBox : SearchBox;
        box.Focus(NavigationMethod.Tab);
        box.SelectAll();
    }
}
