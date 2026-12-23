using Avalonia.Controls;
using Avalonia.Interactivity;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.WorkItems;

public partial class WorkItemDetailView : UserControl
{
    public WorkItemDetailView() => InitializeComponent();

    // A link clicked: one of the pane's cursor (the parent, a child, a pull request) beside, or in the browser on Ctrl+click;
    // a change of the Environments section (not on the cursor) as its pull request's row would open it.
    private void OnLinkClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not WorkItemDetailViewModel pane || sender is not LinkButton { DataContext: CursorItem item } button)
        {
            return;
        }

        _ = item.Value is EnvironmentChangeRow change ? pane.OpenChangeAsync(change, button.IsBrowserGesture)
            : button.IsBrowserGesture ? pane.Links.OpenInBrowserAsync(item)
            : pane.Links.OpenAsync(item);
    }
}
