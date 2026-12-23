using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace DevOpsDeck.App.Shared.Panes;

/// <summary>
/// Which key is held down, so a held action key acts once: Avalonia 12's key events say nothing of repeat, and the system
/// repeats a held key's key-down without its key-up. A key-down of the key that went down last, with no key-up of it since,
/// is a repeat. Plain logic, so it is tested without a window; <see cref="KeyRepeat"/> feeds it a window's keys.
/// </summary>
public sealed class HeldKey
{
    private Key? _held;

    /// <summary>A key went down: whether it is a repeat of the key still held.</summary>
    public bool Down(Key key)
    {
        var repeat = _held == key;
        _held = key;
        return repeat;
    }

    /// <summary>A key came up: the held key is no longer held.</summary>
    public void Up(Key key)
    {
        if (_held == key)
        {
            _held = null;
        }
    }

    /// <summary>Input went elsewhere (the window lost the activation): nothing is held as far as this window knows.</summary>
    public void Forget() => _held = null;
}

/// <summary>
/// A window's <see cref="HeldKey"/>: <see cref="Attach"/> watches its key-downs and key-ups (tunnel, handled ones too, so
/// a key-up that lands in a dialog or a text box still counts), and the key router asks <see cref="IsRepeat"/> before it
/// starts an action, so holding T, E or M sends one request, not one per repeat.
/// </summary>
public static class KeyRepeat
{
    private static readonly ConditionalWeakTable<TopLevel, State> _states = [];

    /// <summary>Starts watching <paramref name="top"/>'s keys (the main window does, once).</summary>
    public static void Attach(TopLevel top)
    {
        ArgumentNullException.ThrowIfNull(top);
        if (_states.TryGetValue(top, out _))
        {
            return;
        }

        var state = new State();
        _states.Add(top, state);
        top.AddHandler(InputElement.KeyDownEvent, (_, e) => state.Down(e), RoutingStrategies.Tunnel, handledEventsToo: true);
        top.AddHandler(InputElement.KeyUpEvent, (_, e) => state.Held.Up(e.Key), RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>
    /// Whether a key-down in a menu opened from <paramref name="opener"/> repeats a held key, also one held from before the
    /// menu opened. Counted with the window's keys, which need not pass the window; <see cref="MenuKeyUp"/> is its other half.
    /// </summary>
    public static bool IsRepeatInMenu(Visual opener, KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (StateOf(opener) is { } state && !ReferenceEquals(state.LastDown, e))
        {
            state.Down(e);
        }

        return IsRepeat(opener, e);
    }

    /// <summary>A key let go in a menu opened from <paramref name="opener"/>: it is not held once the menu has closed.</summary>
    public static void MenuKeyUp(Visual opener, Key key) => StateOf(opener)?.Held.Up(key);

    private static State? StateOf(Visual visual) =>
        TopLevel.GetTopLevel(visual) is { } top && _states.TryGetValue(top, out var state) ? state : null;

    /// <summary>Input went elsewhere: forgets the held key of <paramref name="top"/>.</summary>
    public static void Forget(TopLevel top)
    {
        if (_states.TryGetValue(top, out var state))
        {
            state.Held.Forget();
        }
    }

    /// <summary>Whether <paramref name="e"/>, a key-down under <paramref name="visual"/>, repeats a held key (false where nothing watches).</summary>
    public static bool IsRepeat(Visual visual, KeyEventArgs e) =>
        StateOf(visual) is { } state && ReferenceEquals(state.LastDown, e) && state.LastWasRepeat;

    /// <summary>The key held under <paramref name="visual"/> has done all it does: its repeats do nothing, wherever the focus went.</summary>
    public static void Spend(Visual visual) => StateOf(visual)?.IsSpent = true;

    /// <summary>Whether <paramref name="e"/> repeats a held key that is spent (<see cref="Spend"/>).</summary>
    public static bool IsSpent(Visual visual, KeyEventArgs e) => IsRepeat(visual, e) && StateOf(visual)!.IsSpent;

    private sealed class State
    {
        public HeldKey Held { get; } = new();

        public bool IsSpent { get; set; }

        public void Down(KeyEventArgs e)
        {
            (LastDown, LastWasRepeat) = (e, Held.Down(e.Key));
            IsSpent &= LastWasRepeat;
        }

        public KeyEventArgs? LastDown { get; set; }

        public bool LastWasRepeat { get; set; }
    }
}
