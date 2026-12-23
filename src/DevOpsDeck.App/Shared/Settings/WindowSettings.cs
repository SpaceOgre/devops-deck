namespace DevOpsDeck.App.Shared.Settings;

/// <summary>What the window's close button does.</summary>
public enum CloseWindowAction
{
    /// <summary>The app exits, as it always did (the default).</summary>
    Exit,

    /// <summary>The window hides and the app keeps running with its icon in the tray (notification area).</summary>
    KeepRunningInTray,
}

/// <summary>
/// The window's own choices, saved per user in <c>settings.json</c> as <c>window</c> (never in a profile). Notifications
/// never change them: turning notifications on does not keep the app running.
/// </summary>
/// <param name="OnClose">What the close button does; Exit unless the user chose the tray.</param>
/// <param name="TrayExplained">Whether the app has said once where it went the first time its window was closed to the tray.</param>
public sealed record WindowSettings(CloseWindowAction OnClose = CloseWindowAction.Exit, bool TrayExplained = false)
{
    public static WindowSettings Default { get; } = new();

    /// <summary>Whether the close button keeps the app running in the tray.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool KeepsRunningInTray => OnClose == CloseWindowAction.KeepRunningInTray;
}
