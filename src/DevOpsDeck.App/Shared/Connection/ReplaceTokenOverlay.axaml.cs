using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// Draws <see cref="ReplaceTokenPrompt"/>: the dialog takes the keyboard focus (its token box, or its button without one) and gives it back to where it
/// was when it closes, else to <see cref="FocusFallback"/>.
/// </summary>
public partial class ReplaceTokenOverlay : UserControl
{
    private ReplaceTokenPrompt? _prompt;
    private IInputElement? _focusBefore;
    private ReplaceTokenViewModel? _dialog;

    public ReplaceTokenOverlay()
    {
        InitializeComponent();
    }

    public Action? FocusFallback { get; set; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _prompt?.PropertyChanged -= OnPromptChanged;
        _prompt = DataContext as ReplaceTokenPrompt;
        _prompt?.PropertyChanged += OnPromptChanged;
    }

    private void OnPromptChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ReplaceTokenPrompt.Current) || _prompt is null)
        {
            return;
        }

        _dialog?.PropertyChanged -= OnDialogChanged;
        _dialog?.Cli.PropertyChanged -= OnDialogChanged;
        _dialog = _prompt.Current;
        _dialog?.PropertyChanged += OnDialogChanged;
        _dialog?.Cli.PropertyChanged += OnDialogChanged;
        if (_prompt.IsOpen)
        {
            _focusBefore = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            Dispatcher.UIThread.Post(
                () => (this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.IsEffectivelyVisible)
                    ?? this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "PrimaryButton") as Control)?.Focus(NavigationMethod.Tab),
                DispatcherPriority.Loaded);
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

    // Its buttons hide and are switched off while something is asked: the keyboard stays in the dialog, or Esc and Tab would not
    // work. The dialog itself takes it when no button can.
    private void OnDialogChanged(object? sender, PropertyChangedEventArgs e) => FocusKeeper.BringBack(this, () =>
    {
        if (_prompt?.IsOpen != true)
        {
            return [];
        }

        var parts = this.GetVisualDescendants().OfType<Control>().Where(c => c.Focusable).ToList();
        return ((string[])["StopButton", "SignInButton", "PrimaryButton", "Body"]).Select(n => parts.FirstOrDefault(p => p.Name == n));
    });
}
