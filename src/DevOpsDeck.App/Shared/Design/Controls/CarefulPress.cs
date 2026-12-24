using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A button that does something with no way back is pressed only on purpose: Enter does not press it, nor does the second half
/// of a double click (the first may have been on the button that stood there before), nor a press that began while it said
/// something else, or as soon after as a hurried second click comes. A click does, and Space, pressed and let go on it.
/// </summary>
public static class CarefulPress
{
    public static readonly AttachedProperty<bool> IsOnProperty = AvaloniaProperty.RegisterAttached<Button, bool>("IsOn", typeof(CarefulPress));

    // What the button said when the press began.
    private static readonly AttachedProperty<string?> _saidProperty = AvaloniaProperty.RegisterAttached<Button, string?>("Said", typeof(CarefulPress));

    // When it last began to say something else, or came into view.
    private static readonly AttachedProperty<long?> _changedProperty = AvaloniaProperty.RegisterAttached<Button, long?>("Changed", typeof(CarefulPress));

    static CarefulPress() => IsOnProperty.Changed.AddClassHandler<Button>((button, e) =>
    {
        button.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
        button.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        button.Click -= OnClick;
        button.PropertyChanged -= OnButtonChanged;
        if (e.GetNewValue<bool>())
        {
            button.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            button.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            button.Click += OnClick;
            button.PropertyChanged += OnButtonChanged;
        }
    });

    /// <summary>What a hurried press is measured with; a test sets its own.</summary>
    internal static TimeProvider Clock { get; set; } = TimeProvider.System;

    public static bool GetIsOn(Button button) => (button ?? throw new ArgumentNullException(nameof(button))).GetValue(IsOnProperty);

    public static void SetIsOn(Button button, bool value) => (button ?? throw new ArgumentNullException(nameof(button))).SetValue(IsOnProperty, value);

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var button = (Button)sender!;
        button.SetValue(_saidProperty, Said(button));
        var hurried = Application.Current?.PlatformSettings?.GetDoubleTapTime(e.Pointer.Type) ?? TimeSpan.FromMilliseconds(500);
        e.Handled |= e.ClickCount > 1 || (button.GetValue(_changedProperty) is { } changed && Clock.GetElapsedTime(changed) < hurried);
    }

    private static void OnButtonChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ContentControl.ContentProperty || e.Property == Visual.IsVisibleProperty)
        {
            ((Button)sender!).SetValue(_changedProperty, Clock.GetTimestamp());
        }
    }

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var button = (Button)sender!;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
        }
        else if (e.Key == Key.Space && !button.IsPressed)
        {
            button.SetValue(_saidProperty, Said(button));
        }
    }

    // Before the button's command: a handled click does not run it. One without a press (a screen reader's) is on purpose.
    private static void OnClick(object? sender, RoutedEventArgs e)
    {
        var button = (Button)sender!;
        e.Handled |= button.GetValue(_saidProperty) is { } said && said != Said(button);
        button.ClearValue(_saidProperty);
    }

    private static string Said(Button button) => button.Content?.ToString() ?? string.Empty;
}
