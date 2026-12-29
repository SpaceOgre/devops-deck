using System.Text.Json;
using DevOpsDeck.App.Features.Connect;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;

/// <summary>
/// Settings › Team profile with several projects: a change never lands on another project than the one shown. Each keeps its own
/// profile, a draft stays with its project whatever happens to the projects meanwhile, and a file goes to the project it names.
/// </summary>
public class ProfileEditorProjectsTests
{
    private const string First = "Sample Project";
    private const string Second = "Tailspin Portal";
    private const string Third = "Billing Engine";

    private static readonly Guid _second = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000102");
    private static readonly Guid _third = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000103");
    private static readonly Guid _team = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000302");

    [Test]
    public async Task Two_projects_edited_one_after_the_other_each_keep_their_own_also_after_a_restart()
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        using var editor = Editor(test);
        var (changed, others) = (0, test.Services.Connection.Projects);
        test.Services.Connection.Changed += (_, _) => changed++;
        var (firstBefore, thirdBefore) = (Saved(test, First), Saved(test, Third));

        await Assert.That(editor.Choose(3)).IsTrue();
        await Assert.That(EnvironmentOf(editor)).IsEqualTo("Two");
        Rename(editor, "Two again");
        editor.Apply();

        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Profile of Tailspin Portal applied. 1 environment added. 1 environment removed.");
        await Assert.That(editor.IsDirty).IsFalse();
        await Assert.That((Saved(test, First), Saved(test, Third))).IsEqualTo((firstBefore, thirdBefore));
        await Assert.That(changed).IsEqualTo(0);
        await Assert.That(test.Services.Connection.Projects[0]).IsSameReferenceAs(others[0]);
        await Assert.That(test.Services.Connection.Projects[1]).IsNotSameReferenceAs(others[1]);
        await Assert.That(test.Services.Connection.Projects[2]).IsSameReferenceAs(others[2]);
        await Assert.That(test.Services.Connection.Projects[1].Memory).IsSameReferenceAs(others[1].Memory);
        await Assert.That(test.Services.Connection.Projects[1].Follow).IsEqualTo(ProjectFollow.WhatNeedsMe);
        await Assert.That(test.Services.Connection.Session!.Projects).IsEquivalentTo(test.Services.Connection.Projects);

        var secondBefore = Saved(test, Second);
        await Assert.That(editor.Choose(2)).IsTrue();
        await Assert.That(EnvironmentOf(editor)).IsEqualTo("One");
        Rename(editor, "One again");
        editor.Apply();
        await Assert.That((Saved(test, Second), Saved(test, Third))).IsEqualTo((secondBefore, thirdBefore));
        await Assert.That(changed).IsEqualTo(1);

