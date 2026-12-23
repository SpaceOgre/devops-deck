using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.UiTests.Support;

/// <summary>Keys pressed in a window, and who has the keyboard. Call on the headless UI thread.</summary>
internal static class Keys
{
    /// <summary>Presses and releases a key, then lays out and runs the queued work.</summary>
    public static void Press(Window window, Key key, RawInputModifiers modifiers)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The element for a failure's message: its type, name and automation name, and what it is in.</summary>
    public static string Describe(object? element) => element switch
    {
        null => "nothing",
        Control c => $"{c.GetType().Name} {c.Name} '{AutomationProperties.GetName(c)}' in {string.Join("/", c.GetVisualAncestors().OfType<Control>().Take(5).Select(a => a.GetType().Name))}",
        _ => element.GetType().Name,
    };
}
