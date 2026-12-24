using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Settings;

public class SettingsViewModelTests
{
    [Test]
    public async Task When_I_close_the_window_is_saved_at_once_and_the_notifications_note_follows_it()
    {
        using var test = new TestServices();
        var navigator = new RecordingNavigator();
        using var notifications = new NotificationService([], test.Services, navigator);
        using var viewModel = new SettingsViewModel(test.Services, navigator, notifications);
        await Assert.That(viewModel.General.ExitsOnClose).IsTrue();
        await Assert.That(viewModel.Notifications.Status).IsEqualTo(NotificationService.WhenTheyArrive);

        await Assert.That(viewModel.StartAction("close:tray")).IsTrue();

        await Assert.That(test.Services.Settings.Current.WindowOptions.OnClose).IsEqualTo(CloseWindowAction.KeepRunningInTray);
        await Assert.That(viewModel.General.KeepsRunningInTray).IsTrue();
        await Assert.That(viewModel.Notifications.Status).IsEqualTo(NotificationService.WhenTheyArriveInTray);
        await Assert.That(test.Services.Actions.LastResult!.Message).Contains("its icon is in the notification area");
        await Assert.That(test.Services.Settings.Current.NotificationOptions.Enabled).IsFalse();

        await Assert.That(viewModel.StartAction("close:exit")).IsTrue();
        await Assert.That(test.Services.Settings.Current.WindowOptions.OnClose).IsEqualTo(CloseWindowAction.Exit);
        await Assert.That(viewModel.StartAction("close:minimise")).IsFalse();
    }

    [Test]
    public async Task About_shows_the_log_folder_and_opens_it()
    {
        using var test = new TestServices();
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        await viewModel.About.OpenLogFolderCommand.ExecuteAsync(null);

        await Assert.That(viewModel.About.LogDirectory).IsEqualTo(Path.Combine(test.DataDirectory, "logs"));
        await Assert.That(test.Folders.Opened).IsEquivalentTo([Path.Combine(test.DataDirectory, "logs")]);
    }

    [Test]
    public async Task Choosing_a_theme_applies_and_saves_it()
    {
        using var test = new TestServices();
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        viewModel.General.SetTheme(ThemePreference.Light);

        await Assert.That(test.Theme.Applied).IsEquivalentTo([ThemePreference.Light]);
        await Assert.That(test.Services.Settings.Current.Theme).IsEqualTo(ThemePreference.Light);
        await Assert.That(viewModel.General.IsLightTheme).IsTrue();
        await Assert.That(viewModel.General.IsSystemTheme).IsFalse();
    }

    [Test]
    public async Task The_auto_complete_options_show_the_defaults_and_save_at_once()
    {
        using var test = new TestServices();
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(viewModel.General.DeleteSourceBranch).IsTrue();
        await Assert.That(viewModel.General.CompleteWorkItems).IsFalse();

        viewModel.General.CompleteWorkItems = true;
        viewModel.General.DeleteSourceBranch = false;

        await Assert.That(test.Services.Settings.Current.AutoCompleteOptions).IsEqualTo(new AutoCompleteDefaults(false, true));
        using var again = new SettingsViewModel(test.Services, new RecordingNavigator());
        await Assert.That(again.General.DeleteSourceBranch).IsFalse();
        await Assert.That(again.General.CompleteWorkItems).IsTrue();
    }

    [Test]
    public async Task Opening_the_page_with_both_auto_complete_options_on_saves_nothing()
    {
        using var test = new TestServices();
        test.Services.Settings.Update(s => s with { AutoComplete = new AutoCompleteDefaults(true, true) });
        var saves = 0;
        test.Services.Settings.Changed += (_, _) => saves++;

        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(saves).IsEqualTo(0);
        await Assert.That(viewModel.General.DeleteSourceBranch).IsTrue();
        await Assert.That(viewModel.General.CompleteWorkItems).IsTrue();
    }

    [Test]
    public async Task The_merge_queue_page_switch_saves_at_once_and_needs_a_queue_in_the_profile()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(viewModel.StartAction("merge-queue-page:off")).IsFalse();

        var current = test.Services.Connection.Primary!;
        await test.Services.Connection.SaveAsync(
            current.Organization, null, current.Project, current.ProjectId, current.Team, current.TeamId, "Test User", null,
            current.Profile with { MergeQueue = new MergeQueueSettings("release-train/position", "express") });

