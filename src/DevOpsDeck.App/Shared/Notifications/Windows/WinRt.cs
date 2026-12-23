using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DevOpsDeck.App.Shared.Notifications.Windows;

/// <summary>
/// The few WinRT calls a toast needs, by hand, so the app stays on plain <c>net11.0</c> with no projection, no package
/// and no reflection: combase.dll's activation and string functions through <c>[LibraryImport]</c>, and each interface
/// method as an unmanaged function pointer at its vtable slot. IInspectable has six methods (IUnknown's QueryInterface,
/// AddRef, Release, then GetIids, GetRuntimeClassName, GetTrustLevel), so an interface's first own method is slot 6.
/// Every IID and slot below was checked against the Windows SDK 10.0.26100 headers (<c>windows.ui.notifications.h</c>,
/// <c>windows.data.xml.dom.h</c>, <c>windows.foundation.h</c>). A failed HRESULT becomes a
/// <see cref="ToastPlatformException"/> naming the call, never anything the call carried.
/// </summary>
[SupportedOSPlatform("windows10.0.17763")]
internal static unsafe partial class WinRt
{
    public static readonly Guid IidXmlDocument = new("f7f3a506-1e87-42d6-bcfb-b8c809fa5494");
    public static readonly Guid IidXmlDocumentIO = new("6cd0e74e-ee65-4489-9ebf-ca43e87ba637");
    public static readonly Guid IidToastNotification2 = new("9dfb9fd1-143a-490e-90bf-b9fba7132de7");
    public static readonly Guid IidToastNotificationFactory = new("04124b20-82c6-4229-b109-fd9ed4662b53");
    public static readonly Guid IidToastNotificationManagerStatics = new("50ac103f-d235-4598-bbef-98fe4d1a3ad4");
    public static readonly Guid IidToastNotificationManagerStatics2 = new("7ab93c52-0e48-4750-ba9d-1a4113981847");
    public static readonly Guid IidToastNotificationHistory2 = new("3bc3d253-2f31-4092-9129-8ad5abf067da");
    public static readonly Guid IidPropertyValueStatics = new("629bdbc8-d932-4ff4-96b9-8d96c5c1e858");

    /// <summary><c>IReference&lt;Windows.Foundation.DateTime&gt;</c>, what <c>put_ExpirationTime</c> takes.</summary>
    public static readonly Guid IidReferenceOfDateTime = new("5541d8a7-497c-5aa4-86fc-7713adbf2a2c");

    private const int CoENotInitialized = unchecked((int)0x800401F0);
    private const int CoinitMultithreaded = 0;

    // Creates a WinRT object that has a default constructor (XmlDocument).
    [LibraryImport("combase.dll")]
    private static partial int RoActivateInstance(nint activatableClassId, out nint instance);

