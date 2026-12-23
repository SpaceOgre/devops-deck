using Avalonia.Controls;
using Avalonia.Interactivity;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>The selected pipeline's pane; a click on a recent run opens it beside (Ctrl+click: in the browser).</summary>
public partial class PipelineDetailView : UserControl
{
    public PipelineDetailView() => InitializeComponent();

    private void OnRunClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PipelineDetailViewModel detail && sender is LinkButton { DataContext: CursorItem item } button)
        {
            _ = button.IsBrowserGesture ? detail.Links.OpenInBrowserAsync(item) : detail.Links.OpenAsync(item);
        }
    }
}
