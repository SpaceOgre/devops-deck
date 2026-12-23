using DevOpsDeck.App.Shared.Logging;

namespace DevOpsDeck.App.Shared.Notifications;

/// <summary>
/// The notifier on Windows: one toast per notification (<see cref="ToastContent"/>: two lines of text in the form the
/// setting chose, one Open button, the click's arguments, a day's expiry), tagged with its item and grouped by its kind
/// so a newer one about the same item, or a newer summary of the kind, replaces the older toast. Nothing else is in it.
/// A failure is logged by kind and HRESULT and never reaches the user as an error: the notification is simply not shown.
/// Platform-free over <see cref="IToastPlatform"/>, so tests check it with a recording fake.
/// </summary>
public sealed class WindowsToastNotifier(IToastPlatform platform, IAppLog log, bool silent = false) : INotifier
{
    private NotifierStatus? _status;
    private ToastSetting? _logged;

    public NotifierStatus Status => _status ??= Read();

    public void Show(NotificationToast toast)
    {
        ArgumentNullException.ThrowIfNull(toast);
        var what = toast.IsTest ? "test" : NotificationKinds.Name(toast.Kind);
        try
        {
            platform.Show(ToastContent.Xml(toast, silent), ToastContent.Tag(toast), ToastContent.Group(toast), toast.ExpiresAt, suppressPopup: silent);
            log.Info("notifications", $"Showed a notification ({what}), {toast.Count} {(toast.Count == 1 ? "event" : "events")}.");
        }
        catch (ToastPlatformException ex)
        {
            log.Warning("notifications", $"Could not show a notification ({what}): {ex.Operation}, HRESULT 0x{ex.HResult:X8}.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.Warning("notifications", $"Could not show a notification ({what}): {ex.GetType().Name}, HRESULT 0x{ex.HResult:X8}.");
        }
    }

    public void RefreshStatus() => _status = Read();

    public void Clear()
    {
        try
        {
            platform.Clear();
        }
        catch (ToastPlatformException ex)
        {
            log.Warning("notifications", $"Could not clear the notifications: {ex.Operation}, HRESULT 0x{ex.HResult:X8}.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.Warning("notifications", $"Could not clear the notifications: {ex.GetType().Name}, HRESULT 0x{ex.HResult:X8}.");
        }
    }

    private NotifierStatus Read()
    {
        ToastSettingReading reading;
        try
        {
            reading = platform.ReadSetting();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            reading = new ToastSettingReading(ToastSetting.Unknown, ex.HResult);
        }

        if (reading.Setting != _logged)
        {
            // Once per change, so reading it each time the tab is shown does not fill the log.
            _logged = reading.Setting;
            log.Info("notifications", $"Windows' setting for the app's notifications: {reading.Setting}{(reading.HResult is { } hr ? $", HRESULT 0x{hr:X8}" : string.Empty)}.");
        }

        return new NotifierStatus(reading.Setting == ToastSetting.Enabled, reading.Describe());
    }
}
