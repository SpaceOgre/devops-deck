using System.Net;
using DevOpsDeck.App.Features.Connect;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Connect;

/// <summary>
/// Connect's three steps: what each needs, what goes wrong at each and stays typed, a profile file, Settings' Switch… (nothing
/// changes before the last button) and a connection whose token is gone.
/// </summary>
public class ConnectViewModelTests
{
    private const string Address = "https://dev.azure.com/sample-org";

    private const string OtherAddress = "https://dev.azure.com/other-org";

    private const string KeptProfileText =
        """{ "name": "Sample", "organizationUrl": "https://dev.azure.com/sample-org", "project": "Sample Project", "team": "Sample Project Team", "mergeQueue": { "statusContext": "queue/one" } }""";

    [Test]
    [Arguments("sample-org.visualstudio.com", "https://sample-org.visualstudio.com/")]
    [Arguments("https://dev.azure.com/sample-org/Sample%20Project/_git/web/pullrequest/12?_a=files", "https://dev.azure.com/sample-org/")]
    public async Task Any_link_of_the_organisation_leads_to_the_token_and_stays_as_typed(string link, string address)
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var connect = Create(test, out _);
        await Assert.That(connect.StepText).IsEqualTo("Step 1 of 3");
        await Assert.That(connect.NextCommand.CanExecute(null)).IsFalse();

        connect.Address = link;
        connect.Next();

        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(connect.Organization!.BaseUri.AbsoluteUri).IsEqualTo(address);
        await Assert.That(connect.TokenFor).Contains("It is for sample-org.");
        connect.Previous();
        await Assert.That(connect.Address).IsEqualTo(link);
        await Assert.That(test.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task An_address_that_is_not_azure_devops_is_said_at_the_first_step_and_stays_typed()
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var connect = Create(test, out _);
        connect.Address = "https://example.com/not-ado";

        connect.Next();

        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Organisation);
        await Assert.That(connect.Error).Contains("not an Azure DevOps organisation URL");
        await Assert.That(connect.Address).IsEqualTo("https://example.com/not-ado");
        connect.Address = Address;
        await Assert.That(connect.Error).IsNull();
        await Assert.That(test.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task The_token_is_checked_and_then_who_it_is_and_the_projects_show()
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var connect = await AtProjectStepAsync(test);

        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Project);
        await Assert.That(connect.SignedInAs).IsEqualTo("Test User");
        await Assert.That(connect.ProjectChoices.All.Select(p => p.Name)).IsEquivalentTo(["Sample Project", "Zeta Project"], CollectionOrdering.Matching);

        // Two projects and none asked for: the first by name is not picked for anybody.
        await Assert.That(connect.SelectedProject).IsNull();
        await Assert.That(connect.SaveCommand.CanExecute(null)).IsFalse();

