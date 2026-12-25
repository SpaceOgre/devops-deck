using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>The pages that show one project at a time, with several: the row, its keys, and the place kept in each project.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ProjectPagesTests
{
    private static readonly string[] _pages = ["sprints", "releases", "deployments", "mergequeue", "pipelines", "pullrequests"];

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
    public async Task A_project_has_the_same_key_on_every_page_and_All_only_on_My_work()
    {
        using var app = new CopiedProjects(4);
        app.Shell.Start();
        await app.SettleAsync();
        var home = ((MyWorkViewModel)app.Shell.CurrentPage!).Choices.Select(c => $"{c.Name} {c.Shortcut}").ToList();
        await Assert.That(home).IsEquivalentTo(["All Alt+1", "Sample Project Alt+2", "Copy 2 Alt+3", "Copy 3 Alt+4", "Copy 4 Alt+5"]);

        foreach (var page in _pages)
        {
            await app.OpenAsync(page);
            await Assert.That(app.Page.Projects!.Choices.Select(c => $"{c.Name} {c.Shortcut}")).IsEquivalentTo(home.Skip(1)).Because(page);
            await Assert.That(app.Marked).IsEqualTo("Sample Project").Because(page);

            await Assert.That(app.Page.ChooseProject(1)).IsTrue().Because(page);
            await Assert.That(app.Shell.Panes.Notice).EndsWith("shows one project at a time: Alt+2 to Alt+5 choose which.").Because(page);
            await Assert.That((app.Shell.CurrentPageKey, app.Marked)).IsEqualTo((page, "Sample Project"));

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
        await Assert.That(second.StartAction("view:sprints")).IsTrue();
        await app.SettleAsync();

        await Assert.That(app.Page.ChooseProject(2)).IsTrue();
        await Assert.That(app.Shell.CurrentPage).IsSameReferenceAs(first);
        await Assert.That((first.IsBacklogView, first.Backlog.Text, row > 0)).IsEqualTo((true, "invoice", true));
        await app.OpenAsync("sprints", 2);
        await Assert.That(app.Shell.CurrentPage).IsSameReferenceAs(second);
        await Assert.That(second.IsSprintsView).IsTrue();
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

        // The first is what shows without a choice: nothing is kept for it.
        await Assert.That(again.Page.ChooseProject(2)).IsTrue();
        await Assert.That(again.Test.Services.Settings.Current.ShownProject).IsNull();
    }

    [Test]
    public async Task A_project_chosen_on_My_work_shows_on_the_pages_and_the_other_way_My_work_stays()
    {
        using var app = new CopiedProjects();
        app.Shell.Start();
        await app.SettleAsync();
        var home = (MyWorkViewModel)app.Shell.CurrentPage!;
        await Assert.That(home.Choose(3)).IsTrue();
        app.Shell.NavigateTo("sprints");
        await Assert.That(app.Marked).IsEqualTo("Copy 2");

        app.Shell.NavigateTo("home");
        await Assert.That(home.Choose(1)).IsTrue();
        app.Shell.NavigateTo("sprints");
        await Assert.That(app.Marked).IsEqualTo("Copy 2");
        await Assert.That(app.Page.ChooseProject(2)).IsTrue();
        app.Shell.NavigateTo("home");
        await Assert.That(app.Marked).IsEqualTo("All");
    }

    [Test]
    public async Task A_page_the_project_has_no_use_for_is_left_out_there_and_choosing_it_says_why()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var shell = Shell(test);
        shell.Start("releases");
        await Assert.That(Rail(shell)).Contains("releases");

        await Assert.That(((IPanePage)shell.CurrentPage!).ChooseProject(3)).IsTrue();

        await Assert.That(shell.CurrentPageKey).IsEqualTo("home");
        await Assert.That(((MyWorkViewModel)shell.CurrentPage!).Choices.Single(c => c.IsSelected).Name).IsEqualTo("Billing Engine");
        await Assert.That(shell.Panes.Notice).IsEqualTo("Billing Engine has no Releases page: it needs a profile with a versioning section.");
        await Assert.That(Rail(shell)).DoesNotContain("releases");
        await Assert.That(Rail(shell)).DoesNotContain("deployments");
        await Assert.That(Rail(shell)).DoesNotContain("mergequeue");

        // Back in the first one the page is there again.
        shell.NavigateTo("sprints");
        await Assert.That(((IPanePage)shell.CurrentPage!).ChooseProject(2)).IsTrue();
        await Assert.That(Rail(shell)).Contains("releases");
        await shell.WhenIdleAsync();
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

        await Assert.That(app.Page.ChooseProject(3)).IsTrue();
        await Assert.That(app.Shell.CurrentPageKey).IsEqualTo("home");
        await Assert.That(app.Shell.Panes.Notice).StartsWith("Sprints is left out in Copy 2: Azure DevOps refused to show");
        await Assert.That(Rail(app.Shell)).DoesNotContain("sprints");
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
