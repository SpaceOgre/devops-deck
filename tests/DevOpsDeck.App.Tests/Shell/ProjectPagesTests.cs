using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>The pages that show one project at a time, with several: the row, its keys, and the place kept in each project.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ProjectPagesTests
{
    private static readonly string[] _pages = ["sprints", "releases", "deployments", "mergequeue", "pipelines", "pullrequests", "wiki"];

    // The pages that also show all projects together.
    private static readonly string[] _pagesOfAll = ["pipelines", "pullrequests"];

    [Test]
    public async Task With_one_project_there_is_no_row_no_key_no_command_and_nothing_is_kept()
    {
        using var app = new CopiedProjects(1);
        app.Shell.Start();
        foreach (var page in _pages)
        {
            await app.OpenAsync(page);
            await Assert.That((app.Page.ProjectChoices, app.Page.ChooseProject(1), app.Page.ChooseProject(2))).IsEqualTo((0, false, false)).Because(page);
            await Assert.That(app.Shell.Panes.Projects.Choices).IsEmpty().Because(page);
            await Assert.That(app.Shell.BuildCommands().Any(c => c.Title is "Show all projects" or "Show Sample Project")).IsFalse().Because(page);
        }

        await Assert.That(app.Test.Services.Settings.Current.ShownProject).IsNull();
    }

    [Test]
    public async Task A_project_has_the_same_key_on_every_page_and_All_is_the_first_where_a_page_has_it()
    {
        using var app = new CopiedProjects(4);
        app.Shell.Start();
        await app.SettleAsync();
        var home = ((MyWorkViewModel)app.Shell.CurrentPage!).Choices.Select(c => $"{c.Name} {c.Shortcut}").ToList();
        await Assert.That(home).IsEquivalentTo(["All Alt+1", "Sample Project Alt+2", "Copy 2 Alt+3", "Copy 3 Alt+4", "Copy 4 Alt+5"]);

        foreach (var page in _pages)
        {
            await app.OpenAsync(page);
            var hasAll = _pagesOfAll.Contains(page);
            await Assert.That(app.Page.Projects!.Choices.Select(c => $"{c.Name} {c.Shortcut}")).IsEquivalentTo(hasAll ? home : home.Skip(1), CollectionOrdering.Matching).Because(page);
            await Assert.That(app.Marked).IsEqualTo("Sample Project").Because(page);

            await Assert.That(app.Page.ChooseProject(1)).IsTrue().Because(page);
            await Assert.That(app.Shell.Panes.Notice?.EndsWith("shows one project at a time: Alt+2 to Alt+5 choose which.", StringComparison.Ordinal) == true).IsEqualTo(!hasAll).Because(page);
            await Assert.That((app.Shell.CurrentPageKey, app.Marked)).IsEqualTo((page, hasAll ? "All" : "Sample Project"));

            await Assert.That(app.Page.ChooseProject(5)).IsTrue().Because(page);
            await Assert.That((app.Shell.CurrentPageKey, app.Marked)).IsEqualTo((page, "Copy 4"));
            await Assert.That(app.Page.ChooseProject(6)).IsFalse().Because(page);
        }
    }

    [Test]
    public async Task Where_you_were_in_a_project_is_there_when_it_is_shown_again()
    {
        using var app = new CopiedProjects();
        app.Shell.Start();
        await app.OpenAsync("sprints");
        var first = (SprintsViewModel)app.Shell.CurrentPage!;
        await Assert.That(first.StartAction("view:backlog")).IsTrue();
        await app.SettleAsync();
        first.MoveSelection(1);
        first.MoveSelection(1);
        var row = first.Backlog.Detail.Selected!.Id;
        first.Backlog.Text = "invoice";

        await app.OpenAsync("sprints", 2);
        var second = (SprintsViewModel)app.Shell.CurrentPage!;
        await Assert.That(ReferenceEquals(first, second)).IsFalse();
        await Assert.That(second.Backlog.Text ?? string.Empty).IsEqualTo(string.Empty);
        await app.SettleAsync();
        second.MoveSelection(1);
        var other = second.Backlog.Detail.Selected!.Id;
        await Assert.That(other).IsNotEqualTo(row);

        await Assert.That(app.Page.ChooseProject(2)).IsTrue();
        await Assert.That(app.Shell.CurrentPage).IsSameReferenceAs(first);
        await Assert.That((first.IsBacklogView, first.Backlog.Text)).IsEqualTo((true, "invoice"));
        await app.OpenAsync("sprints", 2);
        await Assert.That(app.Shell.CurrentPage).IsSameReferenceAs(second);
        await Assert.That((second.IsBacklogView, second.Backlog.Detail.Selected!.Id)).IsEqualTo((true, other));
    }

    [Test]
    public async Task A_plan_is_its_projects_own_though_the_numbers_are_the_same()
    {
        using var app = new CopiedProjects();
        app.Shell.Start();
        await app.OpenAsync("sprints");
        var first = (SprintsViewModel)app.Shell.CurrentPage!;
        await Assert.That(app.Shell.StartAction("view:plan")).IsTrue();
        await app.SettleAsync();
        await Assert.That(app.Shell.StartAction("select-work-item")).IsTrue();
        var story = first.Plan.Selected!.Id;
        await Assert.That(app.Shell.StartAction("plan-move")).IsTrue();
        string? Planned(ActiveConnection project) => app.Test.Services.Drafts.Select(d => d.PlannedFor(project, story)).FirstOrDefault(p => p is not null);

        await app.OpenAsync("sprints", 2);
        var second = (SprintsViewModel)app.Shell.CurrentPage!;
        await Assert.That(app.Shell.StartAction("view:plan")).IsTrue();
        await app.SettleAsync();
        await Assert.That((first.Plan.Draft.Count, second.Plan.Draft.Count)).IsEqualTo((1, 0));
        await Assert.That(Planned(app.Projects[0])).StartsWith("moving to ");
        await Assert.That(Planned(app.Projects[1])).IsNull();
        await Assert.That(UnsentDrafts.Of(app.Test.Services.Drafts).Unsent).IsEqualTo("Sample Project: 1 story moved, nothing sent yet");
    }

    [Test]
    public async Task The_action_for_a_screenshot_chooses_on_every_page()
    {
        using var app = new CopiedProjects(3);
        app.Shell.Start("sprints");
        foreach (var (action, project) in new[] { ("only-project:2", "Copy 2"), ($"only-project:{ProjectCopies.Id(3)}", "Copy 3"), ("only-project:1", "Sample Project") })
        {
            await Assert.That(app.Shell.StartAction(action)).IsTrue().Because(action);
            await Assert.That(app.Marked).IsEqualTo(project);
        }

        await Assert.That(app.Shell.StartAction("only-project:4")).IsFalse();
        await Assert.That(app.Shell.StartAction($"only-project:{Guid.Empty}")).IsFalse();
        await app.SettleAsync();
    }

    [Test]
    public async Task Another_page_and_the_next_start_show_the_same_project()
    {
        using var app = new CopiedProjects();
        app.Shell.Start();
        await app.OpenAsync("sprints");
        await Assert.That(app.Page.ChooseProject(3)).IsTrue();
        app.Shell.NavigateTo("deployments");
        await Assert.That(app.Marked).IsEqualTo("Copy 2");
        var kept = app.Test.Services.Settings.Current.ShownProject;
        await Assert.That(kept).IsEqualTo(ProjectCopies.Id(2));

        using var again = new CopiedProjects(settings: s => s with { ShownProject = kept });
        again.Shell.Start("sprints");
        await Assert.That(again.Marked).IsEqualTo("Copy 2");

        // The first is kept by its own id too: it is a choice.
        await Assert.That(again.Page.ChooseProject(2)).IsTrue();
        await Assert.That(again.Test.Services.Settings.Current.ShownProject).IsEqualTo(again.Projects[0].ProjectId);
    }

    [Test]
    public async Task The_project_shown_is_remembered_through_a_start_that_cannot_read_the_token()
    {
        using var app = new CopiedProjects();
        using var test = TestServices.Over(new RouteHandler());
        test.Services.Settings.Save(app.Test.Services.Settings.Current with { ShownProject = ProjectCopies.Id(2) });
        await Assert.That(test.Services.Connection.LoadSaved()).IsFalse();
        Shell(test).Start();
        await Assert.That(test.Services.Settings.Current.ShownProject).IsEqualTo(ProjectCopies.Id(2));

        // Disconnect forgets it.
        await test.Services.Connection.DisconnectAsync();
        await Assert.That(test.Services.Settings.Current.ShownProject).IsNull();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Another_first_project_does_not_change_the_one_shown(bool isChosen)
    {
        using var app = new CopiedProjects();
        app.Shell.Start("sprints");
        await app.SettleAsync();
        if (isChosen)
        {
            await Assert.That(app.Page.ChooseProject(2)).IsTrue();
        }

        var second = app.Projects[1];
        await app.Test.Services.Connection.SaveAsync(second.Organization, null, second.Project, second.ProjectId, second.Team, second.TeamId, "Alex Example");

        await Assert.That(app.Projects.Select(p => p.Project)).IsEquivalentTo(["Copy 2", "Sample Project"], CollectionOrdering.Matching);
        app.Shell.NavigateTo("sprints");
        await Assert.That(app.Marked).IsEqualTo("Sample Project");
        await app.SettleAsync();
    }

    [Test]
    public async Task My_work_and_the_pages_are_chosen_each_for_itself()
    {
        using var app = new CopiedProjects();
        app.Shell.Start();
        await app.SettleAsync();
        var home = (MyWorkViewModel)app.Shell.CurrentPage!;
        await Assert.That(home.Choose(3)).IsTrue();
        app.Shell.NavigateTo("sprints");
        await Assert.That(app.Marked).IsEqualTo("Sample Project");
        await Assert.That(app.Page.ChooseProject(3)).IsTrue();

        app.Shell.NavigateTo("home");
        await Assert.That(home.Choose(1)).IsTrue();
        app.Shell.NavigateTo("sprints");
        await Assert.That(app.Marked).IsEqualTo("Copy 2");
        app.Shell.NavigateTo("home");
        await Assert.That(app.Marked).IsEqualTo("All");
        await app.SettleAsync();
    }

    [Test]
    public async Task The_rail_stays_as_it_is_and_a_page_only_one_project_has_opens_for_that_one()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var shell = Shell(test);
        shell.Start("releases");
        await Assert.That(Rail(shell)).Contains("releases");
        var rail = Rail(shell).ToList();
        var buttons = shell.RailTop.ToList();

        // The row greys the project without the page and says why; its key says it in the footer and stays.
        const string Why = "Billing Engine has no Releases page: it needs a profile with a versioning section.";
        var billing = shell.Panes.Projects.Choices.Single(c => c.Name == "Billing Engine");
        await Assert.That((billing.IsAvailable, billing.ToolTip)).IsEqualTo((false, Why));
        await Assert.That(shell.Panes.Projects.Choices.Single(c => c.Name == "Sample Project").IsAvailable).IsTrue();
        await Assert.That(((IPanePage)shell.CurrentPage!).ChooseProject(3)).IsTrue();

        await Assert.That((shell.CurrentPageKey, CopiedProjects.MarkedIn(shell))).IsEqualTo(("releases", "Sample Project"));
        await Assert.That(test.Services.Shown.Connection!.Project).IsEqualTo("Sample Project");
        await Assert.That(shell.Panes.Notice).IsEqualTo(Why);
        await Assert.That(Rail(shell)).IsEquivalentTo(rail, CollectionOrdering.Matching);
        await Assert.That(shell.RailTop).IsEquivalentTo(buttons, CollectionOrdering.Matching).Because("the same buttons: nothing moves under the pointer");
        await Assert.That(shell.BuildCommands().Any(c => c.Title == "Go to Releases")).IsTrue();

        // A page the project shown has, opens for it; one it has not, for the first that has it, and the row says which.
        shell.NavigateTo("sprints");
        await Assert.That(((IPanePage)shell.CurrentPage!).ChooseProject(3)).IsTrue();
        await Assert.That(CopiedProjects.MarkedIn(shell)).IsEqualTo("Billing Engine");
        shell.NavigateTo("releases");
        await Assert.That((shell.CurrentPageKey, CopiedProjects.MarkedIn(shell))).IsEqualTo(("releases", "Sample Project"));

        // Settings and a refusal never change the project: the app did that, not the user.
        shell.NavigateTo("sprints");
        await Assert.That(((IPanePage)shell.CurrentPage!).ChooseProject(3)).IsTrue();
        await Assert.That(test.Services.Shown.Connection!.Project).IsEqualTo("Billing Engine");
        test.Services.Settings.Update(s => s with { Pages = s.PageOptions.WithPage("pipelines", false) });
        await Assert.That(test.Services.Shown.Connection!.Project).IsEqualTo("Billing Engine");
        await shell.WhenIdleAsync();
    }

    [Test]
    public async Task A_start_page_the_project_shown_does_not_have_says_why_another_one_opens()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        test.Services.Settings.Update(s => s with { ShownProject = two.Second.ProjectId, Pages = s.PageOptions with { Start = "releases" } });
        var shell = Shell(test);
        shell.Start();

        await Assert.That(shell.CurrentPageKey).IsEqualTo("home");
        await Assert.That(shell.Panes.Notice).IsEqualTo("Billing Engine has no Releases page: it needs a profile with a versioning section.");
        await Assert.That(test.Services.Shown.Connection!.Project).IsEqualTo("Billing Engine");
        await shell.WhenIdleAsync();
    }

    [Test]
    public async Task Views_saved_renamed_and_deleted_in_one_project_are_so_on_the_kept_page_of_the_other()
    {
        using var app = new CopiedProjects();
        app.Shell.Start("pullrequests");
        var first = (PullRequestsViewModel)app.Page;
        await app.OpenAsync("pullrequests", 2);
        var second = (PullRequestsViewModel)app.Page;
        string Names(PullRequestsViewModel page) => string.Join(", ", page.Views.Options.Select(o => o.Name));

        await Assert.That(app.Shell.StartAction("filter:text=retry")).IsTrue();
        second.Views.Save("Retries");
        second.Views.ConfirmDialog();
        await app.OpenAsync("pullrequests", 1);
        await Assert.That(Names(first)).IsEqualTo("Mine, All active, Retries");
        await Assert.That(first.Views.Selected!.Name).IsEqualTo("Mine").Because("each project keeps the view it was left in");
        await Assert.That(app.Shell.StartAction("view:Retries")).IsTrue();
        await Assert.That(first.Panel.Filter).IsEqualTo(second.Panel.Filter);

        first.Views.Rename();
        first.Views.DialogName = "Again";
        first.Views.ConfirmDialog();
        await app.OpenAsync("pullrequests", 2);
        await Assert.That(Names(second)).IsEqualTo("Mine, All active, Again");
        await Assert.That(second.Views.Selected!.Name).IsEqualTo("Again");

        // The first page's list was filtered further: that stays when its view goes.
        await app.OpenAsync("pullrequests", 1);
        await Assert.That(app.Shell.StartAction("filter:text=retry now")).IsTrue();
        var filter = first.Panel.Filter;
        await app.OpenAsync("pullrequests", 2);
        second.Views.Delete();
        second.Views.ConfirmDialog();
        await app.OpenAsync("pullrequests", 1);
        await Assert.That((Names(first), first.Views.Selected!.Name, first.Panel.Filter)).IsEqualTo(("Mine, All active", "Mine", filter));
    }

    [Test]
    public async Task A_kept_page_follows_the_view_scope_and_days_chosen_in_the_other_project()
    {
        using var app = new CopiedProjects();
        app.Shell.Start("pipelines");
        await app.OpenAsync("sprints");
        await app.OpenAsync("pipelines", 2);
        foreach (var action in new[] { "scope:mine", "window:90", "view:pipelines" })
        {
            await Assert.That(app.Shell.StartAction(action)).IsTrue().Because(action);
        }

        await app.OpenAsync("sprints", 2);
        await Assert.That(app.Shell.StartAction("scope:mine")).IsTrue();
        await Assert.That(app.Shell.StartAction("view:backlog")).IsTrue();
        var kept = app.Test.Services.Settings.Current;

        await app.OpenAsync("pipelines");
        var pipelines = (PipelinesViewModel)app.Page;
        await Assert.That((pipelines.SelectedView.Name, pipelines.Panel.Scope.ToString(), pipelines.Panel.WindowDays)).IsEqualTo(("Pipelines", "Mine", 90));
        await app.OpenAsync("sprints");
        var sprints = (SprintsViewModel)app.Page;
        await Assert.That((sprints.SelectedView.Name, sprints.Board.Scope.ToString())).IsEqualTo(("Backlog", "Mine"));
        await Assert.That((app.Test.Services.Settings.Current.PipelineRuns, app.Test.Services.Settings.Current.Sprints)).IsEqualTo((kept.PipelineRuns, kept.Sprints));
    }

    [Test]
    public async Task The_footer_names_the_keys_of_the_row_that_is_shown()
    {
        using var app = new CopiedProjects(4);
        app.Shell.Start();
        await Assert.That(app.Shell.Panes.ProjectKeys).IsEqualTo(new ProjectKeys(1, 5));
        foreach (var page in _pages)
        {
            app.Shell.NavigateTo(page);
            await Assert.That(app.Shell.Panes.ProjectKeys).IsEqualTo(new ProjectKeys(_pagesOfAll.Contains(page) ? 1 : 2, 5)).Because(page);
        }

        app.Shell.NavigateTo("settings");
        await Assert.That(app.Shell.Panes.ProjectKeys).IsNull();
        await app.SettleAsync();

        using var one = new CopiedProjects(1);
        one.Shell.Start("sprints");
        await Assert.That(one.Shell.Panes.ProjectKeys).IsNull();
        await one.SettleAsync();
    }

    [Test]
    public async Task A_wiki_refused_in_one_project_is_read_in_the_other_alone()
    {
        using var app = new CopiedProjects();
        app.Shell.Start("sprints");
        await Assert.That(app.Page.ChooseProject(3)).IsTrue();
        var first = app.Projects[0];
        app.Test.Services.Settings.Update(s => AccessSettings.Keep(s, AccessSettings.Of(s, first.Key).WithRefused([AccessArea.Wiki], app.Test.Time.GetUtcNow())));
        await app.SettleAsync();
        var before = app.Sent.Count;

        app.Shell.NavigateTo("wiki");
        await app.SettleAsync();
        await Assert.That((app.Shell.CurrentPageKey, app.Marked)).IsEqualTo(("wiki", "Copy 2"));
        var read = app.Sent.Skip(before).Where(s => s.Uri.Contains("/_apis/wiki/", StringComparison.Ordinal)).Select(s => s.Project).Distinct();
        await Assert.That(read).IsEquivalentTo([2]);

        await Assert.That(app.Page.ChooseProject(2)).IsTrue();
        await Assert.That((app.Shell.CurrentPageKey, app.Marked)).IsEqualTo(("wiki", "Copy 2"));
        await Assert.That(app.Shell.Panes.Notice).StartsWith("Wiki is left out in Sample Project: Azure DevOps refused to show");
        await app.SettleAsync();
    }

    [Test]
    public async Task A_page_refused_in_one_project_stays_in_the_other()
    {
        using var app = new CopiedProjects();
        app.Shell.Start("sprints");
        var second = app.Projects[1];
        app.Test.Services.Settings.Update(s => AccessSettings.Keep(s, AccessSettings.Of(s, second.Key).WithRefused([AccessArea.WorkItems], app.Test.Time.GetUtcNow())));
        await Assert.That(app.Shell.CurrentPageKey).IsEqualTo("sprints");
        await Assert.That(Rail(app.Shell)).Contains("sprints");

        // The row follows what is known, both ways, without a restart.
        var other = app.Shell.Panes.Projects.Choices.Single(c => c.Name == "Copy 2");
        await Assert.That(other.IsAvailable).IsFalse();
        await Assert.That(other.ToolTip).StartsWith("Sprints is left out in Copy 2: Azure DevOps refused to show");
        await Assert.That(app.Page.ChooseProject(3)).IsTrue();
        await Assert.That((app.Shell.CurrentPageKey, app.Marked)).IsEqualTo(("sprints", "Sample Project"));
        await Assert.That(app.Shell.Panes.Notice).StartsWith("Sprints is left out in Copy 2: Azure DevOps refused to show");
        await Assert.That(Rail(app.Shell)).Contains("sprints");

        app.Test.Services.Settings.Update(s => s with { Access = null, MoreAccess = null });
        var again = app.Shell.Panes.Projects.Choices.Single(c => c.Name == "Copy 2");
        await Assert.That((again.IsAvailable, again.ToolTip)).IsEqualTo((true, "Copy 2. Alt+3 shows this project."));
        await Assert.That(app.Page.ChooseProject(3)).IsTrue();
        await Assert.That((app.Shell.CurrentPageKey, app.Marked)).IsEqualTo(("sprints", "Copy 2"));
    }

    [Test]
    public async Task A_removed_project_leaves_the_pages_and_does_not_come_back_by_itself()
    {
        using var app = new CopiedProjects(3);
        app.Shell.Start();
        await app.OpenAsync("sprints", 3);
        var gone = app.Shell.CurrentPage;

        await app.Test.Services.Connection.RemoveProjectAsync(app.Projects[2].Key);
        await Assert.That((app.Shell.CurrentPageKey, app.Marked)).IsEqualTo(("sprints", "Sample Project"));
        await Assert.That(app.Page.ProjectChoices).IsEqualTo(3);
        await Assert.That(ReferenceEquals(app.Shell.CurrentPage, gone)).IsFalse();

        app.Test.Services.Connection.AddProject(app.Saved(3));
        await Assert.That((app.Page.ProjectChoices, app.Marked)).IsEqualTo((4, "Sample Project"));

        await app.Test.Services.Connection.RemoveProjectAsync(app.Projects[2].Key);
        await app.Test.Services.Connection.RemoveProjectAsync(app.Projects[1].Key);
        await Assert.That(app.Page.ProjectChoices).IsEqualTo(0);
        await app.SettleAsync();
    }

    [Test]
    public async Task The_palette_names_each_project_with_its_key()
    {
        using var app = new CopiedProjects();
        app.Shell.Start("sprints");
        var commands = app.Shell.BuildCommands().Where(c => c.Keywords == "project switch").ToList();
        await Assert.That(commands.Select(c => $"{c.Title} {c.Shortcut} {c.Detail}")).IsEquivalentTo(["Show Sample Project Alt+2 shown now", "Show Copy 2 Alt+3 "]);
        commands[1].Run();
        await Assert.That(app.Marked).IsEqualTo("Copy 2");

        app.Shell.NavigateTo("home");
        await Assert.That(app.Shell.BuildCommands().Where(c => c.Keywords == "project switch").Select(c => c.Title))
            .IsEquivalentTo(["Show all projects", "Show Sample Project", "Show Copy 2"]);
        app.Shell.NavigateTo("settings");
        await Assert.That(app.Shell.BuildCommands().Any(c => c.Keywords == "project switch")).IsFalse();
        await app.SettleAsync();
    }

    [Test]
    public async Task An_answer_for_the_project_left_does_not_land_in_the_page_shown()
    {
        using var app = new CopiedProjects();
        app.Shell.Start("sprints");
        await app.SettleAsync();
        var release = new TaskCompletionSource();
        app.Hold = (project, _) => project == 2 ? release.Task : null;
        await Assert.That(app.Page.ChooseProject(3)).IsTrue();
        var late = (SprintsViewModel)app.Shell.CurrentPage!;
        await Assert.That(app.Page.ChooseProject(2)).IsTrue();
        var shown = app.Page;
        var before = shown.Subject;

        release.SetResult();
        await app.SettleAsync();

        await Assert.That(ReferenceEquals(late, app.Shell.CurrentPage)).IsFalse();
        await Assert.That(app.Shell.CurrentPage).IsSameReferenceAs(shown);
        await Assert.That(shown.Subject).IsEqualTo(before);
        await Assert.That(app.Marked).IsEqualTo("Sample Project");
    }

    [Test]
    public async Task Show_in_opens_the_page_of_the_items_project_though_the_shown_one_has_the_same_number()
    {
        using var app = new CopiedProjects();
        app.Shell.Start();
        foreach (var number in new[] { 2, 1 })
        {
            await app.OpenAsync("pullrequests", number);
            await Assert.That(app.Shell.StartAction("view:all")).IsTrue();
            await app.SettleAsync();
        }

        var item = app.Projects[1].Item("pullrequest", "4821");
        _ = app.Shell.OpenBeside(item);
        await app.SettleAsync();
        app.Shell.SidePane.Main.Move(app.Shell.SidePane.Tabs[0]);
        await Assert.That(app.Marked).IsEqualTo("Sample Project");
        await Assert.That(app.Shell.SidePane.Main.ShowInText).IsEqualTo("Show in Pull requests");

        app.Shell.SidePane.Main.ShowInList();

        await Assert.That((app.Shell.CurrentPageKey, app.Marked)).IsEqualTo(("pullrequests", "Copy 2"));
        await Assert.That(app.Page.Subject!.Ref).IsEqualTo(item);
        await app.SettleAsync();
    }

    [Test]
    public async Task Pages_cost_a_project_nothing_until_it_is_shown_and_four_stay_far_under_the_limit()
    {
        var one = await PerMinuteAsync(1, visited: 1);
        await Assert.That(await PerMinuteAsync(4, visited: 1)).IsEqualTo(one);

        // 8 with one, and 5 for each other project whose pages were all opened: they are kept, read as seldom as any page left.
        await Assert.That(await PerMinuteAsync(4, visited: 4)).IsLessThan(one * 4);
    }

    // On Sprints, over six minutes after as many, with every page opened in the first projects.
    private static async Task<double> PerMinuteAsync(int count, int visited)
    {
        using var app = new CopiedProjects(count);
        app.Shell.Start("sprints");
        for (var project = 1; project <= visited; project++)
        {
            foreach (var page in _pages)
            {
                await app.OpenAsync(page, project);
            }
        }

        await app.OpenAsync("sprints");
        await PassAsync();
        var before = app.Sent.Count;
        await PassAsync();
        return (app.Sent.Count - before) / 6.0;

        async Task PassAsync()
        {
            for (var i = 0; i < 24; i++)
            {
                app.Test.Time.Advance(TimeSpan.FromSeconds(15));
                await Task.Yield();
                await app.Test.Sync.WhenSettledAsync();
            }
        }
    }

    private static IEnumerable<string> Rail(MainWindowViewModel shell) => shell.RailTop.Select(r => r.Key);

    private static MainWindowViewModel Shell(TestServices test)
    {
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        return new MainWindowViewModel(builder.Registry, test.Services);
    }
}
