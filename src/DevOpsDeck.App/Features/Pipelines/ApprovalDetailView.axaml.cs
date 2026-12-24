using Avalonia.Controls;
using Avalonia.Interactivity;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Features.Pipelines;

public partial class ApprovalDetailView : UserControl
{
    public ApprovalDetailView() => InitializeComponent();

    private void OnNewerClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ApprovalDetailViewModel { NewerLink: { } newer } pane && sender is LinkButton button)
        {
            _ = button.IsBrowserGesture ? pane.Links.OpenInBrowserAsync(newer) : pane.Links.OpenAsync(newer);
        }
    }
}
