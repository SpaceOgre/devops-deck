using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The line of a <see cref="PageToolbar"/> with views: its three children are the tabs (left), the status and the
/// Refresh button (right). The tabs keep their width whatever the pane's; when the three do not fit, the status goes
/// first, then the button is measured at what is left, so its <see cref="FitSwitch"/> shows the icon. Nothing is clipped
/// to its own bounds, so the button's focus ring shows.
/// </summary>
public sealed class ToolbarViewsPanel : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<ToolbarViewsPanel, double>(nameof(Spacing));

    static ToolbarViewsPanel() => AffectsMeasure<ToolbarViewsPanel>(SpacingProperty);

    private bool _showsStatus;

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 3)
        {
            return base.MeasureOverride(availableSize);
        }

        var (tabs, status, refresh) = (Children[0], Children[1], Children[2]);
        var infinite = new Size(double.PositiveInfinity, availableSize.Height);
        tabs.Measure(infinite);
        status.Measure(infinite);
        refresh.Measure(infinite);
        var spacing = Spacing;
        var both = tabs.DesiredSize.Width + spacing + refresh.DesiredSize.Width;
        var statusWidth = status.DesiredSize.Width;
        _showsStatus = statusWidth > 0 && both + spacing + statusWidth <= availableSize.Width;
        if (both > availableSize.Width)
        {
            refresh.Measure(new Size(Math.Max(0, availableSize.Width - tabs.DesiredSize.Width - spacing), availableSize.Height));
            both = tabs.DesiredSize.Width + spacing + refresh.DesiredSize.Width;
        }

        var width = both + (_showsStatus ? spacing + statusWidth : 0);
        var height = Math.Max(tabs.DesiredSize.Height, Math.Max(status.DesiredSize.Height, refresh.DesiredSize.Height));
        return new Size(Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 3)
        {
            return base.ArrangeOverride(finalSize);
        }

        var (tabs, status, refresh) = (Children[0], Children[1], Children[2]);
        tabs.Arrange(new Rect(0, 0, tabs.DesiredSize.Width, finalSize.Height));

        // After the tabs at the least: a pane too narrow for both cuts the button, never the tabs.
        var refreshX = Math.Max(tabs.DesiredSize.Width + Spacing, finalSize.Width - refresh.DesiredSize.Width);
        refresh.Arrange(new Rect(refreshX, 0, refresh.DesiredSize.Width, finalSize.Height));

        status.ClipToBounds = true;
        var statusWidth = status.DesiredSize.Width;
        status.Arrange(_showsStatus ? new Rect(refreshX - Spacing - statusWidth, 0, statusWidth, finalSize.Height) : default);
        return finalSize;
    }
}
