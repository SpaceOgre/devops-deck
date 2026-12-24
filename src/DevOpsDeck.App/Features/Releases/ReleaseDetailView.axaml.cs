using Avalonia.Controls;
using Avalonia.Interactivity;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>The selected version's pane; a click on a run opens it beside, Ctrl+click in the browser.</summary>
public partial class ReleaseDetailView : UserControl
{
    public ReleaseDetailView() => InitializeComponent();

    private void OnRunClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ReleaseDetailViewModel detail && sender is LinkButton { DataContext: CursorItem item } button)
        {
            _ = detail.RunLinks.ClickAsync(item, button.IsBrowserGesture);
        }
    }
}
