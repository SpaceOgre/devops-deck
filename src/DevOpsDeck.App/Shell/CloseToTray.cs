using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// What the window's close button does, with no Avalonia type: exit (the default), or hide the window and keep the app
/// running in the tray (<see cref="WindowSettings.KeepsRunningInTray"/>). The palette's Exit and the tray's Exit always
/// quit (<see cref="Exit"/> first, then the window closes). A run that cannot keep running (fixture mode, screenshots and
/// probes: <c>allowed</c> false) exits; fixture mode says on stderr what it would have done. The first time the window is
/// closed to the tray, the app says once where it went (<see cref="NotificationService.ShowStillRunning"/>).
/// </summary>
public sealed class CloseToTray(SettingsStore settings, IAppLog log, bool allowed, TextWriter? fixtureConsole = null)
{
    /// <summary>The window's notification service (it exists after the window's view model, which takes this class's exit).</summary>
    public NotificationService? Notifications { get; set; }

    /// <summary>Whether the app is quitting (Exit chosen), so a close goes through.</summary>
    public bool IsExiting { get; private set; }

    /// <summary>Whether the update is installed once the app has closed: "Restart and update" was pressed and nothing else since.</summary>
    public bool UpdatesOnExit { get; private set; }

    /// <summary>Marks the app as quitting: the next close is not turned into a hide.</summary>
    /// <param name="goesOn">Whether this goes on with a close that had something to ask or send first.</param>
    public void Exit(bool goesOn = false)
    {
        IsExiting = true;
        UpdatesOnExit &= goesOn;
    }

    /// <summary>
    /// The close that follows is "Restart and update"'s. When the user then keeps the app open (a plan not sent), it installs
    /// nothing later: any other way of closing forgets it.
    /// </summary>
    public void ExitToUpdate() => UpdatesOnExit = true;

    /// <summary>The app closes in another way: Windows shuts down.</summary>
    public void ForgetUpdate() => UpdatesOnExit = false;

    /// <summary>
    /// The close button was pressed (or Alt+F4): true when the window should hide instead of closing (the caller cancels the
    /// close, hides the window and calls <see cref="Hidden"/>).
    /// </summary>
    public bool ShouldHide()
    {
        ForgetUpdate();
        if (IsExiting || !settings.Current.WindowOptions.KeepsRunningInTray)
        {
            return false;
        }

        if (!allowed)
        {
            fixtureConsole?.WriteLine("Fixture mode: would keep running in the tray; exiting instead.");
            return false;
        }

        return true;
    }

    /// <summary>The window was hidden to the tray: the first time ever, says where the app went.</summary>
    public void Hidden()
    {
        log.Info("app", "Window closed to the tray; still running.");
        if (settings.Current.WindowOptions.TrayExplained)
        {
            return;
        }

        var shown = Notifications?.ShowStillRunning() ?? false;
        _ = settings.Update(s => s with { Window = s.WindowOptions with { TrayExplained = true } });
        log.Info("app", shown ? "Said where the app went in a notification." : "Notifications cannot show: the Settings line said where the app goes.");
    }
}
