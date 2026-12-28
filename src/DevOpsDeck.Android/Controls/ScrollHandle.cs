using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.Phone;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// A scroll viewer with a handle that a thumb can hold, in place of its thin bar. The handle comes when a long page is
/// scrolled and goes a moment later; only it takes touches, never the rest of the edge. It is beside the scroll viewer
/// and not in it, so neither scrolling, pulling to refresh nor selecting a text starts from it. A screen reader has its
/// own gestures for scrolling and does not see it. Nothing here is Android's: the tests run it.
/// </summary>
internal sealed class ScrollHandle : Panel
{
    // The touch area, which is larger than what is seen.
    internal const double TouchWidth = Sizes.Touch;
    internal const double TouchHeight = 56;

    private const double EndGap = 4;
    private const double Shape = 28;
    private const double HeldShape = 34;
    private const double ShapeHeight = 52;
    private const double WordGap = 8;
    private static readonly TimeSpan _fade = TimeSpan.FromMilliseconds(200);

    private readonly ScrollViewer _scroll;
    private readonly Border _touch = new() { Width = TouchWidth, Height = TouchHeight, Background = Brushes.Transparent, IsVisible = false };
    private readonly Border _shape = new()
    {
        Width = Shape,
        Height = ShapeHeight,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center,
        CornerRadius = new CornerRadius(ShapeHeight / 2, 0, 0, ShapeHeight / 2),
        BorderThickness = new Thickness(1, 1, 0, 1),
    };

    private readonly Avalonia.Controls.Shapes.Path _signs = new()
    {
        Data = Geometry.Parse("M0,5 L5,0 L10,5 M0,11 L5,16 L10,11"),
        StrokeThickness = 1.75,
        StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private readonly TextBlock _word = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
    private readonly Border _bubble = new() { Padding = new Thickness(13, 8), CornerRadius = new CornerRadius(10), IsHitTestVisible = false, IsVisible = false };
    private readonly DispatcherTimer _linger = new();
    private readonly DispatcherTimer _gone = new() { Interval = _fade };

    private IPointer? _pointer;
    private HandleDrag _drag;
    private double _grip;
    private double _place;

    private readonly Control _whole;

    private ScrollHandle(Control whole, ScrollViewer scroll)
    {
        _whole = whole;
        _scroll = scroll;
        _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        _shape.Child = _signs;
        _touch.Child = _shape;
        _bubble.Child = _word;
        _word.Bind(TextBlock.FontSizeProperty, Resource(TextSize.Base));
        _word.Bind(TextBlock.ForegroundProperty, Resource("Text.OnAccent"));
        _bubble.Bind(Border.BackgroundProperty, Resource("Accent"));
        Colour();
        AutomationProperties.SetAccessibilityView(_touch, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_bubble, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_word, AccessibilityView.Raw);
        Children.Add(whole);
        Children.Add(_bubble);
        Children.Add(_touch);

        Linger = ScrollHandleRules.Linger;
        _linger.Tick += (_, _) => Fade();
        _gone.Tick += (_, _) => Hide();
        _scroll.ScrollChanged += OnScrolled;
        _touch.PointerPressed += OnPressed;
        _touch.PointerMoved += OnMoved;
        _touch.PointerReleased += (_, e) =>
        {
            if (e.Pointer == _pointer)
            {
                e.Handled = true;
                LetGo();
            }
        };
        _touch.PointerCaptureLost += (_, _) => LetGo();
        LayoutUpdated += (_, _) =>
        {
            if (IsHeld)
            {
                Say();
            }
        };
        DetachedFromVisualTree += (_, _) =>
        {
            LetGo();
            Hide();
        };
    }

    /// <summary>The light tick when it is taken.</summary>
    internal static Action? Tick { get; set; }

    /// <summary>Whether things may move by themselves: false with Android's animations removed.</summary>
    internal static Func<bool> Moves { get; set; } = () => true;

    /// <summary>
    /// Keeps Android's back gesture off the handle's place while it is shown; the second value is its place in the window,
    /// or null when it went.
    /// </summary>
    internal static Action<Control, Rect?>? Claim { get; set; }

    /// <summary>What it says beside it while held: a word about what is at the top of the page, or null.</summary>
    internal Func<ScrollViewer, string?>? Word { get; set; }

    internal TimeSpan Linger
    {
        get => _linger.Interval;
        set => _linger.Interval = value;
    }

    internal bool IsShown => _touch.IsVisible;

    internal bool IsHeld => _pointer is not null;

    internal string? Said => _bubble.IsVisible ? _word.Text : null;

    /// <summary>The touch area, the word and what they are in, for the tests.</summary>
    internal (Control Touch, Control Bubble) Parts => (_touch, _bubble);

    private double Track => Math.Max(1, Bounds.Height - TouchHeight - (2 * EndGap));

    private double Max => Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height);

    internal static ScrollHandle Over(ScrollViewer scroll) => new(scroll, scroll);

    /// <param name="whole">What the scroll viewer is in, which fills the same place.</param>
    /// <param name="scroll">What the handle scrolls.</param>
    internal static ScrollHandle Over(Control whole, ScrollViewer scroll) => new(whole, scroll);

