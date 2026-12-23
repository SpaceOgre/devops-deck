using System.Buffers.Binary;

namespace DevOpsDeck.App.Shared.Notifications;

/// <summary>
/// The current user's registry (HKCU), as much of it as the registration needs: the app's is <c>Windows/UserRegistry</c>,
/// tests use an in-memory one, so no test ever writes the registry. Every path is relative to HKCU; a null value name
/// is the key's default value.
/// </summary>
public interface IUserRegistry
{
    /// <summary>The string value, or null when the key or the value is missing.</summary>
    string? GetString(string subKey, string? name);

    /// <summary>Creates the key if needed and writes the value.</summary>
    void SetString(string subKey, string? name, string value);

    bool KeyExists(string subKey);

    /// <summary>Deletes the key and everything under it; nothing when it is missing.</summary>
    void DeleteTree(string subKey);
}

/// <summary>One value the registration writes: its key (under HKCU), its name (null: the default value) and its data.</summary>
public sealed record RegistryValue(string SubKey, string? Name, string Value);

/// <summary>What <see cref="NotificationRegistration.Apply"/> did.</summary>
public enum RegistrationChange
{
    /// <summary>Every value was already as wanted: nothing written.</summary>
    Unchanged,

    /// <summary>Nothing was there: every value written.</summary>
    Written,

    /// <summary>Some values differed (the exe moved, the data folder moved): those were written again.</summary>
    Rewritten,
}

/// <summary>
/// The per-user registration that lets an unpackaged exe show toasts and receive their clicks, with no Start menu shortcut
/// and nothing machine-wide (the way the Windows Community Toolkit and Firefox register):
/// <list type="bullet">
/// <item><c>HKCU\Software\Classes\AppUserModelId\{id}</c>: <c>DisplayName</c>, <c>IconUri</c> (a PNG file in the data
/// folder) and <c>CustomActivator</c> (the activator's CLSID).</item>
/// <item><c>HKCU\Software\Classes\CLSID\{clsid}\LocalServer32</c>: <c>"…\DevOpsDeck.exe" -ToastActivated</c>, what COM
/// starts when a toast is clicked and no instance has registered the activator.</item>
/// </list>
/// Windows itself adds <c>…\Notifications\Settings\{id}</c> and <c>…\PushNotifications\Backup\{id}</c> once a toast was
/// shown (the user's choices for the app live there); <see cref="Remove"/> deletes those too. Pure logic over
/// <see cref="IUserRegistry"/>: every rule is tested against an in-memory registry.
/// </summary>
public sealed class NotificationRegistration(IUserRegistry registry, ToastIdentity identity)
{
    public ToastIdentity Identity { get; } = identity;

    public string AppIdKey => AllKeys[0];

    public string ClsidKey => AllKeys[1];

    public string LocalServerKey => $@"{ClsidKey}\LocalServer32";

    /// <summary>The key Windows adds for the app's notification settings (the user's on and off, banners, sound).</summary>
    public string WindowsSettingsKey => AllKeys[2];

    /// <summary>The key Windows adds as a backup of the same settings.</summary>
    public string WindowsBackupKey => AllKeys[3];

    /// <summary>Every key the registration and Windows may have made, in the order <see cref="Remove"/> deletes them.</summary>
    public IReadOnlyList<string> AllKeys => KeysOf(Identity);

    private string Clsid => Identity.ActivatorClsid.ToString("B").ToUpperInvariant();

    /// <summary>The keys of <see cref="AllKeys"/> for an identity, under HKCU (what Remove the registration names).</summary>
    public static IReadOnlyList<string> KeysOf(ToastIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var clsid = identity.ActivatorClsid.ToString("B").ToUpperInvariant();
        return
        [
            $@"Software\Classes\AppUserModelId\{identity.AppId}",
            $@"Software\Classes\CLSID\{clsid}",
            $@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\{identity.AppId}",
            $@"Software\Microsoft\Windows\CurrentVersion\PushNotifications\Backup\{identity.AppId}",
        ];
    }

    /// <summary>The command line COM starts: the exe in quotes, then the identity's activation arguments.</summary>
    public string LocalServerCommand(string exePath) => $"\"{exePath}\" {Identity.ActivationArguments}";

    /// <summary>Every value the registration holds, for this exe and icon file.</summary>
    public IReadOnlyList<RegistryValue> Wanted(string exePath, string iconPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(exePath);
        ArgumentException.ThrowIfNullOrEmpty(iconPath);
        return
        [
            new(AppIdKey, "DisplayName", Identity.DisplayName),
            new(AppIdKey, "IconUri", iconPath),
            new(AppIdKey, "CustomActivator", Clsid),
            new(ClsidKey, null, $"{Identity.DisplayName} notification activator"),
            new(LocalServerKey, null, LocalServerCommand(exePath)),
        ];
    }

    /// <summary>Whether the app's own keys exist (either of them).</summary>
    public bool IsRegistered => registry.KeyExists(AppIdKey) || registry.KeyExists(ClsidKey);

