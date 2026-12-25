using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// Joins a message dialog's box to its mentions (<see cref="ActionPipeline.Mentions"/>), or, while it has the focus, a form's
/// (<see cref="MentionBox"/>): tells the model where each
/// change happens, moves the list's keys before the box and the dialog see them, inserts what was chosen, places the
/// list at its mark and tints the chosen mentions. Without a session it does nothing.
/// </summary>
internal sealed class MentionInput
{
    private readonly Control _overlay;
    private readonly ConfirmDialog _dialog;
    private readonly Canvas _layer;
    private readonly MentionList _list;
    private ActionPipeline? _pipeline;
    private MentionSession? _session;
    private TextBox? _box;
    private TextHighlights? _highlights;
    private bool _typed;
    private bool _inserting;

    // The key that started a search, for as long as it is held down.
    private Key? _spent;
    private Size _natural;

    public MentionInput(Control overlay, ConfirmDialog dialog, Canvas layer, MentionList list)
    {
        _overlay = overlay;
        _dialog = dialog;
        _layer = layer;
        _list = list;

        // Above the dialog, so these run first: the list's Enter, Tab and Esc never reach the box or the dialog.
        overlay.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        overlay.AddHandler(InputElement.TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
        overlay.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        // After the box had the key: what it did not change is no longer expected.
        overlay.AddHandler(InputElement.KeyDownEvent, (_, _) => _session?.Draft.Settle(keepPaste: true), RoutingStrategies.Bubble, handledEventsToo: true);
        overlay.AddHandler(InputElement.PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel, handledEventsToo: true);
        overlay.AddHandler(InputElement.GotFocusEvent, OnGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        overlay.AddHandler(InputElement.KeyUpEvent, (_, _) => _spent = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        dialog.TemplateApplied += (_, _) => Attach(_dialog.CommentBox, _dialog.CommentHighlights);
        list.Chosen += (_, _) => AcceptSelected();
        list.SearchChosen += (_, _) => Search();
        overlay.LayoutUpdated += (_, _) => Place();
    }

    public void SetPipeline(ActionPipeline? pipeline)
    {
        if (_pipeline is not null)
        {
            _pipeline.PropertyChanged -= OnPipelineChanged;
            _pipeline.MentionSuggestRequested -= OnSuggestRequested;
            _pipeline.MentionPickRequested -= OnPickRequested;
        }

        _pipeline = pipeline;
        if (_pipeline is not null)
        {
            _pipeline.PropertyChanged += OnPipelineChanged;
            _pipeline.MentionSuggestRequested += OnSuggestRequested;
            _pipeline.MentionPickRequested += OnPickRequested;
        }

        SetSession(_pipeline?.Mentions);
    }

    // A form's box is joined while it has the focus; the message's is the one that is left.
    private void OnGotFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TextBox box && !ReferenceEquals(box, _box) && MentionBox.GetMentions(box) is { } mentions)
        {
            SetSession(null);
            Attach(box, null);
            SetSession(mentions.Session);
        }
    }

    private void Leave()
    {
        if (_box is not null && !ReferenceEquals(_box, _dialog.CommentBox))
        {
            SetSession(null);
            Attach(_dialog.CommentBox, _dialog.CommentHighlights);
            SetSession(_pipeline?.Mentions);
        }
    }

    private void Attach(TextBox? box, TextHighlights? highlights)
    {
        if (_box is not null)
        {
            _box.PropertyChanged -= OnBoxChanged;
            _box.CopyingToClipboard -= OnCopying;
            _box.CuttingToClipboard -= OnCopying;
            _box.PastingFromClipboard -= OnPasting;
            _box.LostFocus -= OnBoxLostFocus;
        }

        _box = box;
        _highlights = highlights;
        if (_box is not null)
        {
            _box.PropertyChanged += OnBoxChanged;
            _box.CopyingToClipboard += OnCopying;
            _box.CuttingToClipboard += OnCopying;
            _box.PastingFromClipboard += OnPasting;
            _box.LostFocus += OnBoxLostFocus;
        }

        Highlight();
    }

    private void OnPipelineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ActionPipeline.Mentions))
        {
            SetSession(_pipeline?.Mentions);
        }
        else if (e.PropertyName == nameof(ActionPipeline.PendingForm))
        {
            Leave();
        }
        else if (e.PropertyName == nameof(ActionPipeline.IsPreviewing) && _pipeline?.IsPreviewing == true)
        {
            _session?.Suggestions.Close();
        }
    }

    private void SetSession(MentionSession? session)
    {
        if (_session is not null)
        {
            _session.Suggestions.PropertyChanged -= OnSuggestionsChanged;
        }

        _session = session;
        _spent = null;
        _typed = false;
        _list.DataContext = session?.Suggestions;
        if (_session is not null)
        {
            _session.Suggestions.PropertyChanged += OnSuggestionsChanged;
        }

        Show();
        Highlight();
    }

    private void OnSuggestionsChanged(object? sender, PropertyChangedEventArgs e) => Show();

    private void Show()
    {
        var open = _session?.Suggestions.IsShown == true;
        _list.IsVisible = open;
        if (open)
        {
            // Its own height, with all the room there is: measured when the rows change, never during a layout pass.
            _list.MaxHeight = double.PositiveInfinity;
            _list.Measure(new Size(_list.Width, double.PositiveInfinity));
            _natural = _list.DesiredSize;
            Place();
            Avalonia.Threading.Dispatcher.UIThread.Post(_list.ShowSelected, Avalonia.Threading.DispatcherPriority.Loaded);
        }
    }

    // Under the mark, or above it, inside the window.
    private void Place()
    {
        if (_session?.Suggestions is not { IsShown: true } suggestions || _box is null || Presenter() is not { } presenter)
        {
            return;
        }

        var at = presenter.TextLayout.HitTestTextPosition(Math.Clamp(suggestions.At, 0, _box.Text?.Length ?? 0));
        if (presenter.TranslatePoint(at.Position, _layer) is not { } corner)
        {
            return;
        }

        var gap = _overlay.TryFindResource("Space.1", out var value) && value is double space ? space : 0;
        var place = MentionPlacement.Place(new Rect(corner, at.Size), _natural, _layer.Bounds.Size, gap);
        if (_list.MaxHeight != place.MaxHeight)
        {
            _list.MaxHeight = place.MaxHeight;
        }

        if (Canvas.GetLeft(_list) != place.X)
        {
            Canvas.SetLeft(_list, place.X);
        }

        if (Canvas.GetTop(_list) != place.Y)
        {
            Canvas.SetTop(_list, place.Y);
        }
    }

    private void Highlight()
    {
        _highlights?.Ranges = _session is null ? [] : [.. _session.Draft.Active.Select(r => (r.Start, r.Length))];
    }

    private void OnBoxChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextBox.TextProperty)
        {
            _typed = true;
            Refresh();
        }
        else if (e.Property == TextBox.CaretIndexProperty)
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        if (_session is null || _box is null || _inserting)
        {
            return;
        }

        _session.Draft.Update(_box.Text);
        Highlight();

        // An input method is composing: the text is not the user's yet.
        if (!IsComposing())
        {
            _session.Suggestions.Update(_box.CaretIndex, _typed);
            Place();
        }
    }

    // An input method holds text it has not given the box yet: Esc is its own, to drop it.
    /// <summary>Whether an input method is composing in the box.</summary>
    public bool IsComposing() => !string.IsNullOrEmpty(Presenter()?.PreeditText);

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _typed = false;
        _session?.Draft.Settle(keepPaste: false);
        if (e.Source is Visual source && !IsPartOfTyping(source))
        {
            _session?.Suggestions.Close();
        }
    }

    // A form scrolls its boxes away under the dialog's title and buttons, and the list would stay over them.
    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_box is not null && !ReferenceEquals(_box, _dialog.CommentBox) && e.Source is Visual source && !_list.IsVisualAncestorOf(source))
        {
            _session?.Suggestions.Close();
        }
    }

    private void OnBoxLostFocus(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(_overlay)?.FocusManager?.GetFocusedElement() is not Visual focused || !IsPartOfTyping(focused))
        {
            _typed = false;
            _session?.Suggestions.Close();
            Leave();
        }
    }

    // The box or the list: what the person is typing in.
    private bool IsPartOfTyping(Visual visual) =>
        (_box is not null && (ReferenceEquals(visual, _box) || _box.IsVisualAncestorOf(visual)))
        || ReferenceEquals(visual, _list) || _list.IsVisualAncestorOf(visual);

    private void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (_session is not null && ReferenceEquals(e.Source, _box) && _box is not null)
        {
            var (start, end) = Selection(_box);
            _session.Draft.Expect(start, end, TextEditKind.Insert);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_session is null || _box is null || !ReferenceEquals(e.Source, _box) || e.Handled
            || IsComposing())
        {
            return;
        }

        var suggestions = _session.Suggestions;
        if (e.KeyModifiers == KeyModifiers.None && suggestions.IsShown)
        {
            switch (e.Key)
            {
                case Key.Up or Key.Down when suggestions.Move(e.Key == Key.Up ? -1 : 1):
                    _list.ShowSelected();
                    e.Handled = true;
                    return;
                case Key.Enter or Key.Tab when _spent == e.Key:
                    // Still held down from the search: it does not choose from what was found, nor search again after a failure.
                    e.Handled = true;
                    return;
                case Key.Enter or Key.Tab when suggestions.IsSearchSelected:
                    Search();
                    _spent = e.Key;
                    e.Handled = true;
                    return;
                case Key.Enter when suggestions.TakesEnter:
                case Key.Tab when suggestions.IsOpen:
                    AcceptSelected();
                    e.Handled = true;
                    return;
                case Key.Escape:
                    suggestions.Dismiss();
                    e.Handled = true;
                    return;
            }
        }

        var (start, end) = Selection(_box);
        var keys = Application.Current?.PlatformSettings?.HotkeyConfiguration;
        if (keys is not null && (Matches(keys.Undo, e) || Matches(keys.Redo, e)))
        {
            _session.Draft.ExpectUndoRedo();
        }
        else if (keys is not null && Matches(keys.Paste, e))
        {
            _session.Draft.ExpectPaste(start, end);
        }
        else if (e.Key == Key.Back)
        {
            if (start == end && _session.Draft.EndingAt(start) is { } mention && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Control)
            {
                // Backspace right after a mention takes all of it.
                _session.Draft.Expect(mention.Start, mention.End, TextEditKind.Insert);
                Replace(mention.Start, mention.End, string.Empty);
                e.Handled = true;
            }
            else
            {
                _session.Draft.Expect(start, end, TextEditKind.Backspace);
            }
        }
        else if (e.Key == Key.Delete)
        {
            _session.Draft.Expect(start, end, TextEditKind.Delete);
        }
        else if (e.Key == Key.Enter)
        {
            _session.Draft.Expect(start, end, TextEditKind.Insert);
        }
        else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            _typed = false;
        }
    }

    private static bool Matches(List<KeyGesture> gestures, KeyEventArgs e) => gestures.Any(g => g.Matches(e));

    private void OnCopying(object? sender, RoutedEventArgs e)
    {
        if (_session is null || _box is null)
        {
            return;
        }

        var (start, end) = Selection(_box);
        _session.Draft.Copy(start, end);
        _session.Draft.Expect(start, end, TextEditKind.Delete);
    }

    private void OnPasting(object? sender, RoutedEventArgs e)
    {
        if (_session is not null && _box is not null)
        {
            var (start, end) = Selection(_box);
            _session.Draft.ExpectPaste(start, end);
        }
    }

    private static (int Start, int End) Selection(TextBox box) =>
        box.SelectionStart == box.SelectionEnd
            ? (box.CaretIndex, box.CaretIndex)
            : (Math.Min(box.SelectionStart, box.SelectionEnd), Math.Max(box.SelectionStart, box.SelectionEnd));

    // Through the box's own editing, so it can be undone.
    private void Replace(int start, int end, string text)
    {
        _box!.SelectionStart = start;
        _box.SelectionEnd = end;
        _box.SelectedText = text;
    }

    private void Search()
    {
        _box?.Focus();
        _ = _session?.Suggestions.SearchAsync();
    }

    private void AcceptSelected()
    {
        // Nothing is selected for a number that is only begun: Tab, which is no part of the text, takes the first.
        if (_session?.Suggestions is { IsOpen: true, SelectedIndex: < 0 } suggestions)
        {
            suggestions.Select(0);
        }

        if (_session is null || _box is null || _session.Suggestions.Accept() is not { } choice)
        {
            return;
        }

        var text = _box.Text ?? string.Empty;
        var end = Math.Min(choice.At + choice.Length, text.Length);
        var shown = choice.Shown;
        var space = end < text.Length && char.IsWhiteSpace(text[end]) ? string.Empty : " ";
        _inserting = true;
        try
        {
            _session.Draft.Expect(choice.At, end, TextEditKind.Insert);
            Replace(choice.At, end, shown + space);
            _session.Draft.Update(_box.Text);
            if (choice.Person is { } person)
            {
                _session.Draft.Mark(choice.At, person.Id, person.Name);
            }

            // Past the space after it, never over a line break.
            var after = choice.At + shown.Length;
            var caret = after < _box.Text?.Length && _box.Text[after] is ' ' or '\t' ? after + 1 : after;
            _box.CaretIndex = caret;
            _box.SelectionStart = caret;
            _box.SelectionEnd = caret;
        }
        finally
        {
            _inserting = false;
        }

        _typed = false;
        _box.Focus();
        Highlight();
    }

    private void OnSuggestRequested(object? sender, EventArgs e)
    {
        // An --action can ask before the dialog was ever laid out.
        TopLevel.GetTopLevel(_overlay)?.UpdateLayout();
        if (_pipeline?.PendingForm?.Typing is { } typing)
        {
            _dialog.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => MentionBox.GetMentions(b)?.Session == typing && b.IsEffectivelyVisible)?.Focus();
        }

        if (_box is null || _session is null)
        {
            return;
        }

        _box.Focus();
        _box.CaretIndex = _box.Text?.Length ?? 0;
        _typed = true;
        Refresh();
    }

    private void OnPickRequested(object? sender, EventArgs e)
    {
        if (_session?.Suggestions.IsSearchSelected == true)
        {
            Search();
        }
        else
        {
            AcceptSelected();
        }
    }

    private TextPresenter? Presenter() => _box?.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();
}
