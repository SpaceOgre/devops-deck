using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Notifications.Windows;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// What a second start does when an instance already runs: it hands over and exits. A plain start asks the first to show
/// its window. A start by COM for a toast's click (<c>-ToastActivated</c>: the first instance did not hold the click
/// activator, as when notifications were turned off after the toast showed) first receives the click itself (it registers
/// the activator, as a cold start does, and waits up to <see cref="ClickWait"/>), then hands its arguments over, so the
/// item opens in the first instance's window.
/// </summary>
internal static partial class InstanceHandOver
{
    // ASFW_ANY: any process may take the foreground from this one (the one the user just started, which Windows lets give
    // it away), so the running instance can bring its window to the front instead of only flashing its taskbar button.
    private const int AllowAnyProcess = -1;

    /// <summary>How long a start by COM waits for the click it was started for.</summary>
    public static readonly TimeSpan ClickWait = TimeSpan.FromSeconds(10);

    /// <summary>What this start asks of the one that goes on for it; it waits for the click that started it.</summary>
    public static string Message(AppArguments arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return arguments.ToastActivated && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)
            ? InstanceMessage.Open(WaitForClick()) ?? InstanceMessage.Show
            : InstanceMessage.Show;
    }

    /// <summary>Sends the message to the running instance; false when none answered (the caller then starts as before).</summary>
    public static bool Send(string message)
    {
        LetOthersComeForward();
        return SingleInstance.Send(SingleInstance.AppIdentity, message, SingleInstance.SendTimeout);
    }

    /// <summary>Lets the process that goes on for this one bring its window to the front.</summary>
    internal static void LetOthersComeForward()
    {
        if (OperatingSystem.IsWindows())
        {
            _ = AllowSetForegroundWindow(AllowAnyProcess);
        }
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);

    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0.17763")]
    private static string? WaitForClick()
    {
        var click = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        uint cookie;
        try
        {
            cookie = ToastActivator.Register(ToastIdentity.App.ActivatorClsid, arguments => click.TrySetResult(arguments));
        }
        catch (ToastPlatformException)
        {
            return null;
        }

        try
        {
            return click.Task.Wait(ClickWait) ? click.Task.Result : null;
        }
        finally
        {
            ToastActivator.Revoke(cookie);
        }
    }
}
