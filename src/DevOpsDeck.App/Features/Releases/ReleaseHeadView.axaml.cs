using Avalonia.Controls;

namespace DevOpsDeck.App.Features.Releases;

public partial class ReleaseHeadView : UserControl
{
    public ReleaseHeadView()
    {
        InitializeComponent();
        Hover = new ReleaseCalendarHover(Body, Calendar);
    }

    /// <summary>The table of the row pointed at.</summary>
    internal ReleaseCalendarHover Hover { get; }
}
