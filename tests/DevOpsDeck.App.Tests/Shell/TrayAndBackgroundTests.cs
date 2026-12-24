using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>The tray icon's rules, the close button's rule and the pause, with a recorded icon (nothing real is created).</summary>
public class TrayAndBackgroundTests
{
    private sealed class Setup : IDisposable
    {
        public Setup()
        {
            SampleConnection.Seed(Test);
            Test.Services.Connection.LoadSaved();
            Service = new NotificationService([], Test.Services, new RecordingNavigator());
            Service.Start();
            Tray = new TrayController(Icon, Test.Services.Settings, Service, Test.Time, action => action(), () => Opened++, () => Exits++);
        }

        public TestServices Test { get; } = new();

        public NotificationService Service { get; }

        public RecordingTrayIcon Icon { get; } = new();

        public TrayController Tray { get; }

        public int Opened { get; private set; }

        public int Exits { get; private set; }

        public void Close(CloseWindowAction action) =>
            Test.Services.Settings.Update(s => s with { Window = s.WindowOptions with { OnClose = action } });

        public void Notifications(bool on) =>
            Test.Services.Settings.Update(s => s with { Notifications = s.NotificationOptions with { Enabled = on } });

        public void Dispose()
        {
            Tray.Dispose();
            Service.Dispose();
            Test.Dispose();
        }
    }

    [Test]
    public async Task An_older_settings_file_exits_on_close_and_shows_no_tray_icon()
    {
        using var setup = new Setup();
        setup.Tray.Start();

        await Assert.That(setup.Test.Services.Settings.Current.WindowOptions.OnClose).IsEqualTo(CloseWindowAction.Exit);
        await Assert.That(setup.Icon.IsVisible).IsFalse();
        var closer = new CloseToTray(setup.Test.Services.Settings, setup.Test.Log, allowed: true);
        await Assert.That(closer.ShouldHide()).IsFalse();
    }

    [Test]
    public async Task The_icon_shows_while_the_tray_is_chosen_with_open_pause_and_exit()
    {
        using var setup = new Setup();
        setup.Tray.Start();
        setup.Close(CloseWindowAction.KeepRunningInTray);

        await Assert.That(setup.Icon.IsVisible).IsTrue();
        await Assert.That(setup.Icon.Headers).IsEquivalentTo([TrayController.OpenText, TrayController.PauseText, TrayController.ExitText]);
        await Assert.That(setup.Icon.Shown!.ToolTip).IsEqualTo("DevOpsDeck");

        // Pause needs notifications on; the menu follows the switch.
        await Assert.That(setup.Icon.Shown.Menu.Single(m => m.Header == TrayController.PauseText).IsEnabled).IsFalse();
        setup.Notifications(true);
        await Assert.That(setup.Icon.Shown!.Menu.Single(m => m.Header == TrayController.PauseText).IsEnabled).IsTrue();

        setup.Icon.Click();
        setup.Icon.Choose(TrayController.OpenText);
        await Assert.That(setup.Opened).IsEqualTo(2);
        setup.Icon.Choose(TrayController.ExitText);
        await Assert.That(setup.Exits).IsEqualTo(1);

        setup.Close(CloseWindowAction.Exit);
        await Assert.That(setup.Icon.IsVisible).IsFalse();
        setup.Tray.Dispose();
        await Assert.That(setup.Icon.Disposed).IsTrue();
    }

    [Test]
    public async Task Pause_shows_until_when_resumes_from_the_menu_and_ends_by_itself_after_an_hour()
    {
        using var setup = new Setup();
        setup.Notifications(true);
        setup.Close(CloseWindowAction.KeepRunningInTray);
        setup.Tray.Start();

        setup.Icon.Choose(TrayController.PauseText);
        await Assert.That(setup.Service.PausedUntil).IsEqualTo(setup.Test.Time.GetUtcNow() + NotificationService.PauseLength);
        await Assert.That(setup.Icon.Headers).Contains("Paused until 10:00 · Resume");
        await Assert.That(setup.Icon.Shown!.ToolTip).IsEqualTo("DevOpsDeck · notifications paused until 10:00");
        await Assert.That(setup.Service.StatusText).StartsWith("Paused until 10:00");

        setup.Icon.Choose("Paused until");
        await Assert.That(setup.Service.PausedUntil).IsNull();
        await Assert.That(setup.Icon.Headers).Contains(TrayController.PauseText);

        setup.Icon.Choose(TrayController.PauseText);
        setup.Test.Time.Advance(TimeSpan.FromMinutes(59));
        await Assert.That(setup.Icon.Headers).Contains("Paused until 10:00 · Resume");
        setup.Test.Time.Advance(TimeSpan.FromMinutes(1));
        await Assert.That(setup.Service.PausedUntil).IsNull();
        await Assert.That(setup.Icon.Headers).Contains(TrayController.PauseText);
    }