        await Assert.That(viewModel.StartAction("merge-queue-page:off")).IsTrue();
        await Assert.That(test.Services.Settings.Current.MergeQueueOptions.ShowPage).IsFalse();
        await Assert.That(viewModel.StartAction("merge-queue-page:maybe")).IsFalse();
        await Assert.That(viewModel.StartAction("merge-queue-page:on")).IsTrue();
        await Assert.That(test.Services.Settings.Current.MergeQueueOptions.ShowPage).IsTrue();
    }

    [Test]
    public async Task A_theme_changed_elsewhere_shows_on_the_page()
    {
        using var test = new TestServices();
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        ChangeTheme.Run(test.Services.Settings, test.Services.Theme, ThemePreference.Dark);

        await Assert.That(viewModel.General.IsDarkTheme).IsTrue();
    }

    [Test]
    public async Task Disconnect_asks_through_the_pipeline_then_removes_the_connection()
    {
        using var test = new TestServices(SampleJson.Organisation());
        test.Services.Settings.Save(new AppSettings(Connection: new SavedConnection(
            "https://dev.azure.com/sample-org/", "Sample Project", Guid.NewGuid(), "Sample Project Team", Guid.NewGuid(), "Test User")));
        test.Secrets.Write("pat/sample-org", SampleJson.Token);
        test.Services.Connection.LoadSaved();
        var navigator = new RecordingNavigator();
        using var viewModel = new SettingsViewModel(test.Services, navigator);

        await Assert.That(viewModel.Connection.IsConnected).IsTrue();

        // Cancelled: nothing goes.
        var cancelled = viewModel.Connection.DisconnectAsync();
        var pending = test.Services.Actions.Pending!;
        await Assert.That(pending.Title).IsEqualTo("Disconnect from sample-org?");
        await Assert.That(pending.IsDestructive).IsTrue();
        await Assert.That(pending.ConfirmText).IsEqualTo("Disconnect");
        await Assert.That(pending.Consequence).Contains("The token is removed from");
        await Assert.That(pending.Details).IsEqualTo(
            "Deleted from this computer:\ntoken pat/sample-org\nsaved connection sample-org · Sample Project · Sample Project Team\n"
            + "stored lists of sample-org\nfiles written for Send to Claude\n\nNothing is sent to Azure DevOps.");
        test.Services.Actions.Cancel();
        await cancelled;
        await Assert.That(test.Secrets.Read("pat/sample-org")).IsNotNull();
        await Assert.That(navigator.CurrentPageKey).IsNull();

        // Confirmed, through --action as a screenshot would.
        await Assert.That(viewModel.StartAction("disconnect")).IsTrue();
        test.Services.Actions.Confirm();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        // The pipeline's run ends before the view model has acted on its outcome (opened Connect): wait for that too.
        await viewModel.Started;
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Disconnected from sample-org.");
        await Assert.That(test.Secrets.Read("pat/sample-org")).IsNull();
        await Assert.That(viewModel.Connection.IsConnected).IsFalse();
        await Assert.That(navigator.CurrentPageKey).IsEqualTo(MainWindowViewModel.ConnectPage);
    }

    [Test]
    [Arguments("general", SettingsTab.General, "General")]
    [Arguments("pages", SettingsTab.Pages, "Pages")]
    [Arguments("notifications", SettingsTab.Notifications, "Notifications")]
    [Arguments("connection", SettingsTab.Connection, "Connection")]
    [Arguments("token", SettingsTab.Connection, "Connection")]
    [Arguments("profile", SettingsTab.Profile, "Team profile")]
    [Arguments("localfolders", SettingsTab.LocalFolders, "Folders and editor")]
    [Arguments("claude", SettingsTab.Claude, "Claude")]
    [Arguments("about", SettingsTab.About, "About")]
    public async Task Every_page_opens_by_its_action_name(string name, SettingsTab tab, string title)
    {
        using var test = new TestServices();
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(viewModel.StartAction($"tab:{name}")).IsTrue();

        await Assert.That(viewModel.Tab).IsEqualTo(tab);
        await Assert.That(((SettingsSubject)viewModel.Subject).Title).IsEqualTo(title);
        await Assert.That(viewModel.StartAction("tab:3")).IsFalse();
    }

    [Test]
    [Arguments("claude-template:comment", SettingsTab.Claude)]
    [Arguments("local-editor:program", SettingsTab.LocalFolders)]
    [Arguments("token:scopes", SettingsTab.Connection)]
    public async Task An_action_on_a_page_shows_that_page_first(string action, SettingsTab tab)
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(viewModel.StartAction(action)).IsTrue();
        await Assert.That(viewModel.Tab).IsEqualTo(tab);
    }

    [Test]
    public async Task Settings_opens_on_General_and_switches_pages()
    {
        using var test = new TestServices();
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(viewModel.IsGeneralTab).IsTrue();
        await Assert.That(viewModel.StartAction("tab:notifications")).IsTrue();
        await Assert.That(viewModel.IsNotificationsTab).IsTrue();
        await Assert.That(viewModel.IsGeneralTab).IsFalse();
        await Assert.That(viewModel.StartAction("tab:general")).IsTrue();
        await Assert.That(viewModel.Tab).IsEqualTo(SettingsTab.General);
        await Assert.That(viewModel.StartAction("tab:nowhere")).IsFalse();
    }

    [Test]
    public async Task The_notification_switches_save_at_once_and_kinds_wait_for_the_master_switch()
    {
        using var test = new TestServices();
        using var viewModel = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(viewModel.Notifications.IsOn).IsFalse();
        await Assert.That(viewModel.Notifications.Kinds.Select(r => r.Kind)).IsEquivalentTo(NotificationKinds.All, CollectionOrdering.Matching);
        await Assert.That(viewModel.Notifications.Kinds.All(r => r.IsOn && !r.IsAvailable)).IsTrue();
        await Assert.That(viewModel.Notifications.KindsNote).IsEqualTo("Turn on Notify me first to change these.");

        viewModel.Notifications.IsOn = true;
        viewModel.Notifications.Kinds.Single(r => r.Kind == NotificationKind.MyRunFailed).IsOn = false;
        viewModel.Notifications.ShowsTitles = false;

        var saved = test.Services.Settings.Current.NotificationOptions;
        await Assert.That(saved.Enabled).IsTrue();
        await Assert.That(saved.IsOn(NotificationKind.MyRunFailed)).IsFalse();
        await Assert.That(saved.IsOn(NotificationKind.ReviewRequested)).IsTrue();
        await Assert.That(saved.Text).IsEqualTo(NotificationTextMode.IdsOnly);
        await Assert.That(viewModel.Notifications.Kinds.All(r => r.IsAvailable)).IsTrue();
        await Assert.That(viewModel.Notifications.KindsNote).IsNull();
        await Assert.That(viewModel.Notifications.ShowsTitles).IsFalse();

        using var again = new SettingsViewModel(test.Services, new RecordingNavigator());
        await Assert.That(again.Notifications.IsOn).IsTrue();
        await Assert.That(again.Notifications.Kinds.Single(r => r.Kind == NotificationKind.MyRunFailed).IsOn).IsFalse();
        await Assert.That(again.Notifications.ShowsTitles).IsFalse();
    }

    [Test]
    public async Task A_test_notification_reaches_the_notifier_and_says_whether_it_shows()
    {
        using var test = new TestServices();
        var navigator = new RecordingNavigator();
        using var notifications = new NotificationService([], test.Services, navigator);
        notifications.Start();
        using var viewModel = new SettingsViewModel(test.Services, navigator, notifications);

        await Assert.That(viewModel.StartAction("test-notification")).IsTrue();

        await Assert.That(test.Notifier.Shown.Single().IsTest).IsTrue();
        await Assert.That(test.Registrar.Registrations).IsEqualTo(1);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Test notification sent, but it may not show: Recording only.");
        await Assert.That(viewModel.Notifications.Status).IsEqualTo(NotificationService.WhenTheyArrive);

        test.Notifier.Status = new NotifierStatus(true, "On.");
        await Assert.That(viewModel.StartAction("test-notification")).IsTrue();
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Sent a test notification. It is in the notification centre too.");

        await Assert.That(viewModel.StartAction("notifications:on")).IsTrue();
        await Assert.That(viewModel.Notifications.Status).IsEqualTo("Not connected: nothing is checked until you connect.");
    }

    [Test]
    public async Task The_status_is_read_again_when_the_notifications_tab_is_shown()
    {
        using var test = new TestServices();
        var navigator = new RecordingNavigator();
        using var notifications = new NotificationService([], test.Services, navigator);
        notifications.Start();
        using var viewModel = new SettingsViewModel(test.Services, navigator, notifications);

        viewModel.OnShown();
        await Assert.That(test.Notifier.Refreshes).IsEqualTo(0);
        await Assert.That(viewModel.StartAction("tab:notifications")).IsTrue();
        await Assert.That(test.Notifier.Refreshes).IsEqualTo(1);
        viewModel.OnHidden();
        viewModel.OnShown();
        await Assert.That(test.Notifier.Refreshes).IsEqualTo(2);
    }

    [Test]
    public async Task Removing_the_registration_asks_first_then_turns_notifications_off()
    {
        using var test = new TestServices();
        var navigator = new RecordingNavigator();
        using var notifications = new NotificationService([], test.Services, navigator);
        notifications.Start();
        using var viewModel = new SettingsViewModel(test.Services, navigator, notifications);
        viewModel.Notifications.IsOn = true;
        await Assert.That(viewModel.Notifications.CanRemoveRegistration).IsTrue();

        await Assert.That(viewModel.StartAction("remove-notification-registration")).IsTrue();
        var confirming = await test.Services.Actions.WhenConfirmingAsync();
        await Assert.That(confirming.Details).Contains(@"Software\Classes\AppUserModelId\DevOpsDeck");
        await Assert.That(confirming.Details).Contains("Nothing is sent to Azure DevOps.");
        await Assert.That(test.Registrar.Unregistrations).IsEqualTo(0);

        test.Services.Actions.Confirm();
        await test.Services.Actions.LastRun;

        await Assert.That(test.Registrar.Unregistrations).IsEqualTo(1);
        await Assert.That(viewModel.Notifications.IsOn).IsFalse();
        await Assert.That(test.Services.Settings.Current.NotificationOptions.Enabled).IsFalse();
    }
}
