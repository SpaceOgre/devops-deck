using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The palette overlay. Keys are caught on the way down (tunnel), before the filter box sees them: Up and Down
/// move the selection (never onto a heading), Enter runs it (an item opens beside), Shift+Enter opens an item in the
/// browser (as in a pane's links), Escape goes back a level and closes at the first. A click on a row runs it, Ctrl+click (Cmd on macOS) opens an item in the browser; a click
/// outside the card closes. Ctrl+V pastes into the filter box as in any text box.
/// </summary>
public partial class PaletteView : UserControl
{
    private PaletteViewModel? _viewModel;

    public PaletteView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        CommandList.AddHandler(PointerReleasedEvent, OnRowReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        CommandList.ContainerPrepared += OnContainerPrepared;
        CommandList.SelectionChanged += OnSelectionChanged;
        PointerPressed += OnPointerPressed;
    }

    // The list took a heading (an automation client can select one): back to the current row, once the change is done.
    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (CommandList.SelectedItem is PaletteHeading or PaletteNote)
        {
            Dispatcher.UIThread.Post(() => CommandList.SelectedItem = _viewModel?.Current);
        }
    }

    // A heading or a note is neither hovered nor clicked; a row is announced with its group. Containers are used again for other rows.
    private static void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        var row = (sender as ItemsControl)?.Items[e.Index];
        e.Container.IsHitTestVisible = row is not (PaletteHeading or PaletteNote);
        if (row is PaletteEntry entry)
        {
            AutomationProperties.SetName(e.Container, entry.AccessibleName);
        }
        else
        {
            e.Container.ClearValue(AutomationProperties.NameProperty);
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _viewModel?.PropertyChanged -= OnViewModelChanged;
        _viewModel = DataContext as PaletteViewModel;
        _viewModel?.PropertyChanged += OnViewModelChanged;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible)
        {
            // Focus once the overlay is laid out, so typing goes straight to the filter.
            Dispatcher.UIThread.Post(() => FilterBox.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PaletteViewModel.Current) && _viewModel?.Current is { } selected)
        {
            // The first row of a group brings its heading into view with it.
            var index = _viewModel.Rows.IndexOf(selected);
            if (index > 0 && _viewModel.Rows[index - 1] is PaletteHeading)
            {
                CommandList.ScrollIntoView(index - 1);
            }

            CommandList.ScrollIntoView(selected);
        }
        else if (e.PropertyName == nameof(PaletteViewModel.Level) && _viewModel is { IsOpen: true })
        {
            // A click opened or left a level: typing goes to the filter box still.
            FilterBox.Focus(NavigationMethod.Tab);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is not { IsOpen: true } palette)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down:
                palette.MoveSelection(1);
                e.Handled = true;
                break;
            case Key.Up:
                palette.MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.Enter:
                palette.RunSelected(inBrowser: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                e.Handled = true;
                break;
            case Key.Escape:
                palette.Back();
                e.Handled = true;
                break;
        }
    }

    private void OnRowReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Only a click on the current row runs it: not one on a heading or on the scroll bar.
        if (e.InitialPressMouseButton != MouseButton.Left || _viewModel is not { } palette
            || (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { } item
            || !ReferenceEquals(item.DataContext, palette.Current))
        {
            return;
        }

        switch (palette.Current)
        {
            case PaletteEntry entry:
                palette.Run(entry.Command, inBrowser: Shared.Design.Controls.LinkButton.IsBrowserModifier(e.KeyModifiers));
                break;
            case PaletteItemResult result:
                // Ctrl+click (Cmd on macOS) is the browser gesture, as on a pane's links.
                palette.Open(result, inBrowser: Shared.Design.Controls.LinkButton.IsBrowserModifier(e.KeyModifiers));
                break;
        }
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_viewModel is { } palette && !Card.IsPointerOver)
        {
            palette.Close();
            e.Handled = true;
        }
    }
}
