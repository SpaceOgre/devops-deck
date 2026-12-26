using Android.Content;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Design.Diagrams;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Diagrams;
using DevOpsDeck.PhoneUi.Controls;
using AccessibilityManager = Android.Views.Accessibility.AccessibilityManager;
using Button = Avalonia.Controls.Button;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>
/// A diagram opened large on the whole screen: the fingers move it and change its size, as the buttons over it do. One tap
/// hides the buttons or shows them again; with a screen reader on they stay.
/// </summary>
internal sealed class LargeDiagramView : ScreenView
{
    private readonly Shell _shell;
    private readonly DiagramScreen _screen;
    private readonly LargeDiagram _large = new();
    private readonly DiagramCanvas _canvas = new()
    {
        Scale = 1,
        Font = DiagramView.Font,
        MonoFont = DiagramView.MonoFont,
        IsHitTestVisible = false,
        RenderTransformOrigin = RelativePoint.TopLeft,
    };

    private readonly Room _room;
    private readonly Stage _stage;
    private readonly Grid _atTopLeft = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = Sizes.Gap };
    private readonly StackPanel _atTopRight;
    private readonly StackPanel _atBottomRight;
    private readonly TextBlock _name = Ui.Small(string.Empty, "Text.Primary");
    private readonly DispatcherTimer _oneTap = new() { Interval = LargeDiagram.TapWait };

    internal LargeDiagramView(Shell shell, DiagramScreen screen)
    {
        _shell = shell;
        _screen = screen;
        _room = new Room(_canvas);
        _room.PointerPressed += (_, e) => _large.Pressed(e.Pointer.Id, e.GetPosition(_room).X, e.GetPosition(_room).Y, TimeSpan.FromMilliseconds(e.Timestamp));
        _room.PointerMoved += (_, e) => _large.Moved(e.Pointer.Id, e.GetPosition(_room).X, e.GetPosition(_room).Y);
        _room.PointerReleased += (_, e) =>
        {
            AskForScreenReader();
            _large.Released(e.Pointer.Id, TimeSpan.FromMilliseconds(e.Timestamp));
            _oneTap.Stop();
            if (_large.IsTapPending)
            {
                _oneTap.Start();
            }
        };
        _room.PointerCaptureLost += (_, e) => _large.Lost(e.Pointer.Id);
        _oneTap.Tick += (_, _) =>
        {
            _oneTap.Stop();
            _large.Waited();
        };
        _large.Changed += Lay;

        _name.TextWrapping = TextWrapping.NoWrap;
        _name.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetHeadingLevel(_name, 1);
        _name.Text = DiagramCard.KindOf(screen.Written);
        _atTopLeft.Children.Add(Round(Ui.Icon("Icon.Back", Sizes.BarIcon, "Text.Primary"), shell.Back, "Back"));
        _atTopLeft.Children.Add(Floating(new Border { Child = _name, Padding = new Thickness(Sizes.IconGap, Sizes.Gap) }, Sizes.Touch / 2).At(column: 1));

        var copy = Round(Ui.Icon("Icon.Copy", Sizes.BarIcon, "Text.Primary"), () => MainActivity.Current?.Copy("The diagram's text", _screen.Written), "Copy text");
        _atTopRight = Ui.Row(Sizes.Gap, copy);
        if (_screen.Address is { } address)
        {
            _atTopRight.Children.Add(Round(Ui.Icon("Icon.Phone.Share", Sizes.BarIcon, "Text.Primary"), () => MainActivity.Current?.Share(DiagramCard.KindOf(_screen.Written), address), "Share the link"));
            _atTopRight.Children.Add(Round(Ui.Icon("Icon.External", Sizes.BarIcon, "Text.Primary"), () => _shell.OpenInBrowser(address), "Open in the browser"));
        }

        _atBottomRight = Ui.Row(
            Sizes.Gap,
            Round(Ui.Icon("Icon.Minus", colour: "Text.Primary"), _large.Smaller, "Smaller"),
            Round(Ui.Icon("Icon.Plus", colour: "Text.Primary"), _large.Larger, "Larger"),
            Round(Ui.Text("Show all", wrap: false), _large.ShowAll, "Show all", Sizes.IconGap));

        _stage = new Stage(_room, _atTopLeft, _atTopRight, _atBottomRight);
        _stage.Arranged += Take;
        SetRowSpan(_stage, 3);
        Children.Add(_stage);
        _ = new DiagramPainter(this, Show) { Written = screen.Written };
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen == _screen;

    // Also when the app is come back to, where a screen reader may have been turned on.
    internal override void Opened() => AskForScreenReader();

    internal override void Closed() => _oneTap.Stop();

    // With one on the buttons never hide. Those that were hidden before are in its reach all the same.
    private void AskForScreenReader() => _large.AlwaysShowsButtons =
        Android.App.Application.Context.GetSystemService(Context.AccessibilityService) is AccessibilityManager { IsTouchExplorationEnabled: true };

    // A round button on a background of its own: solid enough to be read over any drawing, with a thin line around it.
    private static Button Round(Control content, Action run, string name, double sides = 0)
    {
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Center;
        var button = Ui.Flat(Floating(new Border { Child = content, Padding = new Thickness(sides, 0) }, Sizes.Touch / 2), run, name);
        button.Padding = default;
        button.CornerRadius = new CornerRadius(Sizes.Touch / 2);
        return button;
    }

    private static Panel Floating(Control content, double corner) => new()
    {
        MinWidth = Sizes.Touch,
        MinHeight = Sizes.Touch,
        Children =
        {
            new Border { CornerRadius = new CornerRadius(corner), BorderThickness = new Thickness(1), Opacity = LargeDiagram.ButtonSolidness }
                .Token(Border.BackgroundProperty, "Surface.Raised").Token(Border.BorderBrushProperty, "Border.Strong"),
            content,
        },
    };

    // Only a diagram that was drawn is opened, and in the other theme it has the same text.
    private void Show(Drawn drawn)
    {
        if (drawn.Picture is not { } picture)
        {
            return;
        }

        _canvas.Picture = picture;
        _name.Text = picture.Title ?? picture.Kind;

        // As one name: a help text would be read in the name's place.
        _room.Named($"{DiagramNames.Of(picture.Kind, picture.Title)}. {_screen.Written}");

        // Looked at once the name has its width, which moves what is free of the buttons.
        _stage.InvalidateArrange();
    }

    private void Take()
    {
        if (_canvas.Picture is { } picture && Application.Current!.TryGetResource(TextSize.Base, null, out var size) && size is double text)
        {
            _large.Take(picture, _room.Bounds.Width, _room.Bounds.Height, text, AreaOf(_atTopLeft), AreaOf(_atTopRight), AreaOf(_atBottomRight));
        }
    }

    // With the gap that is kept between a button and the drawing.
    private static RoomArea AreaOf(Control buttons) =>
        new(buttons.Bounds.Left - Sizes.Gap, buttons.Bounds.Top - Sizes.Gap, buttons.Bounds.Right + Sizes.Gap, buttons.Bounds.Bottom + Sizes.Gap);

    // The drawing is moved as a whole and not drawn anew for each step of a finger. Hidden buttons stay for a screen reader
    // and other services of Android's: they only are not seen and not touched.
    private void Lay()
    {
        _canvas.RenderTransform = new MatrixTransform(Matrix.CreateScale(_large.Scale, _large.Scale) * Matrix.CreateTranslation(_large.X, _large.Y));
        foreach (var group in new Control[] { _atTopLeft, _atTopRight, _atBottomRight })
        {
            group.Opacity = _large.AreButtonsShown ? 1 : 0;
            group.IsHitTestVisible = _large.AreButtonsShown;
        }
    }

    /// <summary>The drawing on the whole screen, and the buttons in its corners.</summary>
    private sealed class Stage : Panel
    {
        internal Stage(Control room, Control topLeft, Control topRight, Control bottomRight)
        {
            // In the order a screen reader goes through them; the drawing is under the buttons whatever the order.
            Place(topLeft, HorizontalAlignment.Left, VerticalAlignment.Top);
            Place(topRight, HorizontalAlignment.Right, VerticalAlignment.Top);
            room.ZIndex = -1;
            Children.Add(room);
            Place(bottomRight, HorizontalAlignment.Right, VerticalAlignment.Bottom);
        }

        /// <summary>Raised when everything has its place.</summary>
        internal event Action? Arranged;

        protected override Size MeasureOverride(Size availableSize)
        {
            var size = base.MeasureOverride(availableSize);

            // The name takes what the buttons on the right leave.
            var (left, right) = (Children[0], Children[1]);
            left.Measure(availableSize.WithWidth(Math.Max(0, availableSize.Width - right.DesiredSize.Width)));
            return size;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var size = base.ArrangeOverride(finalSize);
            Arranged?.Invoke();
            return size;
        }

        private void Place(Control control, HorizontalAlignment across, VerticalAlignment down)
        {
            (control.HorizontalAlignment, control.VerticalAlignment) = (across, down);
            control.Margin = new Thickness(Sizes.IconGap);
            Children.Add(control);
        }
    }

    /// <summary>Where the diagram is looked at. A screen reader has its name and its text.</summary>
    private sealed class Room : Canvas
    {
        internal Room(DiagramCanvas canvas)
        {
            Background = Brushes.Transparent;
            ClipToBounds = true;
            Children.Add(canvas);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new SpokenPeer(this);
    }
}
