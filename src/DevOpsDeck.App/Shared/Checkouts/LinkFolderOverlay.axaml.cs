using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>
/// Draws <see cref="LinkPrompt"/>: the dialog takes the keyboard focus (its folder box) and gives it back to where it
/// was when it closes, else to <see cref="FocusFallback"/>.
/// </summary>
public partial class LinkFolderOverlay : UserControl
{
    private LinkPrompt? _prompt;
    private IInputElement? _focusBefore;

    public LinkFolderOverlay()
    {
        InitializeComponent();
    }

    public Action? FocusFallback { get; set; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _prompt?.PropertyChanged -= OnPromptChanged;
        _prompt = DataContext as LinkPrompt;
        _prompt?.PropertyChanged += OnPromptChanged;
    }

    private void OnPromptChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LinkPrompt.Current) || _prompt is null)
        {
            return;
        }

        if (_prompt.IsOpen)
        {
            _focusBefore = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            Dispatcher.UIThread.Post(
                () => this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus(NavigationMethod.Tab),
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
}