        await PickAsync(connect, "Sample Project");
        await Assert.That(connect.SelectedTeam!.Name).IsEqualTo("Sample Project Team");
        await Assert.That(connect.SaveCommand.CanExecute(null)).IsTrue();
        await Assert.That(test.Services.Connection.Primary).IsNull();
        await Assert.That(test.Secrets.Read("pat/sample-org")).IsNull();
    }

    [Test]
    public async Task The_only_project_is_picked()
    {
        using var test = new TestServices(SampleJson.Organisation().Json(
            "_apis/projects", """{ "count": 1, "value": [ { "id": "0a1b2c3d-0000-4000-8000-000000000101", "name": "Sample Project", "state": "wellFormed" } ] }"""));
        using var connect = await AtProjectStepAsync(test);

        await Assert.That(connect.SelectedProject!.Name).IsEqualTo("Sample Project");
        await Assert.That(connect.SelectedTeam!.Name).IsEqualTo("Sample Project Team");
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized, "did not accept the token", ConnectStep.Token)]
    [Arguments(HttpStatusCode.Forbidden, "lacks a scope", ConnectStep.Token)]
    [Arguments(HttpStatusCode.NotFound, "Check the URL", ConnectStep.Organisation)]
    public async Task A_refused_token_is_said_at_its_step_with_what_was_typed_and_never_the_token(HttpStatusCode status, string expected, ConnectStep step)
    {
        using var test = new TestServices(new RouteHandler().Status("_apis/connectionData", status));
        using var connect = await AtProjectStepAsync(test);

        await Assert.That(connect.Step).IsEqualTo(step);
        await Assert.That(connect.Error).Contains(expected);
        await Assert.That(connect.Error!.Contains(SampleJson.Token, StringComparison.Ordinal)).IsFalse();
        await Assert.That(test.ReadLog().Contains(SampleJson.Token, StringComparison.Ordinal)).IsFalse();
        await Assert.That(connect.Address).IsEqualTo(Address);
        await Assert.That(connect.Token == SampleJson.Token).IsTrue();
        await Assert.That(connect.SignedInAs).IsNull();
    }

    [Test]
    public async Task No_answer_and_no_projects_are_said_at_the_token()
    {
        using var offline = new TestServices(new RouteHandler().Throw("_apis/connectionData", new HttpRequestException("No such host is known.")));
        using var connect = await AtProjectStepAsync(offline);
        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(connect.Error).IsNotNull();
        await Assert.That(connect.CheckTokenCommand.CanExecute(null)).IsTrue();

        using var empty = new TestServices(SampleJson.Organisation().Json("_apis/projects", """{ "count": 0, "value": [] }"""));
        using var none = await AtProjectStepAsync(empty);
        await Assert.That(none.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(none.Error).Contains("no projects in sample-org");
    }

    [Test]
    public async Task A_project_without_teams_is_said_and_another_can_be_picked()
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var connect = await AtProjectStepAsync(test);

        await PickAsync(connect, "Zeta Project");
        await Assert.That(connect.Error).Contains("Zeta Project has no teams");
        await Assert.That(connect.SaveCommand.CanExecute(null)).IsFalse();

        await PickAsync(connect, "Sample Project");
        await Assert.That(connect.Error).IsNull();
        await Assert.That(connect.SaveCommand.CanExecute(null)).IsTrue();
    }

    [Test]
    public async Task Back_keeps_what_was_typed_and_a_token_is_never_kept_for_another_organisation()
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var connect = await AtProjectStepAsync(test);
        await PickAsync(connect, "Sample Project");

        connect.Previous();
        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(connect.Token == SampleJson.Token).IsTrue();
        await connect.CheckTokenAsync();
        await connect.WhenLoadedAsync();
        await Assert.That(connect.SelectedProject!.Name).IsEqualTo("Sample Project");

        connect.Previous();
        connect.Previous();
        connect.Next();
        await Assert.That(connect.Token == SampleJson.Token).IsTrue();

        connect.Previous();
        connect.Address = OtherAddress;
        connect.Next();
        await Assert.That(connect.Token.Length).IsEqualTo(0);
        await Assert.That(connect.SignedInAs).IsNull();
        await Assert.That(connect.ProjectChoices.All).IsEmpty();
    }

    [Test]
    public async Task Back_while_the_token_is_checked_drops_the_answer()
    {
        var answer = new TaskCompletionSource();
        using var test = new TestServices(SampleJson.Organisation().Delay("_apis/connectionData", answer.Task));
        using var connect = Create(test, out _);
        connect.Address = Address;
        connect.Next();
        connect.Token = SampleJson.Token;
        var checking = connect.CheckTokenAsync();
        await Assert.That(connect.IsCheckingToken).IsTrue();

        connect.Previous();
        answer.SetResult();
        await checking;

        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Organisation);
        await Assert.That(connect.IsCheckingToken).IsFalse();
        await Assert.That(connect.SignedInAs).IsNull();
        await Assert.That(connect.Error).IsNull();
    }

    [Test]
    public async Task Back_while_the_teams_are_read_drops_the_answer()
    {
        var answer = new TaskCompletionSource();
        using var test = new TestServices(SampleJson.Organisation().Delay("_apis/projects/0a1b2c3d-0000-4000-8000-000000000102/teams", answer.Task));
        using var connect = await AtProjectStepAsync(test);
        var reading = PickAsync(connect, "Zeta Project");
        await Assert.That(connect.IsLoadingTeams).IsTrue();

        connect.Previous();
        answer.SetResult();
        await reading;

        // Its answer, no teams, would be an error at the token.
        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(connect.Error).IsNull();
        await Assert.That(connect.IsLoadingTeams).IsFalse();
    }

    [Test]
    public async Task A_token_changed_while_it_is_checked_is_checked_again_before_it_can_be_saved()
    {
        var answer = new TaskCompletionSource();
        using var test = new TestServices(SampleJson.Organisation().Delay("_apis/connectionData", answer.Task));
        using var connect = Create(test, out _);
        connect.Address = Address;
        connect.Next();
        connect.Token = SampleJson.Token;
        var checking = connect.CheckTokenAsync();

        connect.Token = "another-test-token";
        answer.SetResult();
        await checking;

        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(connect.CheckTokenCommand.CanExecute(null)).IsTrue();
    }

    [Test]
    public async Task The_last_button_puts_the_token_only_in_the_secret_store_and_goes_home()
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var connect = Create(test, out var navigator);
        await ToProjectStepAsync(connect);
        await PickAsync(connect, "Sample Project");
        await Assert.That(connect.SaveLabel).IsEqualTo("Open DevOpsDeck");
        await Assert.That(connect.ReplaceNotice).IsNull();

        await connect.SaveAsync();

        await Assert.That(test.Secrets.Read("pat/sample-org") == SampleJson.Token).IsTrue();
        var settings = await File.ReadAllTextAsync(test.Services.Paths.SettingsFile);
        await Assert.That(settings.Contains(SampleJson.Token, StringComparison.Ordinal)).IsFalse();
        await Assert.That(test.Services.Connection.Primary!.Team).IsEqualTo("Sample Project Team");
        await Assert.That(connect.Token.Length).IsEqualTo(0);
        await Assert.That(navigator.CurrentPageKey).IsEqualTo(MainWindowViewModel.HomePage);
    }

    [Test]
    public async Task A_save_that_fails_is_said_and_the_last_button_works_again()
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var connect = Create(test, out var navigator);
        await ToProjectStepAsync(connect);
        await PickAsync(connect, "Sample Project");
        var settings = test.Services.Paths.SettingsFile;
        File.Delete(settings);
        Directory.CreateDirectory(settings);

        await connect.SaveAsync();

        await Assert.That(connect.Error).StartsWith("The connection could not be saved:");
        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Project);
        await Assert.That(connect.Token == SampleJson.Token).IsTrue();
        await Assert.That(navigator.CurrentPageKey).IsNotEqualTo(MainWindowViewModel.HomePage);

        Directory.Delete(settings);
        await Assert.That(connect.SaveCommand.CanExecute(null)).IsTrue();
        await connect.SaveAsync();
        await Assert.That(test.Services.Connection.Primary!.Project).IsEqualTo("Sample Project");
    }

    [Test]
    [Arguments(ConnectStep.Token)]
    [Arguments(ConnectStep.Project)]
    public async Task Leaving_on_the_first_start_forgets_the_token_and_keeps_the_rest(ConnectStep left)
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var connect = await AtProjectStepAsync(test);
        await PickAsync(connect, "Sample Project");
        if (left == ConnectStep.Token)
        {
            connect.Previous();
        }

        connect.OnHidden();

        await Assert.That(connect.Token.Length).IsEqualTo(0);
        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(connect.Address).IsEqualTo(Address);
        connect.Token = SampleJson.Token;
        await connect.CheckTokenAsync();
        await connect.WhenLoadedAsync();
        await Assert.That(connect.SelectedProject!.Name).IsEqualTo("Sample Project");
    }

    [Test]
    public async Task Nothing_readable_holds_the_token()
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var connect = await AtProjectStepAsync(test);
        await PickAsync(connect, "Sample Project");

        string?[] readable =
        [
            connect.Address, connect.TokenFor, connect.Notice, connect.Error, connect.SignedInAs, connect.ReplaceNotice, connect.SaveLabel,
            connect.Access.Missing, connect.Access.Why, connect.Access.Note, test.ReadLog(),
        ];
        await Assert.That(readable.Any(text => text?.Contains(SampleJson.Token, StringComparison.Ordinal) == true)).IsFalse();
    }

    [Test]
    public async Task What_the_token_will_not_give_shows_before_the_last_button_and_is_not_read_again_after_it()
    {
        using var test = new TestServices(SampleJson.Organisation()
            .Status("Sample%20Project/_apis/test/runs", HttpStatusCode.Forbidden));
        using var connect = await AtProjectStepAsync(test);
        await Assert.That(test.Handler.Requests).Count().IsEqualTo(2);

        await PickAsync(connect, "Sample Project");

        // The teams, then who am I and one read for each scope but Pipeline Resources and those for editing the wiki and a variable group.
        await Assert.That(test.Handler.Requests).Count().IsEqualTo(2 + 1 + TokenScopes.All.Count - 3);
        await Assert.That(connect.Access.Missing).IsEqualTo("Test results will be missing.");
        await Assert.That(connect.Access.Why).Contains("Test Management (Read): without it, no test results or coverage.");
        await Assert.That(connect.SaveCommand.CanExecute(null)).IsTrue();

        var before = test.Handler.Requests.Count;
        await connect.SaveAsync();
        await Assert.That(test.Handler.Requests).Count().IsEqualTo(before);
        await Assert.That(test.Services.Connection.TokenAccess.LastCheck!.For(TokenScopes.TestManagement).Seen).IsEqualTo(ScopeSeen.Refused);

        // Kept with the connection, so it is there after a restart.
        await test.Services.Connection.TokenAccess.Saved;
        var next = new TokenAccess(() => test.Services.Connection.Primary, test.Snapshots, test.Time);
        await next.ReadCheckAsync();
        await Assert.That(next.LastCheck!.For(TokenScopes.TestManagement).Seen).IsEqualTo(ScopeSeen.Refused);
    }

    [Test]
    public async Task Saving_before_the_check_has_ended_checks_the_saved_connection_instead()
    {
        var answer = new TaskCompletionSource();
        using var test = new TestServices(SampleJson.Organisation().Delay("Sample%20Project/_apis/git/repositories", answer.Task));
        using var connect = await AtProjectStepAsync(test);
        connect.SelectedProject = connect.ProjectChoices.All.Single(p => p.Name == "Sample Project");
        await Assert.That(connect.Access.IsChecking).IsTrue();

        await connect.SaveAsync();
        connect.Dispose();
        answer.SetResult();
        await test.Services.Connection.TokenAccess.Started;

        await Assert.That(test.Services.Connection.TokenAccess.LastCheck).IsNotNull();
    }

    // --- A profile file

    [Test]
    public async Task With_a_profile_file_only_the_token_is_left_and_it_is_applied_by_the_last_button()
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var folder = new TempFolder();
        test.Dialogs.Next = await WriteProfileAsync(folder, Address, "Sample Project", "Alpha Team");
        using var connect = Create(test, out var navigator);

        await connect.PickProfileAsync();

        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(connect.Address).IsEqualTo(Address);
        await Assert.That(connect.Notice).IsEqualTo("Team profile fills in the organisation, project and team. It is applied in the last step.");
        await Assert.That(test.Handler.Requests).IsEmpty();

        connect.Token = SampleJson.Token;
        await connect.CheckTokenAsync();
        await connect.WhenLoadedAsync();
        await Assert.That(connect.SelectedTeam!.Name).IsEqualTo("Alpha Team");
        await connect.SaveAsync();

        await Assert.That(test.Services.Connection.Primary!.Profile.MergeQueue!.StatusContext).IsEqualTo("release-train/position");
        await Assert.That(test.Services.Connection.ProfileDocument).Contains("Team profile");
        await Assert.That(test.Services.Actions.LastResult!.Message).Contains("Applied Team profile.");
        await Assert.That(navigator.CurrentPageKey).IsEqualTo(MainWindowViewModel.HomePage);
    }

    [Test]
    [Arguments("Nobody's Project", null, "The project Nobody's Project was not found")]
    [Arguments("Sample Project", "Nobody's Team", "The team Nobody's Team was not found, so Sample Project Team is picked.")]
    public async Task A_project_or_team_of_the_file_that_is_not_there_is_said(string project, string? team, string expected)
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var folder = new TempFolder();
        using var connect = Create(test, out _);
        await connect.UseProfileAsync(await WriteProfileAsync(folder, Address, project, team));
        connect.Token = SampleJson.Token;

        await connect.CheckTokenAsync();
        await connect.WhenLoadedAsync();

        await Assert.That(connect.Notice).Contains(expected);
        await Assert.That(connect.SelectedProject is null).IsEqualTo(team is null);
    }

    [Test]
    [Arguments("Nobody's Project")]
    [Arguments("Zeta Project")]
    public async Task A_file_is_not_used_with_another_project_than_its_own_and_that_is_said(string its)
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var folder = new TempFolder();
        using var connect = Create(test, out _);
        await connect.UseProfileAsync(await WriteProfileAsync(folder, Address, its));
        connect.Token = SampleJson.Token;
        await connect.CheckTokenAsync();
        await connect.WhenLoadedAsync();
        await Assert.That(connect.ImportNotice).IsNull();

        await PickAsync(connect, "Sample Project");

        await Assert.That(connect.ImportNotice).IsEqualTo($"Team profile is made for {its}, so it is not used.");
        await connect.SaveAsync();
        await Assert.That(test.Services.Connection.Primary!.Profile).IsEqualTo(ConnectionProfile.None);
        await Assert.That(test.Services.Connection.ProfileDocument).IsNull();
        await Assert.That(test.Services.Actions.LastResult?.Message.Contains("Applied", StringComparison.Ordinal) == true).IsFalse();
    }

    [Test]
    public async Task A_file_used_after_a_project_was_picked_takes_its_own_project()
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var folder = new TempFolder();
        using var connect = await AtProjectStepAsync(test);
        await PickAsync(connect, "Zeta Project");
        connect.Previous();
        connect.Previous();

        await connect.UseProfileAsync(await WriteProfileAsync(folder, Address, "Sample Project", "Alpha Team"));
        await connect.CheckTokenAsync();
        await connect.WhenLoadedAsync();

        await Assert.That(connect.SelectedProject!.Name).IsEqualTo("Sample Project");
        await Assert.That(connect.SelectedTeam!.Name).IsEqualTo("Alpha Team");
        await Assert.That(connect.ImportNotice).IsNull();
        await connect.SaveAsync();
        await Assert.That(test.Services.Connection.ProfileDocument).Contains("Team profile");
    }

    [Test]
    public async Task A_file_that_cannot_be_read_changes_nothing_and_one_is_not_used_for_another_organisation()
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var folder = new TempFolder();
        var bad = folder.File("bad.profile.json");
        await File.WriteAllTextAsync(bad, "{ \"project\": \"Sample Project\" }");
        using var connect = Create(test, out _);
        connect.Address = Address;

        await connect.UseProfileAsync(bad);
        await Assert.That(connect.Error).Contains("organizationUrl");
        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Organisation);
        await Assert.That(connect.Address).IsEqualTo(Address);

        await connect.UseProfileAsync(await WriteProfileAsync(folder, OtherAddress));
        connect.Previous();
        connect.Address = Address;
        connect.Next();
        await Assert.That(connect.Notice).IsEqualTo("Team profile is for other-org, so it is not used.");
        connect.Token = SampleJson.Token;
        await connect.CheckTokenAsync();
        await PickAsync(connect, "Sample Project");
        await connect.SaveAsync();
        await Assert.That(test.Services.Connection.Primary!.Profile).IsEqualTo(ConnectionProfile.None);
    }

    [Test]
    public async Task Leaving_with_a_file_that_was_not_applied_says_so_and_the_first_connection_keeps_what_was_typed()
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var folder = new TempFolder();
        using var connect = Create(test, out _);
        await connect.UseProfileAsync(await WriteProfileAsync(folder, Address));

        connect.OnHidden();

        await Assert.That(test.Services.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(test.Services.Actions.LastResult.Message).Contains("Team profile is not applied");
        await Assert.That(connect.Address).IsEqualTo(Address);
    }

    [Test]
    [Arguments(Address)]
    [Arguments("https://sample-org.visualstudio.com")]
    public async Task A_file_for_the_organisation_in_use_is_applied_at_once_and_goes_back_to_settings(string address)
    {
        using var test = Connected();
        using var folder = new TempFolder();
        using var connect = Create(test, out var navigator);

        await connect.UseProfileAsync(await WriteProfileAsync(folder, address, "Sample Project", "Sample Project Team"));

        await Assert.That(test.Services.Connection.Primary!.Profile.MergeQueue!.StatusContext).IsEqualTo("release-train/position");
        await Assert.That(test.Services.Connection.Primary.Organization.BaseUri.AbsoluteUri).IsEqualTo(Address + "/");
        await Assert.That(test.Handler.Requests).IsEmpty();
        await Assert.That(navigator.CurrentPageKey).IsEqualTo(MainWindowViewModel.SettingsPage);
    }

    // --- Switch…

    [Test]
    public async Task Switching_changes_nothing_before_the_last_button_and_leaving_forgets_the_token()
    {
        using var test = Connected();
        await KeepAListAsync(test);
        var before = test.Services.Connection.Primary;
        var settings = await File.ReadAllTextAsync(test.Services.Paths.SettingsFile);
        using var connect = Create(test, out var navigator);
        await ToProjectStepAsync(connect, OtherAddress);
        await PickAsync(connect, "Sample Project");
        await Assert.That(connect.PageTitle).IsEqualTo("Switch organisation");
        await Assert.That(connect.SaveLabel).IsEqualTo("Switch to other-org");

        connect.Cancel();
        connect.OnHidden();

        await Assert.That(navigator.CurrentPageKey).IsEqualTo(MainWindowViewModel.SettingsPage);
        await Assert.That(connect.Token.Length).IsEqualTo(0);
        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Organisation);
        await Assert.That(test.Services.Connection.Primary).IsSameReferenceAs(before);
        await Assert.That(test.Secrets.Read("pat/sample-org") == SampleJson.Token).IsTrue();
        await Assert.That(test.Secrets.Read("pat/other-org") is null).IsTrue();
        await Assert.That(await HasTheListAsync(test)).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(test.Services.Paths.SettingsFile)).IsEqualTo(settings);
    }

    [Test]
    public async Task The_last_step_names_what_is_removed_and_offers_the_export_first()
    {
        using var folder = new TempFolder();
        using var test = Connected();
        test.Services.Connection.ApplyProfile(new ConnectionProfile(new MergeQueueSettings("queue/one", null)), KeptProfileText);
        test.Dialogs.NextSave = folder.File("kept.profile.json");
        await KeepAListAsync(test);
        using var connect = Create(test, out _);
        await ToProjectStepAsync(connect, OtherAddress);
        await PickAsync(connect, "Sample Project");

        await Assert.That(connect.ReplaceNotice).IsEqualTo(
            "sample-org is then removed from this computer: its token, the team profile \"Sample\", the stored lists, which pipeline runs you hid and which wiki you chose.");
        await Assert.That(connect.OffersExport).IsTrue();
        await connect.ExportProfileCommand.ExecuteAsync(null);
        await Assert.That(await File.ReadAllTextAsync(test.Dialogs.NextSave)).IsEqualTo(KeptProfileText + "\n");

        // No plan is lost, so the last button asks nothing more: the step has said it.
        var saving = connect.SaveAsync();
        await Assert.That(test.Services.Actions.Pending).IsNull();
        await saving;
        await Assert.That(test.Services.Connection.Primary!.Organization.Name).IsEqualTo("other-org");
        await Assert.That(test.Secrets.Read("pat/sample-org") is null).IsTrue();
        await Assert.That(await HasTheListAsync(test)).IsFalse();
        await Assert.That(test.Services.Connection.ProfileDocument).IsNull();
    }

    [Test]
    public async Task The_organisation_in_use_leads_to_settings_instead()
    {
        using var test = Connected();
        using var connect = Create(test, out _);
        await Assert.That(connect.Address).IsEmpty();
        connect.Address = "https://sample-org.visualstudio.com/Sample%20Project";

        connect.Next();

        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Organisation);
        await Assert.That(connect.Error).IsEqualTo("You are connected to sample-org already. Its project, team and sign-in are changed in Settings › Connection.");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task An_unsent_plan_is_asked_about_and_dropped_only_once_the_switch_is_saved(bool discard)
    {
        using var test = Connected();
        var plan = new OtherPlan(test);
        using var connect = new ConnectViewModel(
            test.Services, new RecordingNavigator(), new ConnectionSwitcher(test.Services.Connection, test.Services.Actions, [plan], test.Services.KeptProfile));
        await ToProjectStepAsync(connect, OtherAddress);
        await PickAsync(connect, "Sample Project");

        var save = connect.SaveAsync();
        await Assert.That(test.Services.Actions.Pending!.Title).IsEqualTo("Discard your plan and switch?");
        (discard ? test.Services.Actions.ConfirmCommand : test.Services.Actions.CancelCommand).Execute(null);
        await save;

        await Assert.That(plan.DiscardedAfterTheSave).IsEqualTo(discard ? true : null);
        await Assert.That(test.Services.Connection.Primary!.Organization.Name).IsEqualTo(discard ? "other-org" : "sample-org");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task What_another_person_typed_in_the_same_project_is_asked_about_and_dropped(bool isOtherPerson)
    {
        using var test = TokenGone(isOtherPerson ? Guid.NewGuid() : null, isOtherPerson ? "Former Name" : "Test User");
        var typed = new OtherPlan(test, isPersonal: true);
        using var connect = new ConnectViewModel(
            test.Services, new RecordingNavigator(), new ConnectionSwitcher(test.Services.Connection, test.Services.Actions, [typed], test.Services.KeptProfile));
        connect.Token = SampleJson.Token;
        await connect.CheckTokenAsync();
        await connect.WhenLoadedAsync();

        var save = connect.SaveAsync();
        await Assert.That(test.Services.Actions.Pending is not null).IsEqualTo(isOtherPerson);
        if (isOtherPerson)
        {
            await Assert.That(test.Services.Actions.Pending!.Consequence).Contains("the person signed in before");
            test.Services.Actions.ConfirmCommand.Execute(null);
        }

        await save;
        await Assert.That(typed.DiscardedAfterTheSave).IsEqualTo(isOtherPerson ? true : null);
    }

    // --- A connection whose token is gone

    [Test]
    public async Task A_connection_whose_token_is_gone_asks_only_for_the_token_and_keeps_its_profile_and_lists()
    {
        using var test = TokenGone();
        await KeepAListAsync(test);
        using var connect = Create(test, out _);

        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Token);
        await Assert.That(connect.Notice).Contains("No sign-in for sample-org is stored on this computer. Connect again");
        connect.Token = SampleJson.Token;
        await connect.CheckTokenAsync();
        await connect.WhenLoadedAsync();
        await Assert.That(connect.SelectedTeam!.Name).IsEqualTo("Sample Project Team");
        await Assert.That(connect.ReplaceNotice).IsNull();

        await connect.SaveAsync();

        await Assert.That(test.Services.Connection.ProfileDocument).IsEqualTo(KeptProfileText);
        await Assert.That(test.Services.Connection.Primary!.Profile.MergeQueue!.StatusContext).IsEqualTo("queue/one");
        await Assert.That(await HasTheListAsync(test)).IsTrue();
    }

    [Test]
    [Arguments("0a1b2c3d-0000-4000-8000-000000000001", "Former Name", true)]
    [Arguments("0a1b2c3d-0000-4000-8000-000000000009", "Test User", false)]
    [Arguments(null, "Test User", true)]
    [Arguments(null, "Other User", false)]
    public async Task Another_persons_token_is_said_and_the_lists_of_the_one_before_go(string? before, string name, bool isSamePerson)
    {
        using var test = TokenGone(before is null ? null : Guid.Parse(before), name);
        await KeepAListAsync(test);
        using var connect = Create(test, out _);
        connect.Token = SampleJson.Token;
        await connect.CheckTokenAsync();
        await connect.WhenLoadedAsync();
        await Assert.That(connect.ReplaceNotice?.Contains("the stored lists are then removed", StringComparison.Ordinal) == true).IsEqualTo(!isSamePerson);
        await Assert.That(connect.OffersExport).IsFalse();

        await connect.SaveAsync();

        await Assert.That(await HasTheListAsync(test)).IsEqualTo(isSamePerson);
        await Assert.That(test.Services.Connection.ProfileDocument).IsEqualTo(KeptProfileText);
        await Assert.That(test.Services.Connection.TokenAccess.LastCheck).IsNotNull();
    }

    [Test]
    public async Task A_file_that_takes_the_place_of_its_profile_is_said_first()
    {
        using var test = TokenGone();
        using var folder = new TempFolder();
        using var connect = Create(test, out _);

        await connect.UseProfileAsync(await WriteProfileAsync(folder, Address));

        await Assert.That(connect.ReplaceNotice).IsEqualTo("The team profile \"Sample\" is then replaced by Team profile.");
        await Assert.That(connect.OffersExport).IsTrue();
    }

    [Test]
    [Arguments("Zeta Project", Address)]
    [Arguments("Sample Project", OtherAddress)]
    public async Task Its_profile_goes_with_another_project_or_organisation_and_is_named_first(string project, string address)
    {
        using var test = TokenGone();
        test.Handler.Json(
            "_apis/projects/0a1b2c3d-0000-4000-8000-000000000102/teams",
            """{ "count": 1, "value": [ { "id": "0a1b2c3d-0000-4000-8000-000000000203", "name": "Zeta Project Team" } ] }""");
        using var connect = Create(test, out _);
        connect.Previous();
        await ToProjectStepAsync(connect, address);
        await PickAsync(connect, project);

        await Assert.That(connect.ReplaceNotice).Contains("eam profile \"Sample\"");
        await Assert.That(connect.OffersExport).IsTrue();

        // No plan is lost, so the last button asks nothing more: the step has said it.
        var saving = connect.SaveAsync();
        await Assert.That(test.Services.Actions.Pending).IsNull();
        await saving;
        await Assert.That(test.Services.Connection.Primary!.Project).IsEqualTo(project);
        await Assert.That(test.Services.Connection.ProfileDocument).IsNull();
    }

    // --- The --action names

    [Test]
    public async Task The_connect_action_presses_the_steps_button_and_never_the_last_one()
    {
        using var test = new TestServices(SampleJson.Organisation());
        using var connect = Create(test, out _);
        await Assert.That(connect.StartAction("approve")).IsFalse();
        await Assert.That(connect.StartAction("connect")).IsFalse();

        // Invented answers are for fixture mode only.
        await Assert.That(connect.StartAction("connect:step:3")).IsFalse();
        await Assert.That(connect.StartAction("connect:address:" + Address)).IsTrue();
        await Assert.That(connect.StartAction("connect")).IsTrue();
        connect.Token = SampleJson.Token;
        await Assert.That(connect.StartAction("connect")).IsTrue();
        await connect.WhenLoadedAsync();
        await PickAsync(connect, "Sample Project");

        await Assert.That(connect.StartAction("connect")).IsFalse();
        await Assert.That(test.Services.Connection.Primary).IsNull();
        await Assert.That(connect.StartAction("another-organisation")).IsTrue();
        await Assert.That(connect.Token.Length).IsEqualTo(0);
        await Assert.That(connect.Step).IsEqualTo(ConnectStep.Organisation);
    }

    private static ConnectViewModel Create(TestServices test, out RecordingNavigator navigator)
    {
        navigator = new RecordingNavigator();
        return new ConnectViewModel(test.Services, navigator);
    }

    private static async Task<ConnectViewModel> AtProjectStepAsync(TestServices test)
    {
        var connect = Create(test, out _);
        await ToProjectStepAsync(connect);
        return connect;
    }

    // The first two steps done, or as far as they get.
    private static async Task ToProjectStepAsync(ConnectViewModel connect, string address = Address)
    {
        connect.Address = address;
        connect.Next();
        connect.Token = SampleJson.Token;
        await connect.CheckTokenAsync();
        await connect.WhenLoadedAsync();
    }

    private static Task PickAsync(ConnectViewModel connect, string project)
    {
        connect.SelectedProject = connect.ProjectChoices.All.Single(p => p.Name == project);
        return connect.WhenLoadedAsync();
    }

    private static Task KeepAListAsync(TestServices test) =>
        test.Snapshots.SetAsync(Address + "/", "pull-requests", new ItemList([]), test.Time.GetUtcNow(), SyncTestJsonContext.Default.ItemList);

    private static async Task<bool> HasTheListAsync(TestServices test) =>
        await test.Snapshots.GetAsync(Address + "/", "pull-requests", SyncTestJsonContext.Default.ItemList) is not null;

    private static TestServices Connected()
    {
        var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        return test;
    }

    private static TestServices TokenGone(Guid? userId = null, string name = "Test User")
    {
        var test = new TestServices(SampleJson.Organisation());
        test.Services.Settings.Save(new AppSettings(Connection: SavedConnection.Create(
            Address + "/", "Sample Project", SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId, name, userId,
            new ConnectionProfile(new MergeQueueSettings("queue/one", null)), null, KeptProfileText)));
        test.Services.Connection.LoadSaved();
        return test;
    }

    private static async Task<string> WriteProfileAsync(TempFolder folder, string url, string? project = null, string? team = null)
    {
        var path = folder.File("team.profile.json");
        var picks = (project is null ? string.Empty : $", \"project\": \"{project}\"") + (team is null ? string.Empty : $", \"team\": \"{team}\"");
        await File.WriteAllTextAsync(path, $$"""
            { "name": "Team profile", "organizationUrl": "{{url}}"{{picks}}, "mergeQueue": { "statusContext": "release-train/position" } }
            """);
        return path;
    }

    // A plan made for some other project; it notes whether the new connection was in place when it was dropped.
    private sealed class OtherPlan(TestServices test, bool isPersonal = false) : IUnsentDraft
    {
        private readonly object? _before = test.Services.Connection.Primary;

        public bool? DiscardedAfterTheSave { get; private set; }

        public string? Unsent => "1 story moved, nothing sent yet";

        public string Noun => "plan";

        public string? PageKey => "sprints";

        public string? ShowAction => "view:plan";

        public bool IsPersonal => isPersonal;

        public bool BelongsTo(Uri organization, Guid projectId, Guid teamId) => isPersonal;

        public void Discard() => DiscardedAfterTheSave = !ReferenceEquals(test.Services.Connection.Primary, _before);

        public string? PlannedFor(ActiveConnection project, int workItemId) => null;

        public void Remove(ActiveConnection project, int workItemId)
        {
        }
    }
}