    protected override Size ArrangeOverride(Size finalSize)
    {
        var whole = new Rect(finalSize);
        _whole.Arrange(whole);
        var track = Math.Max(1, finalSize.Height - TouchHeight - (2 * EndGap));
        var fraction = IsHeld ? _place : ScrollHandleRules.Fraction(_scroll.Offset.Y, _scroll.Extent.Height, _scroll.Viewport.Height);
        var top = EndGap + (fraction * track);
        var touch = new Rect(finalSize.Width - TouchWidth, top, TouchWidth, TouchHeight);
        _touch.Arrange(touch);

        // Left of the handle's touch area, so it never covers it.
        var width = Math.Min(_bubble.DesiredSize.Width, WordRoom(finalSize.Width));
        var height = _bubble.DesiredSize.Height;
        _bubble.Arrange(new Rect(touch.X - WordGap - width, top + ((TouchHeight - height) / 2), width, height));
        Claimed();
        return finalSize;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _whole.Measure(availableSize);
        _touch.Measure(new Size(TouchWidth, TouchHeight));
        _bubble.Measure(new Size(WordRoom(availableSize.Width), double.PositiveInfinity));
        return _whole.DesiredSize;
    }

    // At most two thirds of the width, and what is left of the handle.
    private static double WordRoom(double width) => Math.Max(0, Math.Min(width * 2 / 3, width - TouchWidth - (2 * WordGap)));

    private static IObservable<object?> Resource(string key) => Application.Current!.GetResourceObservable(key);

    private void Colour()
    {
        _shape.Width = IsHeld ? HeldShape : Shape;
        _shape.Bind(Border.BackgroundProperty, Resource(IsHeld ? "Accent" : "Surface.Hover"));
        _shape.Bind(Border.BorderBrushProperty, Resource(IsHeld ? "Accent" : "Border.Strong"));
        _signs.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, Resource(IsHeld ? "Text.OnAccent" : "Text.Primary"));
    }

    private void OnScrolled(object? sender, ScrollChangedEventArgs e)
    {
        var isWanted = ScrollHandleRules.IsLongEnough(_scroll.Extent.Height, _scroll.Viewport.Height) && ScrollHandleRules.HasRoom(_scroll.Viewport.Height);
        if (IsHeld)
        {
            // The ends stay the ends while the heights that were guessed are measured.
            if (_place is 0 or 1)
            {
                Go(_drag.OffsetAt(_place, Max));
            }
        }
        else if (!isWanted)
        {
            Hide();
        }
        // A handle that has gone does not come back for a list that was put at its top, as another filter does.
        else if (e.OffsetDelta.Y != 0 && (IsShown || _scroll.Offset.Y > 0))
        {
            Show();
        }

        InvalidateArrange();
    }

    private void Show()
    {
        _gone.Stop();
        _linger.Stop();
        _touch.Transitions = null;
        _touch.Opacity = 1;
        _touch.IsVisible = true;
        _linger.Start();
        InvalidateArrange();
    }

    private void Fade()
    {
        _linger.Stop();
        if (!Moves())
        {
            Hide();
            return;
        }

        _touch.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = _fade }];
        _touch.Opacity = 0;
        _gone.Start();
    }

    private void Hide()
    {
        _linger.Stop();
        _gone.Stop();
        if (_touch.IsVisible)
        {
            _touch.IsVisible = false;
            Claim?.Invoke(this, null);
        }
    }

    private void Claimed()
    {
        if (IsShown && TopLevel.GetTopLevel(this) is { } top && _touch.TranslatePoint(default, top) is { } at)
        {
            Claim?.Invoke(this, new Rect(at, new Size(TouchWidth, TouchHeight)));
        }
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_pointer is not null)
        {
            return;
        }

        e.Handled = true;
        e.PreventGestureRecognition();
        _grip = e.GetPosition(_touch).Y;
        _place = ScrollHandleRules.Fraction(_scroll.Offset.Y, _scroll.Extent.Height, _scroll.Viewport.Height);
        _drag = new HandleDrag(_place, _scroll.Offset.Y);
        _pointer = e.Pointer;
        e.Pointer.Capture(_touch);
        Show();
        _linger.Stop();
        Colour();
        Tick?.Invoke();
        Say();
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != _pointer)
        {
            return;
        }

        e.Handled = true;
        e.PreventGestureRecognition();
        var place = Math.Clamp((e.GetPosition(this).Y - _grip - EndGap) / Track, 0, 1);

        // A finger that rests does not move the page.
        if (Math.Abs(place - _place) < 0.0005)
        {
            return;
        }

        _place = place;
        Go(_drag.OffsetAt(_place, Max));
        InvalidateArrange();
    }

    private void Go(double offset) => _scroll.Offset = _scroll.Offset.WithY(offset);

    private void Say()
    {
        var word = IsHeld ? Word?.Invoke(_scroll) : null;
        var isSaid = !string.IsNullOrEmpty(word);
        if (_bubble.IsVisible != isSaid || (isSaid && _word.Text != word))
        {
            _word.Text = word;
            _bubble.IsVisible = isSaid;
            InvalidateMeasure();
        }
    }

    private void LetGo()
    {
        if (_pointer is not { } pointer)
        {
            return;
        }

        _pointer = null;
        pointer.Capture(null);
        _bubble.IsVisible = false;
        Colour();
        if (IsShown)
        {
            _linger.Start();
        }

        InvalidateArrange();
    }
}
