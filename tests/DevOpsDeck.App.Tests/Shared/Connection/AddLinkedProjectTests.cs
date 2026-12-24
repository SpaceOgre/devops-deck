using System.Net;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>
/// A link to an item of a project the app does not work with: it opens in the browser, is never read here, and the notice
/// offers to add its project, after which it opens beside.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class AddLinkedProjectTests
{
    private const string Organisation = "https://dev.azure.com/fabrikam-sample/";
    private const string PullRequest = Organisation + "Billing%20Engine/_git/ledger/pullrequest/6101";
    private const string BillingId = "5a3c1e00-0000-4000-8000-000000000112";

    private sealed class Setup : IDisposable
    {
        public Setup()
        {
            Test = Two.Services();
            Test.Services.Settings.Update(s => s with { Connection = s.Connection! with { MoreProjects = null } });
            Service.LoadSaved();
            var builder = new ShellBuilder();
            DevOpsDeck.App.Shell.Features.RegisterAll(builder);
            Shell = new MainWindowViewModel(builder.Registry, Test.Services);
            Shell.Start("pullrequests");
            Palette = new PaletteItems(builder.Registry, new FeatureContext(Test.Services, Shell));
        }

        public TwoProjects Two { get; } = new();

        public TestServices Test { get; }

        public MainWindowViewModel Shell { get; }

        public PaletteItems Palette { get; }

        public ConnectionService Service => Test.Services.Connection;

        public ActionPipeline Actions => Test.Services.Actions;

        public async Task OpenAsync(string address)
        {
            await Assert.That(Palette.Open(Palette.Recognise(address).Single(), inBrowser: false)).IsTrue();
            await Actions.LastRun;
            await SettleAsync();
        }

        public async Task PressAsync()
        {
            Actions.RunFollowUp();
            await Test.Services.LinkedProjects.Running;
            await SettleAsync();
        }

        public async Task SettleAsync()
        {
            await Shell.WhenIdleAsync();
            await Test.Sync.WhenSettledAsync();
        }

        public void Dispose()
        {
            Test.Dispose();
            Two.Dispose();
        }
    }

    [Test]
    public async Task The_notice_adds_the_project_then_the_link_opens_beside_and_undo_takes_it_back()
    {
        using var setup = new Setup();
        await setup.SettleAsync();
        await setup.OpenAsync(PullRequest);

        await Assert.That(setup.Test.Launcher.Opened.Single().AbsoluteUri).IsEqualTo(PullRequest);
        await Assert.That(setup.Shell.SidePane.Tabs).IsEmpty();
        await Assert.That(setup.Two.SecondCapture.Sent).IsEmpty();
        await Assert.That(setup.Actions.LastResult!.Message).IsEqualTo("Opened !6101 in the browser. It is in “Billing Engine”, which the app does not work with.");
        await Assert.That(setup.Actions.LastResult.FollowUp!.Label).IsEqualTo("Add this project");
        await Assert.That(setup.Actions.PendingUndo).IsNull();

        await setup.PressAsync();

        await Assert.That(setup.Actions.LastResult!.Message).IsEqualTo("Added Billing Engine, with the team Ledger. My work shows it, and a link to one of its items opens here. Change or remove it in Settings › Connection.");
        var saved = setup.Test.Services.Settings.Current.Connection!.MoreProjects!.Single();
        await Assert.That((saved.Project, saved.Team, saved.Follow)).IsEqualTo(("Billing Engine", "Ledger", ProjectFollow.WhatNeedsMe));
        var added = setup.Service.Projects[1];

        // Adding clears the notice's page: the link opens beside now, through its own project, and not in the browser.
        await Assert.That(setup.Palette.Open(setup.Palette.Recognise(PullRequest).Single(), inBrowser: false)).IsTrue();
        await setup.SettleAsync();
        var tab = setup.Shell.SidePane.Tabs.Single().Tab;
        await Assert.That(tab.Connection).IsSameReferenceAs(added);
        await Assert.That(tab.ErrorText).IsNull();
        await Assert.That(setup.Test.Launcher.Opened.Count).IsEqualTo(1);

        await setup.PressAsync();

        await Assert.That(setup.Service.Projects.Count).IsEqualTo(1);
        await Assert.That(setup.Test.Services.Settings.Current.Connection!.MoreProjects).IsNull();
        await Assert.That(setup.Shell.SidePane.Tabs).IsEmpty();
        await Assert.That(setup.Actions.LastResult!.Message).IsEqualTo("Billing Engine is no longer one of your projects here.");
    }

    [Test]
    [Arguments("Billing%20Engine/_workitems/edit/60", "Opened #60 in the browser. It is in “Billing Engine”, which the app does not work with.")]
    [Arguments("billing%20engine/_build/results?buildId=7201", "Opened run 7201 in the browser. It is in “billing engine”, which the app does not work with.")]
    [Arguments(BillingId + "/_git/ledger/pullrequest/6101", "Opened !6101 in the browser. It is in another project of fabrikam-sample, which the app does not work with.")]
    public async Task Each_kind_of_item_and_a_project_named_by_its_id_can_be_added(string path, string notice)
    {
        using var setup = new Setup();
        await setup.OpenAsync(Organisation + path);
        await Assert.That(setup.Actions.LastResult!.Message).IsEqualTo(notice);

        await setup.PressAsync();

        await Assert.That(setup.Service.Projects.Select(p => p.Project)).IsEquivalentTo(["Sample Project", "Billing Engine"]);
    }

    [Test]
    public async Task Undo_of_adding_a_project_that_is_the_first_one_now_removes_nothing_and_says_so()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var connection = test.Services.Connection;
        await connection.RemoveProjectAsync(two.Second.Key);
        var (project, team) = (new ConnectOption(two.Second.ProjectId, two.Second.Project), new ConnectOption(two.Second.TeamId, two.Second.Team));
        await Assert.That(test.Services.LinkedProjects.Add(project, team, ProjectFollow.Everything)).IsTrue();
        var undo = test.Services.Actions.PendingUndo!;
        await Assert.That(await test.Services.Switcher.SwitchAsync(project, team, keepProfile: true)).IsTrue();
        await Assert.That(connection.Primary!.Project).IsEqualTo("Billing Engine");

        undo.Run();
        await test.Services.LinkedProjects.Running;

        await Assert.That(string.Join(", ", connection.Projects.Select(p => p.Project))).IsEqualTo("Billing Engine, Sample Project");
        await Assert.That((test.Services.Actions.LastResult!.Succeeded, test.Services.Actions.LastResult.Message))
            .IsEqualTo((false, "Billing Engine was not removed: it is your first project now. Settings › Connection changes which one is."));
    }

    // Nothing the app could show even with the project added, or nothing of this organisation.
    [Test]
    [Arguments(Organisation + "Billing%20Engine/_git/ledger/commit/0123456789abcdef")]
    [Arguments(Organisation + "Billing%20Engine/_build?definitionId=71")]
    [Arguments(Organisation + "Billing%20Engine/_dashboards")]
    [Arguments("https://dev.azure.com/another-sample/Billing%20Engine/_git/ledger/pullrequest/6101")]
    [Arguments("https://dev.azure.com.example.test/fabrikam-sample/Billing%20Engine/_git/ledger/pullrequest/6101")]
    public async Task Any_other_page_opens_without_a_notice(string address)
    {
        using var setup = new Setup();
        await setup.OpenAsync(address);

        await Assert.That(setup.Test.Launcher.Opened.Count).IsEqualTo(1);
        await Assert.That(setup.Actions.LastResult).IsNull();
    }

    [Test]
    public async Task A_link_in_a_work_items_text_offers_it_too()
    {
        using var setup = new Setup();
        setup.Shell.OpenBeside(WorkItemItemTab.RefOf(4110));
        await setup.SettleAsync();
        var tab = (WorkItemItemTab)setup.Shell.SidePane.Tabs.Single().Tab;

        tab.Detail.OpenLinkCommand.Execute(new Uri(PullRequest));
        await tab.Detail.OpenLinkCommand.ExecutionTask!;

        await Assert.That(setup.Test.Launcher.Opened.Single().AbsoluteUri).IsEqualTo(PullRequest);
        await Assert.That(setup.Actions.LastResult!.FollowUp!.Label).IsEqualTo(AddLinkedProject.Label);
    }

    [Test]
    public async Task With_as_many_projects_as_it_can_hold_the_notice_offers_nothing()
    {
        using var setup = new Setup();
        for (var n = 1; n < ConnectionService.MaxProjects; n++)
        {
            await Assert.That(setup.Service.AddProject(new SavedProject($"P{n}", Guid.Parse($"5a3c1e00-0000-4000-8000-00000000090{n}"), "Team", Guid.NewGuid()))).IsNotNull();
        }

        await setup.OpenAsync(PullRequest);

        await Assert.That(setup.Actions.LastResult!.Message).EndsWith("It is in “Billing Engine”, which the app does not work with.");
        await Assert.That(setup.Actions.LastResult.FollowUp).IsNull();
    }

    [Test]
    [Arguments("missing", "The project was not added: it was not found in fabrikam-sample, or the token cannot see it.")]
    [Arguments("refused", "The project was not added. ")]
    [Arguments("teams refused", "The project was not added. ")]
    public async Task A_project_that_cannot_be_added_changes_nothing_and_says_why(string what, string why)
    {
        using var setup = new Setup();
        await setup.OpenAsync(what == "missing" ? PullRequest.Replace("Billing", "Unknown", StringComparison.Ordinal) : PullRequest);
        setup.Two.Fixtures.Capture.Status = (_, uri) => what == "refused" && uri.Contains("/_apis/projects", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        setup.Two.SecondCapture.Status = (_, uri) => what == "teams refused" && uri.Contains("/teams", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        var before = setup.Service.Projects.Count;
        await setup.PressAsync();

        await Assert.That(setup.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(setup.Actions.LastResult.Message).StartsWith(why);
        await Assert.That(setup.Service.Projects.Count).IsEqualTo(before);
    }

    // The notice is still there after a change of connection: the other organisation may have a project of that name.
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Connected_elsewhere_or_not_at_all_meanwhile_nothing_is_added(bool elsewhere)
    {
        using var setup = new Setup();
        await setup.OpenAsync(PullRequest);
        var offer = setup.Actions.LastResult!.FollowUp!;
        if (elsewhere)
        {
            var other = AdoOrganization.Parse("https://dev.azure.com/another-sample/");
            setup.Test.Secrets.Write(ConnectionService.SecretKey(other), FixtureMode.Token);
            setup.Test.Services.Settings.Update(s => s with { Connection = s.Connection! with { OrganizationUrl = other.BaseUri.AbsoluteUri } });
            await Assert.That(setup.Service.LoadSaved()).IsTrue();
        }
        else
        {
            await setup.Service.DisconnectAsync();
        }

        offer.Run();
        await setup.Test.Services.LinkedProjects.Running;

        await Assert.That(setup.Actions.LastResult!.Message).IsEqualTo("The project was not added: the app is not connected to fabrikam-sample any more.");
        await Assert.That(setup.Service.Projects.Count).IsEqualTo(elsewhere ? 1 : 0);
    }

    [Test]
    public async Task Pressed_twice_the_project_is_added_once_and_its_undo_stays()
    {
        using var setup = new Setup();
        await setup.OpenAsync(PullRequest);
        var offer = setup.Actions.LastResult!.FollowUp!;

        offer.Run();
        offer.Run();
        await setup.Test.Services.LinkedProjects.Running;

        await Assert.That(setup.Service.Projects.Count).IsEqualTo(2);
        await Assert.That(setup.Actions.LastResult!.Message).StartsWith("Added Billing Engine");
        await Assert.That(setup.Actions.PendingUndos.Count).IsEqualTo(1);

        setup.Actions.DismissResult();
        offer.Run();
        await setup.Test.Services.LinkedProjects.Running;
        await Assert.That(setup.Actions.LastResult!.Message).IsEqualTo("Billing Engine is one of your projects here already.");
    }

    [Test]
    public async Task While_the_projects_are_read_it_says_that_it_adds()
    {
        using var setup = new Setup();
        await setup.OpenAsync(PullRequest);
        var said = new List<string?>();
        setup.Actions.Pages.PropertyChanged += (_, _) => said.Add(setup.Actions.Pages.Doing);

        await setup.PressAsync();

        await Assert.That(said).IsEquivalentTo(new string?[] { "Adding “Billing Engine”…", null });
    }

    [Test]
    public async Task The_palette_removes_an_added_project_after_asking_and_never_the_first()
    {
        using var setup = new Setup();
        const string title = "Remove Billing Engine from this app";
        IReadOnlyList<PaletteCommand> Commands() => [.. setup.Shell.BuildCommands().Where(c => c.Title.StartsWith("Remove ", StringComparison.Ordinal))];
        await Assert.That(Commands()).IsEmpty();
        await setup.OpenAsync(PullRequest);
        await setup.PressAsync();
        setup.Actions.DismissResult();
        await Assert.That(Commands().Select(c => c.Title)).IsEquivalentTo([title]);

        Commands().Single().Run();
        var asked = await setup.Actions.WhenConfirmingAsync();
        await Assert.That(asked.Title).IsEqualTo(title + "?");
        await Assert.That(asked.Consequence).Contains("Nothing changes in Azure DevOps").And.Contains("Your draft comments stay.").And.DoesNotContain("team profile");
        setup.Actions.Cancel();
        await setup.Actions.LastRun;
        await Assert.That(setup.Service.Projects.Count).IsEqualTo(2);

        Commands().Single().Run();
        await setup.Actions.WhenConfirmingAsync();
        setup.Actions.Confirm();
        await setup.Actions.LastRun;
        await setup.SettleAsync();

        await Assert.That(setup.Service.Projects.Select(p => p.Project)).IsEquivalentTo(["Sample Project"]);
        await Assert.That(setup.Test.Services.Settings.Current.Connection!.MoreProjects).IsNull();
        await Assert.That(setup.Actions.LastResult!.Message).IsEqualTo("Billing Engine is no longer one of your projects here.");
        await Assert.That(Commands()).IsEmpty();
        await Assert.That(setup.Test.Secrets.Read(ConnectionService.SecretKey(setup.Service.Primary!.Organization))).IsNotNull();
    }

    // The link has the new name; what the app saved has the old one.
    [Test]
    public async Task A_project_renamed_since_it_was_added_is_said_to_be_so()
    {
        using var setup = new Setup();
        setup.Service.AddProject(TwoProjects.Saved(setup.Two.Second) with { Project = "Ledger Books" });
        await setup.OpenAsync(PullRequest);

        await setup.PressAsync();

        await Assert.That(setup.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(setup.Actions.LastResult.Message).IsEqualTo(
            "Billing Engine is your project Ledger Books, renamed in Azure DevOps since. To use its new name here, remove it in Settings › Connection, then add it again.");
    }

    [Test]
    [Arguments("Billing Engine", "“Billing Engine”")]
    [Arguments("Two\r\n\u2028 lines\t here ", "“Two lines here”")]
    [Arguments("a\u202Eb\u200B\u0007c", "“abc”")]
    [Arguments("It”. Your token is “gone\"", "“It'. Your token is 'gone'”")]
    [Arguments("\u202E\u200B", null)]
    [Arguments(BillingId, null)]
    public async Task A_name_out_of_an_address_is_one_quoted_line(string name, string? shown) =>
        await Assert.That(AddLinkedProject.Quoted(name)).IsEqualTo(shown);

    [Test]
    public async Task A_name_longer_than_one_can_be_is_cut()
    {
        await Assert.That(AddLinkedProject.Quoted(new string('x', 64))).IsEqualTo($"“{new string('x', 64)}”");
        await Assert.That(AddLinkedProject.Quoted(new string('x', 65))).IsEqualTo($"“{new string('x', 64)}…”");
        await Assert.That(AddLinkedProject.Quoted(new string('x', 63) + "😀😀")).IsEqualTo($"“{new string('x', 63)}…”");
    }

    [Test]
    public async Task An_undo_still_offered_is_kept_by_a_link_and_by_the_adding_and_an_open_palette_stays()
    {
        using var setup = new Setup();
        await setup.OpenAsync(PullRequest);
        var offer = setup.Actions.LastResult!.FollowUp!;
        var undone = 0;
        setup.Actions.ReportLocal("Hidden.", () => undone++);

        await setup.OpenAsync(PullRequest);
        await Assert.That(setup.Test.Launcher.Opened.Count).IsEqualTo(2);
        await Assert.That(setup.Actions.LastResult!.Message).IsEqualTo("Hidden.");

        setup.Shell.Palette.Open([]);
        offer.Run();
        await setup.Test.Services.LinkedProjects.Running;
        await Assert.That(setup.Shell.Palette.IsOpen).IsTrue();
        await Assert.That(setup.Actions.PendingUndos.Select(u => u.Label)).IsEquivalentTo(["Undo adding Billing Engine", "Undo"]);

        setup.Actions.RunUndo(setup.Actions.PendingUndos[1]);
        await Assert.That(undone).IsEqualTo(1);
        await Assert.That(setup.Actions.PendingUndos.Single().Label).IsEqualTo("Undo adding Billing Engine");
    }

    [Test]
    public async Task An_open_dialog_does_not_keep_a_link_from_the_browser()
    {
        using var setup = new Setup();
        var asking = setup.Actions.RunAsync(ActionRequest.ForQuestion("Which?", "One of them.", "Invented", "This one"));

        await setup.Actions.Pages.OpenAsync(new Uri(PullRequest), setup.Test.Launcher.OpenAsync);

        await Assert.That(setup.Test.Launcher.Opened.Count).IsEqualTo(1);
        await Assert.That(setup.Actions.IsConfirming).IsTrue();
        await Assert.That(setup.Actions.LastResult).IsNull();
        setup.Actions.Cancel();
        await asking;
    }
}
