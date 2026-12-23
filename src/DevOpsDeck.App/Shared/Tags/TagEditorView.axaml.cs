using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shared.Tags;

/// <summary>
/// The view decides how the list closes. It sends only for Esc and a click outside the list in the window ("+ Tag"
/// included; Create is the model's own). It discards when the focus goes elsewhere (another page, the palette, a
/// dialog), the window loses the focus, closes or hides, or the pane is hidden or detached. The popup has no light
/// dismiss of its own, which cannot tell these apart.
/// </summary>
public sealed partial class TagEditorView : UserControl
{
    // Where the keys were when the list opened: they go back there when it closes.
    private IInputElement? _before;
    private TopLevel? _top;
    private TagEditor? _editor;
    private bool _pressedInList;

    public TagEditorView()
    {
        InitializeComponent();
        AddButton.Click += (_, _) => (DataContext as TagEditor)?.Open();
        Picker.Opened += OnOpened;
        Picker.Closed += OnClosed;

        // The popup's content sits in the overlay layer, outside this control's visual tree: its keys are caught on it.
        Picker.Child?.AddHandler(KeyDownEvent, OnPickerKey, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        _editor?.Discard();
        _editor = DataContext as TagEditor;
        base.OnDataContextChanged(e);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _editor?.Discard();
        Unwatch();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        Unwatch();
        _top = TopLevel.GetTopLevel(this);
        _before = _top?.FocusManager?.GetFocusedElement();
        Watch();
        Dispatcher.UIThread.Post(
            () =>
            {
                Search.Focus(NavigationMethod.Tab);
                Search.CaretIndex = Search.Text?.Length ?? 0;
            },
            DispatcherPriority.Input);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        var before = _before;
        _before = null;
        var focused = _top?.FocusManager?.GetFocusedElement();
        Unwatch();

        // Back only when the focus has not gone somewhere of its own.
        if (focused is null || IsInList(focused))
        {
            before?.Focus();
        }
    }

    private void Watch()
    {
        LayoutUpdated += OnLayout;
        if (_top is null)
        {
            return;
        }

        _top.AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        _top.AddHandler(GotFocusEvent, OnFocusMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        _top.PropertyChanged += OnTopChanged;
        if (_top is Window window)
        {
            window.Deactivated += OnWindowGone;
            window.Closing += OnWindowClosing;
        }
    }

    private void Unwatch()
    {
        LayoutUpdated -= OnLayout;
        if (_top is null)
        {
            return;
        }

        _top.RemoveHandler(PointerPressedEvent, OnPressed);
        _top.RemoveHandler(GotFocusEvent, OnFocusMoved);
        _top.PropertyChanged -= OnTopChanged;
        if (_top is Window window)
        {
            window.Deactivated -= OnWindowGone;
            window.Closing -= OnWindowClosing;
        }

        _top = null;
    }

    private bool IsInList(object? element) =>
        element is Visual visual && Picker.Child is { } list && visual.GetSelfAndVisualAncestors().Contains(list);

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsInList(e.Source))
        {
            // The press only closes the list, as with a light dismiss.
            e.Handled = true;
            _editor?.Commit();
            return;
        }

        // The pane takes the focus for a press anywhere "in" it, the list's rows included (the press reaches the pane
        // through the popup): that move is not the user leaving the list.
        _pressedInList = true;
        Dispatcher.UIThread.Post(() => _pressedInList = false, DispatcherPriority.Input);
    }

    private void OnFocusMoved(object? sender, RoutedEventArgs e)
    {
        if (IsInList(e.Source))
        {
            return;
        }

        if (_pressedInList)
        {
            // Typing stays in the box.
            Dispatcher.UIThread.Post(() => Search.Focus(), DispatcherPriority.Input);
            return;
        }

        _editor?.Discard();
    }

    /// <summary>The window lost the focus. Internal for tests, which cannot deactivate a window.</summary>
    internal void WindowDeactivated() => _editor?.Discard();

    private void OnWindowGone(object? sender, EventArgs e) => WindowDeactivated();

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e) => _editor?.Discard();

    // Hidden to the tray, or minimised.
    private void OnTopChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if ((e.Property == IsVisibleProperty && e.NewValue is false) || (e.Property == Window.WindowStateProperty && e.NewValue is WindowState.Minimized))
        {
            _editor?.Discard();
        }
    }

    // A pane hidden around this view.
    private void OnLayout(object? sender, EventArgs e)
    {
        if (!IsEffectivelyVisible)
        {
            _editor?.Discard();
        }
    }

    private void OnPickerKey(object? sender, KeyEventArgs e)
    {
        // While an input method composes, Enter, Esc and the arrows are its own.
        if (DataContext is not TagEditor editor || e.KeyModifiers != KeyModifiers.None
            || !string.IsNullOrEmpty(Search.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault()?.PreeditText))
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                editor.Commit();
                break;
            case Key.Down:
                editor.Move(1);
                break;
            case Key.Up:
                editor.Move(-1);
                break;
            case Key.Enter:
                editor.Activate();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnTickClick(object? sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: TagChoice choice })
        {
            (DataContext as TagEditor)?.Ticked(choice);
        }
    }
}
