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
    private readonly WrapPanel _actions;
    private readonly Dictionary<Control, Point> _places = [];

    // Where the bar goes to follows from how large it is.
    private (double Start, double End, double Middle, Rect Page)? _around;

    internal SelectionLayer(TextSelection selection)
    {
        _selection = selection;
        _highlight = new Highlight(selection).Token(Highlight.ColourProperty, "Accent");
        _start = new(selection, isStart: true);
        _end = new(selection, isStart: false);

        // With large words the bar has two lines: none of them is cut.
        _actions = Ui.Wrapped(Button("Copy", selection.Copy), Button("Select all", selection.SelectAll), Button("Share", selection.Share));
        (_actions.ItemSpacing, _actions.LineSpacing) = (Sizes.SmallGap, 0);
        _bar = new Border
        {
            Child = _actions,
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

    /// <summary>The finger rested on a link: its address can be copied as well.</summary>
    internal void AddCopyLink() => _actions.Children.Add(Button("Copy link", _selection.CopyLink));

    /// <summary>Follows the selection and the text under it.</summary>
    internal void Place()
    {
        var lines = _selection.Lines().ToList();
        var (hasStart, hasEnd) = _selection.HasEnds();
        var page = _selection.Page;
        Put(_start, hasStart && lines.Count > 0 ? lines[0] : null);
        Put(_end, hasEnd && lines.Count > 0 ? lines[^1] : null);

        // What is far away counts as beyond the edge it is behind.
        _around = lines.Count == 0 ? (page.Top, page.Bottom, page.Center.X, page)
            : (hasStart ? lines[0].Line.Top : double.NegativeInfinity, hasEnd ? BottomOf(lines[^1]) : double.PositiveInfinity, lines[^1].Line.Right, page);
        _bar.IsVisible = !_selection.IsPulled;
        PutBar();
        _highlight.InvalidateVisual();
    }

    // A line that is cut in its middle, by the fold of a long text or the page's end, has its handle where it is cut.
    private static double BottomOf((Rect Line, Rect Sight) end) =>
        end.Line.Top < end.Sight.Bottom ? Math.Min(end.Line.Bottom, end.Sight.Bottom) : end.Line.Bottom;

    private void Put(Handle handle, (Rect Line, Rect Sight)? end)
    {
        // One that is pulled stays there while its line is out of sight: the finger is on it.
        handle.IsShown = false;
        if (end is var (line, sight))
        {
            var tip = new Point(ReferenceEquals(handle, _start) ? line.Left : line.Right, BottomOf((line, sight)));
            handle.IsShown = tip.Y > sight.Top && tip.Y <= sight.Bottom && tip.X >= sight.Left - 1 && tip.X <= sight.Right + 1;
            handle.Tip = tip;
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
            child.Measure(ReferenceEquals(child, _bar) ? room.Deflate(new Thickness(Sizes.Gap)) : room);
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
        private (IPointer Finger, Point Away)? _held;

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
            if (_selection.IsPulled)
            {
                // By another finger.
                return;
            }

            e.Pointer.Capture(this);

            // The finger is under the line it moves: what counts is as far from it as it was when it came down.
            _held = (e.Pointer, Tip - e.GetPosition(Parent as Visual) - new Point(0, 4));
            _selection.Grab(_isStart);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_held is var (finger, away) && ReferenceEquals(finger, e.Pointer))
            {
                e.Handled = true;
                e.PreventGestureRecognition();
                _selection.PullTo(e.GetPosition(Parent as Visual) + away);
            }
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            e.Handled = true;
            Let(e.Pointer);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            Let(e.Pointer);
        }

        private void Let(IPointer finger)
        {
            if (_held is { } held && ReferenceEquals(held.Finger, finger))
            {
                _held = null;
                _selection.Let();
            }
        }
    }
}
