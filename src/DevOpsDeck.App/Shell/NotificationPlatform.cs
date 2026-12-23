using Avalonia.Platform;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Notifications.Windows;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// Picks the notifier and the registrar for this run: Windows toasts and the per-user registration on Windows 10 1809 or
/// later (build 17763: 64-character tags, the registry route), outside fixture mode; the log-only notifier and no registration everywhere else (macOS for now, fixture mode,
/// which never writes the registry nor shows a toast).
/// </summary>
internal static class NotificationPlatform
{
    public static (INotifier Notifier, INotificationRegistrar Registrar) Create(
        bool fixtureMode,
        AppPaths paths,
        IAppLog log,
        TextWriter? console,
        Action<string?> clicked)
    {
        if (!fixtureMode && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763) && Environment.ProcessPath is { } exe)
        {
            var toasts = new WindowsToasts(ToastIdentity.App);
            var registrar = new WindowsNotificationRegistrar(
                ToastIdentity.App,
                new UserRegistry(),
                toasts,
                exe,
                Path.Combine(paths.DataDirectory, NotificationIcon.FileName),
                ReadIcon,
                clicked,
                log);
            return (new WindowsToastNotifier(toasts, log), registrar);
        }

        return (new LogNotifier(log, fixtureMode ? console : null), NoNotificationRegistrar.Instance);
    }

    /// <summary>
    /// Gives the process the app's AppUserModelID before any window exists (Windows only, not in fixture mode), so its
    /// taskbar button and its toasts are filed under the same identity. Costs one shell32 call.
    /// </summary>
    public static void SetProcessIdentity(bool fixtureMode, IAppLog log)
    {
        if (fixtureMode || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
        {
            return;
        }

        var hr = ProcessIdentity.Set(ToastIdentity.App.AppId);
        if (hr < 0)
        {
            log.Warning("notifications", $"Setting the process's AppUserModelID failed: HRESULT 0x{hr:X8}.");
        }
    }

    // The largest PNG frame of the exe's own icon (an Avalonia resource), for the registration's IconUri file.
    private static byte[]? ReadIcon()
    {
        using var stream = AssetLoader.Open(new Uri("avares://DevOpsDeck/Assets/AppIcon.ico"));
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return NotificationIcon.LargestPng(copy.GetBuffer().AsSpan(0, (int)copy.Length));
    }
}
