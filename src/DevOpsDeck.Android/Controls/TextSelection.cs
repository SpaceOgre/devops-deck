using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.Phone.Reading;
using PhoneShell = DevOpsDeck.PhoneUi.Shell;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// A part of a text, selected with a finger as in Android's own texts: hold a word, pull the handles, tap beside it to stop. One
/// at a time on the whole screen, over what shows it, so the text itself is drawn and read aloud as it always was.
/// </summary>
internal sealed class TextSelection
{
    private static readonly TextSelectionStarter _starter = new();

    private readonly Control _text;
    private readonly TopLevel _top;
    private readonly OverlayLayer _over;
    private readonly SelectionLayer _layer;
    private readonly ScrollViewer? _scroll;
    private readonly Phone.Navigation? _navigation;
    private IReadOnlyList<ShownPiece> _pieces;
    private SelectableText _whole;
    private (Control? First, Control? Last, int Count) _drawn;
    private TextPart _part;

    // While a finger pulls: what stays, whether whole words are taken, and where the finger is.
    private TextPart? _kept;
    private bool _byWord;
    private Point _finger;
    private bool _isScrolling;
    private bool _isOver;

    // What the finger rested on, when that was a link.
    private string? _link;

    private TextSelection(Control text, TopLevel top, OverlayLayer over)
    {
        _text = text;
        _top = top;
        _over = over;
        _scroll = text.FindAncestorOfType<ScrollViewer>();
        _navigation = PhoneShell.Current?.Navigation;
        _pieces = TextPieces.Of(text);
        _whole = new([.. _pieces.Select(p => p.Piece)]);
        _drawn = Drawn();
        _layer = new(this);
    }

    internal static TextSelection? Current
    {
        get;
        private set
        {
            field = value;
            Changed?.Invoke();
        }
    }

    /// <summary>A selection began or ended.</summary>
    internal static event Action? Changed;

    /// <summary>Lets a finger select in <paramref name="text"/>: a text block or a Markdown text.</summary>
    internal static T In<T>(T text)
        where T : Control
    {
        _starter.Attach(text);
        return text;
    }

    /// <summary>Ends the selection there is; false when there is none.</summary>
    internal static bool End()
    {
        var current = Current;
        current?.Close();
        return current is not null;
    }

    /// <summary>
    /// Selects the word at <paramref name="at"/>, which is in <paramref name="text"/>. Null where there is none, as on a picture
    /// without a text: nothing of it could be copied.
    /// </summary>
    internal static TextSelection? Begin(Control text, Point at)
    {
        End();
        if (TopLevel.GetTopLevel(text) is not { } top || OverlayLayer.GetOverlayLayer(text) is not { } over)
        {
            return null;
        }

        // Of a long text the end may not be made yet; this makes all of it.
        var viewer = TextPieces.Viewer(text);
        viewer?.SelectAll();
        viewer?.ClearSelection();

        var selection = new TextSelection(text, top, over);
        if (text.TranslatePoint(at, over) is not { } finger || selection.WordAt(finger) is not { } word || selection._whole.Copy(word).Length == 0)
        {
            return null;
        }

        selection.Open(word, finger);
        return selection;
    }

    /// <summary>The finger that began it moved, and takes words with it.</summary>
    internal void Pull(PointerEventArgs e)
    {
        _finger = e.GetPosition(_over);
        Follow();
        ScrollAtEdge();
    }

    /// <summary>A finger is on a handle: the other end stays.</summary>
    internal void Grab(bool isStart)
    {
        var end = isStart ? _part.End : _part.Start;
        (_kept, _byWord) = (new(end, end), false);
        _layer.Place();
    }

    /// <summary>The end that is pulled goes to <paramref name="to"/>.</summary>
    internal void PullTo(Point to)
    {
        _finger = to;
        Follow();
        ScrollAtEdge();
    }

    internal void Let()
    {
        _kept = null;
        _layer.Place();
    }

    /// <summary>A finger pulls it. Another one that comes down meanwhile does nothing to it.</summary>
    internal bool IsPulled => _kept is not null && !_isOver;

    /// <summary>Selects the whole text, and shows what of it is folded away: what is copied is what is seen.</summary>
    internal void SelectAll()
    {
        _text.FindAncestorOfType<Folded>()?.Open();
        Select(_whole.All);
    }

    internal void Copy() => Give((activity, text) => activity.Copy("Text", text));

    internal void Share() => Give((activity, text) => activity.Share(null, text));

    internal void CopyLink()
    {
        var link = _link!;
        Close();
        MainActivity.Current?.Copy("Link", link);
    }

