using System.Net;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// A project has two panels while the app runs, its own page's and the one on the page of all projects: what is chosen on one
/// is so on the other, and what is chosen on the page of all holds for every project on it.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class AllProjectsStateTests
{
    [Test]
    public async Task A_pipeline_hidden_on_one_page_is_hidden_on_the_other_and_none_undoes_the_other()
    {
        using var app = await OpenAsync("pipelines");
        var all = ((PipelinesViewModel)app.Page).Panels[1];
        await ShowAsync(app, 3);
        var own = ((PipelinesViewModel)app.Page).Panel;
        await Assert.That(own).IsNotSameReferenceAs(all);
        await Assert.That(own.Connection).IsSameReferenceAs(all.Connection);
        var ids = own.Completed.Select(r => r.Snapshot!.PipelineId).Distinct().Take(3).ToList();

        // On the project's page, then looked at on that of all.
        own.Hide([ids[0]]);
        await app.SettleAsync();
        await ShowAsync(app, 1);
        await HidesAsync(all, ids[0]);

        // In the picker of all, then looked at on the project's.
        var page = (PipelinesViewModel)app.Page;
        page.AllRuns!.IsPickerOpen = true;
        await app.SettleAsync();
        page.AllRuns.Picker.All.Single(i => i.Key.Equals((all.Connection.Key, ids[1]))).IsChecked = false;
        await app.SettleAsync();
        await HidesAsync(all, ids[0], ids[1]);
        await Assert.That(page.Panels[0].Hidden).IsEmpty();
        await ShowAsync(app, 3);
        await HidesAsync(own, ids[0], ids[1]);

        // And once more here: what was hidden there stays.
        own.Hide([ids[2]]);
        await app.SettleAsync();
        await ShowAsync(app, 1);
        await HidesAsync(all, [.. ids]);

        // Shown again there, and here.
        page.AllRuns.ShowAllPipelines();
        await app.SettleAsync();
        await ShowAsync(app, 3);
        await HidesAsync(own);
        await Assert.That(own.Completed.Select(r => r.Snapshot!.PipelineId)).Contains(ids[0]);
    }

    [Test]
    public async Task The_days_and_the_scope_chosen_on_one_page_are_the_others()
    {
        using var app = await OpenAsync("pipelines");
        var all = ((PipelinesViewModel)app.Page).Panels[1];
        await Assert.That(app.Shell.StartAction("window:30") && app.Shell.StartAction("scope:mine")).IsTrue();
        await ShowAsync(app, 3);
        var own = ((PipelinesViewModel)app.Page).Panel;
        await Assert.That((own.WindowDays, own.Scope)).IsEqualTo((30, PipelineRunScope.Mine));

        await Assert.That(app.Shell.StartAction("window:7") && app.Shell.StartAction("scope:everyone")).IsTrue();
        await ShowAsync(app, 1);
        await Assert.That((all.WindowDays, all.Scope)).IsEqualTo((7, PipelineRunScope.Everyone));
    }

    [Test]
    public async Task Runs_of_a_choice_changed_on_the_other_page_do_not_show_while_the_new_ones_are_read()
    {
        using var app = await OpenAsync("pipelines");
        var all = ((PipelinesViewModel)app.Page).Panels[1];
        await Assert.That(all.VisibleRows()).IsNotEmpty();
        await ShowAsync(app, 3);
        var release = new TaskCompletionSource();
        app.Hold = (project, uri) => project == 2 && uri.Contains("/_apis/build/builds", StringComparison.Ordinal) ? release.Task : null;
        ((PipelinesViewModel)app.Page).Panel.Hide([all.Completed[0].Snapshot!.PipelineId]);

        await Assert.That(app.Page.ChooseProject(1)).IsTrue();
        await Assert.That(all.VisibleRows()).IsEmpty();
        await Assert.That(all.ReadingText).IsNotNull();
        release.SetResult();
        await app.SettleAsync();
        await Assert.That(all.VisibleRows()).IsNotEmpty();
    }

    [Test]
    public async Task Opening_the_page_of_all_saves_no_other_days()
    {
        using var app = new CopiedProjects(settings: s => s with { PipelineRuns = new PipelineRunSettings(PipelineRunScope.Mine, 30), PagesOfAll = ["pipelines"] });
        List<int> saved = [];
        app.Test.Services.Settings.Changed += (_, s) => saved.Add(s.PipelineRunOptions.WindowDays);
        app.Shell.Start("pipelines");
        await app.SettleAsync();

        await Assert.That(((PipelinesViewModel)app.Page).Panels.Select(p => p.WindowDays).Distinct()).IsEquivalentTo([30]);
        await Assert.That(saved.Distinct().Where(d => d != 30)).IsEmpty();
    }

    [Test]
    public async Task What_is_chosen_for_the_pane_stays_from_one_projects_row_to_the_next_and_the_tab_is_each_rows_own()
    {
        using var app = await OpenAsync("pullrequests");
        var page = (PullRequestsViewModel)app.Page;
        SelectPull(app, 0, 4821);
        var first = page.Panel.Detail;
        first.ShowTab(PullRequestTab.Files);
        first.FileTree.HideViewed = true;
        first.FileDiff.ToggleResolved();

        // As from one row to the next of one project: the first look is at Overview, and the way back at the tab left.
        SelectPull(app, 1, 4817);
        var second = page.Panel.Detail;
        await Assert.That(second).IsNotSameReferenceAs(first);
        await Assert.That((second.Tab, second.FileTree.HideViewed, second.FileDiff.ShowResolved)).IsEqualTo((PullRequestTab.Overview, true, false));
        SelectPull(app, 0, 4817);
        await Assert.That(page.Panel.Detail.Tab).IsEqualTo(PullRequestTab.Overview);
        second.FileTree.HideViewed = false;
        SelectPull(app, 1, 4817);
        await Assert.That(second.FileTree.HideViewed).IsTrue().Because("the last pane shown had it on");
        SelectPull(app, 0, 4821);
        await Assert.That(page.Panel.Detail.Tab).IsEqualTo(PullRequestTab.Files);
        await app.SettleAsync();
    }

    [Test]
    public async Task What_is_chosen_for_a_log_stays_from_one_projects_run_to_the_next()
    {
        using var app = await OpenAsync("pipelines");
        var page = (PipelinesViewModel)app.Page;
        page.Panels[0].Selection.SelectFirst();
        page.Panel.Detail.JobLog.ShowTimes = false;
        page.Panel.Detail.JobLog.IsStepsGrown = true;
        page.Panels[1].Selection.SelectFirst();
        await Assert.That(page.Panel).IsSameReferenceAs(page.Panels[1]);
        await Assert.That((page.Panel.Detail.JobLog.ShowTimes, page.Panel.Detail.JobLog.IsStepsGrown)).IsEqualTo((false, true));
    }

    [Test]
    [Arguments("view:pipelines")]
    [Arguments("view:library")]
    public async Task The_filter_typed_stays_when_the_first_project_goes_and_comes_back(string view)
    {
        using var app = await OpenAsync("pipelines");
        await Assert.That(app.Shell.StartAction(view)).IsTrue();
        await app.SettleAsync();
        var page = (PipelinesViewModel)app.Page;
        await Assert.That(app.Shell.StartAction("filter:text=orders")).IsTrue();
        var first = app.Projects[0];
        void Refuse(bool isRefused) => app.Test.Services.Settings.Update(s => AccessSettings.Keep(s, isRefused
            ? AccessSettings.Of(s, first.Key).WithRefused([AccessArea.Runs, AccessArea.Library], app.Test.Time.GetUtcNow())
            : AccessSettings.Of(s, first.Key) with { Refused = [] }));

        Refuse(true);
        await SettleFilterAsync();
        await Assert.That(Filters()).IsEquivalentTo(["orders"]);
        Refuse(false);
        await SettleFilterAsync();
        await Assert.That(Filters()).IsEquivalentTo(["orders", "orders"]);
        await Assert.That(view == "view:library" ? page.VariableGroups.Filter : page.Catalog.Filter).IsEqualTo("orders");

        // The first match's runs are read once the box has been still for a while.
        Task SettleFilterAsync()
        {
            app.Test.Time.Advance(PipelineListPanel.FilterQuiet);
            return app.SettleAsync();
        }

        List<string> Filters() => view == "view:library" ? [.. page.VariableGroups.Panels.All.Select(p => p.Filter)] : [.. page.Catalog.Panels.All.Select(p => p.Filter)];
    }

    [Test]
    [Arguments("pullrequests", null)]
    [Arguments("pipelines", null)]
    [Arguments("pipelines", "view:pipelines")]
    public async Task A_token_that_is_not_accepted_is_told_once_and_nothing_is_counted(string page, string? view)
    {
        using var app = new CopiedProjects(3, s => s with { PagesOfAll = [page] }) { Status = (_, _) => HttpStatusCode.Unauthorized };
        app.Shell.Start(page);
        await app.SettleAsync();
        if (view is not null)
        {
            await Assert.That(app.Shell.StartAction(view)).IsTrue();
            await app.SettleAsync();
            var told = ((PipelinesViewModel)app.Page).Catalog.Entries.OfType<EntriesNotice>().Where(n => n.IsError).ToList();
            await Assert.That(told.Select(n => n.Project)).IsEquivalentTo(new string?[] { null });
            return;
        }

        var groups = app.Page is PipelinesViewModel pipelines ? pipelines.AllRuns!.Groups : ((PullRequestsViewModel)app.Page).All!.Groups;
        var errors = groups.All.SelectMany(g => g.Notes).Where(n => n.IsError).ToList();
        await Assert.That(errors.Select(n => n.Project)).IsEquivalentTo(new string?[] { null });
        await Assert.That(groups.All.Select(g => g.Count).Where(c => c is not null)).IsEmpty();
    }

    [Test]
    [Arguments("view:runs")]
    [Arguments("view:pipelines")]
    public async Task Run_pipeline_waits_until_the_pipelines_of_every_project_are_read(string view)
    {
        using var app = new CopiedProjects(settings: s => s with { PagesOfAll = ["pipelines"] });
        app.Shell.Start("sprints");
        await app.SettleAsync();
        var release = new TaskCompletionSource();
        app.Hold = (project, uri) => project == 2 && (uri.Contains("/_apis/build/definitions", StringComparison.Ordinal) || uri.Contains("/_apis/build/builds", StringComparison.Ordinal)) ? release.Task : null;
        app.Shell.NavigateTo("pipelines");
        await Assert.That(app.Shell.StartAction(view)).IsTrue();
        var page = (PipelinesViewModel)app.Page;
        await Wait.UntilAsync(() => view == "view:runs" ? page.Panels[0].Completed.Count > 0 : page.Catalog.Panels.All[0].VisibleRows.Count > 0, "the first project's rows");

        // Only the first project is known to have it so far.
        await Assert.That(app.Shell.StartAction("run-pipeline:41")).IsTrue();
        await Assert.That(app.Test.Services.Actions.IsBusy).IsFalse();
        release.SetResult();
        await app.SettleAsync();
        await Assert.That(app.Shell.Panes.Notice).StartsWith("Several of your projects have that pipeline");
        await Assert.That(app.Test.Services.Actions.IsBusy).IsFalse();
    }

    [Test]
    [Arguments("view:runs")]
    [Arguments("view:pipelines")]
    public async Task Run_pipeline_starts_nothing_while_one_projects_pipelines_cannot_be_read(string view)
    {
        using var app = new CopiedProjects(settings: s => s with { PagesOfAll = ["pipelines"] })
        {
            Status = (project, uri) => project == 2 && uri.Contains("/_apis/build/definitions", StringComparison.Ordinal) ? HttpStatusCode.NotFound : null,
        };
        app.Shell.Start("pipelines");
        await Assert.That(app.Shell.StartAction(view)).IsTrue();
        await app.SettleAsync();

        await Assert.That(app.Shell.StartAction("run-pipeline:41")).IsTrue();
        await app.SettleAsync();
        await Assert.That(app.Shell.Panes.Notice).IsEqualTo("The pipelines of Copy 2 are not known, so nothing was started: choose the project first, Alt with its number.");
        await Assert.That(app.Test.Services.Actions.IsBusy).IsFalse();
    }

    [Test]
    public async Task One_projects_page_that_was_never_read_counts_nothing_and_says_not_that_there_is_none()
    {
        using var app = new CopiedProjects(1) { Status = (_, uri) => uri.Contains("/pullrequests", StringComparison.OrdinalIgnoreCase) ? HttpStatusCode.NotFound : null };
        app.Shell.Start("pullrequests");
        await app.SettleAsync();
        var panel = ((PullRequestsViewModel)app.Page).Panel;
        await Assert.That(panel.Error).IsNotNull();
        await Assert.That((panel.NeedsMyReviewCount, panel.CreatedByMeCount)).IsEqualTo((null, null));
        await Assert.That(panel.IsNeedsMyReviewEmpty || panel.IsCreatedByMeEmpty).IsFalse();

        app.Status = null;
        app.Shell.Refresh();
        await app.SettleAsync();
        await Assert.That(panel.NeedsMyReviewCount).IsEqualTo($"{panel.NeedsMyReview.Listed}");
    }

    [Test]
    public async Task A_project_that_answers_later_takes_nothing_from_who_is_in_the_pane()
    {
        using var app = new CopiedProjects(settings: s => s with { PagesOfAll = ["pullrequests"] });
        app.Shell.Start("sprints");
        await app.SettleAsync();
        var release = new TaskCompletionSource();
        app.Hold = (project, uri) => project == 1 && uri.Contains("/pullrequests?", StringComparison.Ordinal) ? release.Task : null;
        app.Shell.NavigateTo("pullrequests");
        await Wait.UntilAsync(() => app.Page.Subject is not null, "the second project's first row chosen");
        var shown = app.Page.Subject!.Ref;
        app.Shell.Panes.Focus(Pane.Detail);

        release.SetResult();
        await app.SettleAsync();
        await Assert.That(((PullRequestsViewModel)app.Page).All!.Groups.Rows()[0].Selection.HasSelection).IsFalse();
        await Assert.That(app.Page.Subject!.Ref).IsEqualTo(shown);
    }

    private static void SelectPull(CopiedProjects app, int project, int id)
    {
        var name = app.Projects[project].Project;
        var part = ((PullRequestsViewModel)app.Page).All!.Groups.All.SelectMany(g => g.Parts)
            .Single(p => p.Project == name && p.Rows.OfType<PullRequestRowViewModel>().Any(r => r.Id == id));
        part.Selection.SelectRow(part.Rows.OfType<PullRequestRowViewModel>().Single(r => r.Id == id));
    }

    private static async Task HidesAsync(ProjectPipelineRunPanel panel, params int[] ids)
    {
        await Assert.That(panel.Hidden).IsEquivalentTo(ids);
        await Assert.That(panel.Picker.All.Where(i => !i.IsChecked).Select(i => (int)i.Key)).IsEquivalentTo(ids);
        await Assert.That(panel.VisibleRows().Select(r => r.Snapshot!.PipelineId).Intersect(ids)).IsEmpty();
    }

    // The choice of the page's row: 1 for all, 3 for the second project.
    private static async Task ShowAsync(CopiedProjects app, int choice)
    {
        await Assert.That(app.Page.ChooseProject(choice)).IsTrue();
        await app.SettleAsync();
    }

    private static async Task<CopiedProjects> OpenAsync(string page)
    {
        var app = new CopiedProjects(settings: s => s with { PagesOfAll = [page] });
        app.Shell.Start(page);
        await app.SettleAsync();
        return app;
    }
}
