using System.Net;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>
/// "Change the project or team": the project, its team and its team profile are changed together. Nothing is used before
/// Change; another project's profile goes unless it is kept, and then there is no Undo; nothing but reads is sent.
/// </summary>
public class ChangeProjectTests
{
    private const string ZetaTeams = "_apis/projects/0a1b2c3d-0000-4000-8000-000000000102/teams";

    private const string OneZetaTeam =
        """{ "count": 1, "value": [ { "id": "0a1b2c3d-0000-4000-8000-000000000203", "name": "Zeta Project Team", "projectId": "0a1b2c3d-0000-4000-8000-000000000102" } ] }""";

    private const string ProfileText =
        """{ "name": "Sample", "organizationUrl": "https://dev.azure.com/sample-org", "project": "Sample Project", "team": "Sample Project Team", "mergeQueue": { "statusContext": "queue/one" } }""";

    [Test]
    public async Task Picking_changes_nothing_and_a_project_comes_with_its_own_team()
    {
        using var test = Connected();
        var before = test.Services.Connection.Primary;
        var (asked, dialog) = await OpenAsync(test);
        await Assert.That(dialog.SelectedProject!.Name).IsEqualTo("Sample Project");
        await Assert.That(dialog.SelectedTeam!.Name).IsEqualTo("Sample Project Team");
        await Assert.That(dialog.Teams.All.Select(t => t.Name)).IsEquivalentTo(["Alpha Team", "Sample Project Team"]);
        await Assert.That(dialog.ApplyCommand.CanExecute(null)).IsFalse();

        await PickProjectAsync(dialog, "Zeta Project");

        await Assert.That(dialog.SelectedTeam!.Name).IsEqualTo("Zeta Project Team");
        await Assert.That(dialog.ApplyCommand.CanExecute(null)).IsTrue();
        await Assert.That(test.Services.Connection.Primary).IsSameReferenceAs(before);
        await Assert.That(test.Handler.Requests.All(r => r.Method == HttpMethod.Get)).IsTrue();

        dialog.Cancel();
        await Assert.That(await asked).IsFalse();
        await Assert.That(test.Services.Connection.Primary).IsSameReferenceAs(before);
        await Assert.That(test.Services.ChangeProject.IsOpen).IsFalse();
    }

