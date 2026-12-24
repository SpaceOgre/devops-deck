using Avalonia.Controls;
using Avalonia.Threading;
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
        KeepFocus(EarlierButton, HideEarlierButton);
        KeepFocus(LaterButton, HideLaterButton);
    }

    // Each of the two buttons at an end can go by its own click; the focus then goes to the other, which is there.
    private static void KeepFocus(Button show, Button hide)
    {
        show.Click += (_, _) => Dispatcher.UIThread.Post(() => FocusIfGone(show, hide));
        hide.Click += (_, _) => Dispatcher.UIThread.Post(() => FocusIfGone(hide, show));

        static void FocusIfGone(Button clicked, Button other)
        {
            if (!clicked.IsVisible)
            {
                other.Focus();
            }
        }
    }

    private ReleasesViewModel? Page => DataContext as ReleasesViewModel;
}