    // Android takes no more than about a megabyte from an app at once.
    private void Give(Action<MainActivity, string> give)
    {
        var text = _whole.Copy(_part);
        if (text.Length == 0)
        {
            // Closed without a word, it would seem copied, and the clipboard would still have what it had.
            PhoneShell.Current?.Notice("There is no text in what is selected.");
            return;
        }

        Close();
        try
        {
            if (MainActivity.Current is { } activity)
            {
                give(activity, text);
            }
        }
        catch (Java.Lang.RuntimeException)
        {
            PhoneShell.Current?.Notice("That is more text than Android takes at once. Select less of it.");
        }
    }

    private void Open(TextPart word, Point finger)
    {
        Current = this;
        (_part, _kept, _byWord, _finger) = (word, word, true, finger);
        _link = _whole.Link(word);
        if (_link is not null)
        {
            _layer.AddCopyLink();
        }

        _over.Children.Add(_layer);
        _text.LayoutUpdated += OnLayout;
        _text.DetachedFromVisualTree += OnGone;
        _over.SizeChanged += OnResized;
        _navigation?.Changed += Close;
        _top.AddHandler(InputElement.TappedEvent, OnTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        _top.AddHandler(InputElement.PullGestureEvent, OnPagePulled, RoutingStrategies.Bubble, handledEventsToo: true);
        _top.AddHandler(InputElement.PullGestureEndedEvent, OnPageLet, RoutingStrategies.Bubble, handledEventsToo: true);
        _layer.Place();
        MainActivity.Current?.Window?.DecorView.PerformHapticFeedback(Android.Views.FeedbackConstants.LongPress);
    }

    private void Close()
    {
        if (_isOver)
        {
            return;
        }

        _isOver = true;
        Current = null;
        _over.Children.Remove(_layer);
        _text.LayoutUpdated -= OnLayout;
        _text.DetachedFromVisualTree -= OnGone;
        _over.SizeChanged -= OnResized;
        _navigation?.Changed -= Close;
        _top.RemoveHandler(InputElement.TappedEvent, OnTapped);
        _top.RemoveHandler(InputElement.PullGestureEvent, OnPagePulled);
        _top.RemoveHandler(InputElement.PullGestureEndedEvent, OnPageLet);
    }

    private void OnGone(object? sender, VisualTreeAttachmentEventArgs e) => Close();

    private void OnResized(object? sender, SizeChangedEventArgs e) => _layer.Place();

    // A page that is pulled down to refresh is moved without a layout, so nothing says where its text is.
    private void OnPagePulled(object? sender, PullGestureEventArgs e) => _layer.Opacity = 0;

    private void OnPageLet(object? sender, PullGestureEndedEventArgs e) => _layer.Opacity = 1;

    // A finger that taps anywhere but on the handles and the bar stops it. One that scrolls does not tap.
    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (!IsPulled && (e.Source is not Visual source || !(ReferenceEquals(source, _layer) || _layer.IsVisualAncestorOf(source))))
        {
            Close();
        }
    }

    private void OnLayout(object? sender, EventArgs e)
    {
        if (!_text.IsEffectivelyVisible || !FollowText())
        {
            Close();
            return;
        }

        // The text moved under a finger that rests: at the edge it scrolls.
        if (_isScrolling && IsPulled)
        {
            Follow();
        }

        _layer.Place();
    }

    // Drawn anew (names that arrived, the colours of code), a text that reads the same keeps its selection.
    private bool FollowText()
    {
        var drawn = Drawn();
        if (drawn == _drawn)
        {
            return true;
        }

        _drawn = drawn;
        _pieces = TextPieces.Of(_text);
        var (before, now) = (_whole, new SelectableText([.. _pieces.Select(p => p.Piece)]));
        _whole = now;
        return now.Reads(before);
    }

    private (Control? First, Control? Last, int Count) Drawn() =>
        TextPieces.Blocks(_text) is { Count: > 0 } blocks ? (blocks[0], blocks[^1], blocks.Count) : (null, null, 0);

    private void Follow()
    {
        if (_kept is not { } kept)
        {
            return;
        }

        if (_byWord)
        {
            if (WordAt(_finger) is { } word)
            {
                Select(kept.With(word));
            }
        }
        else if (PlaceAt(_finger) is { } at && _whole.At(at.Piece, at.Place) is var to && to != kept.Start)
        {
            // Past the other end the two change places; on it, what was selected last stays.
            Select(TextPart.Between(kept.Start, to));
        }
    }

