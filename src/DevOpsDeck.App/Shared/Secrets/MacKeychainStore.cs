using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace DevOpsDeck.App.Shared.Secrets;

/// <summary>
/// The macOS login Keychain, as generic passwords with service <c>DevOpsDeck</c> and the key as account, through
/// Security.framework with source-generated <c>[LibraryImport]</c>. Only compiled on Windows so far: it has not
/// run on a Mac yet.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed partial class MacKeychainStore : ISecretStore
{
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const int ErrSecSuccess = 0;
    private const int ErrSecItemNotFound = -25300;

    public string Description => "the macOS Keychain";

    public unsafe string? Read(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var service = Encoding.UTF8.GetBytes(SecretStores.Service);
        var account = Encoding.UTF8.GetBytes(key);
        fixed (byte* s = service)
        fixed (byte* a = account)
        {
            uint length = 0;
            void* data = null;
            var status = SecKeychainFindGenericPassword(null, (uint)service.Length, s, (uint)account.Length, a, &length, &data, null);
            if (status == ErrSecItemNotFound)
            {
                return null;
            }

            Check(status, "read");
            try
            {
                return Encoding.UTF8.GetString((byte*)data, (int)length);
            }
            finally
            {
                _ = SecKeychainItemFreeContent(null, data);
            }
        }
    }

    public unsafe void Write(string key, string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentException.ThrowIfNullOrEmpty(secret);
        var service = Encoding.UTF8.GetBytes(SecretStores.Service);
        var account = Encoding.UTF8.GetBytes(key);
        var password = Encoding.UTF8.GetBytes(secret);
        try
        {
            fixed (byte* s = service)
            fixed (byte* a = account)
            fixed (byte* p = password)
            {
                nint item = 0;
                var status = SecKeychainFindGenericPassword(null, (uint)service.Length, s, (uint)account.Length, a, null, null, &item);
                if (status == ErrSecSuccess)
                {
                    try
                    {
                        Check(SecKeychainItemModifyAttributesAndData(item, null, (uint)password.Length, p), "save");
                    }
                    finally
                    {
                        CFRelease(item);
                    }
                }
                else if (status == ErrSecItemNotFound)
                {
                    Check(SecKeychainAddGenericPassword(null, (uint)service.Length, s, (uint)account.Length, a, (uint)password.Length, p, null), "save");
                }
                else
                {
                    Check(status, "save");
                }
            }
        }
        finally
        {
            Array.Clear(password);
        }
    }

    public unsafe bool Delete(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var service = Encoding.UTF8.GetBytes(SecretStores.Service);
        var account = Encoding.UTF8.GetBytes(key);
        fixed (byte* s = service)
        fixed (byte* a = account)
        {
            nint item = 0;
            var status = SecKeychainFindGenericPassword(null, (uint)service.Length, s, (uint)account.Length, a, null, null, &item);
            if (status == ErrSecItemNotFound)
            {
                return false;
            }

            Check(status, "delete");
            try
            {
                Check(SecKeychainItemDelete(item), "delete");
                return true;
            }
            finally
            {
                CFRelease(item);
            }
        }
    }

    private static void Check(int status, string action)
    {
        if (status != ErrSecSuccess)
        {
            throw new SecretStoreException($"The macOS Keychain could not {action} the token (OSStatus {status}).");
        }
    }

    [LibraryImport(Security)]
    private static unsafe partial int SecKeychainFindGenericPassword(
        void* keychainOrArray,
        uint serviceNameLength,
        byte* serviceName,
        uint accountNameLength,
        byte* accountName,
        uint* passwordLength,
        void** passwordData,
        nint* itemRef);

    [LibraryImport(Security)]
    private static unsafe partial int SecKeychainAddGenericPassword(
        void* keychain,
        uint serviceNameLength,
        byte* serviceName,
        uint accountNameLength,
        byte* accountName,
        uint passwordLength,
        void* passwordData,
        nint* itemRef);

    [LibraryImport(Security)]
    private static unsafe partial int SecKeychainItemModifyAttributesAndData(nint itemRef, void* attrList, uint length, void* data);

    [LibraryImport(Security)]
    private static partial int SecKeychainItemDelete(nint itemRef);

    [LibraryImport(Security)]
    private static unsafe partial int SecKeychainItemFreeContent(void* attrList, void* data);

    [LibraryImport(CoreFoundation)]
    private static partial void CFRelease(nint cf);
}
