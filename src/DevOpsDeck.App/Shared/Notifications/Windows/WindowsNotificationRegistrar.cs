using System.Runtime.Versioning;
using DevOpsDeck.App.Shared.Logging;

namespace DevOpsDeck.App.Shared.Notifications.Windows;

/// <summary>
/// <see cref="INotificationRegistrar"/> on Windows: the keys (<see cref="NotificationRegistration"/> over
/// <see cref="UserRegistry"/>), the icon file, and the click activator registered in this process
/// (<see cref="ToastActivator"/>).
/// </summary>
/// <remarks>
/// One instance per user receives clicks and shows toasts: the one holding the named mutex <c>Local\{AppId}.Notifications</c>.
/// COM keeps one server per CLSID, so with two instances showing toasts a click could reach the one that did not show it;
/// a second instance therefore shows none (<see cref="RegistrationOutcome.OtherInstance"/>) and tries again at its next
/// <see cref="Register"/> (the first may have exited). A second start of the app hands over to the first
/// (<c>Shell/SingleInstance</c>).
/// </remarks>
[SupportedOSPlatform("windows10.0.17763")]
public sealed class WindowsNotificationRegistrar : INotificationRegistrar, IDisposable
{
    private readonly NotificationRegistration _registration;
    private readonly IToastPlatform _platform;
    private readonly string _exePath;
    private readonly string _iconPath;
    private readonly Func<byte[]?> _icon;
    private readonly Action<string?> _activated;
    private readonly IAppLog _log;
    private readonly Mutex _instance;
    private bool _ownsInstance;
    private uint? _cookie;
    private bool _toldOtherInstance;

    /// <param name="identity">Whose registration (the app's).</param>
    /// <param name="registry">HKCU.</param>
    /// <param name="platform">Clears the toasts on <see cref="Unregister"/>.</param>
    /// <param name="exePath">The running exe, which <c>LocalServer32</c> names.</param>
    /// <param name="iconPath">Where the icon file goes (the data folder).</param>
    /// <param name="icon">The icon's PNG (from the exe's own icon), or null when it cannot be read.</param>
    /// <param name="activated">Gets each click's arguments, on a COM thread.</param>
    /// <param name="log">The app's log.</param>
    public WindowsNotificationRegistrar(
        ToastIdentity identity,
        IUserRegistry registry,
        IToastPlatform platform,
        string exePath,
        string iconPath,
        Func<byte[]?> icon,
        Action<string?> activated,
        IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(identity);
        _registration = new NotificationRegistration(registry, identity);
        _platform = platform;
        _exePath = exePath;
        _iconPath = iconPath;
        _icon = icon;
        _activated = activated;
        _log = log;
        _instance = new Mutex(initiallyOwned: false, $@"Local\{identity.AppId}.Notifications");
    }

    public bool CanRegister => true;

    public RegistrationOutcome? Outcome { get; private set; }

    public RegistrationOutcome Register()
    {
        if (!_ownsInstance && !TryOwnInstance())
        {
            if (!_toldOtherInstance)
            {
                _toldOtherInstance = true;
                _log.Info("notifications", "Another DevOpsDeck instance shows the notifications and receives their clicks; this one shows none.");
            }

            Outcome = RegistrationOutcome.OtherInstance;
            return Outcome.Value;
        }

        try
        {
            if (_icon() is { } png)
            {
                NotificationIcon.Write(_iconPath, png);
            }

            var change = _registration.Apply(_exePath, _iconPath);
            _cookie ??= ToastActivator.Register(_registration.Identity.ActivatorClsid, _activated);
            Outcome = change switch
            {
                RegistrationChange.Written => RegistrationOutcome.Written,
                RegistrationChange.Rewritten => RegistrationOutcome.Rewritten,
                RegistrationChange.Unchanged => RegistrationOutcome.Unchanged,
            };
            if (change == RegistrationChange.Written)
            {
                _log.Info("notifications", "Registered with Windows for notifications (per user).");
            }
            else if (change == RegistrationChange.Rewritten)
            {
                _log.Info("notifications", "Registration for notifications written again: the app's path or data folder changed.");
            }
        }
        catch (ToastPlatformException ex)
        {
            _log.Warning("notifications", $"Registering for notifications failed: {ex.Operation}, HRESULT 0x{ex.HResult:X8}.");
            Outcome = RegistrationOutcome.Failed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _log.Warning("notifications", $"Registering for notifications failed: {ex.GetType().Name}, HRESULT 0x{ex.HResult:X8}.");
            Outcome = RegistrationOutcome.Failed;
        }

        return Outcome.Value;
    }

    public IReadOnlyList<string> Unregister()
    {
        var removed = new List<string>();
        RevokeActivator();
        try
        {
            _platform.Clear();
            removed.Add("the app's notifications in the notification centre");
        }
        catch (ToastPlatformException ex)
        {
            _log.Warning("notifications", $"Clearing the notifications failed: {ex.Operation}, HRESULT 0x{ex.HResult:X8}.");
        }

        try
        {
            removed.AddRange(_registration.Remove().Select(key => $@"HKEY_CURRENT_USER\{key}"));
            if (File.Exists(_iconPath))
            {
                File.Delete(_iconPath);
                removed.Add(NotificationIcon.FileName);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _log.Warning("notifications", $"Removing the registration failed: {ex.GetType().Name}, HRESULT 0x{ex.HResult:X8}.");
        }

        Outcome = null;
        _log.Info("notifications", $"Registration removed: {removed.Count} {(removed.Count == 1 ? "part" : "parts")}.");
        return removed;
    }

    public void Dispose()
    {
        RevokeActivator();
        if (_ownsInstance)
        {
            try
            {
                _instance.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Released on another thread than it was taken on: Windows releases it when the process ends.
            }

            _ownsInstance = false;
        }

        _instance.Dispose();
    }

    private void RevokeActivator()
    {
        if (_cookie is { } cookie)
        {
            _cookie = null;
            try
            {
                ToastActivator.Revoke(cookie);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _log.Warning("notifications", $"Revoking the click activator failed: {ex.GetType().Name}.");
            }
        }
    }

    private bool TryOwnInstance()
    {
        try
        {
            _ownsInstance = _instance.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            // The instance that held it ended without releasing it: this one owns it now.
            _ownsInstance = true;
        }

        return _ownsInstance;
    }
}