    /// <summary>
    /// Writes the values that differ from <see cref="Wanted"/> (all of them the first time, the exe path when the zip was
    /// moved), and leaves equal ones alone, so a start with nothing changed writes nothing.
    /// </summary>
    public RegistrationChange Apply(string exePath, string iconPath)
    {
        var wanted = Wanted(exePath, iconPath);
        var differing = wanted.Where(v => !string.Equals(registry.GetString(v.SubKey, v.Name), v.Value, StringComparison.Ordinal)).ToList();
        if (differing.Count == 0)
        {
            return RegistrationChange.Unchanged;
        }

        var nothingThere = !IsRegistered;
        foreach (var value in differing)
        {
            registry.SetString(value.SubKey, value.Name, value.Value);
        }

        return nothingThere ? RegistrationChange.Written : RegistrationChange.Rewritten;
    }

    /// <summary>Deletes every key in <see cref="AllKeys"/>; returns the ones that existed.</summary>
    public IReadOnlyList<string> Remove()
    {
        var removed = new List<string>();
        foreach (var key in AllKeys)
        {
            if (registry.KeyExists(key))
            {
                registry.DeleteTree(key);
                removed.Add(key);
            }
        }

        return removed;
    }
}

/// <summary>
/// The icon Windows shows beside the app's toasts and in its notification settings: <c>IconUri</c> must be a file, and the
/// app ships its icon only inside the exe, so the largest PNG frame of <c>AppIcon.ico</c> is written to the data folder.
/// </summary>
public static class NotificationIcon
{
    /// <summary>The icon file's name in the data folder.</summary>
    public const string FileName = "notification-icon.png";

    private static ReadOnlySpan<byte> PngSignature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The largest PNG frame of an ICO file (frames from 64 px up are PNG in the app's icon), or null.</summary>
    public static byte[]? LargestPng(ReadOnlySpan<byte> ico)
    {
        // ICONDIR: reserved 0, type 1, count; then 16-byte entries: width (0 = 256), height, ..., size at 8, offset at 12.
        if (ico.Length < 6 || BinaryPrimitives.ReadUInt16LittleEndian(ico[2..]) != 1)
        {
            return null;
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(ico[4..]);
        byte[]? best = null;
        var bestWidth = 0;
        for (var i = 0; i < count; i++)
        {
            var entry = 6 + (i * 16);
            if (entry + 16 > ico.Length)
            {
                return best;
            }

            var width = ico[entry] == 0 ? 256 : ico[entry];
            var size = BinaryPrimitives.ReadUInt32LittleEndian(ico[(entry + 8)..]);
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(ico[(entry + 12)..]);
            if (offset + (ulong)size > (ulong)ico.Length || size < (uint)PngSignature.Length)
            {
                continue;
            }

            var frame = ico.Slice((int)offset, (int)size);
            if (frame.StartsWith(PngSignature) && width > bestWidth)
            {
                best = frame.ToArray();
                bestWidth = width;
            }
        }

        return best;
    }

    /// <summary>Writes <paramref name="png"/> to <paramref name="path"/> unless the file already holds exactly it.</summary>
    public static void Write(string path, byte[] png)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(png);
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(png))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, png);
    }
}

/// <summary>What <see cref="INotificationRegistrar.Register"/> found.</summary>
public enum RegistrationOutcome
{
    /// <summary>No registration on this platform or in this mode (macOS, Linux, fixture mode): nothing to do.</summary>
    NotNeeded,

    /// <summary>Registered and receiving clicks; the keys were as wanted.</summary>
    Unchanged,

    /// <summary>Registered for the first time.</summary>
    Written,

    /// <summary>Some values were written again (the exe moved).</summary>
    Rewritten,

    /// <summary>Another DevOpsDeck instance receives the clicks and shows the toasts; this one shows none.</summary>
    OtherInstance,

    /// <summary>Writing the keys or registering the activator failed (logged by kind and HRESULT).</summary>
    Failed,
}

/// <summary>
/// The app's registration with Windows and its click activator in this process. <c>Windows/WindowsNotificationRegistrar</c>
/// in the app on Windows; <see cref="NoNotificationRegistrar"/> elsewhere and in fixture mode; a fake in tests.
/// </summary>
public interface INotificationRegistrar
{
    /// <summary>Whether there is anything to register here (Windows, not fixture mode): Settings shows Remove only then.</summary>
    bool CanRegister { get; }

    /// <summary>The last outcome of <see cref="Register"/>, or null before the first.</summary>
    RegistrationOutcome? Outcome { get; }

    /// <summary>
    /// Writes or refreshes the keys and the icon, and makes this process receive clicks (unless another instance already
    /// does). Cheap and idempotent: call it at start while notifications are on, and when they are turned on.
    /// </summary>
    RegistrationOutcome Register();

    /// <summary>
    /// Stops receiving clicks, clears the app's toasts from the notification centre, and deletes the keys (the app's and
    /// the two Windows added) and the icon file. Returns what was removed, in words.
    /// </summary>
    IReadOnlyList<string> Unregister();
}

/// <summary>Where nothing is registered (not Windows, fixture mode, tests that do not care).</summary>
public sealed class NoNotificationRegistrar : INotificationRegistrar
{
    public static NoNotificationRegistrar Instance { get; } = new();

    public bool CanRegister => false;

    public RegistrationOutcome? Outcome => RegistrationOutcome.NotNeeded;

    public RegistrationOutcome Register() => RegistrationOutcome.NotNeeded;

    public IReadOnlyList<string> Unregister() => [];
}
