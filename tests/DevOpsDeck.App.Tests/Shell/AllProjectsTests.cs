using System.Net;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// Pull requests and Pipelines over all projects. The projects are copies with the same numbers, so a row, a selection or a
/// write that is taken for another project's shows.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class AllProjectsTests
{
    private static readonly string[] _both = ["Sample Project", "Copy 2"];

    [Test]
    public async Task The_pull_requests_of_every_project_are_in_one_group_each_with_its_project_and_one_count()
    {
        using var app = await OpenAsync("pullrequests");
        var page = (PullRequestsViewModel)app.Page;

        await Assert.That(page.OneProject).IsNull();
        foreach (var title in new[] { "Needs my review", "Created by me" })
        {
            await GroupIsOfBothAsync(page.All!.Groups, title);
        }

        await Assert.That(app.Shell.StartAction("view:all")).IsTrue();
        await app.SettleAsync();
        var all = page.All!.Groups;
        await GroupIsOfBothAsync(all, "All active");

        // One filter over all of them, and one count.
        await Assert.That(app.Shell.StartAction("filter:text=retry")).IsTrue();
        await Assert.That(Ids(all).Distinct().Count()).IsEqualTo(Ids(all).Count / 2);
        await Assert.That(page.Lists(app.Projects[1].Item("pullrequest", "4821"))).IsTrue();
        await Assert.That(page.Lists(app.Projects[1].Item("pullrequest", "4830"))).IsFalse();

        // Every copy has the same authors, so the filter's choices name each once.
        await Assert.That(page.Filters.AuthorChoices.All).HasDistinctItems();
    }

    [Test]
    public async Task The_runs_of_every_project_are_in_one_group_and_one_scope_window_and_filter_work_on_all()
    {
        using var app = await OpenAsync("pipelines");
        var page = (PipelinesViewModel)app.Page;
        var groups = page.AllRuns!.Groups;
        await Assert.That(page.OneProjectRuns).IsNull();
        await GroupIsOfBothAsync(groups, "Running");
        await GroupIsOfBothAsync(groups, "Completed");

        foreach (var action in new[] { "scope:mine", "window:30" })
        {
            await Assert.That(app.Shell.StartAction(action)).IsTrue();
            await app.SettleAsync();
        }

        await Assert.That(page.Panels.Select(p => (p.Scope, p.WindowDays)).Distinct()).IsEquivalentTo([(PipelineRunScope.Mine, 30)]);
        await Assert.That((page.SelectedScope.Scope, page.SelectedWindow.Days)).IsEqualTo((PipelineRunScope.Mine, 30));

        await Assert.That(app.Shell.StartAction("filter:text=no such run")).IsTrue();
        await Assert.That(groups.Rows()).IsEmpty();
        await Assert.That(groups.All.SelectMany(g => g.Notes).Where(n => n.Project is null).Select(n => n.Text)).IsEquivalentTo(["No run matches the filters."]);
        await Assert.That(app.Shell.StartAction("clear-filters")).IsTrue();
        await Assert.That(groups.Rows()).IsNotEmpty();
    }

    [Test]
    public async Task A_pipeline_is_hidden_in_its_own_project_though_the_other_has_the_same_number()
    {
        using var app = await OpenAsync("pipelines");
        var page = (PipelinesViewModel)app.Page;
        app.Page.StartAction("pick-pipelines");
        await app.SettleAsync();
        var runs = page.AllRuns!;
        await Assert.That(runs.Picker.All.Select(i => i.Text)).HasDistinctItems();
        var second = runs.Picker.All.First(i => i.Text.EndsWith(" · Copy 2", StringComparison.Ordinal));

        second.IsChecked = false;

        await Assert.That(page.Panels.Select(p => p.Hidden.Count)).IsEquivalentTo([0, 1], CollectionOrdering.Matching);
        await Assert.That(runs.HiddenText).IsEqualTo("1 pipeline hidden");
        await app.SettleAsync();
        await Assert.That(runs.Picker.All.Where(i => !i.IsChecked).Select(i => i.Text)).IsEquivalentTo([second.Text]);
        runs.ShowAllPipelines();
        await Assert.That((page.Panels[1].Hidden.Count, runs.HiddenText)).IsEqualTo((0, null));
    }

    [Test]
    [Arguments("view:pipelines")]
    [Arguments("view:library")]
    public async Task The_other_views_say_the_project_in_their_headings_and_walk_over_all(string view)
    {
        using var app = await OpenAsync("pipelines");
        var page = (PipelinesViewModel)app.Page;
        await Assert.That(app.Shell.StartAction(view)).IsTrue();
        await app.SettleAsync();
        var entries = page.IsLibraryView ? page.VariableGroups.Entries : page.Catalog.Entries;
        var headings = entries.Select(ProjectOf).OfType<string>().ToList();
        await Assert.That(headings.Distinct()).IsEquivalentTo(_both, CollectionOrdering.Matching);

        var rows = entries.Where(e => ProjectOf(e) is null).ToList();
        await Assert.That(page.SubjectName).IsNotNull();
        await Assert.That(rows.Skip(1).Select(_ => page.MoveSelection(1)).ToList()).IsEquivalentTo(rows.Skip(1).Select(r => (object?)r), CollectionOrdering.Matching);
        await Assert.That((page.IsLibraryView ? page.Library.Connection : page.PipelineList.Connection).Project).IsEqualTo("Copy 2");
        await Assert.That(page.IsLibraryView ? page.VariableGroups.Panels.All.Count(p => p.Selection.HasSelection) : page.Catalog.Panels.All.Count(p => p.Selection.HasSelection)).IsEqualTo(1);

        await Assert.That(app.Shell.StartAction("filter:text=no such name")).IsTrue();
        var notices = (page.IsLibraryView ? page.VariableGroups.Entries : page.Catalog.Entries).OfType<EntriesNotice>().ToList();
        await Assert.That(notices.Select(n => n.Project ?? string.Empty)).IsEquivalentTo(_both);
        await app.SettleAsync();

        static string? ProjectOf(object entry) => entry switch
        {
            PipelineFolderGroup folder => folder.Project,
            DevOpsDeck.App.Features.Pipelines.Library.LibraryHeading heading => heading.Project,
            _ => null,
        };
    }

    public static IEnumerable<(string Page, string View, string Id, string Actions)> Writes() =>
    [
        ("pullrequests", "view:all", "4821", "approve"),
        ("pullrequests", "view:all", "4821", "new-comment|comment:Checked"),
        ("pullrequests", "view:all", "4821", "edit-description|comment:Another text"),
        ("pipelines", "scope:everyone", "9120", "run-new"),
        ("pipelines", "scope:everyone", "9121", "cancel-run"),
    ];

    [Test]
    [MethodDataSource(nameof(Writes))]
    public async Task What_is_started_on_a_row_goes_to_the_rows_project_which_its_dialog_names(string page, string view, string id, string actions)
    {
        foreach (var of in new[] { 2, 1 })
        {
            using var app = await OpenAsync(page);
            await Assert.That(app.Shell.StartAction(view)).IsTrue();
            await app.SettleAsync();
            Pick(app, of, id);
            await app.SettleAsync();
            await Assert.That(app.Page.Subject!.Ref.Project).IsEqualTo(app.Projects[of - 1].ItemProject);
            foreach (var action in actions.Split('|'))
            {
                await Wait.UntilAsync(() => app.Shell.StartAction(action), action, limit: TimeSpan.FromSeconds(15));
                await app.SettleAsync();
            }

            var pipeline = app.Test.Services.Actions;
            var pending = await pipeline.WhenConfirmingAsync().WaitAsync(TimeSpan.FromSeconds(20));
            await Assert.That(pending.ShownProject).IsEqualTo($"Project: {app.Projects[of - 1].Project}");
            if (pending.Form is { } form)
            {
                form.CheckCommand.Execute(null);
                await form.WhenCheckedAsync();
            }

            pipeline.Confirm();
            await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent).Because(pipeline.LastResult?.Message ?? string.Empty);
            await app.SettleAsync();
            await Assert.That(app.Writes.Select(w => w.Project).Distinct()).IsEquivalentTo([of]);
            await Assert.That(app.Marked).IsEqualTo("All");
        }
    }

    [Test]
    public async Task Run_new_without_a_row_is_offered_per_project_and_never_starts_in_a_silent_first()
    {
        using var app = await OpenAsync("pipelines");
        var commands = app.Shell.BuildCommands().Where(c => c.Title.StartsWith("Run pipeline", StringComparison.Ordinal)).ToList();
        await Assert.That(commands.Select(c => c.Title)).HasDistinctItems();
        foreach (var project in _both)
        {
            await Assert.That(commands.Count(c => c.Title.StartsWith($"Run pipeline in {project}: ", StringComparison.Ordinal))).IsEqualTo(commands.Count / 2).Because(project);
        }

        var pipelines = ((PipelinesViewModel)app.Page).Panels[1].RunnablePipelines();
        await Assert.That(app.Shell.StartAction($"run-pipeline:{pipelines[0].Id}")).IsTrue();
        await app.SettleAsync();
        await Assert.That(app.Shell.Panes.Notice).IsEqualTo("Several of your projects have that pipeline: choose the project first, Alt with its number.");

        commands.First(c => c.Title.StartsWith("Run pipeline in Copy 2: ", StringComparison.Ordinal)).Run();
        var pending = await app.Test.Services.Actions.WhenConfirmingAsync().WaitAsync(TimeSpan.FromSeconds(20));
        await Assert.That(pending.ShownProject).IsEqualTo("Project: Copy 2");
        app.Test.Services.Actions.Cancel();
        await app.SettleAsync();
    }

    [Test]
    [Arguments("pullrequests", "/pullrequests?")]
    [Arguments("pipelines", "/_apis/build/builds?")]
    public async Task A_slow_project_keeps_no_other_waiting_and_says_that_it_is_read(string page, string address)
    {
        using var app = new CopiedProjects();
        app.Shell.Start("sprints");
        await app.SettleAsync();
        var release = new TaskCompletionSource();
        app.Hold = (project, uri) => project == 2 && uri.Contains(address, StringComparison.Ordinal) ? release.Task : null;
        app.Shell.NavigateTo(page);
        await Assert.That(app.Page.ChooseProject(1)).IsTrue();
        await Wait.UntilAsync(() => Groups(app).Rows().Count > 0, "the first project's rows");

        await Assert.That(Groups(app).All.SelectMany(g => g.Parts).Select(p => p.Project).Distinct()).IsEquivalentTo(["Sample Project"]);
        var note = Groups(app).All.SelectMany(g => g.Notes).Single(n => n.Project == "Copy 2");
        await Assert.That(note.IsError).IsFalse();
        app.Page.MoveSelection(1);
        var chosen = app.Page.Subject!.Ref;

        release.SetResult();
        app.Hold = null;
        await app.SettleAsync();
        await Assert.That(Groups(app).All.SelectMany(g => g.Parts).Select(p => p.Project).Distinct()).IsEquivalentTo(_both);
        await Assert.That(app.Page.Subject!.Ref).IsEqualTo(chosen).Because("what the user chose stays");
    }

    [Test]
    [Arguments("pullrequests")]
    [Arguments("pipelines")]
    public async Task A_project_that_fails_says_so_by_itself(string page)
    {
        using var two = new TwoProjects();
        two.SecondCapture.Status = (_, uri) => uri.Contains(page == "pipelines" ? "/build/builds" : "/pullrequests", StringComparison.OrdinalIgnoreCase) ? HttpStatusCode.NotFound : null;
        using var test = two.Services();
        test.Services.Settings.Update(s => s with { PagesOfAll = [page] });
        var shell = ShellOf(test);
        shell.Start(page);
        await test.Sync.WhenSettledAsync();
        await shell.WhenIdleAsync();

        var groups = shell.CurrentPage is PipelinesViewModel pipelines ? pipelines.AllRuns!.Groups : ((PullRequestsViewModel)shell.CurrentPage!).All!.Groups;
        await Assert.That(groups.All.SelectMany(g => g.Parts).Select(p => p.Project).Distinct()).IsEquivalentTo(["Sample Project"]);
        var note = groups.All.SelectMany(g => g.Notes).Single(n => n.IsError);
        await Assert.That(note.Project).IsEqualTo("Billing Engine");
    }

    [Test]
    [Arguments("pullrequests", "the pull requests")]
    [Arguments("pipelines", "the pipeline runs")]
    public async Task A_project_that_refuses_is_not_read_and_a_line_says_so(string page, string what)
    {
        var area = page == "pipelines" ? AccessArea.Runs : AccessArea.PullRequests;
        using var app = await OpenAsync(page);
        var second = app.Projects[1];
        app.Test.Services.Settings.Update(s => AccessSettings.Keep(s, AccessSettings.Of(s, second.Key).WithRefused([area], app.Test.Time.GetUtcNow())));
        await app.SettleAsync();

        await Assert.That((app.Shell.CurrentPageKey, app.Marked)).IsEqualTo((page, "All"));
        await Assert.That(Groups(app).All.SelectMany(g => g.Parts).Select(p => p.Project).Distinct()).IsEquivalentTo(["Sample Project"]);
        await Assert.That(Groups(app).All.SelectMany(g => g.Notes).Single(n => n.Project == "Copy 2").Text).StartsWith($"Azure DevOps refused to show {what}.");
        var before = app.Sent.Count;
        app.Shell.Refresh();
        await app.SettleAsync();
        await Assert.That(app.Sent.Skip(before).Select(s => s.Project)).DoesNotContain(2);
    }

    [Test]
    [Arguments("pullrequests")]
    [Arguments("pipelines")]
    public async Task F5_reads_every_project_and_keeps_the_row_chosen(string page)
    {
        using var app = await OpenAsync(page);
        app.Page.MoveSelection(1);
        var last = Groups(app).Rows()[^1];
        last.Selection.SelectRow(last.Row);
        await app.SettleAsync();
        var chosen = app.Page.Subject!.Ref;
        await Assert.That(chosen.Project).IsEqualTo(app.Projects[1].ProjectId);
        var before = app.Sent.Count;

        app.Shell.Refresh();
        await app.SettleAsync();

        await Assert.That(app.Sent.Skip(before).Select(s => s.Project).Where(p => p != 0).Distinct()).IsEquivalentTo([1, 2]);
        await Assert.That(app.Page.Subject!.Ref).IsEqualTo(chosen);
    }

    [Test]
    public async Task A_row_chosen_that_leaves_its_projects_list_is_kept_in_its_place_and_not_counted()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        test.Services.Settings.Update(s => s with { PagesOfAll = ["pullrequests"] });
        var shell = ShellOf(test);
        shell.Start("pullrequests");
        await test.Sync.WhenSettledAsync();
        await shell.WhenIdleAsync();
        var page = (PullRequestsViewModel)shell.CurrentPage!;
        var group = page.All!.Groups.All.Single(g => g.Title == "Needs my review");
        var count = int.Parse(group.Count!, System.Globalization.CultureInfo.InvariantCulture);
        var (selection, row) = page.All.Groups.Rows().Single(r => r.Row is PullRequestRowViewModel { Id: 6102 });
        selection.SelectRow(row);

        two.SecondCapture.EmptyList = uri => uri.Contains("/pullrequests?", StringComparison.OrdinalIgnoreCase);
        page.Refresh();
        await test.Sync.WhenSettledAsync();
        await shell.WhenIdleAsync();

        await Assert.That(group.Count).IsEqualTo($"{count - 1}");
        await Assert.That(group.Parts.Select(p => p.Project)).IsEquivalentTo(["Sample Project", "Billing Engine"]);
        var kept = (PullRequestRowViewModel)group.Parts[1].Rows[0]!;
        await Assert.That((kept.Id, kept.IsKept, page.Panel.Detail.Selected?.Id)).IsEqualTo((6102, true, 6102));

        // Another row chosen, and the kept one goes, with its project's last row in the group.
        page.MoveSelection(-1);
        await Assert.That(group.Parts.Select(p => p.Project)).IsEquivalentTo(["Sample Project"]);
    }

    [Test]
    public async Task All_is_kept_for_each_page_and_leaves_the_project_the_others_show()
    {
        using var app = new CopiedProjects(3);
        app.Shell.Start("sprints");
        await Assert.That(app.Page.ChooseProject(3)).IsTrue();
        app.Shell.NavigateTo("pullrequests");
        await Assert.That(app.Marked).IsEqualTo("Copy 2");

        await Assert.That(app.Page.ChooseProject(1)).IsTrue();
        await Assert.That(app.Marked).IsEqualTo("All");
        app.Shell.NavigateTo("pipelines");
        await Assert.That(app.Marked).IsEqualTo("Copy 2");
        app.Shell.NavigateTo("sprints");
        await Assert.That(app.Marked).IsEqualTo("Copy 2");
        var kept = app.Test.Services.Settings.Current;
        await Assert.That(kept.PagesOfAll).IsEquivalentTo(["pullrequests"]);

        // The next start opens it so again.
        using var again = new CopiedProjects(3, s => s with { ShownProject = kept.ShownProject, PagesOfAll = kept.PagesOfAll });
        again.Shell.Start("pullrequests");
        await Assert.That(again.Marked).IsEqualTo("All");

        // A project chosen there is the one the other pages show, as on any page.
        await Assert.That(again.Page.ChooseProject(4)).IsTrue();
        again.Shell.NavigateTo("sprints");
        await Assert.That(again.Marked).IsEqualTo("Copy 3");
        again.Shell.NavigateTo("pullrequests");
        await Assert.That(again.Marked).IsEqualTo("Copy 3");
        await app.SettleAsync();
        await again.SettleAsync();
    }

    [Test]
    public async Task With_the_last_other_project_gone_the_page_is_the_one_projects_again()
    {
        using var app = await OpenAsync("pullrequests");
        await app.Test.Services.Connection.RemoveProjectAsync(app.Projects[1].Key);
        await app.SettleAsync();

        await Assert.That(app.Shell.CurrentPageKey).IsEqualTo("pullrequests");
        await Assert.That(app.Page.ProjectChoices).IsEqualTo(0);
        await Assert.That(((PullRequestsViewModel)app.Page).OneProject).IsNotNull();
        await Assert.That(app.Test.Services.Settings.Current.PagesOfAll).IsNull();
    }

    [Test]
    public async Task A_project_added_or_removed_joins_or_leaves_the_page_with_its_scope()
    {
        using var app = await OpenAsync("pullrequests", count: 3);
        await Assert.That(app.Shell.StartAction("view:all")).IsTrue();
        await app.SettleAsync();
        await app.Test.Services.Connection.RemoveProjectAsync(app.Projects[2].Key);
        await app.SettleAsync();
        await Assert.That(Groups(app).All.SelectMany(g => g.Parts).Select(p => p.Project).Distinct()).IsEquivalentTo(_both);

        app.Test.Services.Connection.AddProject(app.Saved(3));
        await app.SettleAsync();
        await Assert.That(app.Marked).IsEqualTo("All");
        await Assert.That(Groups(app).All.Single(g => g.Title == "All active").Parts.Select(p => p.Project)).IsEquivalentTo([.. _both, "Copy 3"]);
    }

    [Test]
    public async Task Show_in_stays_on_All_and_selects_the_row_of_the_items_project()
    {
        using var app = await OpenAsync("pullrequests");
        await Assert.That(app.Shell.StartAction("view:all")).IsTrue();
        await app.SettleAsync();
        var item = app.Projects[1].Item("pullrequest", "4821");
        _ = app.Shell.OpenBeside(item);
        await app.SettleAsync();
        app.Shell.SidePane.Main.Move(app.Shell.SidePane.Tabs[0]);

        app.Shell.SidePane.Main.ShowInList();
        await app.SettleAsync();

        await Assert.That((app.Shell.CurrentPageKey, app.Marked)).IsEqualTo(("pullrequests", "All"));
        await Assert.That(app.Page.Subject!.Ref).IsEqualTo(item);
    }

    private static async Task GroupIsOfBothAsync(ProjectGroups groups, string title)
    {
        var group = groups.All.Single(g => g.Title == title);
        await Assert.That(group.Parts.Select(p => p.Project)).IsEquivalentTo(_both, CollectionOrdering.Matching).Because(title);
        await Assert.That(group.Count).IsEqualTo($"{group.Parts.Sum(p => p.Listed())}").Because(title);
        await Assert.That(group.Parts[0].Rows.Count).IsEqualTo(group.Parts[1].Rows.Count).Because(title);
    }

    private static List<string> Ids(ProjectGroups groups) => [.. groups.Rows().Select(r => ((IPaneSubject)r.Row).Ref.Id)];

    private static ProjectGroups Groups(CopiedProjects app) => app.Shell.CurrentPage switch
    {
        PipelinesViewModel pipelines => pipelines.AllRuns!.Groups,
        PullRequestsViewModel pulls => pulls.All!.Groups,
        MyWorkViewModel home => home.Groups,
        var other => throw new InvalidOperationException($"{other} shows no groups."),
    };

    // Selects the row of item `id` in project `of`, as a click does.
    private static void Pick(CopiedProjects app, int of, string id)
    {
        var (selection, row) = Groups(app).Rows().First(r => ((IPaneSubject)r.Row).Ref is var item && item.Id == id && item.Project == app.Projects[of - 1].ItemProject);
        selection.SelectRow(row);
    }

    private static async Task<CopiedProjects> OpenAsync(string page, int count = 2)
    {
        var app = new CopiedProjects(count);
        app.Shell.Start("sprints");
        app.Shell.NavigateTo(page);
        if (!app.Page.ChooseProject(1))
        {
            throw new InvalidOperationException($"{page} has no All.");
        }

        await app.SettleAsync();
        return app;
    }

    private static DevOpsDeck.App.Shell.MainWindowViewModel ShellOf(TestServices test)
    {
        var builder = new DevOpsDeck.App.Shell.ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        return new(builder.Registry, test.Services);
    }
}