        using var again = Restarted(test);
        using var later = Editor(again);
        await Assert.That(EnvironmentOf(later)).IsEqualTo("One again");
        await Assert.That(later.Choose(3)).IsTrue();
        await Assert.That(EnvironmentOf(later)).IsEqualTo("Two again");
        await Assert.That(again.Services.Connection.Projects[1].Profile.EnvironmentList.Single().Name).IsEqualTo("Two again");
        await Assert.That(again.Services.Connection.Projects[1].Follow).IsEqualTo(ProjectFollow.WhatNeedsMe);
        await Assert.That(later.Choose(4)).IsTrue();
        await Assert.That(later.HasNoProfile).IsTrue();
    }

    [Test]
    public async Task A_profile_started_for_a_project_without_one_is_that_projects()
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        using var editor = Editor(test);
        var (first, second) = (Saved(test, First), Saved(test, Second));
        editor.Choose(4);
        editor.StartEmpty();
        await Assert.That(editor.JsonText).Contains("\"project\": \"Billing Engine\"");
        await Assert.That(editor.UnsavedTitle).IsEqualTo("Unsaved changes for Billing Engine");
        editor.Apply();

        await Assert.That((Saved(test, First), Saved(test, Second))).IsEqualTo((first, second));
        await Assert.That(test.Services.KeptProfile.TextOf(test.Services.Connection.Projects[2])).IsEqualTo(editor.JsonText);
    }

    [Test]
    public async Task With_changes_not_applied_the_other_projects_are_greyed_and_everything_names_the_one_shown()
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        var panes = new DevOpsDeck.App.Shared.Panes.PaneFocus();
        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator(), panes: panes);
        var editor = settings.Profile;
        await Assert.That(settings.Projects).IsNull();
        settings.OnShown();
        settings.SelectTab("profile");
        await Assert.That(settings.ChooseProject(3)).IsTrue();
        await Assert.That(string.Join('|', settings.Projects!.Choices.Select(c => $"{c.Name} {c.IsSelected} {c.IsAvailable}")))
            .IsEqualTo("Sample Project False True|Tailspin Portal True True|Billing Engine False True");
        await Assert.That(settings.ChooseProject(1)).IsFalse();
        await Assert.That(panes.Notice).IsEqualTo("Settings › Team profile shows one project at a time: Alt+2 to Alt+4 choose which.");

        await Assert.That(editor.ImportCommand.CanExecute(null)).IsTrue();
        var asked = 0;
        editor.ImportCommand.CanExecuteChanged += (_, _) => asked++;
        Rename(editor, "Changed");
        await Assert.That((editor.ImportCommand.CanExecute(null), asked > 0)).IsEqualTo((false, true));

        const string why = "Apply or discard your changes to Tailspin Portal first.";
        await Assert.That(string.Join('|', settings.Projects.Choices.Select(c => $"{c.Name}: {c.WhyNot}")))
            .IsEqualTo($"Sample Project: {why}|Tailspin Portal: |Billing Engine: {why}");
        await Assert.That(settings.ChooseProject(2)).IsFalse();
        await Assert.That(panes.Notice).IsEqualTo(why);
        await Assert.That(editor.Project!.Project).IsEqualTo(Second);
        await Assert.That(settings.ChooseProject(3)).IsTrue();
        await Assert.That(editor.UnsavedTitle).IsEqualTo("Unsaved changes for Tailspin Portal");
        await Assert.That(((IHoldsDraft)settings).UnappliedChanges).IsEqualTo("Tailspin Portal: 1 environment added · 1 environment removed");
        await Assert.That(test.Services.KeptProfile.UnappliedInWords).IsEqualTo("your changes to the team profile of Tailspin Portal that are not applied");

        // The toast's Discard is for this draft, also when another project's is being changed.
        settings.SelectTab("connection");
        var toast = test.Services.Actions.LastResult!;
        await Assert.That(toast.Message).StartsWith("Your profile changes for Tailspin Portal are kept as a draft");
        editor.Discard();
        await Assert.That(settings.Projects).IsNull();
        settings.SelectTab("profile");
        await Assert.That(settings.Projects!.Choices.All(c => c.IsAvailable)).IsTrue();
        settings.ChooseProject(2);
        Rename(editor, "First's");
        toast.FollowUp!.Run();
        await Assert.That(EnvironmentOf(editor)).IsEqualTo("First's");
    }

    [Test]
    public async Task The_tab_starts_with_the_project_the_pages_show_and_then_keeps_the_one_chosen_here()
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        test.Services.Shown.Show(test.Services.Connection.Projects[1]);
        using var editor = Editor(test);
        await Assert.That(editor.Project!.Project).IsEqualTo(Second);

        test.Services.Shown.Show(test.Services.Connection.Projects[0]);
        await Assert.That(editor.Project.Project).IsEqualTo(Second);
        editor.Left();
        editor.OnShown();
        await Assert.That(editor.Project.Project).IsEqualTo(First);

        // A draft stays, whatever the pages show.
        Rename(editor, "Changed");
        test.Services.Shown.Show(test.Services.Connection.Projects[2]);
        editor.OnShown();
        await Assert.That(EnvironmentOf(editor)).IsEqualTo("Changed");
        editor.Discard();

        editor.Choose(3);
        editor.OnShown();
        await Assert.That(editor.Project.Project).IsEqualTo(Second);
        await Assert.That(test.Services.Shown.Connection!.Project).IsEqualTo(Third);
    }

    [Test]
    public async Task With_one_project_nothing_names_it_and_there_is_no_row()
    {
        using var test = Connected(Profile(First, "One"), null, count: 1);
        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());
        settings.SelectTab("profile");
        var editor = settings.Profile;
        Rename(editor, "Changed");

        await Assert.That(settings.Projects).IsNull();
        await Assert.That(editor.Projects.Choices).IsEmpty();
        await Assert.That(editor.UnsavedTitle).IsEqualTo("Unsaved changes");
        await Assert.That(editor.UnsavedChanges).IsEqualTo("1 environment added · 1 environment removed");
        await Assert.That(test.Services.KeptProfile.UnappliedInWords).IsEqualTo("your changes to the team profile that are not applied");
        editor.Apply();
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Profile applied. 1 environment added. 1 environment removed.");
    }

    // --- Import ----------------------------------------------------------------------------------------------------

    [Test]
    [Arguments(First, 2)]
    [Arguments(Second, 3)]
    [Arguments(Third, 4)]
    [Arguments(null, 3)]
    [Arguments(null, 4)]
    public async Task A_file_for_the_project_shown_is_applied_to_it_and_asks_only_when_it_replaces_a_profile(string? named, int shown)
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        using var editor = Editor(test);
        editor.Choose(shown);
        var project = editor.Project!.Project;
        string[] others = [.. new[] { First, Second, Third }.Where(p => p != project)];
        var before = others.Select(p => Saved(test, p)).ToList();
        var requests = test.Handler.Requests.Count;

        var importing = editor.ImportAsync(await FileAsync(test, Profile(named, "From the file")));

        if (project != Third)
        {
            await Assert.That(test.Services.Actions.Pending!.Title).IsEqualTo($"Replace the team profile of {project}?");
            await Assert.That(test.Services.Actions.PendingConsequence).StartsWith("It is removed from this computer");
            test.Services.Actions.Confirm();
        }

        await importing;
        await Assert.That(EnvironmentOf(editor)).IsEqualTo("From the file");
        await Assert.That(editor.Project!.Project).IsEqualTo(project);
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith($"Applied Sample team to {project}.");
        await Assert.That(others.Select(p => Saved(test, p))).IsEquivalentTo(before);
        await Assert.That(test.Handler.Requests.Count).IsEqualTo(requests);
    }

    [Test]
    [Arguments(Second, 2, true)]
    [Arguments(Second, 2, false)]
    [Arguments(Third, 2, true)]
    [Arguments(Third, 3, false)]
    [Arguments(First, 3, true)]
    [Arguments(First, 4, false)]
    public async Task A_file_for_another_project_asks_naming_it_and_never_goes_to_the_one_shown(string named, int shown, bool confirm)
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        using var editor = Editor(test);
        editor.Choose(shown);
        var before = editor.Project!.Project;
        string[] all = [First, Second, Third];
        var saved = all.ToDictionary(p => p, p => Saved(test, p));

        var importing = editor.ImportAsync(await FileAsync(test, Profile(named.ToUpperInvariant(), "From the file")));

        var had = named != Third;
        await Assert.That(test.Services.Actions.Pending!.Title).IsEqualTo(had ? $"Replace the team profile of {named}?" : $"Apply Sample team to {named}?");
        await Assert.That(test.Services.Actions.PendingConsequence).StartsWith($"Sample team is for {named}, not for {before}, which is shown now.");
        await Assert.That(test.Services.Actions.PendingOfferText is not null).IsEqualTo(had);
        if (confirm)
        {
            test.Services.Actions.Confirm();
        }
        else
        {
            test.Services.Actions.Cancel();
        }

        await importing;
        await Assert.That(editor.Project!.Project).IsEqualTo(confirm ? named : before);
        foreach (var project in all)
        {
            await Assert.That(Saved(test, project) == saved[project]).IsEqualTo(!confirm || project != named).Because(project);
        }

        if (confirm)
        {
            await Assert.That(EnvironmentOf(editor)).IsEqualTo("From the file");
            await Assert.That(test.Services.Connection.Projects[Array.IndexOf(all, named)].Profile.EnvironmentList.Single().Name).IsEqualTo("From the file");
        }
    }

    [Test]
    public async Task A_file_for_a_project_that_is_not_here_changes_nothing_and_says_where_to_add_it()
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        var navigator = new RecordingNavigator();
        using var editor = new ProfileEditorViewModel(test.Services, navigator);
        var (before, requests) = (test.Services.Settings.Current, test.Handler.Requests.Count);

        await editor.ImportAsync(await FileAsync(test, Profile("Web Shop", "From the file")));

        await Assert.That(test.Services.Actions.IsConfirming).IsFalse();
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo(
            "Sample team was not applied, and nothing was changed. It is for Web Shop, which is not one of your projects here. Add Web Shop in Settings › Connection, then import the file again.");
        await Assert.That(test.Services.Settings.Current).IsSameReferenceAs(before);
        await Assert.That(test.Handler.Requests.Count).IsEqualTo(requests);

        await editor.ImportAsync(await FileAsync(test, Profile("Web Shop", "From the file", organisation: "other-org")));
        await Assert.That(navigator.CurrentPageKey).IsEqualTo(MainWindowViewModel.ConnectPage);
        await Assert.That(test.Services.Settings.Current).IsSameReferenceAs(before);
    }

    [Test]
    [Arguments(First, 2, "Sample Project Team")]
    [Arguments(Second, 3, "Tailspin Team")]
    public async Task With_several_projects_a_file_for_another_team_leaves_each_ones_team_and_says_so(string project, int shown, string team)
    {
        using var test = Connected(null, null);
        test.Handler.Json("_apis/projects/0a1b2c3d-0000-4000-8000-000000000101/teams", Teams);
        using var editor = Editor(test);
        editor.Choose(shown);
        await editor.ImportAsync(await FileAsync(test, Profile(project, "From the file", team: "Another Team")));

        await Assert.That(test.Services.Connection.Projects[shown - 2].Team).IsEqualTo(team);
        await Assert.That(test.Services.Connection.Projects[shown - 2].Profile.EnvironmentList.Single().Name).IsEqualTo("From the file");
        await Assert.That(test.Services.Actions.LastResult!.Message).EndsWith($"The file is for the team Another Team; {project} stays with {team}.");
        await Assert.That(editor.JsonText).Contains($"\"team\": \"{team}\"");
        await Assert.That(editor.ErrorText).IsNull();
        await Assert.That(test.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task With_one_project_a_file_for_another_team_changes_to_that_team()
    {
        using var test = Connected(null, null, count: 1);
        test.Handler.Json("_apis/projects/0a1b2c3d-0000-4000-8000-000000000101/teams", Teams);
        using var editor = Editor(test);
        await editor.ImportAsync(await FileAsync(test, Profile(First, "From the file", team: "Another Team")));

        await Assert.That(test.Services.Connection.Primary!.Team).IsEqualTo("Another Team");
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("Applied Sample team. Now Sample Project, Another Team.");
    }

    [Test]
    public async Task Exporting_all_before_a_disconnect_gives_each_project_a_file_of_its_own_also_with_one_name()
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        var folder = test.Dialogs.SaveIn = Directory.CreateDirectory(Path.Combine(test.DataDirectory, "out")).FullName;

        await Assert.That(await test.Services.KeptProfile.ExportAllAsync()).IsTrue();

        await Assert.That(await File.ReadAllTextAsync(Path.Combine(folder, "sample-team-sample-project.profile.json"))).IsEqualTo(Profile(First, "One") + "\n");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(folder, "sample-team-tailspin-portal.profile.json"))).IsEqualTo(Profile(Second, "Two") + "\n");
    }

    [Test]
    [Arguments(true, true, "the team profiles of Sample Project and Tailspin Portal")]
    [Arguments(true, false, "the team profile of Sample Project")]
    [Arguments(false, true, "the team profile of Tailspin Portal")]
    [Arguments(false, false, null)]
    public async Task Disconnect_names_the_profiles_there_are(bool first, bool second, string? named)
    {
        using var test = Connected(first ? Profile(First, "One") : null, second ? Profile(Second, "Two") : null);
        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(settings.Connection.DisconnectNote).IsEqualTo(named is null
            ? "Removes the token and all that was read from this computer"
            : $"Removes the token, {named} and all that was read from this computer");
        await Assert.That(test.Services.KeptProfile.AllInWords).IsEqualTo(named);
    }

    [Test]
    public async Task What_changes_the_project_while_the_question_is_open_leaves_the_file_unapplied()
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        using var editor = Editor(test);
        var importing = editor.ImportAsync(await FileAsync(test, Profile(Second, "From the file")));
        Apply(test, 1, Profile(Second, "Meanwhile"));
        test.Services.Actions.Confirm();
        await importing;

        await Assert.That(test.Services.Connection.Projects[1].Profile.EnvironmentList.Single().Name).IsEqualTo("Meanwhile");
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Sample team was not applied: Tailspin Portal changed meanwhile. Import it again.");
    }

    [Test]
    public async Task Connect_asks_about_each_project_and_then_shows_the_one_it_was_applied_to()
    {
        using var test = Connected(Profile(First, "One"), null);
        var navigator = new RecordingNavigator();
        using var connect = new ConnectViewModel(test.Services, navigator, test.Services.Switcher);
        var using_ = connect.UseProfileAsync(await FileAsync(test, Profile(Second, "From the file")));
        await Assert.That(test.Services.Actions.Pending!.Title).IsEqualTo("Apply Sample team to Tailspin Portal?");
        test.Services.Actions.Confirm();
        await using_;

        await Assert.That(test.Services.Connection.Primary!.Project).IsEqualTo(First);
        await Assert.That(test.Services.Connection.Projects[1].Profile.EnvironmentList.Single().Name).IsEqualTo("From the file");
        await Assert.That(navigator.CurrentPageKey).IsEqualTo(MainWindowViewModel.SettingsPage);
        await Assert.That(navigator.StartedActions).IsEquivalentTo(["tab:profile", $"only-project:{_second}"]);
    }

    [Test]
    public async Task Export_writes_the_profile_of_the_project_shown()
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        using var editor = Editor(test);
        editor.Choose(3);
        var path = test.Dialogs.NextSave = Path.Combine(test.DataDirectory, "out.profile.json");
        await editor.ExportAsync();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(Profile(Second, "Two") + "\n");
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("Exported the profile of Tailspin Portal to ");
    }

    // --- What happens to the projects while there is a draft ---------------------------------------------------------

    [Test]
    [Arguments("add")]
    [Arguments("remove another")]
    [Arguments("make it the first")]
    [Arguments("make another the first")]
    [Arguments("rename it")]
    [Arguments("clear the lists")]
    [Arguments("change another's profile")]
    [Arguments("show less of it")]
    public async Task A_draft_stays_with_its_project_and_is_applied_to_it(string what)
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        var connection = test.Services.Connection;
        using var editor = Editor(test);
        editor.Choose(3);
        Rename(editor, "Changed");

        switch (what)
        {
            case "add":
                connection.AddProject(SavedProject.Create("Web Shop", Guid.NewGuid(), "Web Team", Guid.NewGuid(), ProjectFollow.Everything, null));
                break;
            case "remove another":
                await connection.RemoveProjectAsync(connection.Projects[2].Key);
                break;
            case "make it the first":
                await SaveAsync(test, Second, _second);
                break;
            case "make another the first":
                await SaveAsync(test, Third, _third);
                break;
            case "rename it":
                await SaveAsync(test, Second, _second);
                await SaveAsync(test, "Tailspin Renamed", _second, connection.Primary!.Profile, connection.ProfileDocument);
                break;
            case "clear the lists":
                await connection.ClearCachedDataAsync();
                break;
            case "change another's profile":
                Apply(test, 0, Profile(First, "One again"));
                Apply(test, 2, Profile(Third, "Three"));
                break;
            default:
                connection.SetFollow(connection.Projects[1].Key, ProjectFollow.Everything);
                break;
        }

        await Assert.That(editor.Project!.ProjectId).IsEqualTo(_second);
        await Assert.That(editor.IsDirty).IsTrue();
        await Assert.That(EnvironmentOf(editor)).IsEqualTo("Changed");
        await Assert.That(editor.ErrorText).IsNull();
        await Assert.That(editor.ChangesText).IsEqualTo("1 environment added · 1 environment removed");
        await Assert.That(editor.Projects.Choices.Single(c => c.IsSelected).Name).IsEqualTo(editor.Project.Project);
        var others = connection.Projects.Where(p => p.ProjectId != _second).ToDictionary(p => p.Project, p => Saved(test, p.Project));

        editor.Apply();

        await Assert.That(editor.IsDirty).IsFalse();
        await Assert.That(connection.Projects.Single(p => p.ProjectId == _second).Profile.EnvironmentList.Single().Name).IsEqualTo("Changed");
        foreach (var (project, saved) in others)
        {
            await Assert.That(Saved(test, project)).IsEqualTo(saved).Because(project);
        }
    }

    [Test]
    public async Task A_draft_goes_with_its_project_and_never_to_another()
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        var connection = test.Services.Connection;
        using var editor = Editor(test);
        editor.Choose(3);
        Rename(editor, "Changed");
        await connection.RemoveProjectAsync(connection.Projects[1].Key);
        await Assert.That((editor.Project!.Project, EnvironmentOf(editor), editor.IsDirty)).IsEqualTo((First, "One", false));

        // The first, changed to a project that is not beside it, its profile kept: the draft does not come along with several.
        Rename(editor, "Changed");
        var first = connection.Primary!;
        await SaveAsync(test, "Web Shop", Guid.NewGuid(), first.Profile, connection.ProfileDocument);
        await Assert.That((editor.Project!.Project, EnvironmentOf(editor), editor.IsDirty)).IsEqualTo(("Web Shop", "One", false));

        // Without a connection there is nothing to edit.
        Rename(editor, "Changed");
        await connection.DisconnectAsync();
        await Assert.That((editor.Project is null, editor.Draft is null, editor.IsDirty)).IsEqualTo((true, true, false));
        await Assert.That(editor.Projects.Choices).IsEmpty();
    }

    [Test]
    [Arguments(2)]
    [Arguments(3)]
    [Arguments(4)]
    public async Task A_profile_that_something_else_changed_meanwhile_is_not_overwritten(int shown)
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        using var editor = Editor(test);
        editor.Choose(shown);
        var project = editor.Project!.Project;
        if (editor.Draft is null)
        {
            editor.StartEmpty();
        }
        else
        {
            Rename(editor, "Changed");
        }

        Apply(test, shown - 2, Profile(project, "Meanwhile"));
        await Assert.That(editor.IsDirty).IsTrue();
        var saved = Saved(test, project);

        editor.Apply();

        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith($"Nothing was applied: the profile of {project} was changed meanwhile");
        await Assert.That(Saved(test, project)).IsEqualTo(saved);
        await Assert.That(editor.IsDirty).IsTrue();
        editor.Discard();
        await Assert.That((EnvironmentOf(editor), editor.IsDirty)).IsEqualTo(("Meanwhile", false));
    }

    [Test]
    public async Task The_forms_and_their_lists_are_the_shown_projects()
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        using var editor = Editor(test);
        editor.OnShown();
        editor.Edit(ProfileSection.Environments);
        var (form, lists) = (editor.Environments, editor.PickLists);
        var answer = new TaskCompletionSource();
        test.Handler.Json("Sample%20Project/_apis/git/repositories", Repositories("orders-api")).Delay("Sample%20Project/_apis/git/repositories", answer.Task);
        test.Handler.Json("Tailspin%20Portal/_apis/git/repositories", Repositories("portal-web"));
        lists!.Repositories.EnsureLoaded();

        editor.Choose(3);
        editor.PickLists!.Repositories.EnsureLoaded();
        await editor.PickLists.Repositories.Loaded;
        answer.SetResult();
        await lists.Repositories.Loaded;

        // The same form for the other project; the late answer went to the lists of the one before.
        await Assert.That(lists.Repositories.Options.Single().Label).IsEqualTo("orders-api");
        await Assert.That(editor.PickLists.Repositories.Options.Single().Label).IsEqualTo("portal-web");
        await Assert.That(editor.IsEnvironmentsForm).IsTrue();
        await Assert.That(editor.Environments).IsNotSameReferenceAs(form);
        editor.Choose(4);
        await Assert.That((editor.IsSummary, editor.HasNoProfile)).IsEqualTo((true, true));
    }

    // --- What asks before a profile is lost --------------------------------------------------------------------------

    [Test]
    public async Task The_questions_before_a_profile_is_lost_name_the_right_project()
    {
        using var test = Connected(Profile(First, "One"), Profile(Second, "Two"));
        var (services, connection) = (test.Services, test.Services.Connection);
        using var editor = Editor(test);
        editor.Choose(3);
        Rename(editor, "Changed");

        var disconnect = Disconnect.Create(connection, connection.Primary!, kept: services.KeptProfile);
        await Assert.That(disconnect.Consequence).Contains("the team profiles of Sample Project and Tailspin Portal");
        await Assert.That(disconnect.Consequence).Contains("Your changes to the team profile of Tailspin Portal that are not applied go too.");

        var removing = services.LinkedProjects.RemoveAfterAskingAsync(connection.Projects[2]);
        await Assert.That(services.Actions.PendingConsequence).DoesNotContain("not applied");
        services.Actions.Cancel();
        await removing;
        removing = services.LinkedProjects.RemoveAfterAskingAsync(connection.Projects[1]);
        await Assert.That(services.Actions.PendingConsequence).Contains("Your changes to the team profile of Tailspin Portal that are not applied go too.");
        services.Actions.Cancel();
        await removing;

        var other = new ConnectOption(Guid.NewGuid(), "Web Shop");
        var change = new ChangeProjectViewModel(connection, connection.Primary!, services.Switcher, services.KeptProfile) { SelectedProject = other };
        await Assert.That(change.LostChangesNote).IsNull();
        editor.Discard();
        editor.Choose(2);
        Rename(editor, "Changed");
        await Assert.That(change.LostChangesNote).IsEqualTo("Your changes to the team profile of Sample Project that are not applied are dropped. Apply them first to keep them.");
        await change.WhenIdleAsync();
    }

    // --- Helpers ---------------------------------------------------------------------------------------------------

    private const string Teams = """
        { "count": 1, "value": [ { "id": "0a1b2c3d-0000-4000-8000-000000000399", "name": "Another Team" } ] }
        """;

    private static string Repositories(string name) => $$"""{ "count": 1, "value": [ { "id": "{{Guid.NewGuid()}}", "name": "{{name}}" } ] }""";

    private static string Profile(string? project, string environment, string organisation = "sample-org", string? team = null) =>
        "{\n  \"name\": \"Sample team\",\n  \"organizationUrl\": \"https://dev.azure.com/" + organisation + "\",\n"
        + (project is null ? string.Empty : $"  \"project\": \"{project}\",\n")
        + (team is null ? string.Empty : $"  \"team\": \"{team}\",\n")
        + "  \"environments\": [ { \"name\": \"" + environment + "\" } ]\n}";

    private static SavedProject Beside(string name, Guid id, string team, string? profile, ProjectFollow follow) =>
        SavedProject.Create(name, id, team, _team, follow, profile is null ? null : Read(profile), profile);

    private static ConnectionProfile Read(string profile) => ProfileReader.Check(profile, "test").Profile!.ConnectionProfile;

    private static TestServices Connected(string? first, string? second, int count = 3)
    {
        var test = new TestServices(SampleJson.Organisation());
        SavedProject[] others = [Beside(Second, _second, "Tailspin Team", second, ProjectFollow.WhatNeedsMe), Beside(Third, _third, "Ledger", null, ProjectFollow.Everything)];
        test.Services.Settings.Save(new AppSettings(Connection: SavedConnection.Create(
            "https://dev.azure.com/sample-org/", First, SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId, "Test User", null,
            first is null ? null : Read(first), null, first) with
        { MoreProjects = count == 1 ? null : others }));
        test.Secrets.Write("pat/sample-org", SampleJson.Token);
        test.Services.Connection.LoadSaved();
        return test;
    }

    // Another run of the app over the settings file this one wrote.
    private static TestServices Restarted(TestServices before)
    {
        var test = new TestServices(SampleJson.Organisation());
        test.Services.Settings.Save(new SettingsStore(SettingsFile(before)).Current);
        test.Secrets.Write("pat/sample-org", SampleJson.Token);
        test.Services.Connection.LoadSaved();
        return test;
    }

    private static string SettingsFile(TestServices test) => Directory.EnumerateFiles(test.DataDirectory, "settings.json", SearchOption.AllDirectories).Single();

    // What the settings file holds of one project, as it is written there; of the first without the others.
    private static string Saved(TestServices test, string project)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(SettingsFile(test)));
        var connection = file.RootElement.GetProperty("connection");
        return connection.GetProperty("project").GetString() == project
            ? string.Join('\n', connection.EnumerateObject().Where(p => p.Name != "moreProjects").Select(p => p.ToString()))
            : connection.GetProperty("moreProjects").EnumerateArray().Single(p => p.GetProperty("project").GetString() == project).GetRawText();
    }

    private static void Apply(TestServices test, int at, string profile) =>
        test.Services.Connection.ApplyProfile(test.Services.Connection.Projects[at].Key, Read(profile), profile);

    private static async Task SaveAsync(TestServices test, string project, Guid id, ConnectionProfile? profile = null, string? document = null)
    {
        var organization = AdoOrganization.TryParse("https://dev.azure.com/sample-org", out var parsed, out var error) ? parsed : throw new InvalidOperationException(error);
        await test.Services.Connection.SaveAsync(organization, null, project, id, "Tailspin Team", _team, "Test User", null, profile, document);
    }

    private static ProfileEditorViewModel Editor(TestServices test) => new(test.Services, new RecordingNavigator());

    private static void Rename(ProfileEditorViewModel editor, string name) => editor.StartAction($"profile:set:environments[0].name={name}");

    private static string? EnvironmentOf(ProfileEditorViewModel editor) => editor.Draft?.Profile?.ConnectionProfile.EnvironmentList.Single().Name;

    private static async Task<string> FileAsync(TestServices test, string profile)
    {
        var path = Path.Combine(test.DataDirectory, "team.profile.json");
        await File.WriteAllTextAsync(path, profile);
        return path;
    }
}
