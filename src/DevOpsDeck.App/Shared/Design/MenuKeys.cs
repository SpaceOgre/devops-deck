using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// The keys while a menu of a page is open. As in a Windows menu, whose underlined letter chooses its line: the key a line
/// shows chooses that line and closes the menu, and a line that is off does nothing. Every other key is the menu's own
/// (arrows, Home, End, Esc, and Enter while a line is selected) or nobody's, never the page's.
/// </summary>
internal static class MenuKeys
{
    /// <summary>The key a line shows, where it is drawn by the line itself; else its <see cref="MenuItem.InputGesture"/>.</summary>
    public static readonly AttachedProperty<string?> KeysProperty =
        AvaloniaProperty.RegisterAttached<MenuItem, string?>("Keys", typeof(MenuKeys));

    public static void SetKeys(MenuItem item, string? keys) => item.SetValue(KeysProperty, keys);

    /// <summary>The open menu <paramref name="source"/> is in, or null.</summary>
    public static MenuBase? MenuOf(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<MenuBase>().FirstOrDefault();

    /// <summary>Gives <paramref name="menu"/> these keys, before it sees them itself; once per menu.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="opener">What it was opened from: its window knows which key is held.</param>
    public static void Attach(MenuBase menu, Func<Visual?> opener)
    {
        menu.AddHandler(InputElement.KeyDownEvent, (_, e) => Handle(menu, opener() is { } visual && KeyRepeat.IsRepeatInMenu(visual, e), e), RoutingStrategies.Tunnel);
        menu.AddHandler(
            InputElement.KeyUpEvent,
            (_, e) =>
            {
                if (opener() is { } visual)
                {
                    KeyRepeat.MenuKeyUp(visual, e.Key);
                }
            },
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
    }

    // A repeat of a held key does nothing but move: the Enter that opened the menu must not choose its first line.
    private static void Handle(MenuBase menu, bool repeats, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.Tab)
        {
            return;
        }

        // With no line selected (just opened) Enter is the key a line shows, like any other letter.
        if (e.Key is Key.Space or Key.Escape || (e.Key == Key.Enter && menu.SelectedItem is not null))
        {
            e.Handled = repeats;
            return;
        }

        e.Handled = true;
        if (!repeats && menu.Items.OfType<MenuItem>().FirstOrDefault(i => Matches(i, e)) is { IsEffectivelyEnabled: true } item)
        {
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Close();
        }
    }

    private static bool Matches(MenuItem item, KeyEventArgs e) =>
        (item.GetValue(KeysProperty) is { Length: > 0 } keys ? KeyGesture.Parse(keys) : item.InputGesture)?.Matches(e) == true;
}
