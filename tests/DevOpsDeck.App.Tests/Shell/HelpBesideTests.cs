using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// Help topics as items beside the page: the <c>help</c> kind opens without a connection and its tabs survive a connection
/// change (every other kind is still refused and closed as before), the palette's commands, Copy, the "?" of Settings ›
/// Profile, and Settings as a page without a list that the side pane opens beside.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class HelpBesideTests
{
    [Test]
    public async Task A_topic_opens_without_a_connection_and_every_other_kind_is_still_refused()
    {
        using var test = new TestServices();
        var registry = Registry();
        var shell = new MainWindowViewModel(registry, test.Services);
        shell.Start(MainWindowViewModel.SettingsPage);

        var tab = shell.OpenBeside(new ItemRef("help", "deploy-targets"));
        await Assert.That(tab).IsTypeOf<HelpTopicTab>();
        await tab!.Loaded;
        await Assert.That(tab.Name).IsEqualTo("Deploy targets and deploying");
        await Assert.That(((HelpTopicViewModel)tab.Content).Markdown).Contains("## Deploy");
        await Assert.That(shell.ShowsSidePane).IsTrue();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);

        // The app's own items: help and the licences.
        string[] local = [HelpFeature.ItemKind, LicencesTab.ItemKind];
        await Assert.That(registry.ItemKinds.Where(k => k.IsLocal).Select(k => k.Kind)).IsEquivalentTo(local);
        foreach (var kind in registry.ItemKinds.Where(k => !local.Contains(k.Kind)))
        {
            var id = kind.Kind == "approval" ? "5a3c1e00-0000-4000-8000-00000000a132" : "4150";
            await Assert.That(shell.OpenBeside(new ItemRef(kind.Kind, id))).IsNull();
            await Assert.That(shell.Panes.Notice).IsEqualTo($"Cannot open {kind.Kind}:{id}: not connected to Azure DevOps.");
        }

        await Assert.That(shell.SidePane.Count).IsEqualTo(1);
        await Assert.That(shell.OpenBeside(new ItemRef("help", "no-such-topic"))).IsNull();
        await Assert.That(shell.Panes.Notice).IsEqualTo("Cannot open help:no-such-topic: 'no-such-topic' is not a help topic id.");
    }

    [Test]
    public async Task A_connection_change_keeps_the_topics_and_closes_every_other_tab()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start();
        var workItem = shell.OpenBeside(new ItemRef("workitem", "4150"))!;
        var help = shell.OpenBeside(new ItemRef("help", "team-profile"))!;
        shell.OpenBeside(new ItemRef("pullrequest", "4760"));
        await shell.WhenIdleAsync();

        shell.ResetConnectionPages();

        await Assert.That(shell.SidePane.Tabs.Select(t => t.Tab)).IsEquivalentTo([help]);
        await Assert.That(shell.SidePane.ActiveTab).IsEqualTo(help);
        workItem.Refresh();
        await Assert.That(workItem.IsLoading).IsFalse(); // disposed
        help.Refresh();
        await help.Loaded;
        await Assert.That(help.ErrorText).IsNull(); // still alive, still reads

        // A real disconnect too: the topic stays, and opens again with no connection.
        await test.Services.Connection.DisconnectAsync();
        await Assert.That(shell.SidePane.Tabs.Select(t => t.Tab)).IsEquivalentTo([help]);
    }

    [Test]
    public async Task The_palette_lists_help_and_each_topic_and_opens_them_beside_settings_from_a_page_without_a_side_pane()
    {
        using var test = new TestServices();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(); // no connection: Connect, which has no side pane
        await Assert.That(shell.CurrentPageKey).IsEqualTo(MainWindowViewModel.ConnectPage);

        var titles = shell.BuildCommands().Select(c => c.Title).ToList();
        await Assert.That(titles).Contains("Help");
        foreach (var topic in HelpTopics.All)
        {
            await Assert.That(titles).Contains("Help: " + topic.Title);
        }

        shell.BuildCommands().Single(c => c.Title == "Help: The team profile").Run();

        await Assert.That(shell.CurrentPageKey).IsEqualTo(MainWindowViewModel.SettingsPage);
        await Assert.That(shell.ShowsSidePane).IsTrue();
        await Assert.That(shell.SidePane.ActiveTab!.Ref).IsEqualTo(new ItemRef("help", "team-profile"));

        shell.BuildCommands().Single(c => c.Title == "Help").Run();
        await Assert.That(shell.SidePane.ActiveTab!.Ref).IsEqualTo(new ItemRef("help", HelpTopics.IndexId));
        await shell.SidePane.ActiveTab.Loaded;
        await Assert.That(((HelpTopicViewModel)shell.SidePane.ActiveTab.Content).Markdown).Contains("(help:deploy-targets)");
        await Assert.That(shell.SidePane.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_link_in_a_topic_opens_the_other_topic_beside_or_goes_to_its_place()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(MainWindowViewModel.SettingsPage);
        var deploy = (HelpTopicTab)shell.OpenBeside(new ItemRef("help", "deploy-targets"))!;

        deploy.Topic.OpenLink(new Uri("help:team-profile"));
        await Assert.That(shell.SidePane.ActiveTab!.Ref).IsEqualTo(new ItemRef("help", "team-profile"));
        await Assert.That(shell.SidePane.Tabs.Select(t => t.Tab.Ref.Id)).IsEquivalentTo(["deploy-targets", "team-profile"]);

        deploy.Topic.OpenLink(new Uri("place:settings-profile-deployments"));
        var settings = (SettingsViewModel)shell.CurrentPage!;
        await Assert.That(settings.Tab).IsEqualTo(SettingsTab.Profile);
        await Assert.That(settings.Profile.IsDeploymentsForm).IsTrue();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Detail);

        // Nothing else follows a link from a topic.
        deploy.Topic.OpenLink(new Uri("https://example.com/"));
        await Assert.That(test.Launcher.Opened).IsEmpty();
    }

    [Test]
    public async Task A_place_link_that_cannot_open_its_form_says_why_in_the_footer()
    {
        // No connection: Settings › Team profile is shown, the form is not, and the footer says why.
        using (var test = new TestServices())
        {
            var shell = new MainWindowViewModel(Registry(), test.Services);
            shell.Start(MainWindowViewModel.SettingsPage);
            var topic = ((HelpTopicTab)shell.OpenBeside(new ItemRef("help", "deploy-targets"))!).Topic;

            topic.OpenLink(new Uri("place:settings-profile-deployments"));

            var settings = (SettingsViewModel)shell.CurrentPage!;
            await Assert.That(settings.Tab).IsEqualTo(SettingsTab.Profile);
            await Assert.That(settings.Profile.IsForm).IsFalse();
            await Assert.That(shell.Panes.Notice).IsEqualTo("Settings › Team profile needs a connection to Azure DevOps first: connect, then import or start a profile.");
        }

        // Connected without a profile.
        using (var test = new TestServices(SampleJson.Organisation()))
        {
            SampleConnection.Seed(test);
            test.Services.Connection.LoadSaved();
            var shell = new MainWindowViewModel(Registry(), test.Services);
            shell.Start(MainWindowViewModel.SettingsPage);
            var topic = ((HelpTopicTab)shell.OpenBeside(new ItemRef("help", "deploy-targets"))!).Topic;

            topic.OpenLink(new Uri("place:settings-profile-environments"));

            await Assert.That(((SettingsViewModel)shell.CurrentPage!).Profile.HasNoProfile).IsTrue();
            await Assert.That(shell.Panes.Notice).IsEqualTo("There is no team profile yet: import one, or start an empty one, in Settings › Team profile.");
        }
    }

    [Test]
    public async Task A_place_link_keeps_edit_as_json_open_while_its_text_does_not_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(MainWindowViewModel.SettingsPage);
        var settings = (SettingsViewModel)shell.CurrentPage!;
        settings.StartAction("profile:json");
        settings.Profile.JsonText = "{ \"deployments\": [";
        var topic = ((HelpTopicTab)shell.OpenBeside(new ItemRef("help", "deploy-targets"))!).Topic;

        topic.OpenLink(new Uri("place:settings-profile-deployments"));

        await Assert.That(settings.Profile.IsJson).IsTrue();
        await Assert.That(settings.Profile.JsonText).IsEqualTo("{ \"deployments\": [");
        await Assert.That(shell.Panes.Notice).IsEqualTo("Edit as JSON stays open: its text does not read as JSON, so the form could not show it. Fix the JSON first.");

        // Text that reads: the link opens the form (forms and the JSON view edit the same draft, so nothing is lost).
        settings.Profile.JsonText = "{ \"organizationUrl\": \"https://dev.azure.com/fabrikam-sample\" }";
        topic.OpenLink(new Uri("place:settings-profile-deployments"));
        await Assert.That(settings.Profile.IsDeploymentsForm).IsTrue();
        await Assert.That(shell.Panes.Notice).IsNull();
    }

    [Test]
    public async Task Copy_on_a_topic_copies_its_title_and_it_has_no_other_action()
    {
        using var test = new TestServices();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(MainWindowViewModel.SettingsPage);
        shell.OpenBeside(new ItemRef("help", "team-profile"));

        await Assert.That(shell.StartAction(CopyActions.IdName)).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(shell.StartAction(CopyActions.LinkName)).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Clipboard.Copied).IsEquivalentTo(["The team profile", "The team profile"]);
        await Assert.That(shell.StartAction("approve")).IsFalse();
        await Assert.That(test.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task The_question_mark_of_a_profile_section_opens_its_topic_beside_settings()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(MainWindowViewModel.SettingsPage);
        var settings = (SettingsViewModel)shell.CurrentPage!;
        settings.StartAction("tab:profile");

        var sections = settings.Profile.Summary!.Groups.SelectMany(g => g.Sections).ToList();
        await Assert.That(sections.Single(s => s.Section == ProfileSection.MergeQueue).HelpToolTip).IsEqualTo("Help: The merge queue");
        await Assert.That(sections.Single(s => s.Section == ProfileSection.Deployments).HelpToolTip)
            .IsEqualTo("Help: Deploy targets and deploying");

        settings.Profile.OpenHelp(ProfileSection.Deployments);
        await Assert.That(shell.SidePane.ActiveTab!.Ref).IsEqualTo(new ItemRef("help", "deploy-targets"));
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);

        settings.Profile.Edit(ProfileSection.Environments);
        settings.Profile.OpenFormHelp();
        await Assert.That(shell.SidePane.Count).IsEqualTo(1); // the same topic: one tab

        settings.Profile.OpenHelp(ProfileSection.Versioning); // no topic of its own: the profile's says what it is for
        await Assert.That(shell.SidePane.ActiveTab!.Ref).IsEqualTo(new ItemRef("help", "team-profile"));
    }

    [Test]
    public async Task Settings_is_a_page_without_a_list_its_focus_starts_on_the_page_and_the_list_keys_do_not_apply()
    {
        using var test = new TestServices();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(MainWindowViewModel.SettingsPage);
        var settings = (SettingsViewModel)shell.CurrentPage!;

        await Assert.That(((IPanePage)settings).HasList).IsFalse();
        await Assert.That(shell.Panes.HasList).IsFalse();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Detail);
        await Assert.That(shell.Panes.PaneName).IsEqualTo("Page");
        await Assert.That(settings.ShowsPanes).IsFalse(); // nothing beside: Settings looks as it always did
        await Assert.That(shell.StartAction("hide-list")).IsFalse();
        await Assert.That(shell.StartAction("focus:list")).IsFalse();
        await Assert.That(shell.Panes.IsListHidden).IsFalse();

        shell.OpenBeside(new ItemRef("help", "team-profile"));
        await Assert.That(settings.ShowsPanes).IsTrue();
        await Assert.That(settings.IsPaneActive).IsFalse();
        await Assert.That(shell.StartAction("hide-side")).IsTrue();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Detail); // back to the page, never to a list
        await Assert.That(settings.IsPaneActive).IsTrue();
        await Assert.That(shell.StartAction("show-side")).IsTrue();
        await Assert.That(shell.StartAction("focus:side")).IsTrue();

        // Closing the last tab gives the focus back to the page; another page with a list starts on its list again.
        shell.SidePane.CloseAll();
        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Detail);
        await Assert.That(settings.ShowsPanes).IsFalse();
        shell.NavigateTo(MainWindowViewModel.ConnectPage);
        await Assert.That(shell.Panes.HasList).IsTrue();
    }

    [Test]
    public async Task The_palette_has_no_list_commands_on_settings_and_no_view_commands_with_nothing_beside()
    {
        using var test = new TestServices();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(MainWindowViewModel.SettingsPage);

        await Assert.That(ViewTitles(shell)).IsEmpty();

        shell.OpenBeside(new ItemRef("help", "team-profile"));
        await Assert.That(ViewTitles(shell)).IsEquivalentTo(["View: focus the page", "View: hide the side pane"]);
        shell.Panes.Focus(Pane.Detail);
        await Assert.That(ViewTitles(shell)).IsEquivalentTo(["View: focus the side pane", "View: hide the side pane"]);
        shell.BuildCommands().Single(c => c.Title == "View: hide the side pane").Run();
        await Assert.That(ViewTitles(shell)).IsEquivalentTo(["View: show the side pane"]);

        // A page with a list keeps its list commands.
        shell.NavigateTo(MainWindowViewModel.ConnectPage);
        using var fixtures = new DefaultFixtures();
        using var connected = fixtures.Services();
        connected.Services.Connection.LoadSaved();
        var home = new MainWindowViewModel(Registry(), connected.Services);
        home.Start();
        await Assert.That(ViewTitles(home)).Contains("View: hide the list");
    }

    private static List<string> ViewTitles(MainWindowViewModel shell) =>
        [.. shell.BuildCommands().Select(c => c.Title).Where(t => t.StartsWith(ShellCommands.ViewCommandPrefix, StringComparison.Ordinal))];

    [Test]
    public async Task A_run_tab_beside_settings_shows_its_keys_and_no_list_toggle()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(MainWindowViewModel.SettingsPage);
        var run = shell.OpenBeside(new ItemRef("pipelinerun", "9132"))!;
        await run.Loaded;
        using var hints = new PaneFooterHints(shell.Panes) { Subject = "Settings" };

        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);
        await Assert.That(hints.SideKindKeys.Select(k => k.Keys)).Contains("R");
        await Assert.That(hints.ShowsSideKindKeys).IsTrue();
        await Assert.That(hints.ShowsLinkKeys).IsTrue();
        await Assert.That(hints.ShowsListToggle).IsFalse();
        await Assert.That(hints.ShowsSideToggle).IsTrue();

        shell.Panes.Focus(Pane.Detail);
        await Assert.That(hints.ShowsSideKindKeys).IsFalse();
        await Assert.That(hints.ShowsListToggle).IsFalse();
    }

    [Test]
    public async Task A_help_tab_names_copy_title_and_no_link_keys_in_the_footer()
    {
        using var test = new TestServices();
        var shell = new MainWindowViewModel(Registry(), test.Services);
        shell.Start(MainWindowViewModel.SettingsPage);
        shell.OpenBeside(new ItemRef("help", "team-profile"));
        using var hints = new PaneFooterHints(shell.Panes) { Subject = "Settings" };

        await Assert.That(shell.Panes.Focused).IsEqualTo(Pane.Side);
        await Assert.That(hints.ShowsLinkKeys).IsFalse();
        await Assert.That(hints.SideKindKeys).IsEquivalentTo([new FooterKey("Ctrl+C", "copy title")]);
        await Assert.That(hints.EscText).IsEqualTo("back");

        // Another tab with links shows J K links again.
        using var fixtures = new DefaultFixtures();
        using var connected = fixtures.Services();
        connected.Services.Connection.LoadSaved();
        var other = new MainWindowViewModel(Registry(), connected.Services);
        other.Start(MainWindowViewModel.SettingsPage);
        other.OpenBeside(new ItemRef("help", "team-profile"));
        other.OpenBeside(new ItemRef("workitem", "4150"));
        using var otherHints = new PaneFooterHints(other.Panes);
        await Assert.That(otherHints.ShowsLinkKeys).IsTrue();
    }

    [Test]
    public async Task The_narrow_strip_names_settings_by_the_tab_shown()
    {
        using var test = new TestServices();
        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(settings.Subject.SubjectName).IsEqualTo("Settings");
        await Assert.That(settings.Subject.Title).IsEqualTo("General");
        settings.StartAction("tab:profile");
        await Assert.That(settings.Subject.Title).IsEqualTo("Team profile");
    }

    private static FeatureRegistry Registry()
    {
        var shell = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(shell);
        return shell.Registry;
    }
}
