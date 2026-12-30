using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// Gives the keyboard a place again when the control that had it went away or was switched off, as a button that hides itself
/// does. Focus that is somewhere is never moved.
/// </summary>
internal static class FocusKeeper
{
    /// <summary>Once the change is laid out: focuses the first of <paramref name="places"/> that can take it, when nothing has the focus.</summary>
    public static void BringBack(Control area, Func<IEnumerable<Control?>> places) => Dispatcher.UIThread.Post(
        () =>
        {
            if (TopLevel.GetTopLevel(area) is not { } window || HasFocus(window))
            {
                return;
            }

            places().FirstOrDefault(p => p is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true })?.Focus(NavigationMethod.Tab);
        },
        DispatcherPriority.Loaded);

    private static bool HasFocus(TopLevel window) =>
        window.FocusManager?.GetFocusedElement() is Control { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } focused and not TopLevel
        && TopLevel.GetTopLevel(focused) == window;
}
