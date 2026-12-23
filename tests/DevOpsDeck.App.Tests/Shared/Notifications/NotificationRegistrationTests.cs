using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Notifications;

/// <summary>The registration's keys and values, written to an in-memory registry: never the real one.</summary>
public class NotificationRegistrationTests
{
    private const string Exe = @"C:\Tools\DevOpsDeck\DevOpsDeck.exe";
    private const string Icon = @"C:\Users\sample\AppData\Roaming\DevOpsDeck\notification-icon.png";

    [Test]
    public async Task The_first_apply_writes_the_app_id_and_the_activator()
    {
        var registry = new FakeUserRegistry();
        var registration = new NotificationRegistration(registry, ToastIdentity.App);

        await Assert.That(registration.IsRegistered).IsFalse();
        await Assert.That(registration.Apply(Exe, Icon)).IsEqualTo(RegistrationChange.Written);

        await Assert.That(registration.IsRegistered).IsTrue();
        const string appId = @"Software\Classes\AppUserModelId\DevOpsDeck";
        const string clsid = @"Software\Classes\CLSID\{6D2F4C31-8E1B-4A7D-9C55-3B0E7A1F2D84}";
        await Assert.That(registry.GetString(appId, "DisplayName")).IsEqualTo("DevOpsDeck");
        await Assert.That(registry.GetString(appId, "IconUri")).IsEqualTo(Icon);
        await Assert.That(registry.GetString(appId, "CustomActivator")).IsEqualTo("{6D2F4C31-8E1B-4A7D-9C55-3B0E7A1F2D84}");
        await Assert.That(registry.GetString(clsid, null)).IsEqualTo("DevOpsDeck notification activator");
        await Assert.That(registry.GetString(clsid + @"\LocalServer32", null)).IsEqualTo($"\"{Exe}\" -ToastActivated");
        await Assert.That(registry.Writes).IsEqualTo(5);
    }

    [Test]
    public async Task A_second_apply_with_nothing_changed_writes_nothing()
    {
        var registry = new FakeUserRegistry();
        var registration = new NotificationRegistration(registry, ToastIdentity.App);
        registration.Apply(Exe, Icon);
        var writes = registry.Writes;

        await Assert.That(registration.Apply(Exe, Icon)).IsEqualTo(RegistrationChange.Unchanged);
        await Assert.That(registry.Writes).IsEqualTo(writes);
    }

    [Test]
    public async Task A_moved_exe_rewrites_only_its_path()
    {
        var registry = new FakeUserRegistry();
        var registration = new NotificationRegistration(registry, ToastIdentity.App);
        registration.Apply(Exe, Icon);
        var writes = registry.Writes;
        const string moved = @"D:\Apps\DevOpsDeck 0.3\DevOpsDeck.exe";

        await Assert.That(registration.Apply(moved, Icon)).IsEqualTo(RegistrationChange.Rewritten);

        await Assert.That(registry.Writes).IsEqualTo(writes + 1);
        await Assert.That(registry.GetString(registration.LocalServerKey, null)).IsEqualTo($"\"{moved}\" -ToastActivated");
    }

    [Test]
    public async Task Remove_deletes_the_apps_keys_and_the_ones_windows_added()
    {
        var registry = new FakeUserRegistry();
        var registration = new NotificationRegistration(registry, ToastIdentity.App);
        registration.Apply(Exe, Icon);
        // What Windows writes itself once a toast was shown (the per-app choices and its backup).
        registry.SetString(registration.WindowsSettingsKey, "ShowInActionCenter", "1");
        registry.SetString(registration.WindowsBackupKey, "Type", "1");

        var removed = registration.Remove();

        await Assert.That(removed).IsEquivalentTo(registration.AllKeys);
        foreach (var key in registration.AllKeys)
        {
            await Assert.That(registry.KeyExists(key)).IsFalse();
        }

        await Assert.That(registry.Values).IsEmpty();
        await Assert.That(registration.IsRegistered).IsFalse();
        await Assert.That(registration.Remove()).IsEmpty();
    }

    [Test]
    public async Task Remove_leaves_other_apps_alone()
    {
        var registry = new FakeUserRegistry();
        registry.SetString(@"Software\Classes\AppUserModelId\SomeOtherApp", "DisplayName", "Other");
        registry.SetString(@"Software\Classes\AppUserModelId\DevOpsDeckNot", "DisplayName", "Other");
        var registration = new NotificationRegistration(registry, ToastIdentity.App);
        registration.Apply(Exe, Icon);

        registration.Remove();

        await Assert.That(registry.GetString(@"Software\Classes\AppUserModelId\SomeOtherApp", "DisplayName")).IsEqualTo("Other");
        await Assert.That(registry.GetString(@"Software\Classes\AppUserModelId\DevOpsDeckNot", "DisplayName")).IsEqualTo("Other");
    }

    [Test]
    public async Task The_check_identity_is_separate_from_the_apps()
    {
        var app = NotificationRegistration.KeysOf(ToastIdentity.App);
        var check = NotificationRegistration.KeysOf(ToastIdentity.Check);

        await Assert.That(app.Intersect(check, StringComparer.OrdinalIgnoreCase)).IsEmpty();
        await Assert.That(ToastIdentity.Check.ActivatorClsid).IsNotEqualTo(ToastIdentity.App.ActivatorClsid);
        var registration = new NotificationRegistration(new FakeUserRegistry(), ToastIdentity.Check);
        await Assert.That(registration.LocalServerCommand(Exe)).IsEqualTo($"\"{Exe}\" --toast-check serve");
    }

    [Test]
    public async Task The_icon_is_the_largest_png_frame_of_the_apps_icon()
    {
        var ico = File.ReadAllBytes(AppIconPath());

        var png = NotificationIcon.LargestPng(ico);

        await Assert.That(png).IsNotNull();
        await Assert.That(png!.Take(8).ToArray()).IsEquivalentTo(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        // 256 px: width and height in the IHDR chunk.
        await Assert.That((png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19]).IsEqualTo(256);
        await Assert.That(NotificationIcon.LargestPng([])).IsNull();
        await Assert.That(NotificationIcon.LargestPng([0, 0, 1, 0, 200, 0])).IsNull();
    }

    [Test]
    public async Task The_icon_file_is_written_once_and_left_alone_when_equal()
    {
        using var folder = new TempFolder();
        var path = folder.File(NotificationIcon.FileName);
        byte[] png = [1, 2, 3];

        NotificationIcon.Write(path, png);
        var written = File.GetLastWriteTimeUtc(path);
        File.SetLastWriteTimeUtc(path, written.AddDays(-1));
        NotificationIcon.Write(path, png);

        await Assert.That(File.ReadAllBytes(path)).IsEquivalentTo(png, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(File.GetLastWriteTimeUtc(path)).IsEqualTo(written.AddDays(-1));
    }

    private static string AppIconPath()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "DevOpsDeck.slnx")))
        {
            folder = folder.Parent;
        }

        return Path.Combine(folder!.FullName, "src", "DevOpsDeck.App", "Assets", "AppIcon.ico");
    }
}
