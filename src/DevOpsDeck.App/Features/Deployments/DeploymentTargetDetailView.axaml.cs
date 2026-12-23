using Avalonia.Controls;
using Avalonia.Interactivity;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>The selected deploy target's pane; a click on a run or an approval opens it beside, Ctrl+click in the browser.</summary>
public partial class DeploymentTargetDetailView : UserControl
{
    public DeploymentTargetDetailView() => InitializeComponent();

    private void OnLinkClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DeploymentTargetDetailViewModel detail && sender is LinkButton { DataContext: CursorItem item } button)
        {
            _ = button.IsBrowserGesture ? detail.Links.OpenInBrowserAsync(item) : detail.Links.OpenAsync(item);
        }
    }
}
