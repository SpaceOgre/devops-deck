using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using DevOpsDeck.Phone;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>Draws a <see cref="PlaceLine"/>: always one line, as high with its time as without.</summary>
internal sealed class PlaceLineView : Panel
{
    private readonly TextBlock _about = Ui.Text(string.Empty, TextSize.Small, "Text.Muted", wrap: false);
    private readonly TextBlock _read = Ui.Text(string.Empty, TextSize.Small, "Text.Muted", wrap: false);

    internal PlaceLineView()
    {
        // The time that has no room is still there, without a width.
        ClipToBounds = _read.ClipToBounds = true;
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        Children.AddRange([_about, _read]);
    }

    internal PlaceLine Line
    {
        set
        {
            _about.Text = value.About;
            _read.Text = value.ReadAfter;
            this.Named(value.Spoken);

            // A longer text in the width of the one before is as wide as that was, which tells nobody to measure again.
            InvalidateMeasure();
            (Parent as FitTitle)?.InvalidateMeasure();
        }
    }

    /// <summary>What it needs without the time, which goes first; the time when that is all there is.</summary>
    internal double Needed { get; private set; }

    protected override AutomationPeer OnCreateAutomationPeer() => new SpokenPeer(this);

    protected override Size MeasureOverride(Size availableSize)
    {
        _about.Measure(Size.Infinity);
        _read.Measure(Size.Infinity);
        Needed = _about.DesiredSize.Width > 0 ? _about.DesiredSize.Width : _read.DesiredSize.Width;
        var height = Math.Max(_about.DesiredSize.Height, _read.DesiredSize.Height);
        var (about, read) = PlaceLine.Share(availableSize.Width, _about.DesiredSize.Width, _read.DesiredSize.Width);
        _about.Measure(new Size(about, double.PositiveInfinity));
        _read.Measure(new Size(read, double.PositiveInfinity));
        return new Size(about + read, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _about.Arrange(new Rect(0, 0, _about.DesiredSize.Width, finalSize.Height));
        _read.Arrange(new Rect(_about.DesiredSize.Width, 0, _read.DesiredSize.Width, finalSize.Height));
        return finalSize;
    }
}
