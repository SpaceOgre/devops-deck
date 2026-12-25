using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Diagrams;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Diagrams;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>A diagram opened large: the fingers move it and change its size, as the buttons under it do.</summary>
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
    private readonly Border _header = new Border { BorderThickness = new Thickness(0, 0, 0, 1) }.Token(Border.BorderBrushProperty, "Border.Subtle");

    internal LargeDiagramView(Shell shell, DiagramScreen screen)
    {
        _shell = shell;
        _screen = screen;
        Head(DiagramCard.KindOf(screen.Written));
        _room = new Room(_canvas);
        _room.SizeChanged += (_, _) => Take();
        _room.PointerPressed += (_, e) => _large.Pressed(e.Pointer.Id, e.GetPosition(_room).X, e.GetPosition(_room).Y, TimeSpan.FromMilliseconds(e.Timestamp));
        _room.PointerMoved += (_, e) => _large.Moved(e.Pointer.Id, e.GetPosition(_room).X, e.GetPosition(_room).Y);
        _room.PointerReleased += (_, e) => _large.Released(e.Pointer.Id, TimeSpan.FromMilliseconds(e.Timestamp));
        _room.PointerCaptureLost += (_, e) => _large.Lost(e.Pointer.Id);
        _large.Changed += Lay;

        var smaller = Round("Icon.Minus", _large.Smaller, "Smaller");
        var larger = Round("Icon.Plus", _large.Larger, "Larger");
        var all = Ui.Secondary("Show all", _large.ShowAll);
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = Sizes.Gap, Margin = new Thickness(Sizes.Edge, Sizes.IconGap, Sizes.Edge, Sizes.Edge) };
        buttons.Children.AddRange([smaller, larger.At(column: 1), all.At(column: 3)]);
        Children.Add(_header);
        Children.Add(_room.At(row: 1));
        Children.Add(buttons.At(row: 2));
        _ = new DiagramPainter(this, Show) { Written = screen.Written };
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen == _screen;

    private static Button Round(string icon, Action run, string name)
    {
        var button = Ui.Secondary(string.Empty, run);
        button.Content = Ui.Icon(icon, colour: "Text.Primary");
        return button.Named(name);
    }

    private void Head(string name)
    {
        var title = Ui.Text(name, colour: "Text.Secondary", wrap: false);
        AutomationProperties.SetHeadingLevel(title, 1);
        var copy = Ui.Flat(Ui.Icon("Icon.Copy", Sizes.BarIcon), () => MainActivity.Current?.Copy("The diagram's text", _screen.Written), "Copy text");
        _header.Child = ItemHeader.Build(_shell, title, name, _screen.Address, copy);
    }

    // Only a diagram that was drawn is opened, and in the other theme it has the same text.
    private void Show(Drawn drawn)
    {
        if (drawn.Picture is not { } picture)
        {
            return;
        }

        _canvas.Picture = picture;
        Head(picture.Title ?? picture.Kind);

        // As one name: a help text would be read in the name's place.
        _room.Named($"{DiagramNames.Of(picture.Kind, picture.Title)}. {_screen.Written}");
        Take();
    }

    private void Take()
    {
        if (_canvas.Picture is { } picture && Application.Current!.TryGetResource(TextSize.Base, null, out var size) && size is double text)
        {
            _large.Take(picture, _room.Bounds.Width, _room.Bounds.Height, text);
        }
    }

    // It is moved as a whole and not drawn anew for each step of a finger.
    private void Lay() => _canvas.RenderTransform = new MatrixTransform(Matrix.CreateScale(_large.Scale, _large.Scale) * Matrix.CreateTranslation(_large.X, _large.Y));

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
