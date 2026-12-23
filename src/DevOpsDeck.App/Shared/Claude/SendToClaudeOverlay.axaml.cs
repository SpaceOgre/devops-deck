using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.Claude;

/// <summary>
/// Draws <see cref="ClaudeHandoff"/>'s dialog: it takes the keyboard focus (the prompt box) and gives it back to where
/// it was when it closes, else to <see cref="FocusFallback"/>.
/// </summary>
public partial class SendToClaudeOverlay : UserControl
{
    private ClaudeHandoff? _handoff;
    private SendToClaudeViewModel? _dialog;
    private IInputElement? _focusBefore;

    public SendToClaudeOverlay()
    {
        InitializeComponent();

        // Ctrl+Enter before the box can take it for a new line.
        AddHandler(KeyDownEvent, OnTunnelledKey, RoutingStrategies.Tunnel);

        // A control that is hidden or disabled while it has the focus (Open once it opened) leaves none, and then no key
        // reaches the dialog.
        AddHandler(LostFocusEvent, (_, _) => Dispatcher.UIThread.Post(FocusBoxIfNone), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    public Action? FocusFallback { get; set; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _handoff?.PropertyChanged -= OnHandoffChanged;
        _handoff = DataContext as ClaudeHandoff;
        _handoff?.PropertyChanged += OnHandoffChanged;
    }

    private void OnTunnelledKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control && _handoff?.Current is { } dialog)
        {
            e.Handled = true;
            if (dialog.OpenCommand.CanExecute(null))
            {
                dialog.OpenCommand.Execute(null);
            }
        }
    }

    private void OnDialogChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SendToClaudeViewModel.IsFileShown))
        {
            // After the bindings have changed which box shows, before the next key.
            Dispatcher.UIThread.Post(FocusBox, DispatcherPriority.Send);
        }
    }

    private void FocusBox() =>
        this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.IsEffectivelyVisible)?.Focus(NavigationMethod.Tab);

    private void FocusBoxIfNone()
    {
        if (_handoff is { IsOpen: true }
            && TopLevel.GetTopLevel(this) is { } top
            && top is not Window { IsActive: false }
            && (top.FocusManager?.GetFocusedElement() is not Control { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } focused || focused is TopLevel))
        {
            FocusBox();
        }
    }

    private void OnHandoffChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ClaudeHandoff.Current) || _handoff is null)
        {
            return;
        }

        _dialog?.PropertyChanged -= OnDialogChanged;
        _dialog = _handoff.Current;
        _dialog?.PropertyChanged += OnDialogChanged;
        if (_handoff.IsOpen)
        {
            _focusBefore = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            Dispatcher.UIThread.Post(FocusBox, DispatcherPriority.Loaded);
            return;
        }

        var previous = _focusBefore;
        _focusBefore = null;
        if (ActionOverlay.CanTakeFocusBack(previous))
        {
            previous!.Focus();
        }
        else
        {
            FocusFallback?.Invoke();
        }
    }
}
