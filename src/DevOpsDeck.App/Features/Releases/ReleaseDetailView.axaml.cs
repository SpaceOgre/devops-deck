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
        // The box's button has the run itself, a fact's line what it tells of.
        if (DataContext is ReleaseDetailViewModel detail && sender is LinkButton button
            && (button.DataContext as CursorItem ?? (button.DataContext as EnvironmentRunText)?.Run?.Link) is { } item)
        {
            _ = detail.RunLinks.ClickAsync(item, button.IsBrowserGesture);
        }
    }
}