    // The activation factory or statics of a runtime class (ToastNotification's factory, ToastNotificationManager's statics).
    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint activatableClassId, in Guid iid, out nint factory);

    // HSTRING is how WinRT passes strings: made here, freed by WindowsDeleteString.
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string sourceString, int length, out nint hstring);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint hstring);

    // Reads an HSTRING a getter returned (a toast's tag in the history).
    [LibraryImport("combase.dll")]
    private static partial char* WindowsGetStringRawBuffer(nint hstring, out uint length);

    // Whether this thread is in a COM apartment yet: WinRT calls need one. The UI thread is (Avalonia initialises OLE).
    [LibraryImport("combase.dll")]
    private static partial int CoGetApartmentType(out int apartmentType, out int qualifier);

    // Joins the multithreaded apartment, for a thread that is in none (a call from a thread the app did not set up).
    [LibraryImport("combase.dll")]
    private static partial int CoInitializeEx(nint reserved, int coInit);

    /// <summary>Makes sure the calling thread is in a COM apartment (the UI thread already is).</summary>
    public static void EnsureApartment()
    {
        if (CoGetApartmentType(out _, out _) == CoENotInitialized)
        {
            _ = CoInitializeEx(0, CoinitMultithreaded);
        }
    }

    public static void Check(int hr, string operation)
    {
        if (hr < 0)
        {
            throw new ToastPlatformException(operation, hr);
        }
    }

    /// <summary>An HSTRING for the length of a call.</summary>
    public readonly struct HString : IDisposable
    {
        public HString(string value)
        {
            Check(WindowsCreateString(value, value.Length, out var handle), "WindowsCreateString");
            Handle = handle;
        }

        public nint Handle { get; }

        public void Dispose() => _ = WindowsDeleteString(Handle);
    }

    /// <summary>Reads and frees an HSTRING a call returned.</summary>
    public static string TakeString(nint hstring)
    {
        if (hstring == 0)
        {
            return string.Empty;
        }

        var buffer = WindowsGetStringRawBuffer(hstring, out var length);
        var text = new string(buffer, 0, (int)length);
        _ = WindowsDeleteString(hstring);
        return text;
    }

    public static nint ActivateInstance(string className)
    {
        using var name = new HString(className);
        Check(RoActivateInstance(name.Handle, out var instance), "RoActivateInstance");
        return instance;
    }

    public static nint Factory(string className, Guid iid)
    {
        using var name = new HString(className);
        Check(RoGetActivationFactory(name.Handle, in iid, out var factory), "RoGetActivationFactory");
        return factory;
    }

    private static void** Vtable(nint instance) => *(void***)instance;

    public static nint QueryInterface(nint instance, Guid iid, string operation)
    {
        nint result;
        Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Vtable(instance)[0])(instance, &iid, &result), operation);
        return result;
    }

    public static void Release(nint instance)
    {
        if (instance != 0)
        {
            _ = ((delegate* unmanaged<nint, uint>)Vtable(instance)[2])(instance);
        }
    }

    /// <summary>A method taking one pointer-sized argument (an interface or an HSTRING).</summary>
    public static void CallIn(nint instance, int slot, nint argument, string operation) =>
        Check(((delegate* unmanaged<nint, nint, int>)Vtable(instance)[slot])(instance, argument), operation);

    /// <summary>A method taking one 8-bit boolean (<c>put_SuppressPopup</c>).</summary>
    public static void CallInBool(nint instance, int slot, bool value, string operation) =>
        Check(((delegate* unmanaged<nint, byte, int>)Vtable(instance)[slot])(instance, value ? (byte)1 : (byte)0), operation);

    /// <summary>A method with no argument and one pointer-sized result (an interface or an HSTRING).</summary>
    public static nint CallOut(nint instance, int slot, string operation)
    {
        nint result = 0;
        Check(((delegate* unmanaged<nint, nint*, int>)Vtable(instance)[slot])(instance, &result), operation);
        return result;
    }

    /// <summary>A method with no argument and a 32-bit result (an enum, a count).</summary>
    public static int CallOut32(nint instance, int slot, string operation)
    {
        var result = 0;
        Check(((delegate* unmanaged<nint, int*, int>)Vtable(instance)[slot])(instance, &result), operation);
        return result;
    }

    /// <summary>A method with no argument and a 64-bit result (<c>IReference&lt;DateTime&gt;.get_Value</c>).</summary>
    public static long CallOut64(nint instance, int slot, string operation)
    {
        long result = 0;
        Check(((delegate* unmanaged<nint, long*, int>)Vtable(instance)[slot])(instance, &result), operation);
        return result;
    }

    /// <summary>A method with one pointer-sized argument and one pointer-sized result.</summary>
    public static nint CallInOut(nint instance, int slot, nint argument, string operation)
    {
        nint result = 0;
        Check(((delegate* unmanaged<nint, nint, nint*, int>)Vtable(instance)[slot])(instance, argument, &result), operation);
        return result;
    }

    /// <summary>A method with one 64-bit argument (a DateTime passed by value) and one pointer-sized result.</summary>
    public static nint CallIn64Out(nint instance, int slot, long argument, string operation)
    {
        nint result = 0;
        Check(((delegate* unmanaged<nint, long, nint*, int>)Vtable(instance)[slot])(instance, argument, &result), operation);
        return result;
    }
}
