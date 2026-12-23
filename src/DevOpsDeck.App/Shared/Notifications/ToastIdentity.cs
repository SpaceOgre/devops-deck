namespace DevOpsDeck.App.Shared.Notifications;

/// <summary>
/// Who Windows shows a toast as, and where a click goes: the AppUserModelID (the key Windows files the app's toasts and
/// its notification settings under), the CLSID of the COM class a click activates, and the name Windows Settings and the
/// toast's header show. The app has one (<see cref="App"/>); the real check on a developer's machine uses another
/// (<see cref="Check"/>), so it never touches the app's own registration.
/// </summary>
/// <param name="AppId">The AppUserModelID (<c>DevOpsDeck</c>).</param>
/// <param name="ActivatorClsid">The click activator's CLSID.</param>
/// <param name="DisplayName">The name shown on the toast and in Windows Settings.</param>
public sealed record ToastIdentity(string AppId, Guid ActivatorClsid, string DisplayName)
{
    /// <summary>
    /// What COM passes the exe after its path when a click starts it (<c>LocalServer32</c>): <see cref="ActivatedArgument"/>
    /// for the app; the check's own server mode for <see cref="Check"/>, which opens no window.
    /// </summary>
    public string ActivationArguments { get; init; } = ActivatedArgument;

    /// <summary>The app's own identity. Never change the id or the CLSID: Windows keeps the user's choices under them.</summary>
    public static ToastIdentity App { get; } = new("DevOpsDeck", new Guid("6D2F4C31-8E1B-4A7D-9C55-3B0E7A1F2D84"), "DevOpsDeck");

    /// <summary>
    /// The identity of <c>tools/notifications/check.ps1</c> (<c>--toast-check</c>): clearly named, its own CLSID, removed
    /// by the script when it is done.
    /// </summary>
    public static ToastIdentity Check { get; } = new("DevOpsDeck.NotificationCheck", new Guid("A4E81B62-5F07-4C3E-B9D1-7E26C0F84A15"), "DevOpsDeck notification check")
    {
        ActivationArguments = "--toast-check serve",
    };

    /// <summary>The argument COM starts the exe with when a toast is clicked and no instance has registered the activator.</summary>
    public const string ActivatedArgument = "-ToastActivated";
}
