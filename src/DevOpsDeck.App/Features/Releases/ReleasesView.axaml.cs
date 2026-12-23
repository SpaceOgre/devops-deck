using Avalonia.Controls;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>The Releases page. Its keys are the pane key router's (<see cref="ListKeyboard"/>) with the version's (<see cref="ReleasesKeyboard"/>).</summary>
public partial class ReleasesView : UserControl
{
    public ReleasesView()
    {
        InitializeComponent();
        ListPaneSplitter.Attach(Panes, Splitter, () => Page?.ListPane);
        ListKeyboard.Attach(
            this,
            () => Page,
            () => Page is { } page ? ReleasesKeyboard.MapFor(page) : new Shared.Panes.PaneKeyMap(null, null, []),
            ListFrame,
            DetailFrame);
    }

    private ReleasesViewModel? Page => DataContext as ReleasesViewModel;
}
