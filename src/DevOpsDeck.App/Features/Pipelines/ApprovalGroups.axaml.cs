using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>The two groups of an <see cref="ApprovalPanel"/> on the Deployments page.</summary>
public partial class ApprovalGroups : UserControl
{
    public ApprovalGroups() => InitializeComponent();

    private void OnHeaderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ApprovalPanel panel)
        {
            panel.IsOthersOpen = !panel.IsOthersOpen;
        }
    }
}
