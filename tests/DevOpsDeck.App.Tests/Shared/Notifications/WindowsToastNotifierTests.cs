using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Notifications;

/// <summary>The Windows notifier over a recording platform: what it hands Windows, its status and its failures.</summary>
public class WindowsToastNotifierTests
{
    private static readonly DateTimeOffset _expires = new(2026, 12, 15, 9, 30, 0, TimeSpan.Zero);

    private static NotificationToast Toast() => new(
        NotificationKind.ReviewRequested,
        "review:4821",
        "Review requested by Noor Sample",
        "!4821 Secret customer title · billing-web",
        new ItemRef("pullrequest", "4821"),
        null,
        "https://dev.azure.com/sample-org/",
        1,
        _expires);

    [Test]
    public async Task A_notification_goes_to_windows_with_its_tag_group_and_expiry()
    {
        var platform = new RecordingToastPlatform();
        var notifier = new WindowsToastNotifier(platform, new MemoryLog());

        notifier.Show(Toast());

        var shown = platform.Shown.Single();
        await Assert.That(shown.Xml).IsEqualTo(ToastContent.Xml(Toast()));
        await Assert.That(shown.Tag).IsEqualTo("pullrequest:4821");
        await Assert.That(shown.Group).IsEqualTo("review-requested");
        await Assert.That(shown.ExpiresAt).IsEqualTo(_expires);
        await Assert.That(shown.SuppressPopup).IsFalse();
    }

    [Test]
    public async Task A_failure_is_logged_by_kind_and_hresult_and_never_thrown()
    {
        var platform = new RecordingToastPlatform { Failure = new ToastPlatformException("Show", unchecked((int)0x80070490)) };
        var log = new MemoryLog();
        var notifier = new WindowsToastNotifier(platform, log);

        notifier.Show(Toast());
        notifier.Clear();

        await Assert.That(log.Lines).Contains("Warning notifications: Could not show a notification (review-requested): Show, HRESULT 0x80070490.");
        await Assert.That(log.Lines.Any(l => l.StartsWith("Warning notifications: Could not clear the notifications:", StringComparison.Ordinal))).IsTrue();
        var all = log.ToString();
        await Assert.That(all).DoesNotContain("4821");
        await Assert.That(all).DoesNotContain("Secret");
        await Assert.That(all).DoesNotContain("Noor");
    }

    [Test]
    [Arguments(ToastSetting.Enabled, true, "On: Windows shows")]
    [Arguments(ToastSetting.DisabledForApplication, false, "Windows has DevOpsDeck's notifications turned off.")]
    [Arguments(ToastSetting.DisabledForUser, false, "Windows has notifications turned off for every app.")]
    [Arguments(ToastSetting.DisabledByGroupPolicy, false, "Notifications are turned off on this computer by a group policy.")]
    [Arguments(ToastSetting.DisabledByManifest, false, "Windows refuses DevOpsDeck's notifications")]
    [Arguments(ToastSetting.NotRegistered, false, "Windows lists DevOpsDeck once its first notification has shown")]
    public async Task The_status_says_what_windows_says_in_words(ToastSetting setting, bool shows, string start)
    {
        var platform = new RecordingToastPlatform { Setting = new ToastSettingReading(setting) };
        var notifier = new WindowsToastNotifier(platform, new MemoryLog());

        await Assert.That(notifier.Status.ShowsNative).IsEqualTo(shows);
        await Assert.That(notifier.Status.Text).StartsWith(start);
    }

    [Test]
    public async Task The_setting_maps_from_windows_values_and_errors()
    {
        await Assert.That(ToastSettingReading.FromValue(0).Setting).IsEqualTo(ToastSetting.Enabled);
        await Assert.That(ToastSettingReading.FromValue(3).Setting).IsEqualTo(ToastSetting.DisabledByGroupPolicy);
        await Assert.That(ToastSettingReading.FromValue(9).Setting).IsEqualTo(ToastSetting.Unknown);
        await Assert.That(ToastSettingReading.FromError(ToastSettingReading.NotFound).Setting).IsEqualTo(ToastSetting.NotRegistered);
        var other = ToastSettingReading.FromError(unchecked((int)0x80004005));
        await Assert.That(other.Setting).IsEqualTo(ToastSetting.Unknown);
        await Assert.That(other.Describe()).Contains("0x80004005");
    }

    [Test]
    public async Task The_status_is_read_once_until_refreshed()
    {
        var platform = new RecordingToastPlatform { Setting = new ToastSettingReading(ToastSetting.NotRegistered) };
        var log = new MemoryLog();
        var notifier = new WindowsToastNotifier(platform, log);
        await Assert.That(notifier.Status.ShowsNative).IsFalse();

        platform.Setting = new ToastSettingReading(ToastSetting.Enabled);
        await Assert.That(notifier.Status.ShowsNative).IsFalse();
        notifier.RefreshStatus();
        await Assert.That(notifier.Status.ShowsNative).IsTrue();
        notifier.RefreshStatus();

        // Logged once per change, not on every read.
        await Assert.That(log.Lines.Count(l => l.Contains("Windows' setting", StringComparison.Ordinal))).IsEqualTo(2);
    }

    [Test]
    public async Task The_check_sends_silently()
    {
        var platform = new RecordingToastPlatform();
        var notifier = new WindowsToastNotifier(platform, new MemoryLog(), silent: true);

        notifier.Show(Toast());

        await Assert.That(platform.Shown.Single().SuppressPopup).IsTrue();
        await Assert.That(platform.Shown.Single().Xml).Contains("<audio silent=\"true\"/>");
    }
}