    [Test]
    [Arguments("goes on", true)]
    [Arguments("exit", false)]
    [Arguments("close button", false)]
    [Arguments("shutdown", false)]
    public async Task Only_the_close_that_restart_asked_for_installs_the_update(string then, bool installs)
    {
        using var setup = new Setup();
        var closer = new CloseToTray(setup.Test.Services.Settings, setup.Test.Log, allowed: true);
        closer.ExitToUpdate();

        // What was not sent was asked about first, and the person did this then.
        switch (then)
        {
            case "goes on":
                closer.Exit(goesOn: true);
                break;
            case "exit":
                closer.Exit();
                break;
            case "close button":
                _ = closer.ShouldHide();
                break;
            default:
                closer.ForgetUpdate();
                break;
        }

        await Assert.That(closer.UpdatesOnExit).IsEqualTo(installs);
    }

    [Test]
    public async Task Close_hides_only_with_the_tray_chosen_and_never_once_exit_was_asked_for()
    {
        using var setup = new Setup();
        var closer = new CloseToTray(setup.Test.Services.Settings, setup.Test.Log, allowed: true);
        setup.Close(CloseWindowAction.KeepRunningInTray);

        await Assert.That(closer.ShouldHide()).IsTrue();
        closer.Exit();
        await Assert.That(closer.ShouldHide()).IsFalse();
    }

    [Test]
    public async Task Fixture_mode_and_screenshots_exit_on_close_and_fixture_mode_says_so()
    {
        using var setup = new Setup();
        using var console = new StringWriter();
        var closer = new CloseToTray(setup.Test.Services.Settings, setup.Test.Log, allowed: false, console);
        setup.Close(CloseWindowAction.KeepRunningInTray);

        await Assert.That(closer.ShouldHide()).IsFalse();
        await Assert.That(console.ToString()).Contains("Fixture mode: would keep running in the tray; exiting instead.");
    }

    [Test]
    public async Task The_first_close_to_the_tray_says_where_the_app_went_once_as_a_notification_when_one_can_show()
    {
        using var setup = new Setup();
        setup.Test.Notifier.Status = new NotifierStatus(true, "Shows.");
        setup.Notifications(true);
        setup.Close(CloseWindowAction.KeepRunningInTray);
        var closer = new CloseToTray(setup.Test.Services.Settings, setup.Test.Log, allowed: true) { Notifications = setup.Service };

        closer.Hidden();
        closer.Hidden();

        var shown = setup.Test.Notifier.Shown.Single();
        await Assert.That(shown.Title).IsEqualTo("DevOpsDeck is still running");
        await Assert.That(shown.IsTest).IsTrue();
        await Assert.That(setup.Test.Services.Settings.Current.WindowOptions.TrayExplained).IsTrue();
    }

    [Test]
    public async Task Without_notifications_the_first_close_shows_nothing_native_and_is_not_said_again()
    {
        using var setup = new Setup();
        setup.Test.Notifier.Status = new NotifierStatus(true, "Shows.");
        setup.Close(CloseWindowAction.KeepRunningInTray);
        var closer = new CloseToTray(setup.Test.Services.Settings, setup.Test.Log, allowed: true) { Notifications = setup.Service };

        closer.Hidden();

        await Assert.That(setup.Test.Notifier.Shown).IsEmpty();
        await Assert.That(setup.Test.Services.Settings.Current.WindowOptions.TrayExplained).IsTrue();
    }

    [Test]
    public async Task Fixture_mode_prints_the_tray_icon_once_per_change_instead_of_showing_it()
    {
        using var setup = new Setup();
        using var console = new StringWriter();
        using var tray = new TrayController(new ConsoleTrayIcon(console), setup.Test.Services.Settings, setup.Service, setup.Test.Time, a => a(), () => { }, () => { });
        tray.Start();
        setup.Close(CloseWindowAction.KeepRunningInTray);
        setup.Close(CloseWindowAction.KeepRunningInTray);
        setup.Close(CloseWindowAction.Exit);

        await Assert.That(console.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)).IsEquivalentTo(
        [
            "Fixture mode: would show the tray icon \"DevOpsDeck\" with the menu Open DevOpsDeck | (Pause notifications for 1 hour) | Exit",
            "Fixture mode: would remove the tray icon",
        ]);
    }

    [Test]
    public async Task Turning_notifications_on_never_changes_the_close_button()
    {
        using var setup = new Setup();
        setup.Notifications(true);

        await Assert.That(setup.Test.Services.Settings.Current.WindowOptions.OnClose).IsEqualTo(CloseWindowAction.Exit);
    }
}
