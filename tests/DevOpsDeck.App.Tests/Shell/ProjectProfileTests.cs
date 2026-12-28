using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// Another profile for one project beside the first, in the window: what is open of that project is made again with it, and
/// what is open of the others stays as it is.
/// </summary>
public class ProjectProfileTests
{
    [Test]
    public Task What_is_open_of_the_other_projects_stays() => OneThread.RunAsync(async () =>
    {
        using var app = new CopiedProjects(3);
        app.Shell.Start("pullrequests");
        await app.OpenAsync("pullrequests", 2);
        var second = app.Shell.CurrentPage;
        app.Shell.OpenBeside(PullRequestItemTab.RefOf(4821) with { Project = app.Projects[1].ProjectId });
        await app.OpenAsync("pullrequests", 3);
        app.Shell.OpenBeside(PullRequestItemTab.RefOf(4821) with { Project = app.Projects[2].ProjectId });
        await app.SettleAsync();
        var (third, changed) = (app.Shell.CurrentPage, 0);
        var tab = app.Shell.SidePane.Tabs.Single(t => t.Tab.Connection?.Key == app.Projects[2].Key).Tab;
        app.Test.Services.Connection.Changed += (_, _) => changed++;

        app.Test.Services.Connection.ApplyProfile(app.Projects[1].Key, ConnectionProfile.None, null);
        await app.SettleAsync();

        await Assert.That(changed).IsEqualTo(0);
        await Assert.That(app.Shell.CurrentPage).IsSameReferenceAs(third);
        await Assert.That(app.Shell.SidePane.Tabs.Single().Tab).IsSameReferenceAs(tab);
        await app.OpenAsync("pullrequests", 2);
        await Assert.That(app.Shell.CurrentPage).IsNotSameReferenceAs(second);
        await Assert.That(app.Test.Services.Shown.Connection).IsSameReferenceAs(app.Projects[1]);

        // Without the profile the project has no Deployments page; the others keep theirs, so the rail does too.
        await Assert.That(app.Shell.RailTop.Any(r => r.Key == "deployments")).IsTrue();
        app.Shell.NavigateTo("deployments", app.Projects[2]);
        await Assert.That(app.Page.Projects!.Choices.Single(c => c.Name == "Copy 2").IsAvailable).IsFalse();
        await Assert.That(app.Page.Projects.Choices.Count(c => c.IsAvailable)).IsEqualTo(2);
        await app.SettleAsync();
    });

    [Test]
    public Task My_work_keeps_the_order_of_the_projects_and_the_one_chosen() => OneThread.RunAsync(async () =>
    {
        using var app = new CopiedProjects(3);
        app.Shell.Start("home");
        await app.OpenAsync("home", 2);
        var home = (MyWorkViewModel)app.Shell.CurrentPage!;
        string[] names = [.. home.Choices.Select(c => c.Name)];

        app.Test.Services.Connection.ApplyProfile(app.Projects[1].Key, ConnectionProfile.None, null);
        await app.SettleAsync();

        await Assert.That(app.Shell.CurrentPage).IsSameReferenceAs(home);
        await Assert.That(string.Join('|', home.Choices.Select(c => c.Name))).IsEqualTo(string.Join('|', names));
        await Assert.That(app.Marked).IsEqualTo("Copy 2");
        await Assert.That(home.Choose(4)).IsTrue();
        await Assert.That(app.Marked).IsEqualTo("Copy 3");

        app.Test.Services.Connection.ApplyProfile(app.Projects[1].Key, app.Projects[0].Profile, null);
        await app.SettleAsync();
        await Assert.That(app.Marked).IsEqualTo("Copy 3");
    });

    [Test]
    public Task A_page_of_all_projects_stays_and_reads_the_one_with_another_profile_again() => OneThread.RunAsync(async () =>
    {
        using var app = new CopiedProjects(3);
        app.Shell.Start("pullrequests");
        await Assert.That(app.Page.ChooseProject(1)).IsTrue();
        await app.SettleAsync();
        var (page, sent) = (app.Shell.CurrentPage, app.Sent.Count);

        app.Test.Services.Connection.ApplyProfile(app.Projects[1].Key, ConnectionProfile.None, null);
        await app.SettleAsync();

        await Assert.That(app.Shell.CurrentPage).IsSameReferenceAs(page);
        await Assert.That(app.Marked).IsEqualTo("All");
        await Assert.That(app.Sent.Skip(sent).All(r => r.Uri.Contains("Copy", StringComparison.Ordinal) || r.Uri.Contains(app.Projects[1].ProjectId.ToString(), StringComparison.OrdinalIgnoreCase)))
            .IsTrue().Because(string.Join('\n', app.Sent.Skip(sent).Select(r => r.Uri)));
    });

    [Test]
    public Task The_row_the_palette_and_the_action_choose_on_Team_profile_and_leave_the_pages_project() => OneThread.RunAsync(async () =>
    {
        using var app = new CopiedProjects(3);
        app.Shell.Start("settings");
        await Assert.That(app.Page.Projects).IsNull();
        await Assert.That(app.Shell.StartAction("only-project:2")).IsFalse();
        app.Shell.StartAction("tab:profile");
        await Assert.That(app.Marked).IsEqualTo("Sample Project");
        await Assert.That(app.Shell.Panes.ProjectKeys).IsEqualTo(new ProjectKeys(2, 4));

        await Assert.That(app.Shell.StartAction("only-project:2")).IsTrue();
        await Assert.That(app.Marked).IsEqualTo("Copy 2");
        var commands = app.Shell.BuildCommands().Where(c => c.Title.StartsWith("Show ", StringComparison.Ordinal) && c.Shortcut?.StartsWith("Alt+", StringComparison.Ordinal) == true).ToList();
        await Assert.That(string.Join('|', commands.Select(c => $"{c.Title} {c.Detail}"))).IsEqualTo("Show Sample Project |Show Copy 2 shown now|Show Copy 3 ");
        commands[2].Run();
        await Assert.That(app.Marked).IsEqualTo("Copy 3");
        await Assert.That(app.Test.Services.Shown.Connection!.Project).IsEqualTo("Sample Project");

        // The command that names a project shows that one's, unless another's changes are in the way: then nothing of either is done.
        var edit = app.Shell.BuildCommands().Single(c => c.Title == SettingsFeature.DeploymentsCommandTitle);
        await Assert.That(edit.Detail).IsEqualTo("Sample Project");
        var editor = ((SettingsViewModel)app.Shell.CurrentPage!).Profile;
        app.Shell.StartAction("profile:remove:versioning");
        await Assert.That(editor.IsDirty).IsTrue();
        edit.Run();
        await Assert.That((app.Marked, editor.IsSummary)).IsEqualTo(("Copy 3", true));
        await Assert.That(app.Shell.Panes.Notice).IsEqualTo("Apply or discard your changes to Copy 3 first.");
        editor.Discard();
        edit.Run();
        await Assert.That((app.Marked, editor.IsDeploymentsForm)).IsEqualTo(("Sample Project", true));

        app.Shell.StartAction("tab:connection");
        await Assert.That(app.Shell.Panes.ProjectKeys).IsNull();
        await app.SettleAsync();
    });
}
