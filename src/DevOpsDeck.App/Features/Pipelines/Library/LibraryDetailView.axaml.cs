using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Pipelines.Library;

public partial class LibraryDetailView : UserControl
{
    private LibraryDetailViewModel? _detail;
    private LinkCursor? _links;

    public LibraryDetailView()
    {
        InitializeComponent();

        // Also when the text under the pointer took the press to select in it.
        Variables.AddHandler(PointerPressedEvent, OnVariablePressed, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _links?.PropertyChanged -= OnCursorChanged;
        _detail?.PropertyChanged -= OnDetailChanged;
        _detail = DataContext as LibraryDetailViewModel;
        _detail?.PropertyChanged += OnDetailChanged;
        _links = _detail?.Links;
        _links?.PropertyChanged += OnCursorChanged;
    }

    private void OnVariablePressed(object? sender, PointerPressedEventArgs e)
    {
        for (var at = e.Source as Control; at is not null && at != Variables; at = at.Parent as Control)
        {
            if (at.DataContext is CursorItem item)
            {
                _links?.MoveTo(item.Value);
                return;
            }
        }
    }

    // Another group is shown from its top; the cursor then scrolls to what the filter found.
    private void OnDetailChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryDetailViewModel.Selected))
        {
            Scroll.Offset = default;
        }
    }

    // Raised only when the cursor goes to another variable: a refresh leaves the pane where it was scrolled.
    private void OnCursorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LinkCursor.Current) && _links?.Current is { } current)
        {
            Dispatcher.UIThread.Post(() => Variables.ScrollIntoView(current), DispatcherPriority.Loaded);
        }
    }
}
