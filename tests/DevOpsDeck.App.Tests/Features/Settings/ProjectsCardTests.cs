using System.Text.Json;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Json;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Settings;

/// <summary>Settings › Connection, Projects (<see cref="ProjectsCard"/>) over the default fixtures' project and the other team's.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ProjectsCardTests
{
    [Test]
    public async Task Each_project_is_a_row_with_its_team_and_profile_and_the_first_shows_everything()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        using var card = new ProjectsCard(test.Services);

        await Assert.That(string.Join(", ", card.Rows.Select(r => r.Name))).IsEqualTo("Sample Project, Billing Engine");
        await Assert.That(card.Rows[1].Description).IsEqualTo("Team: Ledger. No profile");
        await Assert.That(card.Rows.All(r => r.HasChoice && r.ShowsEverything)).IsTrue();
        await Assert.That(card.Rows[0].ShowCommand.CanExecute(ProjectFollow.WhatNeedsMe)).IsFalse();
        await Assert.That(card.Rows[0].WhatNeedsMeTip).Contains("always shows everything");
        await Assert.That((card.Rows[0].ChangeCommand.CanExecute(null), card.Rows[0].RemoveCommand.CanExecute(null))).IsEqualTo((true, false));
        await Assert.That((card.Rows[1].ChangeCommand.CanExecute(null), card.Rows[1].RemoveCommand.CanExecute(null))).IsEqualTo((false, true));
    }

    [Test]
    public async Task What_needs_me_is_saved_and_in_effect_at_once_with_the_same_connection_and_row()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        using var card = new ProjectsCard(test.Services);
        using var home = new MyWorkViewModel(test.Services);
        await home.WhenLoadedAsync();
        var (row, second) = (card.Rows[1], test.Services.Connection.Projects[1]);
        await Assert.That(SprintProjects(home)).IsEqualTo("Sample Project, Billing Engine");

        row.ShowCommand.Execute(ProjectFollow.WhatNeedsMe);

        await Assert.That(card.Rows[1]).IsSameReferenceAs(row);
        await Assert.That((row.ShowsWhatNeedsMe, row.Description)).IsEqualTo((true, "Team: Ledger. No profile. Shows pull requests, approvals and runs that need you"));
        await Assert.That(test.Services.Connection.Projects[1]).IsSameReferenceAs(second);
        await Assert.That(test.Services.Settings.Current.Connection!.MoreProjects!.Single().Follow).IsEqualTo(ProjectFollow.WhatNeedsMe);
        await Assert.That(SprintProjects(home)).IsEqualTo("Sample Project");

        row.ShowCommand.Execute(ProjectFollow.Everything);
        await home.WhenLoadedAsync();
        await Assert.That(SprintProjects(home)).IsEqualTo("Sample Project, Billing Engine");
        await Assert.That(test.Services.Connection.SetFollow(test.Services.Connection.Primary!.Key, ProjectFollow.WhatNeedsMe)).IsFalse();
    }

    [Test]
    public async Task Removing_asks_names_the_edits_that_go_and_drops_only_them()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        using var card = new ProjectsCard(test.Services);
        var (first, second) = (test.Services.Connection.Projects[0], test.Services.Connection.Projects[1]);
        var edits = WorkItemEditStore.For(test.Services);
        edits.Keep(first, 4101, Edit(4101));
        edits.Keep(second, 6001, Edit(6001));

        var removing = card.Rows[1].RemoveAsync();
        var asked = test.Services.Actions.Pending!.Consequence;
        await Assert.That(asked).Contains("its stored lists");
        await Assert.That(asked).Contains("What you typed goes too: Changes to ");
        await Assert.That(asked).Contains("6001");
        await Assert.That(asked).DoesNotContain("4101");
        test.Services.Actions.Cancel();
        await removing;
        await Assert.That((card.Rows.Count, edits.Find(second, 6001) is not null)).IsEqualTo((2, true));

        removing = card.Rows[1].RemoveAsync();
        test.Services.Actions.Confirm();
        await removing;
        await Assert.That((card.Rows.Count, card.HasSeveral, card.Rows[0].HasChoice)).IsEqualTo((1, false, false));
        await Assert.That((edits.Find(first, 4101) is not null, edits.Find(second, 6001) is not null)).IsEqualTo((true, false));
    }

    [Test]
    public async Task Adding_offers_the_projects_not_worked_with_and_says_how_much_is_shown()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        await test.Services.Connection.RemoveProjectAsync(test.Services.Connection.Projects[1].Key);
        using var card = new ProjectsCard(test.Services);

        var adding = card.AddAsync();
        var dialog = test.Services.ChangeProject.Current!;
        await dialog.WhenIdleAsync();
        await Assert.That((dialog.Title, dialog.ApplyText, dialog.SelectedProject)).IsEqualTo(("Add a project", "Add", (ConnectOption?)null));
        await Assert.That(dialog.Projects.All.Select(p => p.Name)).DoesNotContain("Sample Project");
        await Assert.That(dialog.ApplyCommand.CanExecute(null)).IsFalse();

        dialog.SelectedProject = dialog.Projects.All.Single(p => p.Name == "Billing Engine");
        await dialog.WhenIdleAsync();
        await Assert.That((dialog.SelectedTeam is not null, dialog.AsksAboutProfile)).IsEqualTo((true, false));
        dialog.ShowCommand.Execute(ProjectFollow.WhatNeedsMe);
        await dialog.ApplyCommand.ExecuteAsync(null);
        await adding;

        await Assert.That(test.Services.ChangeProject.IsOpen).IsFalse();
        await Assert.That(string.Join(", ", card.Rows.Select(r => r.Name))).IsEqualTo("Sample Project, Billing Engine");
        await Assert.That(card.Rows[1].ShowsWhatNeedsMe).IsTrue();
        await Assert.That(test.Services.Connection.Primary!.Project).IsEqualTo("Sample Project");
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("Added Billing Engine");
    }

    [Test]
    public async Task With_four_projects_no_other_is_added_and_the_button_says_why()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        using var card = new ProjectsCard(test.Services);
        await Assert.That(card.AddCommand.CanExecute(null)).IsTrue();
        foreach (var name in new[] { "Third", "Fourth" })
        {
            test.Services.Connection.AddProject(SavedProject.Create(name, Guid.NewGuid(), name + " Team", Guid.NewGuid(), ProjectFollow.WhatNeedsMe, null));
        }

        await Assert.That((card.Rows.Count, card.AddCommand.CanExecute(null))).IsEqualTo((4, false));
        await Assert.That(card.AddTip).IsEqualTo("The app works with at most 4 projects. Remove one first");
        await Assert.That(await test.Services.ChangeProject.AskToAddAsync()).IsFalse();
    }

    [Test]
    public async Task Settings_Pages_names_the_project_that_refuses_and_offers_to_check_again()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var pages = new PagesViewModel(test.Services, Registry());
        var second = test.Services.Connection.Projects[1];
        test.Services.Settings.Update(s => AccessSettings.Keep(s, AccessSettings.Of(s, second.Key).WithRefused([AccessArea.Approvals], test.Time.GetUtcNow())));

        pages.Read();

        await Assert.That(pages.HasRefusals).IsTrue();
        await Assert.That(pages.RefusedText).StartsWith("Azure DevOps refused to show the approvals in Billing Engine.");
        var row = pages.Blocks.Single(b => b.IsLeftOut);
        await Assert.That((row.Key, row.HasSwitch)).IsEqualTo((HomeBlocks.Approvals, true));
        await Assert.That(row.Note).StartsWith("Left out: Azure DevOps refused to show the approvals in Billing Engine (");

        // Show anyway is for the project that refuses, and for no other.
        row.ShowAnywayNow();
        pages.Read();
        await Assert.That((row.IsLeftOut, row.IsShownAnyway)).IsEqualTo((false, true));
        var place = AccessSettings.BlockKey(HomeBlocks.Approvals);
        await Assert.That(test.Services.Access.Of(second).IsShownAnyway(place)).IsTrue();
        await Assert.That(test.Services.Access.Current.IsShownAnyway(place)).IsFalse();
    }

    private static FeatureRegistry Registry()
    {
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        return builder.Registry;
    }

    private static KeptEdit Edit(int id) => new(
        new EditedItem(JsonSerializer.Deserialize(
            $$$"""{"id":{{{id}}},"rev":2,"fields":{"System.WorkItemType":"Task","System.Title":"A"}}""", AdoJsonContext.Default.WorkItem)!),
        new EditedChanges(Title: "B"));

    private static string SprintProjects(MyWorkViewModel home) =>
        string.Join(", ", home.Groups.All.Where(g => g.Project is not null).Select(g => g.Project).Distinct());
}
