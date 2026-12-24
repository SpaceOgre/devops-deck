using DevOpsDeck.App.Features.Connect;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;

/// <summary>
/// Settings › Team profile: no profile, a profile's sections, the draft's Apply and Discard (in effect at once: pages appear or
/// go), Export (never the token or anything of the user's), leaving with a draft, the <c>--action</c> names and the palette.
/// </summary>
public class ProfileEditorViewModelTests
{
    private const string WithReleasesAndDeployments = """
        {
          "name": "Sample team",
          "organizationUrl": "https://dev.azure.com/sample-org",
          "project": "Sample Project",
          "team": "Sample Project Team",
          "environments": [ { "name": "Test" }, { "name": "Prod", "production": true } ],
          "deployments": { "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "deploy_test" } ] },
          "versioning": { "repository": "orders-api", "tag": "v{major}.{minor}.{patch}" }
        }
        """;

    [Test]
    public async Task Without_a_profile_the_tab_offers_to_start_one_or_import_a_file()
    {
        using var test = Connected();
        var navigator = new RecordingNavigator();
        using var editor = new ProfileEditorViewModel(test.Services, navigator);

        await Assert.That(editor.HasNoProfile).IsTrue();
        await Assert.That(editor.HasProfile).IsFalse();
        await Assert.That(editor.CanExport).IsFalse();

        // The file dialog closed without a file: nothing happens.
        await editor.ImportAsync();
        await Assert.That(navigator.CurrentPageKey).IsNull();

        editor.StartEmpty();
        await Assert.That(editor.HasProfile).IsTrue();
        await Assert.That(editor.IsDirty).IsTrue();
        await Assert.That(editor.CanApply).IsTrue();
        await Assert.That(editor.ChangesText).IsEqualTo("A new profile for this connection");
        await Assert.That(editor.JsonText).IsEqualTo(
            "{\n  \"organizationUrl\": \"https://dev.azure.com/sample-org\",\n  \"project\": \"Sample Project\",\n  \"team\": \"Sample Project Team\"\n}\n");

        editor.Discard();
        await Assert.That(editor.HasNoProfile).IsTrue();
    }

    [Test]
    [Arguments("https://dev.azure.com/sample-org", true)]
    [Arguments("https://sample-org.visualstudio.com", true)]
    [Arguments("https://dev.azure.com/other-org", false)]
    public async Task Import_applies_a_file_for_this_organisation_at_once_and_opens_Connect_with_one_for_another(string address, bool applied)
    {
        using var test = Connected();
        test.Secrets.Write("pat/sample-org", SampleJson.Token);
        var path = Path.Combine(test.DataDirectory, "team.profile.json");
        await File.WriteAllTextAsync(path, $$"""{ "name": "Sample team", "organizationUrl": "{{address}}", "environments": [ { "name": "Test" } ] }""");
        test.Dialogs.Next = path;
        var navigator = new RecordingNavigator();
        using var editor = new ProfileEditorViewModel(test.Services, navigator);

        await editor.ImportAsync();

        await Assert.That(test.Services.Connection.Current!.Organization.Name).IsEqualTo("sample-org");
        await Assert.That(editor.HasProfile).IsEqualTo(applied);
        await Assert.That(navigator.CurrentPageKey).IsEqualTo(applied ? null : MainWindowViewModel.ConnectPage);
        await Assert.That(test.Services.Switcher.TakeStart()?.ProfilePath).IsEqualTo(applied ? null : path);
        if (applied)
        {
            await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("Applied Sample team.");
        }
    }

    [Test]
    public async Task Import_waits_while_there_are_unsaved_changes()
    {
        using var test = Connected();
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());
        await Assert.That(editor.CanImport).IsTrue();
        await Assert.That(editor.FileNote).IsNull();

        editor.StartEmpty();

