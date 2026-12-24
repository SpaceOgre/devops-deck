using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Pipelines.Library;

public partial class LibraryDetailView : UserControl
{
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
        _links = (DataContext as LibraryDetailViewModel)?.Links;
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

    private void OnCursorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LinkCursor.Current) && _links?.Current is { } current)
        {
            Dispatcher.UIThread.Post(() => Variables.ContainerFromItem(current)?.BringIntoView(), DispatcherPriority.Loaded);
        }
    }
}
