using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>Settings › About (<see cref="AboutSettingsViewModel"/>).</summary>
public partial class AboutSettingsView : UserControl
{
    private Window? _window;

    public AboutSettingsView()
    {
        InitializeComponent();

        // Only a card that is laid out has a viewport: not one on a page of Settings that is not open.
        ProblemCard.EffectiveViewportChanged += (_, _) => TellShown();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        _window?.Activated += OnActivated;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _window?.Activated -= OnActivated;
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnActivated(object? sender, EventArgs e) => TellShown();

    // An update that did not come in is said until the person has had the card before them, in a window that is open.
    private void TellShown()
    {
        if (ProblemCard is { IsEffectivelyVisible: true, Bounds.Height: > 0 }
            && _window is { IsVisible: true, WindowState: not WindowState.Minimized }
            && DataContext is AboutSettingsViewModel { Updates: { HasProblem: true } updates })
        {
            updates.ProblemShown();
        }
    }
}