        await Assert.That(editor.CanImport).IsFalse();
        await Assert.That(editor.FileNote!).Contains("before you import or export");
    }

    [Test]
    public async Task A_profile_shows_its_sections_on_cards_with_edit_on_each()
    {
        using var test = Connected(ProfileSamples.Small);
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());

        await Assert.That(editor.HasProfile).IsTrue();
        await Assert.That(editor.IsDirty).IsFalse();
        await Assert.That(editor.Summary!.General.Text).IsEqualTo("For sample-org · Sample Project · Sample Project Team");
        await Assert.That(editor.Summary.Groups.Select(g => g.Title)).IsEquivalentTo(["Work", "Deploying", "Lists", "Other"], CollectionOrdering.Matching);
        await Assert.That(editor.Summary.Groups.SelectMany(g => g.Sections).Select(s => s.Section)).IsEquivalentTo(
            [ProfileSection.Release, ProfileSection.MergeQueue, ProfileSection.PullRequests,
             ProfileSection.Environments, ProfileSection.Deployments, ProfileSection.Versioning,
             ProfileSection.Repositories, ProfileSection.Pipelines, ProfileSection.Other],
            CollectionOrdering.Matching);
        await Assert.That(TextOf(editor, ProfileSection.Environments)).IsEqualTo("Test and Prod (production)");
        await Assert.That(TextOf(editor, ProfileSection.Other)).Contains("futureSection");

        editor.Edit(ProfileSection.Environments);
        await Assert.That(editor.IsEnvironmentsForm).IsTrue();
        editor.Edit(ProfileSection.Deployments);
        await Assert.That(editor.IsDeploymentsForm).IsTrue();
        editor.Edit(ProfileSection.Repositories);
        await Assert.That(editor.IsJson).IsTrue();
        await Assert.That(editor.CaretLine).IsNull();
        editor.Edit(ProfileSection.MergeQueue);
        editor.Back();
        await Assert.That(editor.IsSummaryShown).IsTrue();
        editor.EditJson(ProfileSection.MergeQueue);
        await Assert.That(editor.CaretLine).IsEqualTo(12);
    }

    [Test]
    public async Task The_summary_says_what_is_set_as_people_say_it_and_what_is_missing_where_it_is_not()
    {
        using var test = Connected("""
            {
              "organizationUrl": "https://dev.azure.com/sample-org",
              "pipelines": [ { "id": 41, "name": "web Deploy" }, { "id": 42 } ],
              "release": { "releasingDays": 1, "freezeFallback": "monday-of-last-week", "prodDay": "tuesday" },
              "mergeQueue": { "statusContext": "queue/state", "priorityLabel": "first" },
              "environments": [ { "name": "Test" } ],
              "deployments": {
                "targets": [ { "app": "web", "environment": "Test", "pipelines": [41], "stage": "deploy_test" } ],
                "redeploy": { "pipeline": 41, "sourceParameter": "redeployOf" }
              },
              "versioning": { "repository": "web", "tag": "v{major}.{minor}.{patch}", "releaseBranch": "release/{major}.{minor}", "perSprint": true }
            }
            """);
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());

        await Assert.That(editor.Summary!.General.Title).IsEqualTo("No name");
        await Assert.That(TextOf(editor, ProfileSection.Release)).IsEqualTo("A sprint counts as releasing for 1 day after it ends. Freeze on the Monday of its last week and in production the Tuesday after it");
        await Assert.That(TextOf(editor, ProfileSection.MergeQueue)).IsEqualTo("The status queue/state shows as posted, without a place: what its texts mean is not described, and the tag first gives priority");
        await Assert.That(TextOf(editor, ProfileSection.Deployments)).Contains("Redeploy runs web Deploy");
        await Assert.That(TextOf(editor, ProfileSection.Versioning)).IsEqualTo("Tags like v2.8.0 in web, release branches like release/2.8, a new minor version each sprint");
        await Assert.That(TextOf(editor, ProfileSection.Pipelines)).IsEqualTo("web Deploy and pipeline 42");
        await Assert.That(TextOf(editor, ProfileSection.Repositories)).StartsWith("Not set");

        // Described, the place is read.
        editor.JsonText = """{ "organizationUrl": "https://dev.azure.com/sample-org", "mergeQueue": { "statusContext": "queue/state", "statuses": [ { "means": "placed", "text": "^Car (?<place>[0-9]+)" } ] } }""";
        await Assert.That(TextOf(editor, ProfileSection.MergeQueue)).IsEqualTo("The place in the queue is read from the status queue/state");

        editor.JsonText = """{ "organizationUrl": "https://dev.azure.com/sample-org" }""";
        foreach (var section in editor.Summary.Groups.SelectMany(g => g.Sections))
        {
            await Assert.That(section.Text).StartsWith("Not set: ");
        }

        await Assert.That(TextOf(editor, ProfileSection.Release)).Contains("no phase");
        await Assert.That(TextOf(editor, ProfileSection.PullRequests)).Contains("asks how to merge");

        // A text that does not read says nothing about what is set or not.
        editor.JsonText = "{";
        await Assert.That(TextOf(editor, ProfileSection.Versioning)).DoesNotContain("Not set");
    }

    [Test]
    public async Task Deploy_targets_without_a_production_environment_are_warned_about_at_the_environments()
    {
        using var test = Connected(WithReleasesAndDeployments.Replace(", \"production\": true", string.Empty, StringComparison.Ordinal));
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());

        var warned = editor.Summary!.Groups.SelectMany(g => g.Sections).Where(s => s.Warning is not null).ToList();
        await Assert.That(warned.Select(s => s.Section)).IsEquivalentTo([ProfileSection.Environments]);
        await Assert.That(warned[0].Warning!).StartsWith("No environment is marked as production");

        editor.JsonText = WithReleasesAndDeployments;
        await Assert.That(editor.Summary.Groups.SelectMany(g => g.Sections).Any(s => s.Warning is not null)).IsFalse();
    }

    private static string TextOf(ProfileEditorViewModel editor, ProfileSection section) =>
        editor.Summary!.Groups.SelectMany(g => g.Sections).Single(s => s.Section == section).Text;

    [Test]
    public async Task Apply_saves_the_profile_where_an_import_does_and_pages_appear_and_go_at_once()
    {
        using var test = Connected(ProfileSamples.Small);
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());
        var window = Window(test);
        await Assert.That(window.RailTop.Select(r => r.Key)).DoesNotContain(DeploymentsFeature.PageKey);
        var changed = 0;
        test.Services.Connection.Changed += (_, _) => changed++;

        editor.JsonText = WithReleasesAndDeployments;
        await Assert.That(editor.ChangesText).StartsWith("Deployments page appears · Releases page appears");
        editor.Apply();

        await Assert.That(changed).IsEqualTo(1);
        await Assert.That(editor.IsDirty).IsFalse();
        await Assert.That(test.Services.Settings.Current.Connection!.ProfileDocument).IsEqualTo(WithReleasesAndDeployments);
        await Assert.That(test.Services.Connection.ProfileDocument).IsEqualTo(WithReleasesAndDeployments);
        await Assert.That(DeploymentsFeature.IsAvailable(test.Services.Connection.Current)).IsTrue();
        await Assert.That(ReleasesFeature.IsAvailable(test.Services.Connection.Current)).IsTrue();
        await Assert.That(window.RailTop.Select(r => r.Key)).IsEquivalentTo(
            ["home", DeploymentsFeature.PageKey, ReleasesFeature.PageKey], CollectionOrdering.Any);
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("Profile applied. Deployments page appears. Releases page appears.");
        await Assert.That(test.Services.Connection.Current!.Organization.BaseUri.AbsoluteUri).IsEqualTo("https://dev.azure.com/sample-org/");
        await Assert.That(test.Services.Connection.Current!.Team).IsEqualTo("Sample Project Team");

        // Reloaded as a later start would: the kept text, not one written again.
        using var again = new ProfileEditorViewModel(test.Services, new RecordingNavigator());
        await Assert.That(again.JsonText).IsEqualTo(WithReleasesAndDeployments);

        await Assert.That(editor.StartAction("profile:remove:versioning")).IsTrue();
        await Assert.That(editor.StartAction("profile:remove:deployments")).IsTrue();
        await Assert.That(editor.StartAction("profile:apply")).IsTrue();
        await Assert.That(DeploymentsFeature.IsAvailable(test.Services.Connection.Current)).IsFalse();
        await Assert.That(ReleasesFeature.IsAvailable(test.Services.Connection.Current)).IsFalse();
        await Assert.That(window.RailTop.Select(r => r.Key)).IsEquivalentTo(["home"], CollectionOrdering.Any);
        await Assert.That(test.ReadLog()).Contains("profile: Applied a profile in Settings: 2 change(s).");
    }

    [Test]
    public async Task Apply_is_off_while_the_draft_has_a_problem()
    {
        using var test = Connected(ProfileSamples.Small);
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());

        await Assert.That(editor.StartAction("profile:set:environments[0].colour=orange")).IsTrue();

        await Assert.That(editor.IsDirty).IsTrue();
        await Assert.That(editor.CanApply).IsFalse();
        await Assert.That(editor.ApplyCommand.CanExecute(null)).IsFalse();
        await Assert.That(editor.ApplyBlockedText).IsEqualTo("Fix 1 problem before applying.");
        await Assert.That(editor.ErrorLine).IsEqualTo(16);
        editor.Apply();
        await Assert.That(test.Services.Connection.ProfileDocument).IsEqualTo(ProfileSamples.Small);
    }

    [Test]
    public async Task Discard_goes_back_to_the_applied_profile()
    {
        using var test = Connected(ProfileSamples.Small);
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());
        editor.Environments!.Rows[0].Name = "Staging";
        await Assert.That(editor.UnsavedChanges).IsEqualTo("Test renamed to Staging");

        editor.Discard();

        await Assert.That(editor.IsDirty).IsFalse();
        await Assert.That(editor.UnsavedChanges).IsNull();
        await Assert.That(editor.JsonText).IsEqualTo(ProfileSamples.Small);
        await Assert.That(editor.Environments!.Rows[0].Name).IsEqualTo("Test");
    }

    [Test]
    public async Task Export_writes_the_applied_profile_and_nothing_of_the_user_or_the_token()
    {
        using var test = Connected(ProfileSamples.Small);
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());
        var path = Path.Combine(test.DataDirectory, "shared.profile.json");
        test.Dialogs.NextSave = path;
        editor.Environments!.Rows[0].Name = "Not applied yet";

        await editor.ExportAsync();

        var written = await File.ReadAllTextAsync(path);
        await Assert.That(test.Dialogs.SuggestedName).IsEqualTo("sample-team.profile.json");
        await Assert.That(written).IsEqualTo(ProfileSamples.Small + "\n");
        await Assert.That(File.ReadAllBytes(path)[0]).IsEqualTo((byte)'{');
        await Assert.That(written).DoesNotContain(SampleJson.Token);
        await Assert.That(written).DoesNotContain("Test User");
        await Assert.That(written).DoesNotContain("signedInAs");
        await Assert.That(written).DoesNotContain("userId");
        await Assert.That(written).DoesNotContain("theme");
        await Assert.That(written).DoesNotContain("autoComplete");
        await Assert.That(written).DoesNotContain("Not applied yet");
        await Assert.That(ProfileReader.Check(written, "export").IsValid).IsTrue();
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo($"Exported the profile to {path}. A teammate imports it in Settings › Team profile.");
        await Assert.That(test.ReadLog()).DoesNotContain("Sample team");
        await Assert.That(test.ReadLog()).DoesNotContain(path);
    }

    [Test]
    public async Task Export_refuses_a_profile_that_holds_the_token_and_writes_nothing_when_cancelled()
    {
        using var test = Connected(ProfileSamples.Small.Replace("\"Sample team\"", $"\"{SampleJson.Token}\"", StringComparison.Ordinal));
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());
        test.Dialogs.NextSave = Path.Combine(test.DataDirectory, "token.profile.json");

        await editor.ExportAsync();

        await Assert.That(File.Exists(test.Dialogs.NextSave)).IsFalse();
        await Assert.That(test.Dialogs.SuggestedName).IsNull();
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("The profile holds your token, so it was not exported.");

        using var plain = Connected(ProfileSamples.Small);
        using var other = new ProfileEditorViewModel(plain.Services, new RecordingNavigator());
        plain.Dialogs.NextSave = null;
        await other.ExportAsync();
        await Assert.That(plain.Dialogs.SuggestedName).IsEqualTo("sample-team.profile.json");
        await Assert.That(Directory.GetFiles(plain.DataDirectory, "*.profile.json")).IsEmpty();
    }

    [Test]
    public async Task Leaving_with_a_draft_keeps_it_and_says_so_once_with_discard_on_the_toast()
    {
        using var test = Connected(ProfileSamples.Small);
        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());
        var toasts = 0;
        test.Services.Actions.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == "LastResult" && test.Services.Actions.LastResult is not null)
            {
                toasts++;
            }
        };

        await Assert.That(settings.StartAction("profile:edit:environments")).IsTrue();
        await Assert.That(settings.IsProfileTab).IsTrue();
        settings.Profile.Environments!.Rows[1].Production = false;
        await Assert.That(((IHoldsDraft)settings).UnappliedChanges).IsEqualTo("1 environment changed");

        await Assert.That(settings.StartAction("tab:general")).IsTrue();
        await Assert.That(settings.StartAction("tab:profile")).IsTrue();
        await Assert.That(settings.StartAction("tab:notifications")).IsTrue();

        await Assert.That(toasts).IsEqualTo(1);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo(
            "Your profile changes are kept as a draft and are not applied: apply them in Settings › Team profile.");
        await Assert.That(settings.Profile.IsDirty).IsTrue();
        test.Services.Actions.RunFollowUp();
        await Assert.That(settings.Profile.IsDirty).IsFalse();
        await Assert.That(((IHoldsDraft)settings).UnappliedChanges).IsNull();
    }

    [Test]
    public async Task Exiting_with_a_draft_asks_and_discard_exits()
    {
        using var test = Connected(ProfileSamples.Small);
        var shell = new ShellBuilder();
        Home(shell);
        SettingsFeature.Register(shell);
        var window = new MainWindowViewModel(shell.Registry, test.Services);
        window.Start(MainWindowViewModel.SettingsPage);
        var settings = (SettingsViewModel)window.CurrentPage!;
        var exited = 0;

        await Assert.That(window.AskBeforeExit(() => exited++)).IsFalse();
        settings.StartAction("profile:set:name=Renamed");
        window.NavigateTo("home");

        await Assert.That(window.AskBeforeExit(() => exited++)).IsTrue();
        var dialog = await test.Services.Actions.WhenConfirmingAsync();
        await Assert.That(window.CurrentPageKey).IsEqualTo(MainWindowViewModel.SettingsPage);
        await Assert.That(settings.IsProfileTab).IsTrue();
        await Assert.That(dialog.Title).IsEqualTo("Exit without applying your profile changes?");
        await Assert.That(dialog.Subject).Contains("Not applied: Other settings changed: name.");
        test.Services.Actions.Confirm();
        await test.Services.Actions.LastRun!;

        await Assert.That(exited).IsEqualTo(1);
        await Assert.That(settings.Profile.IsDirty).IsFalse();
        await Assert.That(window.AskBeforeExit(() => exited++)).IsFalse();
    }

    [Test]
    public async Task The_actions_open_a_form_or_the_json_and_change_the_draft()
    {
        using var test = Connected(ProfileSamples.Small);
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());

        await Assert.That(editor.StartAction("profile:edit:merge-queue")).IsTrue();
        await Assert.That(editor.IsMergeQueueForm).IsTrue();
        await Assert.That(editor.StartAction("profile:edit:pull-requests")).IsTrue();
        await Assert.That(editor.IsPullRequestsForm).IsTrue();
        await Assert.That(editor.StartAction("profile:edit:versioning")).IsTrue();
        await Assert.That(editor.IsVersioningForm).IsTrue();
        await Assert.That(editor.StartAction("profile:edit:deployments")).IsTrue();
        await Assert.That(editor.IsDeploymentsForm).IsTrue();
        await Assert.That(editor.StartAction("profile:back")).IsTrue();
        await Assert.That(editor.IsSummaryShown).IsTrue();
        await Assert.That(editor.StartAction("profile:edit:nowhere")).IsFalse();
        await Assert.That(editor.StartAction("profile:jump")).IsFalse();
        await Assert.That(editor.StartAction("tab:profile")).IsFalse();

        await Assert.That(editor.StartAction("profile:set:versioning.repository=orders-api")).IsTrue();
        await Assert.That(editor.StartAction("profile:set:versioning.tag=v{major}")).IsTrue();
        await Assert.That(editor.StartAction("profile:json")).IsTrue();
        await Assert.That(editor.IsJson).IsTrue();
        await Assert.That(editor.CaretLine).IsEqualTo(editor.ErrorLine);
        await Assert.That(editor.ErrorText).Contains("\"versioning.tag\" \"v{major}\" cannot be read");
        await Assert.That(editor.StartAction("profile:discard")).IsTrue();
        await Assert.That(editor.IsDirty).IsFalse();
    }

    [Test]
    public async Task A_json_error_keeps_the_text_as_typed_and_the_forms_wait_for_it()
    {
        using var test = Connected(ProfileSamples.Small);
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());

        editor.JsonText = "{\n  \"name\": \"Sample team\",\n";

        await Assert.That(editor.JsonText).IsEqualTo("{\n  \"name\": \"Sample team\",\n");
        await Assert.That(editor.ErrorLine).IsEqualTo(3);
        await Assert.That(editor.CanApply).IsFalse();
        await Assert.That(editor.Environments!.IsAvailable).IsFalse();
    }

    [Test]
    public async Task The_palette_offers_the_tab_export_and_deployments_when_there_is_a_profile()
    {
        using var test = Connected();
        var shell = new ShellBuilder();
        SettingsFeature.Register(shell);
        var navigator = new RecordingNavigator();
        var context = new FeatureContext(test.Services, navigator);
        List<PaletteCommand> Commands() => [.. shell.Registry.CommandSources.SelectMany(source => source(context)).Where(c => c.Title.StartsWith("Settings: team profile", StringComparison.Ordinal) || c.Title.StartsWith("Profile:", StringComparison.Ordinal))];

        await Assert.That(Commands().Select(c => c.Title)).IsEquivalentTo([SettingsFeature.ProfileCommandTitle]);

        test.Services.Connection.ApplyProfile(ProfileReader.Check(ProfileSamples.Small, "test").Profile!.ConnectionProfile, ProfileSamples.Small);
        var commands = Commands();
        await Assert.That(commands.Select(c => c.Title)).IsEquivalentTo(
            [SettingsFeature.ProfileCommandTitle, SettingsFeature.ExportCommandTitle, SettingsFeature.DeploymentsCommandTitle], CollectionOrdering.Matching);

        commands[0].Run();
        commands[1].Run();
        commands[2].Run();
        await Assert.That(navigator.CurrentPageKey).IsEqualTo(MainWindowViewModel.SettingsPage);
        await Assert.That(navigator.StartedActions).IsEquivalentTo(["tab:profile", "profile:export", "profile:edit:deployments"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_profile_kept_from_before_this_version_is_written_from_the_connection_sections()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        var profile = ProfileReader.Check(ProfileSamples.Small, "test").Profile!.ConnectionProfile;
        test.Services.Connection.ApplyProfile(profile, document: null);

        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());

        await Assert.That(editor.IsDirty).IsFalse();
        await Assert.That(editor.Draft!.Profile!.ConnectionProfile.Environments).IsEquivalentTo(profile.Environments!, CollectionOrdering.Matching);
        await Assert.That(editor.Draft.Profile.MergeQueue).IsEqualTo(profile.MergeQueue);
        await Assert.That(editor.JsonText).StartsWith("{\n  \"organizationUrl\": \"https://dev.azure.com/sample-org\",\n  \"project\": \"Sample Project\",\n  \"team\": \"Sample Project Team\",\n  \"environments\": [");
    }

    private static TestServices Connected(string? profile = null)
    {
        var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        if (profile is not null)
        {
            var reading = ProfileReader.Check(profile, "test");
            test.Services.Connection.ApplyProfile(reading.Profile!.ConnectionProfile, profile);
        }

        return test;
    }

    private static MainWindowViewModel Window(TestServices test)
    {
        var shell = new ShellBuilder();
        Home(shell);
        DeploymentsFeature.Register(shell);
        ReleasesFeature.Register(shell);
        var window = new MainWindowViewModel(shell.Registry, test.Services);
        window.Start();
        return window;
    }

    private static void Home(ShellBuilder shell)
    {
        shell.Registry.AddPage(new PageDefinition("home", "Home", "Icon.Home", RailPlacement.Top, _ => new object()));
        shell.Registry.AddPage(new PageDefinition("connect", "Connect", "Icon.Home", RailPlacement.None, _ => new object()) { RecreateOnConnectionChange = true });
    }
}
