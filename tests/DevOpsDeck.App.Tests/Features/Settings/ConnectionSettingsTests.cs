using DevOpsDeck.App.Features.Connect;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Settings;

/// <summary>
/// Settings › Connection: one row for the project with its team and team profile, Switch, and a Disconnect that names the
/// profile and offers to export it first.
/// </summary>
public class ConnectionSettingsTests
{
    private const string ProfileText =
        """{ "name": "Sample", "organizationUrl": "https://dev.azure.com/sample-org", "project": "Sample Project", "team": "Sample Project Team", "mergeQueue": { "statusContext": "queue/one" } }""";

    [Test]
    public async Task The_project_shows_with_its_team_and_profile_and_nothing_is_read()
    {
        using var test = Connected();
        using var page = Page(test);

        await page.WhenIdleAsync();
        await Assert.That(test.Handler.Requests).IsEmpty();
        await Assert.That(page.Organization).IsEqualTo("https://dev.azure.com/sample-org");
        await Assert.That(page.SignedInAs).IsEqualTo("Signed in as Test User");
        await Assert.That(page.Project).IsEqualTo(new ConnectedProject("Sample Project", "Sample Project Team", null));
        await Assert.That(page.Project!.Description).IsEqualTo("Team: Sample Project Team · No team profile");
        await Assert.That(page.DisconnectNote).DoesNotContain("profile");

        ApplyProfile(test);

        await Assert.That(page.Project!.Description).IsEqualTo("Team: Sample Project Team · Team profile: Sample");
        await Assert.That(page.DisconnectNote).Contains("the team profile");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Disconnect_names_the_profile_there_is_and_offers_the_export_first(bool withProfile)
    {
        using var folder = new TempFolder();
        using var test = Connected();
        if (withProfile)
        {
            ApplyProfile(test);
        }

        var file = Path.Combine(folder.Path, "sample.profile.json");
        test.Dialogs.NextSave = file;
        using var page = Page(test);

        var disconnecting = page.DisconnectAsync();
        var actions = test.Services.Actions;
        await Assert.That(actions.Pending!.Consequence.Contains("the team profile \"Sample\"", StringComparison.Ordinal)).IsEqualTo(withProfile);
        await Assert.That(actions.PendingOfferText).IsEqualTo(withProfile ? KeptProfile.OfferText : null);

        // The offer neither confirms nor cancels.
        await actions.RunOfferCommand.ExecuteAsync(null);
        await Assert.That(actions.IsConfirming).IsTrue();
        await Assert.That(test.Services.Connection.Current).IsNotNull();
        await Assert.That(File.Exists(file)).IsEqualTo(withProfile);

        actions.Confirm();
        await disconnecting;
        await Assert.That(test.Services.Connection.Current).IsNull();
        await Assert.That(actions.PendingOfferText).IsNull();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Changes_to_the_profile_that_are_not_applied_are_named_before_they_go(bool withProfile)
    {
        using var test = Connected();
        if (withProfile)
        {
            ApplyProfile(test);
        }

        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());
        using var connect = new ConnectViewModel(test.Services, new RecordingNavigator());
        await Assert.That(connect.ReplaceNotice).DoesNotContain("not applied");

        settings.Profile.StartEmpty();
        settings.Profile.JsonText = ProfileText.Replace("queue/one", "queue/two", StringComparison.Ordinal);

        await Assert.That(connect.ReplaceNotice).Contains("your changes to the team profile that are not applied");
        _ = settings.Connection.DisconnectAsync();
        await Assert.That(test.Services.Actions.Pending!.Consequence).Contains("Your changes to the team profile that are not applied go too.");
        await Assert.That(test.Services.Actions.Pending.StartsOnCancel).IsTrue();
        test.Services.Actions.Cancel();
        await Assert.That(settings.Profile.IsDirty).IsTrue();
    }

    [Test]
    public async Task Switch_opens_Connect_and_changes_nothing_yet()
    {
        using var test = Connected();
        var before = test.Services.Connection.Current;
        var navigator = new RecordingNavigator();
        using var page = new ConnectionSettingsViewModel(test.Services, navigator);

        page.SwitchOrganization();

        await Assert.That(navigator.CurrentPageKey).IsEqualTo(MainWindowViewModel.ConnectPage);
        await Assert.That(test.Services.Connection.Current).IsSameReferenceAs(before);
        await Assert.That(test.Services.Switcher.TakeStart()).IsEqualTo(new ConnectStart());
        await Assert.That(test.Services.Switcher.TakeStart()).IsNull();
    }

    private static void ApplyProfile(TestServices test) =>
        test.Services.Connection.ApplyProfile(ProfileReader.Check(ProfileText, "Profile").Profile!.ConnectionProfile, ProfileText);

    private static ConnectionSettingsViewModel Page(TestServices test) => new(test.Services, new RecordingNavigator());

    private static TestServices Connected()
    {
        var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        return test;
    }
}
