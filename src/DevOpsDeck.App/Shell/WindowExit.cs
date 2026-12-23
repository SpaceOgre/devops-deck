using Avalonia.Controls;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// Quits the app: marks it as exiting (so "keep running in the tray" does not turn the close into a hide), then closes the
/// main window, the same path as its close button, so the app's exit handlers run.
/// </summary>
/// <param name="closer">The close rule.</param>
/// <param name="window">The main window, once it exists.</param>
internal sealed class WindowExit(CloseToTray closer, Func<Window?> window) : IAppExit
{
    public void Close()
    {
        closer.Exit();
        window()?.Close();
    }
}
