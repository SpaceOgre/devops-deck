namespace DevOpsDeck.App.Shell;

/// <summary>One line of the tray icon's menu.</summary>
/// <param name="Header">Its text.</param>
/// <param name="Click">What it does, or null for a separator.</param>
/// <param name="IsEnabled">Whether it can be clicked.</param>
public sealed record TrayMenuItem(string Header, Action? Click, bool IsEnabled = true)
{
    /// <summary>A line between groups.</summary>
    public static TrayMenuItem Separator { get; } = new("-", null, false);

    public bool IsSeparator => Click is null;
}

/// <summary>What the tray icon shows: its tooltip and its menu.</summary>
public sealed record TrayState(string ToolTip, IReadOnlyList<TrayMenuItem> Menu);

/// <summary>
/// The tray icon (Windows' notification area), as <see cref="TrayController"/> drives it: shown with a tooltip and a menu,
/// or hidden. The app's is Avalonia's <c>TrayIcon</c> (<see cref="AvaloniaTrayIcon"/>); fixture mode prints what it would
/// show (<see cref="ConsoleTrayIcon"/>); tests record the calls. Holds no Avalonia type, so the controller stays testable.
/// </summary>
public interface ITrayIcon : IDisposable
{
    /// <summary>Raised when the icon itself is clicked (Windows; on macOS a click opens the menu).</summary>
    event EventHandler? Clicked;

    /// <summary>Shows the icon, or updates it while shown.</summary>
    void Show(TrayState state);

    /// <summary>Removes the icon.</summary>
    void Hide();
}