    [Test]
    public async Task Another_team_keeps_the_profile_without_a_question_and_undo_goes_back()
    {
        using var test = Connected(withProfile: true);
        var (asked, dialog) = await OpenAsync(test);

        dialog.SelectedTeam = dialog.Teams.All.Single(t => t.Name == "Alpha Team");
        await Assert.That(dialog.AsksAboutProfile).IsFalse();
        await dialog.ApplyCommand.ExecuteAsync(null);

        await Assert.That(await asked).IsTrue();
        await Assert.That(test.Services.Connection.Primary!.Team).IsEqualTo("Alpha Team");
        await Assert.That(test.Services.Connection.ProfileDocument).IsEqualTo(ProfileText);
        await Assert.That(test.Services.Connection.Primary.Profile.MergeQueue!.StatusContext).IsEqualTo("queue/one");
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Now Alpha Team.");

        test.Services.Actions.PendingUndo!.Run();

        await Assert.That(test.Services.Connection.Primary!.Team).IsEqualTo("Sample Project Team");
        await Assert.That(test.Services.Connection.ProfileDocument).IsEqualTo(ProfileText);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Another_project_removes_the_profile_unless_it_is_kept(bool keep)
    {
        using var test = Connected(withProfile: true);
        var (asked, dialog) = await OpenAsync(test);
        await PickProjectAsync(dialog, "Zeta Project");

        await Assert.That(dialog.AsksAboutProfile).IsTrue();
        await Assert.That(dialog.ProfileQuestion).IsEqualTo("Keep the team profile? It is used with Sample Project.");
        await Assert.That(dialog.KeepsProfile).IsFalse();
        await Assert.That(dialog.ProfileNote).IsEqualTo("The team profile \"Sample\" is removed from this computer. There is no Undo.");
        if (keep)
        {
            dialog.KeepProfile();
        }

        await dialog.ApplyCommand.ExecuteAsync(null);

        await Assert.That(await asked).IsTrue();
        await Assert.That(test.Services.Connection.Primary!.Project).IsEqualTo("Zeta Project");
        await Assert.That(test.Services.KeptProfile.Exists).IsEqualTo(keep);
        await Assert.That(test.Services.Settings.Current.Connection!.MergeQueue is not null).IsEqualTo(keep);
        await Assert.That(test.Services.Actions.PendingUndo is not null).IsEqualTo(keep);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo(
            keep ? "Now Zeta Project, Zeta Project Team." : "Now Zeta Project, Zeta Project Team. The team profile was removed.");
    }

    [Test]
    public async Task The_profile_can_be_exported_before_it_goes()
    {
        using var folder = new TempFolder();
        using var test = Connected(withProfile: true);
        var file = Path.Combine(folder.Path, "sample.profile.json");
        test.Dialogs.NextSave = file;
        var (_, dialog) = await OpenAsync(test);
        await PickProjectAsync(dialog, "Zeta Project");

        await dialog.ExportCommand.ExecuteAsync(null);

        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo(ProfileText + "\n");
        await Assert.That(test.Services.ChangeProject.IsOpen).IsTrue();
        await Assert.That(test.Services.Connection.Primary!.Project).IsEqualTo("Sample Project");
        dialog.Cancel();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_project_without_a_team_the_token_can_see_cannot_be_used_and_says_so(bool refused)
    {
        var handler = SampleJson.Organisation();
        if (refused)
        {
            handler.Status(ZetaTeams, HttpStatusCode.Forbidden);
        }
        else
        {
            handler.Json(ZetaTeams, """{ "count": 0, "value": [] }""");
        }

        using var test = Connected(handler);
        var (_, dialog) = await OpenAsync(test);

        await PickProjectAsync(dialog, "Zeta Project");

        await Assert.That(dialog.Error).IsNotNull();
        await Assert.That(dialog.SelectedTeam).IsNull();
        await Assert.That(dialog.ApplyCommand.CanExecute(null)).IsFalse();
        dialog.Cancel();
    }

    [Test]
    public async Task Projects_that_cannot_be_read_say_why_and_the_team_can_still_be_changed()
    {
        using var test = Connected(SampleJson.Organisation().Status("_apis/projects", HttpStatusCode.Forbidden));
        var (_, dialog) = await OpenAsync(test);

        await Assert.That(dialog.Error!).StartsWith("Could not read the projects.");
        dialog.SelectedTeam = dialog.Teams.All.Single(t => t.Name == "Alpha Team");
        await dialog.ApplyCommand.ExecuteAsync(null);

        await Assert.That(test.Services.Connection.Primary!.Team).IsEqualTo("Alpha Team");
    }

    [Test]
    public async Task A_project_picked_while_the_teams_of_another_are_read_wins()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var test = Connected(SampleJson.Organisation().Json(ZetaTeams, OneZetaTeam).Delay(ZetaTeams, release.Task));
        var (_, dialog) = await OpenAsync(test);
        dialog.SelectedProject = dialog.Projects.All.Single(p => p.Name == "Zeta Project");
        await Assert.That(dialog.IsReading).IsTrue();

        dialog.SelectedProject = dialog.Projects.All.Single(p => p.Name == "Sample Project");
        await dialog.WhenIdleAsync();
        release.SetResult();
        await Task.Yield();

        await Assert.That(dialog.SelectedTeam!.Name).IsEqualTo("Sample Project Team");
        await Assert.That(dialog.Teams.All.Select(t => t.Name)).IsEquivalentTo(["Alpha Team", "Sample Project Team"]);
        dialog.Cancel();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Changes_to_the_profile_that_are_not_applied_follow_a_kept_one_and_go_with_a_removed_one(bool keep)
    {
        using var test = Connected(withProfile: true);
        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());
        settings.Profile.JsonText = ProfileText.Replace("queue/one", "queue/two", StringComparison.Ordinal);
        await Assert.That(settings.Profile.CanApply).IsTrue();

        var changing = settings.Connection.ChangeProjectAsync();
        var dialog = test.Services.ChangeProject.Current!;
        await dialog.WhenIdleAsync();
        await PickProjectAsync(dialog, "Zeta Project");
        await Assert.That(dialog.ProfileNote).Contains("and so are your changes to it that are not applied");
        if (keep)
        {
            dialog.KeepProfile();
        }

        await dialog.ApplyCommand.ExecuteAsync(null);
        await changing;

        await Assert.That(settings.Profile.HasProfile).IsEqualTo(keep);
        await Assert.That(settings.Profile.IsDirty).IsEqualTo(keep);
        if (keep)
        {
            // It names the new project, so it can still be applied.
            await Assert.That(settings.Profile.CanApply).IsTrue();
            await Assert.That(settings.Profile.JsonText).Contains("Zeta Project Team");
            await Assert.That(settings.Profile.JsonText).Contains("queue/two");
        }
    }

    private static async Task PickProjectAsync(ChangeProjectViewModel dialog, string name)
    {
        dialog.SelectedProject = dialog.Projects.All.Single(p => p.Name == name);
        await dialog.WhenIdleAsync();
    }

    private static async Task<(Task<bool> Asked, ChangeProjectViewModel Dialog)> OpenAsync(TestServices test)
    {
        var asked = test.Services.ChangeProject.AskAsync();
        var dialog = test.Services.ChangeProject.Current!;
        await dialog.WhenIdleAsync();
        return (asked, dialog);
    }

    private static TestServices Connected(RouteHandler? handler = null, bool withProfile = false)
    {
        var test = new TestServices(handler ?? SampleJson.Organisation().Json(ZetaTeams, OneZetaTeam));
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        if (withProfile)
        {
            test.Services.Connection.ApplyProfile(ProfileReader.Check(ProfileText, "Profile").Profile!.ConnectionProfile, ProfileText);
        }

        return test;
    }
}