    private void Select(TextPart part)
    {
        if (_part != part)
        {
            _part = part;
            _layer.Place();
        }
    }

    private TextPart? WordAt(Point finger) => PlaceAt(finger) is { } at ? _whole.Word(at.Piece, at.Place) : null;

    // Only what is seen has a place: not what is folded away or moved out sideways, and not what of a long text is far away,
    // which is not in the tree.
    private (int Piece, int Place)? PlaceAt(Point finger)
    {
        (int Piece, Rect Bounds)? nearest = null;
        var least = (Down: double.PositiveInfinity, Aside: double.PositiveInfinity);
        for (var i = 0; i < _pieces.Count; i++)
        {
            if (Seen(_pieces[i].Control) is not { Width: > 0, Height: > 0 } bounds)
            {
                continue;
            }

            var away = (Down: Away(finger.Y, bounds.Top, bounds.Bottom), Aside: Away(finger.X, bounds.Left, bounds.Right));
            if (away.CompareTo(least) < 0)
            {
                (nearest, least) = ((i, bounds), away);
            }
        }

        if (nearest is not var (piece, within))
        {
            return null;
        }

        if (_pieces[piece].Words is not { } words)
        {
            return (piece, finger.Y < within.Center.Y ? 0 : 1);
        }

        var inside = new Point(Math.Clamp(finger.X, within.Left, within.Right), Math.Clamp(finger.Y, within.Top, within.Bottom - 1));
        return _over.TranslatePoint(inside, words) is { } at
            ? (piece, words.TextLayout.HitTestPoint(at - new Point(words.Padding.Left, words.Padding.Top)).TextPosition)
            : null;

        static double Away(double at, double from, double to) => Math.Max(0, Math.Max(from - at, at - to));
    }

    private Rect? BoundsOf(Control control) =>
        control.GetVisualParent() is not null && control.TransformToVisual(_over) is { } to ? new Rect(control.Bounds.Size).TransformToAABB(to) : null;

    private Rect? Seen(Control control) => BoundsOf(control)?.Intersect(Sight(control));

    /// <summary>What of the screen shows <paramref name="control"/>: not what scrolled away under a header, or sideways.</summary>
    private Rect Sight(Visual control) => Clipped(new(_over.Bounds.Size), control, _top);

    // What is left of a place inside everything that clips it, from a control up to one around it.
    private Rect Clipped(Rect sight, Visual control, Visual? end)
    {
        for (var around = control; around is not null && !ReferenceEquals(around, end); around = around.GetVisualParent())
        {
            if (around.ClipToBounds && around.TransformToVisual(_over) is { } to)
            {
                sight = sight.Intersect(new Rect(around.Bounds.Size).TransformToAABB(to));
            }
        }

        return sight;
    }

    /// <summary>The selected lines, where they are now, and what of the screen shows them. In the order they are read.</summary>
    internal IEnumerable<(Rect Line, Rect Sight)> Lines()
    {
        for (var i = 0; i < _pieces.Count; i++)
        {
            var control = _pieces[i].Control;
            if (_whole.In(i, _part) is not { } within || control.GetVisualParent() is null || control.TransformToVisual(_over) is not { } to)
            {
                continue;
            }

            var sight = Sight(control);
            if (_pieces[i].Words is not { } words)
            {
                yield return (new Rect(control.Bounds.Size).TransformToAABB(to), sight);
                continue;
            }

            var from = new Point(words.Padding.Left, words.Padding.Top);
            foreach (var line in words.TextLayout.HitTestTextRange(within.Start, within.End - within.Start))
            {
                yield return (line.Translate(from).TransformToAABB(to), sight);
            }
        }
    }

    /// <summary>Whether the first and the last selected character are among what has a place: far away they have none.</summary>
    internal (bool Start, bool End) HasEnds()
    {
        var pieces = Enumerable.Range(0, _pieces.Count).Where(i => _whole.In(i, _part) is not null).ToList();
        return pieces.Count == 0 ? (false, false) : (_pieces[pieces[0]].Control.GetVisualParent() is not null, _pieces[pieces[^1]].Control.GetVisualParent() is not null);
    }

    /// <summary>What of the screen shows the whole text's surroundings: the page between its header and what is under it.</summary>
    internal Rect Page => _scroll is null ? new(_over.Bounds.Size) : Sight(_scroll);

