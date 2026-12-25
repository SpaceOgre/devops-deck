using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.Phone.Reading;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>A selection as it looks: the colour over its lines, a handle at each end, and the bar with what can be done.</summary>
internal sealed class SelectionLayer : Panel
{
    private readonly TextSelection _selection;
    private readonly Highlight _highlight;
    private readonly Handle _start;
    private readonly Handle _end;
    private readonly Border _bar;
    private readonly Dictionary<Control, Point> _places = [];

    // Where the bar goes to follows from how large it is.
    private (double Start, double End, double Middle, Rect Page)? _around;

    internal SelectionLayer(TextSelection selection)
    {
        _selection = selection;
        _highlight = new Highlight(selection).Token(Highlight.ColourProperty, "Accent");
        _start = new(selection, isStart: true);
        _end = new(selection, isStart: false);
        var actions = Ui.Row(Sizes.SmallGap, Button("Copy", selection.Copy), Button("Select all", selection.SelectAll), Button("Share", selection.Share));
        _bar = new Border
        {
            Child = actions,
            CornerRadius = new CornerRadius(Sizes.Touch / 2),
            BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 4, Blur = 12, Color = Color.FromArgb(0x66, 0, 0, 0) }),
        }.Token(Border.BackgroundProperty, "Surface.Hover").Token(Border.BorderBrushProperty, "Border.Default");
        Children.AddRange([_highlight, _start, _end, _bar]);
    }

    private static Button Button(string text, Action run)
    {
        var button = Ui.Flat(Ui.Text(text, wrap: false), run, text);
        button.Padding = new Thickness(Sizes.Edge, Sizes.Gap);
        button.CornerRadius = new CornerRadius(Sizes.Touch / 2);
        return button;
    }

    /// <summary>Follows the selection and the text under it.</summary>
    internal void Place()
    {
        var lines = _selection.Lines().ToList();
        var (hasStart, hasEnd) = _selection.HasEnds();
        var page = _selection.Page;
        Put(_start, hasStart && lines.Count > 0 ? (lines[0].Line.BottomLeft, lines[0].Sight) : null);
        Put(_end, hasEnd && lines.Count > 0 ? (lines[^1].Line.BottomRight, lines[^1].Sight) : null);

        // What is far away counts as beyond the edge it is behind.
        _around = lines.Count == 0 ? (page.Top, page.Bottom, page.Center.X, page)
            : (hasStart ? lines[0].Line.Top : double.NegativeInfinity, hasEnd ? lines[^1].Line.Bottom : double.PositiveInfinity, lines[^1].Line.Right, page);
        _bar.IsVisible = !_selection.IsPulled;
        PutBar();
        _highlight.InvalidateVisual();
    }

    private void Put(Handle handle, (Point Tip, Rect Sight)? end)
    {
        // One that is pulled stays there while its line is out of sight: the finger is on it.
        handle.IsShown = end is var (tip, sight) && tip.Y > sight.Top && tip.Y <= sight.Bottom + 1 && tip.X >= sight.Left - 1 && tip.X <= sight.Right + 1;
        if (end is var (at, _))
        {
            handle.Tip = at;
            Move(handle, handle.Corner(Bounds.Width));
        }
    }

    private void PutBar()
    {
        if (_around is not { } around)
        {
            return;
        }

        var size = _bar.DesiredSize;
        Move(_bar, new(
            SelectionBar.Left(around.Middle, size.Width, Sizes.Gap, Bounds.Width),
            SelectionBar.Top(around.Start, around.End, Handle.Drop, size.Height, Sizes.Gap, around.Page.Top, around.Page.Bottom)));
    }

    // Only what moved is laid out again: this is called after every layout.
    private void Move(Control control, Point to)
    {
        if (!_places.TryGetValue(control, out var at) || at != to)
        {
            _places[control] = to;
            InvalidateArrange();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var room = (Parent as Control)?.Bounds.Size ?? default;
        foreach (var child in Children)
        {
            child.Measure(room);
        }

        return room;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        PutBar();
        foreach (var child in Children)
        {
            child.Arrange(ReferenceEquals(child, _highlight) ? new Rect(finalSize) : new Rect(_places.GetValueOrDefault(child), child.DesiredSize));
        }

        return finalSize;
    }

    /// <summary>The colour over the selected lines, thin enough to read them through it.</summary>
    private sealed class Highlight : Control
    {
        internal static readonly StyledProperty<IBrush?> ColourProperty = AvaloniaProperty.Register<Highlight, IBrush?>("Colour");

        private readonly TextSelection _selection;

        static Highlight() => AffectsRender<Highlight>(ColourProperty);

        internal Highlight(TextSelection selection)
        {
            _selection = selection;
            IsHitTestVisible = false;
        }

        public override void Render(DrawingContext context)
        {
            if (GetValue(ColourProperty) is not { } colour)
            {
                return;
            }

            using var faint = context.PushOpacity(0.35);
            foreach (var (line, sight) in _selection.Lines())
            {
                var seen = line.Intersect(sight);
                if (seen is { Width: > 0, Height: > 0 })
                {
                    context.FillRectangle(colour, seen);
                }
            }
        }
    }

    /// <summary>A handle: a drop that hangs from its end of the selection, in as much room as a finger needs.</summary>
    private sealed class Handle : Panel
    {
        /// <summary>The drop's size.</summary>
        internal const double Drop = 22;

        // From the end of the selection to the side of the room, on the side of the selected text.
        private const double Inside = 6;

        private readonly TextSelection _selection;
        private readonly bool _isStart;
        private readonly Border _drop;
        private Point? _held;

        internal Handle(TextSelection selection, bool isStart)
        {
            _selection = selection;
            _isStart = isStart;
            Width = Height = Sizes.Touch;
            Background = Brushes.Transparent;
            _drop = new Border
            {
                Width = Drop,
                Height = Drop,
                CornerRadius = isStart ? new CornerRadius(Drop / 2, 0, Drop / 2, Drop / 2) : new CornerRadius(0, Drop / 2, Drop / 2, Drop / 2),
                HorizontalAlignment = isStart ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = isStart ? new Thickness(0, 0, Inside, 0) : new Thickness(Inside, 0, 0, 0),
            }.Token(Border.BackgroundProperty, "Accent");
            Children.Add(_drop);

            // Touch by touch: the bar's buttons say what it is for to a screen reader.
            Avalonia.Automation.AutomationProperties.SetAccessibilityView(this, Avalonia.Automation.AccessibilityView.Raw);
        }

        internal Point Tip { get; set; }

        /// <summary>Its end is in sight. Under a finger it keeps the finger, without being seen.</summary>
        internal bool IsShown
        {
            set
            {
                _drop.Opacity = value ? 1 : 0;
                IsHitTestVisible = value || _held is not null;
            }
        }

        /// <summary>Its room's corner: the drop never leaves the screen.</summary>
        internal Point Corner(double width) => _isStart
            ? new(Math.Max(Tip.X, Drop) + Inside - Sizes.Touch, Tip.Y)
            : new(Math.Min(Tip.X, width - Drop) - Inside, Tip.Y);

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            e.Handled = true;
            e.PreventGestureRecognition();
            e.Pointer.Capture(this);

            // The finger is under the line it moves: what counts is as far from it as it was when it came down.
            _held = Tip - e.GetPosition(Parent as Visual) - new Point(0, 4);
            _selection.Grab(_isStart);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_held is { } held)
            {
                e.Handled = true;
                e.PreventGestureRecognition();
                _selection.PullTo(e.GetPosition(Parent as Visual) + held);
            }
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            e.Handled = true;
            Let();
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            Let();
        }

        private void Let()
        {
            if (_held is not null)
            {
                _held = null;
                _selection.Let();
            }
        }
    }
}
