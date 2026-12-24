using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Draws <see cref="DiagramLarge"/>: it takes the keyboard focus and gives it back to where it was when it closes, else to
/// <see cref="FocusFallback"/>.
/// </summary>
public partial class DiagramOverlay : UserControl
{
    private const double MoveBy = 60;

    private readonly DiagramZoom _zoom = new();
    private readonly DiagramPainter _painter;
    private DiagramLarge? _large;
    private IInputElement? _focusBefore;
    private Point? _dragged;

    public DiagramOverlay()
    {
        InitializeComponent();
        _painter = new DiagramPainter(this, Show);
        Smaller.Click += (_, _) => Zoom(1 / DiagramZoom.Step);
        Larger.Click += (_, _) => Zoom(DiagramZoom.Step);
        Whole.Click += (_, _) => Fit();
        Room.SizeChanged += (_, _) => Take();
        Room.PointerWheelChanged += OnWheel;
        Room.PointerPressed += OnPressed;
        Room.PointerMoved += OnMoved;
        Room.PointerReleased += (_, _) => _dragged = null;
        Room.PointerCaptureLost += (_, _) => _dragged = null;
    }

    public Action? FocusFallback { get; set; }

    /// <summary>Where the diagram is and how large (tests read it).</summary>
    internal DiagramZoom Place => _zoom;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _large?.PropertyChanged -= OnLargeChanged;
        _large = DataContext as DiagramLarge;
        _large?.PropertyChanged += OnLargeChanged;
        Follow();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (e.Handled || (e.KeyModifiers & ~KeyModifiers.Shift) != 0)
        {
            return;
        }

        e.Handled = true;
        switch (e.KeySymbol, e.Key)
        {
            case ("+", _) or (_, Key.Add):
                Zoom(DiagramZoom.Step);
                break;
            case ("-", _) or (_, Key.Subtract):
                Zoom(1 / DiagramZoom.Step);
                break;
            case ("0", _) or (_, Key.NumPad0):
                Fit();
                break;
            case (_, Key.Left):
                Move(MoveBy, 0);
                break;
            case (_, Key.Right):
                Move(-MoveBy, 0);
                break;
            case (_, Key.Up):
                Move(0, MoveBy);
                break;
            case (_, Key.Down):
                Move(0, -MoveBy);
                break;
            default:
                e.Handled = false;
                break;
        }
    }

    private void OnLargeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiagramLarge.Current))
        {
            Follow();
        }
    }

    private void Follow()
    {
        var wasOpen = _painter.Written is not null;
        // Before the text: one drawn earlier is laid out at once.
        _zoom.Fit();
        _painter.Written = _large?.Current?.Written;
        if (_large?.IsOpen == true)
        {
            _focusBefore = wasOpen ? _focusBefore : TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            Dispatcher.UIThread.Post(() => Room.Focus(), DispatcherPriority.Loaded);
            return;
        }

        if (!wasOpen)
        {
            return;
        }

        var previous = _focusBefore;
        _focusBefore = null;
        Picture.Picture = null;
        if (ActionOverlay.CanTakeFocusBack(previous))
        {
            previous!.Focus(NavigationMethod.Tab);
        }
        else
        {
            FocusFallback?.Invoke();
        }
    }

    private void Show(Drawn drawn)
    {
        // Only a drawn diagram is opened, and its other theme's drawing has the same text.
        Picture.Picture = drawn.Picture;
        var name = drawn.Picture is { } picture ? DiagramView.NameOf(picture.Kind, picture.Title) : null;
        Heading.Text = name;
        AutomationProperties.SetName(Room, name);
        AutomationProperties.SetHelpText(Room, _painter.Written);
        Take();
    }

    private void Take()
    {
        if (Picture.Picture is { } picture)
        {
            _zoom.Take(picture.Width, picture.Height, Room.Bounds.Width, Room.Bounds.Height);
            Lay();
        }
    }

    private void Zoom(double factor)
    {
        _zoom.Zoom(factor);
        Lay();
    }

    private void Fit()
    {
        _zoom.Fit();
        Lay();
    }

    private void Move(double x, double y)
    {
        _zoom.Move(x, y);
        Lay();
    }

    private void Lay()
    {
        Picture.Scale = _zoom.Scale;
        Canvas.SetLeft(Picture, _zoom.X);
        Canvas.SetTop(Picture, _zoom.Y);
        Percent.Text = _zoom.Scale.ToString("P0", CultureInfo.CurrentCulture);
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        var at = e.GetPosition(Room);
        _zoom.ZoomAt(at.X, at.Y, Math.Pow(DiagramZoom.Step, e.Delta.Y));
        Lay();
        e.Handled = true;
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(Room).Properties.IsLeftButtonPressed)
        {
            _dragged = e.GetPosition(Room);
            e.Pointer.Capture(Room);
        }
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_dragged is { } from)
        {
            var at = e.GetPosition(Room);
            _dragged = at;
            Move(at.X - from.X, at.Y - from.Y);
        }
    }
}