    // A handle held at the edge of the page scrolls it, as far as the text goes.
    private void ScrollAtEdge()
    {
        if (_isScrolling || _scroll is null || Speed() == 0)
        {
            return;
        }

        _isScrolling = true;
        TimeSpan? last = null;
        _top.RequestAnimationFrame(Frame);

        void Frame(TimeSpan time)
        {
            var speed = Speed();
            if (_isOver || !IsPulled || speed == 0)
            {
                _isScrolling = false;
                return;
            }

            // A frame that came late does not jump.
            var seconds = last is { } before ? Math.Min(0.05, (time - before).TotalSeconds) : 0;
            last = time;
            _scroll.Offset = _scroll.Offset.WithY(Math.Clamp(_scroll.Offset.Y + (speed * seconds), 0, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height)));
            _top.RequestAnimationFrame(Frame);
        }
    }

    private double Speed()
    {
        var page = Page;
        var speed = SelectionBar.Speed(_finger.Y, page.Top, page.Bottom, Sizes.Touch, 900);

        // As far as the text is shown: not into what is folded away under it.
        if (speed == 0 || BoundsOf(_text) is not { } all)
        {
            return 0;
        }

        var text = Clipped(all, _text, _text.FindAncestorOfType<ScrollContentPresenter>());
        return (speed < 0 ? text.Top < page.Top : text.Bottom > page.Bottom) ? speed : 0;
    }
}

/// <summary>What begins a selection: a finger that rests on a text.</summary>
internal sealed class TextSelectionStarter
{
    // One finger at a time: the pointer that came down on a text last, and the selection it began. Another one that comes down
    // while a selection is pulled is nobody's.
    private IPointer? _pointer;
    private TextSelection? _pulled;

    internal void Attach(Control text)
    {
        if (text is TextBlock { Background: null } words)
        {
            // Between its words too.
            words.Background = Brushes.Transparent;
        }

        if (text is MarkdownView)
        {
            // Its viewer's own selection is a mouse's: two taps would begin one that nothing here shows.
            text.AddHandler(MarkView.Avalonia.MarkdownViewer.SelectionChangedEvent, (_, _) => TextPieces.Viewer(text)?.ClearSelection());
        }

        text.AddHandler(InputElement.PointerPressedEvent, (_, e) => Press(e.Pointer), RoutingStrategies.Tunnel, handledEventsToo: true);
        text.AddHandler(InputElement.HoldingEvent, (_, e) => Hold(text, e), RoutingStrategies.Bubble, handledEventsToo: true);
        text.AddHandler(InputElement.PointerMovedEvent, (_, e) => Move(text, e), RoutingStrategies.Tunnel, handledEventsToo: true);
        text.AddHandler(InputElement.PointerReleasedEvent, (_, e) => e.Handled |= Let(e.Pointer), RoutingStrategies.Tunnel, handledEventsToo: true);
        text.AddHandler(InputElement.PointerCaptureLostEvent, (_, e) => Let(e.Pointer), RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);

        // The viewer's own menu, which had "Select all": the bar is in its place.
        text.AddHandler(InputElement.ContextRequestedEvent, (_, e) => e.Handled = true, RoutingStrategies.Tunnel);
    }

    private void Press(IPointer pointer)
    {
        if (TextSelection.Current is not { IsPulled: true })
        {
            (_pointer, _pulled) = (pointer, null);
        }
    }

    private void Hold(Control text, HoldingRoutedEventArgs e)
    {
        if (e.HoldingState != HoldingState.Started || TextSelection.Current is { IsPulled: true }
            || _pointer is not { } pointer || e.Source is not Visual source || source.TranslatePoint(e.Position, text) is not { } at)
        {
            return;
        }

        if (TextSelection.Begin(text, at) is { } selection)
        {
            // From here the finger is the selection's: what it rests on is not tapped when it is lifted, and nothing scrolls.
            e.Handled = true;
            pointer.Capture(text);

            // Set again: what had the finger until now lost it, which lets go of it here too.
            (_pointer, _pulled) = (pointer, selection);
        }
    }

    private void Move(Control text, PointerEventArgs e)
    {
        if (_pulled is { } selection && ReferenceEquals(e.Pointer, _pointer))
        {
            e.PreventGestureRecognition();
            selection.Pull(e);
        }

        // A finger that moves scrolls (a gesture sees handled moves too); a Markdown viewer would select the text under it.
        e.Handled |= text is MarkdownView || _pulled is not null;
    }

    private bool Let(IPointer pointer)
    {
        if (!ReferenceEquals(pointer, _pointer))
        {
            return false;
        }

        _pointer = null;
        if (_pulled is not { } selection)
        {
            return false;
        }

        _pulled = null;
        selection.Let();
        return true;
    }
}
