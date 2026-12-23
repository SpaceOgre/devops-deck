using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A button that is a link to an item: a click (or Enter, Space) opens it in the app, the usual way; a Ctrl+click
/// (Cmd+click on macOS) is the browser gesture. Then <see cref="BrowserCommand"/> runs instead of
/// <see cref="Button.Command"/> when set; else the <see cref="Button.Click"/> handler reads <see cref="IsBrowserGesture"/>
/// while it runs. Drawn as a <see cref="Button"/> (its classes, <c>ghost</c>, <c>link-cursor</c>).
/// </summary>
public class LinkButton : Button
{
    public static readonly StyledProperty<ICommand?> BrowserCommandProperty =
        AvaloniaProperty.Register<LinkButton, ICommand?>(nameof(BrowserCommand));

    protected override Type StyleKeyOverride => typeof(Button);

    /// <summary>Run with <see cref="Button.CommandParameter"/> on a Ctrl+click; null: such a click is an ordinary one.</summary>
    public ICommand? BrowserCommand
    {
        get => GetValue(BrowserCommandProperty);
        set => SetValue(BrowserCommandProperty, value);
    }

    /// <summary>Whether the click being handled was made with Ctrl (or Cmd) held: true only while it is handled.</summary>
    public bool IsBrowserGesture { get; private set; }

    /// <summary>Whether <paramref name="modifiers"/> make a click the browser gesture: Ctrl, or Cmd on macOS.</summary>
    public static bool IsBrowserModifier(KeyModifiers modifiers) => (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        IsBrowserGesture = IsBrowserModifier(e.KeyModifiers);
        try
        {
            base.OnPointerPressed(e);
        }
        finally
        {
            IsBrowserGesture = false;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        IsBrowserGesture = IsBrowserModifier(e.KeyModifiers);
        try
        {
            base.OnPointerReleased(e);
        }
        finally
        {
            IsBrowserGesture = false;
        }
    }

    protected override void OnClick()
    {
        if (IsBrowserGesture && BrowserCommand is { } browser)
        {
            if (browser.CanExecute(CommandParameter))
            {
                browser.Execute(CommandParameter);
            }

            return;
        }

        base.OnClick();
    }
}
