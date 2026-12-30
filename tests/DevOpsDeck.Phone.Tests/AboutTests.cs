using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests;

public sealed class AboutTests
{
    [Test]
    public async Task The_version_details_hold_the_build_the_system_and_the_phone_and_nothing_else()
    {
        using var app = new InventedApp();
        var phone = new PhoneEnvironment(app.Folder, app.Secrets, TimeProvider.System, () => app.Invented.Network, "1.0.0")
        {
            Commit = "2453aa1",
            Os = InventedApp.Android,
            SystemName = "Android 16 (API 36)",
            Device = "Acme Phone 1",
        };

        await Assert.That(phone.VersionDetails)
            .IsEqualTo("DevOpsDeck for Android\nVersion: 1.0.0\nCommit: 2453aa1\nSystem: Android 16 (API 36)\nDevice: Acme Phone 1");
    }

    /// <summary>A phone that Android stopped comes back where it was, on these pages too.</summary>
    [Test]
    public async Task The_About_pages_are_kept_over_a_restart()
    {
        var navigation = new Navigation();
        navigation.Push(new SettingsScreen());
        navigation.Push(new AboutScreen());
        navigation.Push(new LicencesScreen());
        navigation.Push(new LicenceScreen("Avalonia"));

        var restored = new Navigation();
        restored.Restore(navigation.Save());

        await Assert.That(restored.Stack).IsEquivalentTo(navigation.Stack, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }
}
