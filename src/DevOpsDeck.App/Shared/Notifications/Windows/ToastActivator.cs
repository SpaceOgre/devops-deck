using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace DevOpsDeck.App.Shared.Notifications.Windows;

/// <summary>
/// What Windows calls when the user clicks one of the app's toasts or its Open button: <c>Activate</c> on the COM class
/// the AppUserModelID's <c>CustomActivator</c> names. Declared with source-generated COM (<c>[GeneratedComInterface]</c>),
/// so no reflection and no runtime marshalling: it compiles under Native AOT with no warning. The method order and IID are
/// <c>notificationactivationcallback.h</c>'s.
/// </summary>
[GeneratedComInterface]
[Guid("53E31837-6600-4A81-9395-75CFFE746F94")]
internal partial interface INotificationActivationCallback
{
    // data and count are the toast's text fields; the app's toasts have none, so they are never read.
    void Activate(
        [MarshalAs(UnmanagedType.LPWStr)] string? appUserModelId,
        [MarshalAs(UnmanagedType.LPWStr)] string? invokedArgs,
        nint data,
        uint count);
}

/// <summary>IClassFactory (<c>unknwn.h</c>): what COM asks for an instance of the activator.</summary>
[GeneratedComInterface]
[Guid("00000001-0000-0000-C000-000000000046")]
internal partial interface IClassFactory
{
    [PreserveSig]
    int CreateInstance(nint outer, in Guid riid, out nint instance);

    [PreserveSig]
    int LockServer([MarshalAs(UnmanagedType.Bool)] bool doLock);
}

/// <summary>
/// The activator itself: hands the click's arguments, as text, to the app and returns at once. It never throws back into
/// COM, and it reads nothing but the arguments (which <see cref="NotificationActivation.TryParse"/> then checks).
/// </summary>
[GeneratedComClass]
internal sealed partial class ActivationCallback(Action<string?> activated) : INotificationActivationCallback
{
    public void Activate(string? appUserModelId, string? invokedArgs, nint data, uint count)
    {
        try
        {
            activated(invokedArgs);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Never across the COM boundary: the click is lost, the app goes on.
        }
    }
}

[GeneratedComClass]
[SupportedOSPlatform("windows10.0.17763")]
internal sealed partial class ActivationFactory(Action<string?> activated) : IClassFactory
{
    private const int ClassENoAggregation = unchecked((int)0x80040110);

    public int CreateInstance(nint outer, in Guid riid, out nint instance)
    {
        instance = 0;
        if (outer != 0)
        {
            return ClassENoAggregation;
        }

        var unknown = ToastActivator.Wrappers.GetOrCreateComInterfaceForObject(new ActivationCallback(activated), CreateComInterfaceFlags.None);
        var hr = Marshal.QueryInterface(unknown, in riid, out instance);
        _ = Marshal.Release(unknown);
        return hr;
    }

    public int LockServer(bool doLock) => 0;
}

/// <summary>
/// Makes this process the server of the activator's CLSID, so COM routes a click to it: a click while the app runs
/// reaches this instance; with no instance registered, COM starts the exe through the CLSID's <c>LocalServer32</c>
/// (<c>-ToastActivated</c>), and the new process registers here and receives the call.
/// </summary>
[SupportedOSPlatform("windows10.0.17763")]
internal static unsafe partial class ToastActivator
{
    public static readonly StrategyBasedComWrappers Wrappers = new();

    private const int ClsctxLocalServer = 4;
    private const int RegclsMultipleUse = 1;

    // Puts the class object in COM's table of running servers (the multithreaded apartment's, see Register).
    [LibraryImport("combase.dll")]
    private static partial int CoRegisterClassObject(in Guid clsid, nint unknown, int context, int flags, out uint cookie);

    [LibraryImport("combase.dll")]
    private static partial int CoRevokeClassObject(uint cookie);

    // Keeps the multithreaded apartment alive for the process's life, so a class object registered there stays while no
    // thread of the app's own is in it.
    [LibraryImport("combase.dll")]
    private static partial int CoIncrementMTAUsage(out nint cookie);

    // The real check's probe: what Windows does after a click (create the activator as a local server, then Activate).
    [LibraryImport("combase.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, int context, in Guid iid, out nint instance);

    // INotificationActivationCallback's IID, as on the interface above.
    private static readonly Guid _callbackIid = new("53E31837-6600-4A81-9395-75CFFE746F94");

    private static nint _mtaUsage;

    /// <summary>
    /// Registers the activator for <paramref name="clsid"/>; returns the cookie <see cref="Revoke"/> takes.
    /// <paramref name="activated"/> is called with the click's arguments on a COM thread, never the UI thread: the class
    /// object lives in the multithreaded apartment, so a click arrives even before the UI's message loop runs and never
    /// waits on it.
    /// </summary>
    public static uint Register(Guid clsid, Action<string?> activated)
    {
        if (_mtaUsage == 0)
        {
            WinRt.Check(CoIncrementMTAUsage(out _mtaUsage), "CoIncrementMTAUsage");
        }

        // A thread-pool thread is in the multithreaded apartment; registering from the UI thread would put the class object
        // in its single-threaded apartment instead, where calls wait for its message loop.
        return Task.Run(() =>
        {
            var unknown = Wrappers.GetOrCreateComInterfaceForObject(new ActivationFactory(activated), CreateComInterfaceFlags.None);
            try
            {
                WinRt.Check(CoRegisterClassObject(in clsid, unknown, ClsctxLocalServer, RegclsMultipleUse, out var cookie), "CoRegisterClassObject");
                return cookie;
            }
            finally
            {
                _ = Marshal.Release(unknown);
            }
        }).GetAwaiter().GetResult();
    }

    public static void Revoke(uint cookie) =>
        Task.Run(() => CoRevokeClassObject(cookie)).GetAwaiter().GetResult();

    /// <summary>
    /// Calls the activator the way Windows does after a click (the real check only): creates it as a local server, which
    /// reaches the instance that registered it or starts the exe through <c>LocalServer32</c>, then calls Activate across
    /// processes through the system's proxy.
    /// </summary>
    public static void Probe(Guid clsid, string appId, string arguments)
    {
        var iid = _callbackIid;
        WinRt.Check(CoCreateInstance(in clsid, 0, ClsctxLocalServer, in iid, out var instance), "CoCreateInstance");
        try
        {
            var callback = (INotificationActivationCallback)Wrappers.GetOrCreateObjectForComInstance(instance, CreateObjectFlags.None);
            callback.Activate(appId, arguments, 0, 0);
        }
        finally
        {
            _ = Marshal.Release(instance);
        }
    }
}
