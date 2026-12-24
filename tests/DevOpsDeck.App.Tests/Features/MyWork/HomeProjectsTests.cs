using System.Net;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.MyWork;

/// <summary>My work over two projects (<see cref="HomeProject"/>, <see cref="HomeGroups"/>, <see cref="HomeProjectChoice"/>): the default fixtures' and the other team's.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class HomeProjectsTests
{
    [Test]
    public async Task Each_kind_has_one_group_with_the_rows_of_both_projects_and_one_count()
    {
        using var home = await Home.LoadedAsync();
        var page = home.Page;

        await Assert.That(string.Join(", ", page.Choices.Select(c => c.Name))).IsEqualTo("All, Sample Project, Billing Engine");
        await Assert.That(page.OneProject).IsNull();
        foreach (var title in new[] { "Waiting for my approval", "Needs my review", "Created by me", "Running", "Failed runs" })
        {
            var group = page.Groups.All.Single(g => g.Title == title);
            await Assert.That(string.Join(", ", group.Parts.Select(p => p.Project.Name))).IsEqualTo("Sample Project, Billing Engine").Because(title);
            await Assert.That(group.Count).IsEqualTo($"{group.Parts.Sum(p => p.Rows.Count)}").Because(title);
        }

        // Each sprint is one project's, also where two have the same name; the block's title stands once.
        var sprints = page.Groups.All.Where(g => g.Project is not null).ToList();
        await Assert.That(string.Join(", ", sprints.Where(s => s.Title == "Sprint 23").Select(s => s.Project))).IsEqualTo("Sample Project, Billing Engine");
        await Assert.That(page.Groups.All.Count(g => g.Heading is not null)).IsEqualTo(1);
        await Assert.That(sprints[0].Heading).IsEqualTo("My work items");
    }

    [Test]
    public async Task The_number_of_a_project_counts_approvals_reviews_and_failed_runs_and_says_so()
    {
        using var home = await Home.LoadedAsync();
        var (all, first, second) = (home.Page.Choices[0], home.Page.Choices[1], home.Page.Choices[2]);

        await Assert.That((all.Count, first.Count, second.Count)).IsEqualTo(("13", "10", "3"));
        await Assert.That(second.ToolTip).IsEqualTo("Billing Engine. Needs you: 1 approval, 1 review and 1 failed run. Alt+3 shows only this project.");
        await Assert.That(all.ToolTip).EndsWith("Alt+1 shows all your projects.");

        // A block that is off is not counted: nothing on the page would explain the number.
        home.Test.Services.Settings.Update(s => s with { Pages = s.PageOptions.WithBlock(HomeBlocks.Runs, on: false) });
        await Assert.That(second.Count).IsEqualTo("2");
    }

    [Test]
    public async Task J_and_k_walk_the_rows_as_shown_with_one_selection_over_both_projects()
    {
        using var home = await Home.LoadedAsync();
        var page = home.Page;
        var rows = page.Groups.Rows().Select(r => r.Row).ToList();
        await Assert.That(page.Selected).IsSameReferenceAs(rows[0]);

        foreach (var row in rows.Skip(1))
        {
            await Assert.That(page.MoveSelection(1)).IsSameReferenceAs(row);
            await Assert.That(page.Selected).IsSameReferenceAs(row);
            await Assert.That(page.Groups.All.SelectMany(g => g.Parts).Select(p => p.Selection).Distinct().Count(s => s.HasSelection)).IsEqualTo(1);
        }

        await Assert.That(page.MoveSelection(1)).IsSameReferenceAs(rows[^1]);
        await Assert.That(page.MoveSelection(-1)).IsSameReferenceAs(rows[^2]);
    }

    [Test]
    public async Task The_detail_pane_and_the_actions_are_of_the_selected_rows_project()
    {
        using var home = await Home.LoadedAsync();
        var page = home.Page;
        var (selection, row) = page.Groups.Rows().First(r => r.Row is PullRequestRowViewModel { Id: 6102 });
        selection.SelectRow(row);

        await Assert.That(page.Showing!.Name).IsEqualTo("Billing Engine");
        await Assert.That(page.ShowsPullRequest).IsTrue();
        await Assert.That(page.SubjectContent).IsSameReferenceAs(page.Showing.PullRequests!.Detail);
        await Assert.That(page.PullRequests!.Detail.HasSelection).IsFalse();
        await Assert.That(page.Subject!.Ref.Project).IsEqualTo(home.Second.ProjectId);
    }

    [Test]
    public async Task Choosing_a_project_shows_only_it_puts_it_in_front_and_keeps_the_other_counts()
    {
        using var home = await Home.LoadedAsync();
        var page = home.Page;
        page.OnShown();
        var second = page.Groups.All.First(g => g.Title == "Needs my review").Parts[1].Project;

        await Assert.That(page.Choose(3)).IsTrue();
        await Assert.That(page.Groups.All.SelectMany(g => g.Parts).Select(p => p.Project.Name).Distinct()).IsEquivalentTo(["Billing Engine"]);
        await Assert.That(page.Showing!.Name).IsEqualTo("Billing Engine");
        await Assert.That(page.Selected).IsSameReferenceAs(page.Groups.Rows()[0].Row);
        await Assert.That((page.Choices[2].IsSelected, page.Choices[0].IsSelected, page.Choices[1].Count)).IsEqualTo((true, false, "10"));
        await Assert.That((page.Approvals!.IsBeside, page.Showing.Approvals!.IsBeside, page.Showing.IsBeside)).IsEqualTo((true, false, false));
        await Assert.That(page.Approvals.IsPageVisible).IsTrue();

        await Assert.That(page.StartAction("only-project:all")).IsTrue();
        await Assert.That((page.Choices[0].IsSelected, page.Approvals.IsBeside, second.Approvals!.IsBeside)).IsEqualTo((true, false, true));
        await Assert.That(page.StartAction($"only-project:{home.Second.ProjectId:N}")).IsTrue();
        await Assert.That(page.Choices[2].IsSelected).IsTrue();
        await Assert.That(page.StartAction("only-project:3") || page.Choose(4) || page.Choose(0)).IsFalse();
    }

    [Test]
    public async Task A_project_that_shows_what_needs_me_has_no_work_items_and_reads_none()
    {
        using var home = await Home.LoadedAsync(ProjectFollow.WhatNeedsMe);

        await Assert.That(string.Join(", ", home.Page.Groups.All.Where(g => g.Project is not null).Select(g => g.Project).Distinct())).IsEqualTo("Sample Project");
        await Assert.That(home.Page.Groups.All.Single(g => g.Title == "Needs my review").Parts.Count).IsEqualTo(2);
        await Assert.That(home.Two.SecondCapture.Sent.Any(r => r.Uri.Contains("/wit/", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task What_one_project_refuses_is_left_out_for_it_alone_and_the_line_names_it()
    {
        using var home = await Home.LoadedAsync();
        var settings = home.Test.Services.Settings;
        settings.Update(s => AccessSettings.Keep(s, AccessSettings.Of(s, home.Second.Key).WithRefused([AccessArea.PullRequests], home.Test.Time.GetUtcNow())));

        await Assert.That(home.Page.PullRequests).IsNotNull();
        await Assert.That(home.Page.Groups.All.Single(g => g.Title == "Needs my review").Parts.Select(p => p.Project.Name)).IsEquivalentTo(["Sample Project"]);
        await Assert.That(home.Page.Groups.All.Single(g => g.Title == "Failed runs").Parts.Count).IsEqualTo(2);
        await Assert.That(home.Page.Choices[2].Count).IsEqualTo("2");
        await Assert.That(AccessSettings.Of(settings.Current).Areas).IsEmpty();

        // It can be read again: the block comes back, and nothing is kept for the project.
        await home.Test.Services.Access.CheckAsync();
        await home.Page.WhenLoadedAsync();
        await Assert.That(home.Page.Groups.All.Single(g => g.Title == "Needs my review").Parts.Count).IsEqualTo(2);
        await Assert.That(AccessSettings.Of(settings.Current, home.Second.Key).Areas).IsEmpty();
    }

    [Test]
    public async Task A_project_whose_lists_were_never_read_says_so_and_never_looks_empty()
    {
        using var home = new Home(ProjectFollow.Everything);
        var page = home.Page;

        // Nothing is read yet at all: no "Nothing waits for your review.", and no number.
        var texts = page.Groups.All.SelectMany(g => g.Notes).ToList();
        await Assert.That(texts.Select(n => n.Text)).DoesNotContain("Nothing waits for your review.");
        await Assert.That(texts.Single(n => n.Project == "Billing Engine" && n.Text.StartsWith("Pull requests: ", StringComparison.Ordinal)).IsError).IsFalse();
        await Assert.That((page.Choices[2].Count, page.Choices[2].ToolTip)).IsEqualTo(("…", "Billing Engine. Not read yet. Alt+3 shows only this project."));
        await Assert.That(page.Groups.All.Single(g => g.Title == "Needs my review").Count).IsNull();

        await page.WhenLoadedAsync();
        await Assert.That(page.Groups.All.SelectMany(g => g.Notes).Where(n => n.Project == "Billing Engine").Select(n => n.Text)).IsEmpty();
    }

    [Test]
    public async Task A_projects_failure_is_said_with_its_name_and_the_others_rows_stay()
    {
        using var home = await Home.LoadedAsync();
        home.Two.SecondCapture.Status = (_, uri) => uri.Contains("/_apis/git/pullrequests", StringComparison.Ordinal) ? HttpStatusCode.BadGateway : null;
        home.Page.Refresh();
        await home.Test.Sync.WhenSettledAsync();

        var note = home.Page.Groups.All.SelectMany(g => g.Notes).Single(n => n.IsError);
        await Assert.That(note.Project).IsEqualTo("Billing Engine");
        await Assert.That(home.Page.Groups.All.Single(g => g.Title == "Needs my review").Parts.Count).IsEqualTo(2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task The_number_is_never_told_as_whole_when_a_list_failed_or_is_refused(bool nothingElse)
    {
        using var home = new Home(ProjectFollow.Everything);
        home.Two.SecondCapture.Status = (_, uri) => uri.Contains("/_apis/pipelines/approvals", StringComparison.Ordinal)
            || (nothingElse && (uri.Contains("/_apis/git/pullrequests", StringComparison.Ordinal) || uri.Contains("/_apis/build/builds", StringComparison.Ordinal))) ? HttpStatusCode.BadGateway : null;
        await home.Page.WhenLoadedAsync();
        var (all, first, second) = (home.Page.Choices[0], home.Page.Choices[1], home.Page.Choices[2]);

        await Assert.That((all.IsIncomplete, first.IsIncomplete, second.IsIncomplete)).IsEqualTo((true, false, true));
        await Assert.That((all.Count, second.Count)).IsEqualTo(nothingElse ? ("10", "") : ("12", "2"));
        await Assert.That(second.ToolTip).IsEqualTo(nothingElse
            ? "Billing Engine. Approvals, pull requests and pipeline runs of Billing Engine could not be read. Alt+3 shows only this project."
            : "Billing Engine. Needs you: 1 review and 1 failed run. Approvals of Billing Engine could not be read. Alt+3 shows only this project.");
        await Assert.That(all.ToolTip).Contains(" of Billing Engine could not be read. Alt+1 ");

        // Read again: nothing is missing.
        home.Two.SecondCapture.Status = null;
        home.Page.Refresh();
        await home.Test.Sync.WhenSettledAsync();
        await Assert.That((all.Count, all.IsIncomplete, second.IsIncomplete)).IsEqualTo(("13", false, false));

        // Refused: said, though no list of it is on the page.
        home.Test.Services.Settings.Update(s => AccessSettings.Keep(s, AccessSettings.Of(s, home.Second.Key).WithRefused(
            nothingElse ? AccessArea.All : [AccessArea.Approvals], home.Test.Time.GetUtcNow())));
        await Assert.That((all.IsIncomplete, first.IsIncomplete, second.IsIncomplete)).IsEqualTo((true, false, true));
        await Assert.That(second.ToolTip).IsEqualTo(nothingElse
            ? "Billing Engine. You have no access to the approvals, pull requests and pipeline runs of Billing Engine. Alt+3 shows only this project."
            : "Billing Engine. Needs you: 1 review and 1 failed run. You have no access to the approvals of Billing Engine. Alt+3 shows only this project.");
    }

    [Test]
    public async Task A_choice_ends_with_the_last_other_project_and_when_one_is_added()
    {
        using var home = await Home.LoadedAsync();
        var (page, connection) = (home.Page, home.Test.Services.Connection);
        var saved = home.Test.Services.Settings.Current.Connection!.MoreProjects!.Single();

        // The first one chosen, then the only other removed: no row is left to undo the choice with.
        page.Choose(2);
        await connection.RemoveProjectAsync(home.Second.Key);
        connection.AddProject(saved);
        await page.WhenLoadedAsync();
        await Assert.That((page.Choices[0].IsSelected, page.Choices[1].IsSelected)).IsEqualTo((true, false));
        await Assert.That(page.Groups.All.SelectMany(g => g.Parts).Select(p => p.Project.Name)).Contains("Billing Engine");

        // One added while another is chosen shows too.
        page.Choose(3);
        connection.AddProject(saved with { Project = "Third Sample", ProjectId = Guid.NewGuid() });
        await Assert.That((page.Choices.Count, page.Choices[0].IsSelected)).IsEqualTo((4, true));
    }

    [Test]
    public async Task With_only_work_items_on_a_project_of_what_needs_me_says_so_and_not_that_it_was_refused()
    {
        using var home = await Home.LoadedAsync(ProjectFollow.WhatNeedsMe);
        var page = home.Page;
        home.Test.Services.Settings.Update(s => s with
        {
            Pages = s.PageOptions.WithBlock(HomeBlocks.Approvals, on: false).WithBlock(HomeBlocks.PullRequests, on: false).WithBlock(HomeBlocks.Runs, on: false),
        });
        await Assert.That((page.OnlyWhatNeedsMeText, page.AllLeftOut)).IsEqualTo(((string?)null, false));

        List<string?> raised = [];
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        page.Choose(3);
        await Assert.That((page.OnlyWhatNeedsMeText, page.AllLeftOut)).IsEqualTo(("Billing Engine shows only what needs you, so your work items there are not shown.", false));
        await Assert.That(raised).Contains(nameof(page.OnlyWhatNeedsMeText));

        page.ShowEverythingCommand.Execute(null);
        await page.WhenLoadedAsync();
        await Assert.That(page.OnlyWhatNeedsMeText).IsNull();
        await Assert.That((home.Second.Follow, page.Choices[2].IsSelected, page.Groups.All.Any(g => g.Project == "Billing Engine"))).IsEqualTo((ProjectFollow.Everything, true, true));

        // Refused is still said as that.
        home.Test.Services.Settings.Update(s => AccessSettings.Keep(s, AccessSettings.Of(s, home.Second.Key).WithRefused([AccessArea.WorkItems], home.Test.Time.GetUtcNow())));
        await Assert.That((page.OnlyWhatNeedsMeText, page.AllLeftOut)).IsEqualTo(((string?)null, true));
    }

    [Test]
    public async Task Removing_the_other_project_gives_the_page_of_one_and_adding_it_brings_it_back()
    {
        using var home = await Home.LoadedAsync();
        var page = home.Page;
        var saved = home.Test.Services.Settings.Current.Connection!.MoreProjects!.Single();
        var approvals = page.Approvals;
        page.Choose(3);

        await home.Test.Services.Connection.RemoveProjectAsync(home.Second.Key);
        await Assert.That((page.HasSeveralProjects, page.Choices.Count, page.Groups.All.Count)).IsEqualTo((false, 0, 0));
        await Assert.That(page.OneProject).IsSameReferenceAs(page);
        await Assert.That(page.Approvals).IsSameReferenceAs(approvals);
        await Assert.That(page.Approvals!.IsBeside).IsFalse();
        await Assert.That(page.Selected).IsNotNull();

        home.Test.Services.Connection.AddProject(saved);
        await page.WhenLoadedAsync();
        await Assert.That(page.Choices.Count).IsEqualTo(3);
        await Assert.That(page.Choices[2].Count).IsEqualTo("3");
        await Assert.That(page.Approvals).IsSameReferenceAs(approvals);
    }

    private sealed class Home : IDisposable
    {
        public Home(ProjectFollow follow)
        {
            Test = Two.Services(follow: follow);
            Page = new MyWorkViewModel(Test.Services);
        }

        public TwoProjects Two { get; } = new();

        public TestServices Test { get; }

        public MyWorkViewModel Page { get; }

        public ActiveConnection Second => Test.Services.Connection.Projects[1];

        public static async Task<Home> LoadedAsync(ProjectFollow follow = ProjectFollow.Everything)
        {
            var home = new Home(follow);
            await home.Page.WhenLoadedAsync();
            return home;
        }

        public void Dispose()
        {
            Page.Dispose();
            Test.Dispose();
            Two.Dispose();
        }
    }
}
