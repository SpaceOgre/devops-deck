namespace DevOpsDeck.App.Shell;

/// <summary>
/// Quits the app (the window closes, the app shuts down, its sources stop and the cache closes), also while the close
/// button keeps it running in the tray. The palette's Exit calls it; the shell implements it over the main window, tests
/// record the call.
/// </summary>
public interface IAppExit
{
    /// <summary>Closes the main window, which ends the app.</summary>
    void Close();
}
