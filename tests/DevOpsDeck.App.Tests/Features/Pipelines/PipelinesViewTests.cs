using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// The Pipelines page's second view, Pipelines, on the default fixture: one row per pipeline by folder with its latest
/// run and its queue state, read with one Definitions - List; the filter and the hidden pipelines; the view remembered;
/// the selected pipeline's pane with its recent runs and Run new.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PipelinesViewTests
{
    private const string DefinitionsWithLatest = "GET Sample Project/_apis/build/definitions?queryOrder=definitionNameAscending&includeLatestBuilds=true&api-version=7.1";

    [Test]
    public async Task The_pipelines_are_listed_by_folder_with_their_latest_run_from_one_request()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await Assert.That(fixtures.Requests).DoesNotContain(DefinitionsWithLatest);

        await ShowPipelinesAsync(page);

        var list = page.PipelineList;
        await Assert.That(list.Groups.Select(g => (g.Title, g.Count))).IsEquivalentTo([("Deploy", 4), ("Docs", 1), ("Services", 6)], CollectionOrdering.Matching);
        await Assert.That(list.Groups[2].Rows.Select(r => r.Name)).IsEquivalentTo(
            ["billing-web CI", "orders-api CI", "orders-api Merge queue", "orders-api PR", "search-indexer CI", "web Nightly"], CollectionOrdering.Matching);
        await Assert.That(fixtures.Requests.Count(r => r == DefinitionsWithLatest)).IsEqualTo(1);

        // orders-api CI: its latest run 9120 is running on feature/retry-policy for Alex Example.
        var ci = Row(list, 41);
        await Assert.That((ci.Status, ci.LatestRun, ci.MetaText)).IsEqualTo((StatusKind.Running, "20261214.4", "feature/retry-policy · Alex Example"));
        await Assert.That(ci.Age).IsNotEmpty();
        await Assert.That(ci.ActiveText).IsEqualTo("1 running");
        await Assert.That(ci.HasQueueBadge).IsFalse();

        // Queued, failed, paused, disabled.
        await Assert.That((Row(list, 42).Status, Row(list, 42).ActiveText)).IsEqualTo((StatusKind.Waiting, "1 queued"));
        await Assert.That((Row(list, 43).Status, Row(list, 43).HasActive)).IsEqualTo((StatusKind.Failed, false));
        await Assert.That((Row(list, 52).QueueBadge, Row(list, 52).QueueBadgeTone)).IsEqualTo(("Paused", BadgeTone.Waiting));
        await Assert.That((Row(list, 45).QueueBadge, Row(list, 45).QueueBadgeTone)).IsEqualTo(("Disabled", BadgeTone.Neutral));
        await Assert.That(Row(list, 45).ToolTip).Contains("Disabled: Azure DevOps queues no run of it.");

        // The first row is selected; its keys are a pipeline's (O), not a run's.
        await Assert.That(list.Detail.Selected!.Id).IsEqualTo(51);
        await Assert.That(page.SubjectName).IsEqualTo("orders-api Deploy");
        await Assert.That(page.Subject).IsNull();
        var map = PipelineKeyboard.MapFor(page);
        await Assert.That(map.Kind).IsEqualTo(PipelineKeyboard.PipelineKind);
        var o = PaneKeys.Route(Pane.List, Avalonia.Input.Key.O, Avalonia.Input.KeyModifiers.None, map);
        await Assert.That((o.Kind, o.Name)).IsEqualTo((KeyRouteKind.Action, PipelineListActions.Open.Name));
        await Assert.That(PaneKeys.Route(Pane.List, Avalonia.Input.Key.R, Avalonia.Input.KeyModifiers.None, map).Kind).IsNotEqualTo(KeyRouteKind.Action);
        await Assert.That(page.StartAction(PipelineListActions.Open.Name)).IsTrue();
        await Assert.That(test.Launcher.Opened.Last().ToString()).EndsWith("/_build?definitionId=51");
    }

    [Test]
    public async Task A_pipeline_without_runs_says_so()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("includeLatestBuilds=true", StringComparison.Ordinal)
            ? body.Replace("\"latestBuild\"", "\"ignoredLatest\"", StringComparison.Ordinal).Replace("\"latestCompletedBuild\"", "\"ignoredCompleted\"", StringComparison.Ordinal)
            : body;
        using var page = await RunPipelineTests.OpenAsync(test);
        await ShowPipelinesAsync(page);

        var row = Row(page.PipelineList, 41);
        await Assert.That((row.Status, row.LatestRun, row.StateText, row.Age, row.MetaText)).IsEqualTo((StatusKind.Neutral, "no runs", "No runs yet", string.Empty, string.Empty));
    }

    [Test]
    public async Task The_filter_matches_the_name_or_folder_and_hidden_pipelines_stay_hidden()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);

        // Hidden in the Runs view: left out of the Pipelines view too, and it says so.
        await Assert.That(page.StartAction("hide-pipeline:docs-site CI")).IsTrue();
        await page.WhenLoadedAsync();
        await ShowPipelinesAsync(page);
        var list = page.PipelineList;
        await Assert.That(list.VisibleRows.Any(r => r.Id == 45)).IsFalse();
        await Assert.That(list.Groups.Select(g => g.Title)).IsEquivalentTo(["Deploy", "Services"], CollectionOrdering.Matching);
        await Assert.That(list.HidingText).IsEqualTo("1 pipeline hidden on this page is left out (the Runs view's pipeline picker shows it again).");

        // Every word, in the name or the folder: "deploy" also finds orders-api Redeploy, in the Deploy folder.
        await Assert.That(page.StartAction("filter:text=orders deploy")).IsTrue();
        await Assert.That(list.VisibleRows.Select(r => r.Id)).IsEquivalentTo([51, 53], CollectionOrdering.Matching);
        await Assert.That(page.StartAction("filter:text=services nightly")).IsTrue();
        await Assert.That(list.VisibleRows.Select(r => r.Id)).IsEquivalentTo([52], CollectionOrdering.Matching);
        await Assert.That(list.Detail.Selected!.Id).IsEqualTo(52);
        await Assert.That(page.StartAction("filter:text=53")).IsTrue();
        await Assert.That(list.VisibleRows.Select(r => r.Id)).IsEquivalentTo([53], CollectionOrdering.Matching);

        await Assert.That(page.StartAction("filter:text=nothing like it")).IsTrue();
        await Assert.That(list.Groups).IsEmpty();
        await Assert.That(list.NoMatchText).IsEqualTo("No pipeline matches \"nothing like it\".");
        await Assert.That(list.Detail.HasSelection).IsFalse();

        await Assert.That(page.StartAction(PipelinesViewModel.ClearFiltersAction)).IsTrue();
        await Assert.That(list.VisibleRows.Count).IsEqualTo(10);
    }

    [Test]
    public async Task The_views_keys_switch_as_the_tabs_do_and_keep_the_selection_the_filters_and_the_requests()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await Assert.That(page.StartAction("select-run:9141")).IsTrue();
        await Assert.That(page.StartAction("filter:text=orders")).IsTrue();
        await page.WhenLoadedAsync();
        var run = page.SubjectName;
        await Assert.That(page.Views.Tabs.Select(t => (t.Name, t.IsSelected))).IsEquivalentTo([("Runs", true), ("Pipelines", false)], CollectionOrdering.Matching);

        // Ctrl+2 from the detail pane: the Pipelines view, with the focus on the list.
        page.Panes.Focus(Pane.Detail);
        await Assert.That(PressView(page, Avalonia.Input.Key.D2)).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That((page.IsPipelinesView, page.Panes.Focused)).IsEqualTo((true, Pane.List));
        await Assert.That(page.Views.Tabs.Select(t => t.IsSelected)).IsEquivalentTo([false, true], CollectionOrdering.Matching);
        await Assert.That(test.Services.Settings.Current.PipelineRunOptions.View).IsEqualTo(PipelinesPageView.Pipelines);
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "43")).IsTrue();
        await page.WhenLoadedAsync();

        // Back and forth: each view keeps its own selection and filter.
        await Assert.That(PressView(page, Avalonia.Input.Key.D1)).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That((page.SubjectName, page.Filters.Text)).IsEqualTo((run, "orders"));
        page.Views.Tabs[1].Command.Execute(null);
        await page.WhenLoadedAsync();
        await Assert.That(page.PipelineList.Detail.Selected!.Id).IsEqualTo(43);

        // The view already shown reads nothing and changes nothing.
        var before = fixtures.Requests.Count;
        await Assert.That(PressView(page, Avalonia.Input.Key.D2)).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
        page.OnHidden();
    }

    private static bool PressView(PipelinesViewModel page, Avalonia.Input.Key key) =>
        PaneKeys.Apply(PaneKeys.Route(page.Panes.Focused, key, Avalonia.Input.KeyModifiers.Control, PipelineKeyboard.MapFor(page) with { ViewCount = page.Views.Tabs.Count }), page, out _);

    [Test]
    public async Task The_view_is_remembered_and_only_the_shown_view_reads()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using (var page = await RunPipelineTests.OpenAsync(test))
        {
            await ShowPipelinesAsync(page);
            await Assert.That(test.Services.Settings.Current.PipelineRunOptions.View).IsEqualTo(PipelinesPageView.Pipelines);

            // The runs' list is let go; a refresh reads only the pipelines and the selected one's runs.
            await Assert.That(ProjectPipelineRunLists.Peek(page.Panel.Connection)).IsNull();
            var before = fixtures.Requests.Count;
            await RefreshAsync(page);
            await page.WhenLoadedAsync();
            await Assert.That(fixtures.Requests.Skip(before)).IsEquivalentTo(
                [DefinitionsWithLatest, "GET Sample Project/_apis/build/builds?definitions=51&queryOrder=queueTimeDescending&$top=12&api-version=7.1"],
                CollectionOrdering.Any);
            page.OnHidden();
        }

        // A new page opens in the Pipelines view.
        using var again = await RunPipelineTests.OpenAsync(test);
        await Assert.That(again.IsPipelinesView).IsTrue();
        await Assert.That(again.PipelineList.VisibleRows.Count).IsEqualTo(11);

        // Back to the runs.
        await Assert.That(again.StartAction(PipelinesViewModel.ViewAction + "runs")).IsTrue();
        await again.WhenLoadedAsync();
        await Assert.That(again.IsRunsView).IsTrue();
        await Assert.That(again.Panel.Detail.HasSelection).IsTrue();
        await Assert.That(test.Services.Settings.Current.PipelineRunOptions.View).IsEqualTo(PipelinesPageView.Runs);
        await Assert.That(again.StartAction(PipelinesViewModel.ViewAction + "neither")).IsFalse();
        again.OnHidden();
    }

    [Test]
    public async Task The_selected_pipelines_recent_runs_open_beside()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var page = await RunPipelineTests.OpenAsync(test, opener);
        await ShowPipelinesAsync(page);

        var before = fixtures.Requests.Count;
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "41")).IsTrue();
        await page.WhenLoadedAsync();
        var detail = page.PipelineList.Detail;

        // One Builds - List of its newest twelve, newest first.
        await Assert.That(fixtures.Requests.Skip(before)).IsEquivalentTo(["GET Sample Project/_apis/build/builds?definitions=41&queryOrder=queueTimeDescending&$top=12&api-version=7.1"]);
        await Assert.That(detail.RecentRuns.Count).IsEqualTo(12);
        await Assert.That(detail.RecentRuns[0].Id).IsEqualTo(9120);
        await Assert.That(detail.FolderText).IsEqualTo("Services");
        await Assert.That(page.Links).IsSameReferenceAs(detail.Links);

        // j/k and Enter in the pane, as on any pane: the second run opens beside.
        await Assert.That(detail.Links.Move(1)).IsTrue();
        await Assert.That(detail.Links.Move(1)).IsTrue();
        await Assert.That(detail.Links.OpenCurrent()).IsTrue();
        await Assert.That(opener.Opened.Single()).IsEqualTo(PipelineRunItemTab.RefOf(detail.RecentRuns[1].Id));

        // Ctrl+click: in the browser.
        await detail.Links.OpenInBrowserAsync(detail.Links.Items[0]);
        await Assert.That(test.Launcher.Opened.Last().ToString()).EndsWith("/_build/results?buildId=9120");

        // A pipeline whose read fails says so.
        fixtures.Capture.Status = (_, uri) => uri.Contains("definitions=43&", StringComparison.Ordinal) ? System.Net.HttpStatusCode.InternalServerError : null;
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "43")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(detail.Recent.Error).StartsWith("Could not read the pipeline's recent runs");
        await Assert.That(detail.RecentRuns).IsEmpty();
        await Assert.That(detail.NoRecentRunsText).IsNull();
    }

    [Test]
    public async Task Run_new_is_refused_for_a_deploy_or_disabled_pipeline_before_any_read_though_a_deploy_pipelines_runs_are_listed_and_a_paused_one_warns()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await ShowPipelinesAsync(page);
        var detail = page.PipelineList.Detail;

        // web Deploy (50): its recent runs are read and listed (reading runs starts none), but the button says to use
        // Deploy, and nothing is read for Run new.
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "50")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(detail.RecentRuns.Count).IsEqualTo(10);
        await Assert.That(detail.RunNewAction.UnavailableReason).IsEqualTo(RunPipelineRules.DeployPipelineReason);
        var before = fixtures.Requests.Count;
        await Assert.That(page.StartAction(PipelineListActions.RunNew.Name)).IsFalse();
        await Assert.That(page.StartAction(ProjectPipelineRunPanel.RunPipelineAction + "50")).IsFalse();
        await page.WhenLoadedAsync();
        await Assert.That(test.Services.Actions.Pending).IsNull();
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/build/definitions/", StringComparison.Ordinal))).IsFalse();

        // docs-site CI (45), disabled: the button is off with why, before anything is read; nor from the palette's action.
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "45")).IsTrue();
        await page.WhenLoadedAsync();
        before = fixtures.Requests.Count;
        await Assert.That(detail.RunNewAction.UnavailableReason).IsEqualTo("Disabled in Azure DevOps: it queues no run until the pipeline is enabled again there.");
        await Assert.That(detail.RunNewWarning).IsNull();
        await Assert.That(page.StartAction(PipelineListActions.RunNew.Name)).IsFalse();
        await Assert.That(page.StartAction(ProjectPipelineRunPanel.RunPipelineAction + "45")).IsFalse();
        await Assert.That(test.Services.Actions.Pending).IsNull();
        await Assert.That(fixtures.Requests.Skip(before)).IsEmpty();

        // web Nightly (52), paused: the pane says what that means and Run new warns; it reads it and opens at its default branch.
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "52")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(detail.QueueStateText).IsEqualTo("Paused: new runs are queued but do not start until the pipeline is resumed.");
        await Assert.That(detail.RunNewWarning).IsEqualTo(PipelineListRules.PausedRunNewWarning);
        await Assert.That(detail.RunNewAction.CanRun).IsTrue();
        await Assert.That(page.StartAction(PipelineListActions.RunNew.Name)).IsTrue();
        await page.WhenLoadedAsync();
        var form = (RunPipelineForm)(await test.Services.Actions.WhenConfirmingAsync()).Form!;
        await Assert.That(form.PipelineName).IsEqualTo("web Nightly");
        await Assert.That(form.Branch.Text).IsEqualTo("main");
        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task The_palette_switches_the_view_and_offers_its_commands()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start(PipelinesFeature.PageKey);
        await shell.WhenIdleAsync();

        var titles = shell.BuildCommands().Select(c => c.Title).ToList();
        await Assert.That(titles).Contains("Pipelines: show the pipelines");
        await Assert.That(titles).DoesNotContain("Pipelines: show the runs");
        shell.BuildCommands().Single(c => c.Title == "Pipelines: show the pipelines").Run();
        await shell.WhenIdleAsync();
        var page = (PipelinesViewModel)shell.CurrentPage!;
        await page.WhenLoadedAsync();
        await Assert.That(page.IsPipelinesView).IsTrue();

        titles = [.. shell.BuildCommands().Select(c => c.Title)];
        await Assert.That(titles).Contains("Pipelines: show the runs");
        await Assert.That(titles).Contains("Pipelines: filter by name");
        await Assert.That(titles).DoesNotContain("Pipelines: show my runs");
        await Assert.That(titles).DoesNotContain("Pipelines: clear the filter");
        await Assert.That(titles).Contains("Pipeline: run new…");
        await Assert.That(titles).Contains("Pipeline: open in browser");
        await Assert.That(titles.Where(t => t.StartsWith("Run pipeline: ", StringComparison.Ordinal)).Order()).IsEquivalentTo(
            ["Run pipeline: billing-web CI…", "Run pipeline: docs-site CI…", "Run pipeline: orders-api CI…", "Run pipeline: orders-api Merge queue…", "Run pipeline: orders-api PR…", "Run pipeline: search-indexer CI…", "Run pipeline: web Nightly…"],
            CollectionOrdering.Matching);

        // "Run pipeline: …" selects the pipeline and opens Run new.
        shell.BuildCommands().Single(c => c.Title == "Run pipeline: search-indexer CI…").Run();
        await page.WhenLoadedAsync();
        await Assert.That(page.PipelineList.Detail.Selected!.Id).IsEqualTo(43);
        var form = (RunPipelineForm)(await test.Services.Actions.WhenConfirmingAsync()).Form!;
        await Assert.That(form.Branch.Text).IsEqualTo("develop");
        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task Moving_the_selection_crosses_the_folders()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await ShowPipelinesAsync(page);

        // The last of Deploy, then the first of Docs and of Services.
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "50")).IsTrue();
        await Assert.That(((PipelineRowViewModel)page.MoveSelection(1)!).Id).IsEqualTo(45);
        await Assert.That(((PipelineRowViewModel)page.MoveSelection(1)!).Id).IsEqualTo(42);
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "999")).IsFalse();
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "x")).IsFalse();
    }

    [Test]
    public async Task Shown_again_the_view_keeps_its_selected_pipeline_without_emptying_or_reading_another()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await ShowPipelinesAsync(page);
        var list = page.PipelineList;
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "43")).IsTrue();
        await page.WhenLoadedAsync();
        var emptied = false;
        list.Groups.CollectionChanged += (_, _) => emptied |= list.Groups.Count == 0;
        list.Detail.Selection.SelectionChanged += (_, _) => emptied |= list.Detail.Selected?.Id != 43;

        // To the runs and back, then off the page and back.
        var before = fixtures.Requests.Count;
        await Assert.That(page.StartAction(PipelinesViewModel.ViewAction + "runs")).IsTrue();
        await page.WhenLoadedAsync();
        await ShowPipelinesAsync(page);
        await Assert.That(list.Detail.Selected!.Id).IsEqualTo(43);
        page.OnHidden();
        page.OnShown();
        await Assert.That(list.Groups.Count).IsEqualTo(3);
        await page.WhenLoadedAsync();

        await Assert.That(list.Detail.Selected!.Id).IsEqualTo(43);
        await Assert.That(emptied).IsFalse();
        await Assert.That(fixtures.Requests.Skip(before).Where(r => r.Contains("$top=12", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(list.Detail.RecentRuns.Count).IsGreaterThan(0);
    }

    [Test]
    public async Task The_recent_runs_are_read_again_on_refresh_after_a_failure_after_run_new_and_when_the_latest_run_changes()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await ShowPipelinesAsync(page);
        var detail = page.PipelineList.Detail;
        const string Runs41 = "GET Sample Project/_apis/build/builds?definitions=41&queryOrder=queueTimeDescending&$top=12&api-version=7.1";

        // A failed read, then F5: read again and shown.
        fixtures.Capture.Status = (_, uri) => uri.Contains("definitions=41&", StringComparison.Ordinal) ? System.Net.HttpStatusCode.InternalServerError : null;
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "41")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(detail.Recent.Error).IsNotNull();
        fixtures.Capture.Status = null;
        await RefreshAsync(page);
        await page.WhenLoadedAsync();
        await Assert.That(detail.Recent.Error).IsNull();
        await Assert.That(detail.RecentRuns.Count).IsEqualTo(12);

        // Refresh: the runs shown stay until the answer replaces them, and the cursor stays on its run.
        await Assert.That(detail.Links.Move(1)).IsTrue();
        await Assert.That(detail.Links.Move(1)).IsTrue();
        var before = fixtures.Requests.Count(r => r == Runs41);
        page.Refresh();
        await Assert.That(detail.RecentRuns.Count).IsEqualTo(12);
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Count(r => r == Runs41)).IsEqualTo(before + 1);
        await Assert.That(((PipelineRunRowViewModel)detail.Links.Current!.Value).Id).IsEqualTo(detail.RecentRuns[1].Id);

        // After Run new.
        page.PipelineList.RefreshAfterRunNew();
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Count(r => r == Runs41)).IsEqualTo(before + 2);

        // A poll that shows the same latest run reads nothing more; one that shows another reads them again.
        await PollAsync(page);
        await Assert.That(fixtures.Requests.Count(r => r == Runs41)).IsEqualTo(before + 2);

        // The next one does, though a little under a minute after the recent runs came: one of them is still going.
        test.Time.Advance(TimeSpan.FromSeconds(59));
        await PollAsync(page);
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Count(r => r == Runs41)).IsEqualTo(before + 3);
        before++;
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("includeLatestBuilds=true", StringComparison.Ordinal)
            ? body.Replace("\"id\": 9120,", "\"id\": 9190,", StringComparison.Ordinal)
            : body;
        await PollAsync(page);
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Count(r => r == Runs41)).IsEqualTo(before + 3);
    }

    [Test]
    public async Task Typing_in_the_filter_reads_the_first_matchs_runs_once_the_box_is_still_and_a_picked_row_at_once()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await ShowPipelinesAsync(page);
        var list = page.PipelineList;
        var before = Builds(fixtures);

        // Each keystroke may move the automatic selection to the first match (search-indexer Deploy, 54, from "se"): no
        // request yet.
        foreach (var text in new[] { "s", "se", "sea", "search" })
        {
            list.Filter = text;
            test.Time.Advance(TimeSpan.FromMilliseconds(100));
        }

        await Assert.That(list.Detail.Selected!.Id).IsEqualTo(54);
        await Assert.That(Builds(fixtures)).IsEqualTo(before);

        // Still for long enough: one read, for the match shown.
        test.Time.Advance(PipelineListPanel.FilterQuiet);
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Count(r => r.Contains("builds?definitions=54&", StringComparison.Ordinal) && r.Contains("$top=12", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(Builds(fixtures)).IsEqualTo(before + 1);

        // A row the user picks is read at once, though the box was just typed in.
        list.Filter = "searc";
        list.Filter = "search";
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "43")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(Builds(fixtures)).IsEqualTo(before + 2);
    }

    [Test]
    public async Task The_count_says_at_least_and_follows_the_run_lists_the_app_holds()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var project = ProjectPipelineRunLists.Acquire(test.Services.Connection.Current!, test.Services.Sync);
        await project.Value.WhenLoadedAsync();
        test.Services.Settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { View = PipelinesPageView.Pipelines } });
        using var page = new PipelinesViewModel(test.Services.Connection.Current!, test.Services, new PaneFocus());
        page.OnShown();
        await page.WhenLoadedAsync();
        var list = page.PipelineList;

        // web Deploy (50): its latest run 9133 and the project's 9132 and 9130.
        await Assert.That(Row(list, 50).ActiveText).IsEqualTo("3 running");
        await Assert.That(Row(list, 50).ActiveToolTip).StartsWith("At least 3 running: counted from the runs the app has read");

        // The project's list read again with 9130 finished: the row counts 2, without a read of its own.
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/_apis/build/builds?", StringComparison.Ordinal) && !uri.Contains("$top=12", StringComparison.Ordinal)
            ? Regex.Replace(body, "(\"id\": 9130,[\\s\\S]*?\"status\": )\"inProgress\"", "$1\"completed\"")
            : body;
        var source = project.Value.Source;
        var parked = await source.ParkedAsync(0);
        var again = source.ParkedAsync(parked.Number);
        var own = fixtures.Requests.Count(r => r.Contains("includeLatestBuilds", StringComparison.Ordinal));
        project.Value.RefreshNow();
        await again;
        await Assert.That(Row(list, 50).ActiveText).IsEqualTo("2 running");
        await Assert.That(fixtures.Requests.Count(r => r.Contains("includeLatestBuilds", StringComparison.Ordinal))).IsEqualTo(own);
        page.OnHidden();
    }

    [Test]
    public async Task Run_new_from_the_view_offers_the_branches_of_the_pipelines_recent_runs()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { View = PipelinesPageView.Pipelines } });
        using var page = await RunPipelineTests.OpenAsync(test);
        await Assert.That(ProjectPipelineRunLists.Peek(page.PipelineList.Connection)).IsNull();
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "43")).IsTrue();
        await page.WhenLoadedAsync();
        var branches = page.PipelineList.Detail.RecentRuns.Select(r => r.Snapshot!.SourceBranch).Distinct().ToList();

        await Assert.That(page.StartAction(PipelineListActions.RunNew.Name)).IsTrue();
        await page.WhenLoadedAsync();
        var form = (RunPipelineForm)(await test.Services.Actions.WhenConfirmingAsync()).Form!;
        await Assert.That(form.Branch.Known[0]).IsEqualTo("develop");
        await Assert.That(form.Branch.Known).Contains("feature/synonyms");
        await Assert.That(form.Branch.Known.Count).IsGreaterThanOrEqualTo(branches.Count(b => b!.StartsWith("refs/heads/", StringComparison.Ordinal)));
        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task The_footers_esc_follows_the_shown_view()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await Assert.That(page.StartAction("select-run:9141")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.Detail.StartAction("open-job:Build and test")).IsTrue();
        await page.Panel.Detail.JobLog.Loaded;
        await Assert.That(page.DetailEscHint).IsEqualTo("stages");

        var raised = new List<string?>();
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        await ShowPipelinesAsync(page);
        await Assert.That(page.DetailEscHint).IsNull();
        await Assert.That(raised).Contains(nameof(PipelinesViewModel.DetailEscHint));
        await Assert.That(page.StartAction(PipelinesViewModel.ViewAction + "runs")).IsTrue();
        await Assert.That(page.DetailEscHint).IsEqualTo("stages");
    }

    [Test]
    public async Task Folders_are_one_group_whatever_their_case_a_moved_pipeline_is_never_in_two_and_rows_of_gone_pipelines_go()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        var stage = 0;
        fixtures.Capture.MapBody = (uri, body) => !uri.Contains("includeLatestBuilds=true", StringComparison.Ordinal)
            ? body
            : stage switch
            {
                // docs-site CI in "\\services": the Services group.
                0 => body.Replace("\"\\\\Docs\"", "\"\\\\services\"", StringComparison.Ordinal),

                // Then web Nightly moved to \Deploy, and orders-api Redeploy (53) deleted.
                _ => Regex.Replace(
                    body.Replace("\"\\\\Docs\"", "\"\\\\services\"", StringComparison.Ordinal),
                    "(\"id\": 52,\\s*\"name\": \"web Nightly\",\\s*\"path\": )\"\\\\\\\\Services\"",
                    "$1\"\\\\Deploy\"").Replace("\"id\": 53,\n", "\"id\": 0,\n", StringComparison.Ordinal).Replace("\"id\": 53,\r\n", "\"id\": 0,\r\n", StringComparison.Ordinal),
            };
        using var page = await RunPipelineTests.OpenAsync(test);
        await ShowPipelinesAsync(page);
        var list = page.PipelineList;
        await Assert.That(list.Groups.Select(g => (g.Title, g.Count))).IsEquivalentTo([("Deploy", 4), ("Services", 7)], CollectionOrdering.Matching);
        await Assert.That(list.KeptRows).IsEqualTo(11);

        var twice = false;
        foreach (var group in list.Groups)
        {
            group.Rows.CollectionChanged += (_, _) => twice |= list.Groups.SelectMany(g => g.Rows).GroupBy(r => r.Id).Any(g => g.Count() > 1);
        }

        stage = 1;
        await RefreshAsync(page);
        await Assert.That(twice).IsFalse();
        await Assert.That(list.Groups[0].Rows.Select(r => r.Id)).Contains(52);
        await Assert.That(list.Groups[1].Rows.Select(r => r.Id)).DoesNotContain(52);
        await Assert.That(list.VisibleRows.Any(r => r.Id == 53)).IsFalse();
        await Assert.That(list.KeptRows).IsEqualTo(10);
    }

    // The cap is said.
    [Test]
    public async Task More_than_5000_pipelines_shows_the_first_5000_and_says_so()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("includeLatestBuilds=true", StringComparison.Ordinal)
            ? "{ \"count\": 5001, \"value\": [" + string.Join(',', Enumerable.Range(1, 5001).Select(i => $"{{ \"id\": {i}, \"name\": \"pipeline {i:D4}\", \"path\": \"\\\\\" }}")) + "] }"
            : body;
        using var page = await RunPipelineTests.OpenAsync(test);
        await ShowPipelinesAsync(page);

        await Assert.That(page.PipelineList.VisibleRows.Count).IsEqualTo(5000);
        await Assert.That(page.PipelineList.CutText).IsEqualTo("Showing the first 5,000 pipelines, by name.");
        await Assert.That(page.PipelineList.Groups.Single().Title).IsEqualTo(PipelineListRules.RootTitle);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("includeLatestBuilds", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task A_saved_view_or_scope_the_app_does_not_offer_opens_the_runs_for_everyone()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { View = (PipelinesPageView)7, Scope = (PipelineRunScope)9 } });
        using var page = await RunPipelineTests.OpenAsync(test);

        await Assert.That(page.IsRunsView).IsTrue();
        await Assert.That(page.SelectedScope.Scope).IsEqualTo(PipelineRunScope.Everyone);
    }

    [Test]
    public async Task The_footers_subject_follows_a_renamed_pipeline()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await ShowPipelinesAsync(page);
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "51")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.SubjectName).IsEqualTo("orders-api Deploy");
        var raised = new List<string?>();
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        fixtures.Capture.MapBody = (uri, body) => uri.Contains("includeLatestBuilds=true", StringComparison.Ordinal)
            ? body.Replace("\"name\": \"orders-api Deploy\"", "\"name\": \"orders-api Release\"", StringComparison.Ordinal)
            : body;
        await RefreshAsync(page);

        await Assert.That(page.SubjectName).IsEqualTo("orders-api Release");
        await Assert.That(raised).Contains(nameof(PipelinesViewModel.SubjectName));
    }

    internal static async Task ShowPipelinesAsync(PipelinesViewModel page)
    {
        await Assert.That(page.StartAction(PipelinesViewModel.ViewAction + "pipelines")).IsTrue();
        await page.WhenLoadedAsync();
    }

    private static async Task RefreshAsync(PipelinesViewModel page)
    {
        var source = page.PipelineList.Lists!.Source;
        var parked = await source.ParkedAsync(0);
        var again = source.ParkedAsync(parked.Number);
        page.Refresh();
        await again;
    }

    // The list's own poll (no Refresh): the source refreshes as its interval would.
    private static async Task PollAsync(PipelinesViewModel page)
    {
        var source = page.PipelineList.Lists!.Source;
        var parked = await source.ParkedAsync(0);
        var again = source.ParkedAsync(parked.Number);
        source.RefreshNow();
        await again;
    }

    private static int Builds(DefaultFixtures fixtures) => fixtures.Requests.Count(r => r.Contains("$top=12", StringComparison.Ordinal));

    private static PipelineRowViewModel Row(PipelineListPanel list, int id) => list.VisibleRows.Single(r => r.Id == id);

    private sealed class RecordingOpener : IItemOpener
    {
        public List<ItemRef> Opened { get; } = [];

        public IItemTab? OpenBeside(ItemRef item)
        {
            Opened.Add(item);
            return null;
        }
    }
}
