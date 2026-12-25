namespace DevOpsDeck.App.Shared.Notifications;

/// <summary>
/// What Windows says about the app's toasts (<c>ToastNotifier.Setting</c>), plus the two answers the app has seen
/// instead: Windows does not know the AppUserModelID (<c>0x80070490</c>, ERROR_NOT_FOUND: not registered, or registered
/// in a registry Windows does not read), or the call failed some other way.
/// </summary>
public enum ToastSetting
{
    Enabled,
    DisabledForApplication,
    DisabledForUser,
    DisabledByGroupPolicy,
    DisabledByManifest,
    NotRegistered,
    Unknown,
}

/// <summary>One reading of the setting, with the HRESULT when the call failed.</summary>
public sealed record ToastSettingReading(ToastSetting Setting, int? HResult = null)
{
    /// <summary>HRESULT_FROM_WIN32(ERROR_NOT_FOUND): Windows does not know the AppUserModelID.</summary>
    public const int NotFound = unchecked((int)0x80070490);

    /// <summary>Maps <c>NotificationSetting</c>'s value (0 to 4, as Windows numbers them).</summary>
    public static ToastSettingReading FromValue(int value) => new(value switch
    {
        0 => ToastSetting.Enabled,
        1 => ToastSetting.DisabledForApplication,
        2 => ToastSetting.DisabledForUser,
        3 => ToastSetting.DisabledByGroupPolicy,
        4 => ToastSetting.DisabledByManifest,
        _ => ToastSetting.Unknown,
    });

    /// <summary>Maps a failed reading.</summary>
    public static ToastSettingReading FromError(int hresult) =>
        new(hresult == NotFound ? ToastSetting.NotRegistered : ToastSetting.Unknown, hresult);

    /// <summary>The status line of the Notifications page: what Windows says, in words, and what to do about it.</summary>
    public string Describe() => Setting switch
    {
        ToastSetting.Enabled =>
            "On: Windows shows DevOpsDeck's notifications. Under Do not disturb they go straight to the notification centre.",
        ToastSetting.DisabledForApplication =>
            "Windows has DevOpsDeck's notifications turned off. Turn them on in Windows Settings › System › Notifications › DevOpsDeck.",
        ToastSetting.DisabledForUser =>
            "Windows has notifications turned off for every app. Turn them on in Windows Settings › System › Notifications.",
        ToastSetting.DisabledByGroupPolicy =>
            "Notifications are turned off on this computer by a group policy. Ask whoever manages the computer.",
        ToastSetting.DisabledByManifest =>
            "Windows refuses DevOpsDeck's notifications (disabled by manifest). Remove the registration below, then turn Notify me on again.",
        ToastSetting.NotRegistered =>
            // Seen on Windows 11: right after the keys are written the setting reads ERROR_NOT_FOUND until the first toast
            // has shown, and Enabled from then on.
            "Windows lists DevOpsDeck once its first notification has shown: send a test notification to check. If this stays after one, the log says why.",
        ToastSetting.Unknown => $"Could not read whether Windows shows DevOpsDeck's notifications (error 0x{HResult ?? 0:X8}).",
    };
}

/// <summary>
/// Windows' toast calls for one identity (<see cref="ToastIdentity"/>): show, read the setting, clear what was shown.
/// The app's is <c>Windows/WindowsToasts</c>; tests use a recording fake, so no test ever shows a toast. Every failure is a
/// <see cref="ToastPlatformException"/> (the call and its HRESULT).
/// </summary>
public interface IToastPlatform
{
    /// <summary>
    /// Shows a toast: <paramref name="xml"/> as built by <see cref="ToastContent.Xml"/>, its tag and group (a toast with the
    /// same pair is replaced), dropped from the notification centre at <paramref name="expiresAt"/>.
    /// <paramref name="suppressPopup"/> sends it straight to the notification centre (the real check only).
    /// </summary>
    void Show(string xml, string tag, string group, DateTimeOffset expiresAt, bool suppressPopup);

    ToastSettingReading ReadSetting();

    /// <summary>Removes every toast of the identity from the notification centre.</summary>
    void Clear();
}

/// <summary>A Windows call for toasts failed: which call and its HRESULT, nothing it carried (safe to log).</summary>
public sealed class ToastPlatformException : Exception
{
    public ToastPlatformException()
    {
        Operation = string.Empty;
    }

    public ToastPlatformException(string message)
        : base(message)
    {
        Operation = string.Empty;
    }

    public ToastPlatformException(string message, Exception innerException)
        : base(message, innerException)
    {
        Operation = string.Empty;
    }

    public ToastPlatformException(string operation, int hresult)
        : base($"{operation} failed: HRESULT 0x{hresult:X8}")
    {
        Operation = operation;
        HResult = hresult;
    }

    /// <summary>The Windows call that failed (<c>IToastNotifier.Show</c>).</summary>
    public string Operation { get; }
}
