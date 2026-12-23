using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace DevOpsDeck.App.Shared.Secrets;

/// <summary>
/// Windows Credential Manager (generic credentials, persisted for the local machine and this user), through
/// <c>advapi32</c> with source-generated <c>[LibraryImport]</c>. The entry is named <c>DevOpsDeck:{key}</c> and
/// shows under "Windows Credentials" in Control Panel. The secret is stored as UTF-8.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsCredentialStore : ISecretStore
{
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;
    private const int MaxBlobBytes = 5 * 512;

    public string Description => "Windows Credential Manager";

    public static string TargetName(string key) => $"{SecretStores.Service}:{key}";

    public unsafe string? Read(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (!CredRead(TargetName(key), CredTypeGeneric, 0, out var credential))
        {
            var error = Marshal.GetLastPInvokeError();
            return error == ErrorNotFound ? null : throw Failure("read", error);
        }

        try
        {
            return credential->CredentialBlobSize == 0
                ? string.Empty
                : Encoding.UTF8.GetString(credential->CredentialBlob, (int)credential->CredentialBlobSize);
        }
        finally
        {
            CredFree(credential);
        }
    }

    public unsafe void Write(string key, string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentException.ThrowIfNullOrEmpty(secret);
        var blob = Encoding.UTF8.GetBytes(secret);
        if (blob.Length > MaxBlobBytes)
        {
            throw new SecretStoreException($"The secret is too long for Windows Credential Manager ({MaxBlobBytes} bytes at most).");
        }

        try
        {
            fixed (char* target = TargetName(key))
            fixed (char* user = SecretStores.Service)
            fixed (byte* data = blob)
            {
                var credential = new Credential
                {
                    Type = CredTypeGeneric,
                    TargetName = target,
                    CredentialBlobSize = (uint)blob.Length,
                    CredentialBlob = data,
                    Persist = CredPersistLocalMachine,
                    UserName = user,
                };
                if (!CredWrite(&credential, 0))
                {
                    throw Failure("save", Marshal.GetLastPInvokeError());
                }
            }
        }
        finally
        {
            Array.Clear(blob);
        }
    }

    public bool Delete(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (CredDelete(TargetName(key), CredTypeGeneric, 0))
        {
            return true;
        }

        var error = Marshal.GetLastPInvokeError();
        return error == ErrorNotFound ? false : throw Failure("delete", error);
    }

    private static SecretStoreException Failure(string action, int error) =>
        new($"Windows Credential Manager could not {action} the token (error {error}: {Marshal.GetPInvokeErrorMessage(error)}).");

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CredRead(string targetName, uint type, uint flags, out Credential* credential);

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CredWrite(Credential* credential, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDelete(string targetName, uint type, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredFree")]
    private static unsafe partial void CredFree(void* buffer);

    /// <summary>CREDENTIALW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Credential
    {
        public uint Flags;
        public uint Type;
        public char* TargetName;
        public char* Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public byte* CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public nint Attributes;
        public char* TargetAlias;
        public char* UserName;
    }
}
