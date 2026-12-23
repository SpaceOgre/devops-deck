using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Metadata;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// Content that may be long, shown as its first part with "Show all" under it. What is only a little higher than
/// <see cref="CutHeight"/> is shown whole, without the button. A link reached with Tab below the cut opens it, so the focus is
/// never on something that cannot be seen.
/// </summary>
public class FoldedContent : Panel
{
    public static readonly StyledProperty<double> CutHeightProperty =
        AvaloniaProperty.Register<FoldedContent, double>(nameof(CutHeight), 120);

    public static readonly StyledProperty<double> SpacingProperty =
        StackPanel.SpacingProperty.AddOwner<FoldedContent>();

    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<FoldedContent, bool>(nameof(IsOpen), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    // How much higher than the cut the content may be and still be shown whole: a button that shows two more lines is not worth it.
    private const double Slack = 1.35;
    private const double Fade = 0.75;

    private readonly Cut _clip = new() { ClipToBounds = true };
    private readonly Button _button = new() { IsVisible = false, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };

    static FoldedContent()
    {
        AffectsMeasure<FoldedContent>(CutHeightProperty, SpacingProperty, IsOpenProperty);
    }

    public FoldedContent()
    {
        _button.Classes.AddRange(["ghost", "link"]);
        _button.Bind(MarginProperty, this.GetResourceObservable("Inset.FlushButton"));
        _button.Click += (_, _) => Toggle();
        Children.Add(_clip);
        Children.Add(_button);
        AddHandler(GotFocusEvent, OnFocusWithin, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    [Content]
    public Control? Child
    {
        get => _clip.Child;
        set => _clip.Child = value;
    }

    /// <summary>The height shown while it is folded.</summary>
    public double CutHeight
    {
        get => GetValue(CutHeightProperty);
        set => SetValue(CutHeightProperty, value);
    }

    /// <summary>The gap above the button.</summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>All of it is shown because the reader asked for it.</summary>
    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    /// <summary>It is long enough to be folded.</summary>
    public bool IsLong { get; private set; }

    private bool IsCut => IsLong && !IsOpen;

    protected override Size MeasureOverride(Size availableSize)
    {
        // The parts are placed again after every measure (see TitleFirstRowPanel).
        InvalidateArrange();

        _clip.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        var whole = _clip.DesiredSize;
        IsLong = whole.Height > CutHeight * Slack;
        _button.IsVisible = IsLong;
        _button.Content = IsOpen ? "Show less" : "Show all";
        _clip.OpacityMask = IsCut ? _fade : null;
        if (!IsLong)
        {
            return whole;
        }

        _button.Measure(availableSize);
        return new Size(Math.Max(whole.Width, _button.DesiredSize.Width), Shown(whole.Height) + Spacing + _button.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Shown(_clip.DesiredSize.Height);
        _clip.Arrange(new Rect(0, 0, finalSize.Width, shown));
        if (IsLong)
        {
            _button.Arrange(new Rect(0, shown + Spacing, finalSize.Width, _button.DesiredSize.Height));
        }

        return finalSize;
    }

    private static readonly LinearGradientBrush _fade = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Colors.Black, 0), new GradientStop(Colors.Black, Fade), new GradientStop(Colors.Transparent, 1) },
    };

    private double Shown(double whole) => IsCut ? CutHeight : whole;

    private void Toggle()
    {
        SetCurrentValue(IsOpenProperty, !IsOpen);
        if (!IsOpen)
        {
            // The button moved up with the end of the text, out of a long page's view.
            Dispatcher.UIThread.Post(() => this.BringIntoView(), DispatcherPriority.Loaded);
        }
    }

    private void OnFocusWithin(object? sender, FocusChangedEventArgs e)
    {
        if (IsCut && Child is { } child && e.Source is Visual source && child.IsVisualAncestorOf(source)
            && source.TranslatePoint(new Point(0, source.Bounds.Height), this) is { } bottom && bottom.Y > CutHeight)
        {
            SetCurrentValue(IsOpenProperty, true);
        }
    }

    // Gives its child the height it needs whatever it is given itself, so nothing in it is squeezed: the rest is cut off.
    private sealed class Cut : Decorator
    {
        protected override Size ArrangeOverride(Size finalSize)
        {
            Child?.Arrange(new Rect(0, 0, finalSize.Width, Math.Max(Child.DesiredSize.Height, finalSize.Height)));
            return finalSize;
        }
    }
}
