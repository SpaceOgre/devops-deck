using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.MyWork;

/// <remarks>
/// Runs on one thread with its own synchronization context, as the app's UI thread: the pages' sync sources then
/// apply their lists one at a time, as they do in the app, instead of from two pool threads at once.
/// </remarks>
[TestExecutor<DedicatedThreadExecutor>]
public class MyWorkViewModelTests
{
    // Without approvals unless asked: they come first and would take the page's first row.
    private static async Task<(DefaultFixtures Fixtures, TestServices Test, MyWorkViewModel Home)> OpenAsync(bool withApprovals = false, Func<ConnectionProfile, ConnectionProfile>? profile = null)
    {
        var fixtures = new DefaultFixtures(withApprovals: withApprovals, profile: profile);
        var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        _ = test.Services.Connection.VerifyAsync();
        var home = new MyWorkViewModel(test.Services);
        home.OnShown();
        await home.WhenLoadedAsync();
        return (fixtures, test, home);
    }

    [Test]
    public async Task Shows_who_is_signed_in_and_my_work_items_by_sprint_in_phase_order()
    {
        var (fixtures, test, home) = await OpenAsync();
        using var _ = fixtures;
        using var __ = test;
        using var ___ = home;

        await Assert.That(home.SignedInAs).IsEqualTo("Alex Example");
        await Assert.That(home.Team).IsEqualTo("Sample Project Team");
        var groups = home.WorkItems!.Groups;
        await Assert.That(groups.Select(g => g.Title)).IsEquivalentTo(
            ["Sprint 22 · releasing · 2 days left", "Sprint 23 · test · 5 days left", "Sprint 24 · development · 14 days left"],
            CollectionOrdering.Matching);
        await Assert.That(groups.Select(g => g.Phase!.Value)).IsEquivalentTo([SprintPhase.Releasing, SprintPhase.Test, SprintPhase.Development], CollectionOrdering.Matching);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Rows_group_under_their_story_and_a_story_that_is_not_mine_heads_its_group()
    {
        var (fixtures, test, home) = await OpenAsync();
        using var _ = fixtures;
        using var __ = test;
        using var ___ = home;

        var testSprint = home.WorkItems!.Groups[1].Rows;
        await Assert.That(testSprint.Select(r => (r.Id, r.Kind))).IsEquivalentTo(
            [(4110, WorkItemRowKind.Story), (4111, WorkItemRowKind.Child), (4112, WorkItemRowKind.Child), (4113, WorkItemRowKind.Child), (4114, WorkItemRowKind.Standalone)],
            CollectionOrdering.Matching);
        var story = testSprint[0];
        await Assert.That(story.Snapshot!.IsMine).IsFalse();
        await Assert.That(story.Metadata).IsEqualTo("Robin Sample");
        await Assert.That(home.WorkItems.Groups[1].Count).IsEqualTo("4");

        var development = home.WorkItems.Groups[2].Rows;
        await Assert.That(development.Last().Id).IsEqualTo(4124);
        await Assert.That(development.Last().Kind).IsEqualTo(WorkItemRowKind.Standalone);
        await Assert.That(development.Last().Parent).IsEqualTo("Feature 4090 · Billing revamp");
        var task = testSprint[2];
        await Assert.That(task.IconKey).IsEqualTo("Icon.Task");
        await Assert.That(task.State).IsEqualTo("In review");
        await Assert.That(task.StateColour).IsEqualTo(new HexColour(0x77, 0x3b, 0x93));
        await Assert.That(task.StateStatus).IsEqualTo(StatusKind.Running);

        // Active and Pull Request are both in progress, yet each shows its own colour.
        var active = testSprint[4];
        await Assert.That(active.State).IsEqualTo("Active");
        await Assert.That(active.StateStatus).IsEqualTo(StatusKind.Running);
        await Assert.That(active.StateColour).IsEqualTo(new HexColour(0x00, 0x7a, 0xcc));

        // The bug's New has no colour in the fixture: the row falls back to its category's status.
        var bug = testSprint[3];
        await Assert.That(bug.State).IsEqualTo("New");
        await Assert.That(bug.StateColour).IsNull();
        await Assert.That(bug.StateStatus).IsEqualTo(StatusKind.Neutral);
        await Assert.That(task.Age).IsEqualTo("1h");
        await Assert.That(task.Sprint).IsEqualTo("Sprint 23 · test · 5 days left");
        await Assert.That(task.Parent).IsEqualTo("User Story 4110 · Search orders by customer reference");

        // Each type's own colour: blue story, yellow task, red bug; the feature has none (a neutral icon).
        await Assert.That(story.TypeColour).IsEqualTo(new HexColour(0x00, 0x9C, 0xCC));
        await Assert.That(task.TypeColour).IsEqualTo(new HexColour(0xF2, 0xCB, 0x1D));
        await Assert.That(bug.TypeColour).IsEqualTo(new HexColour(0xCC, 0x29, 0x3D));
        await Assert.That(task.ParentIconKey).IsEqualTo("Icon.Story");
        await Assert.That(task.ParentTypeColour).IsEqualTo(story.TypeColour);
        await Assert.That(development.Last().ParentIconKey).IsEqualTo("Icon.Feature");
        await Assert.That(development.Last().ParentTypeColour).IsNull();
    }

    [Test]
    public async Task Home_opens_each_pull_request_on_the_tab_it_was_left_on()
    {
        var (fixtures, test, home) = await OpenAsync();
        using var _ = fixtures;
        using var __ = test;
        using var ___ = home;
        var detail = home.PullRequests!.Detail;
        var first = detail.Selected!;

        await Assert.That(detail.StartAction("tab:comments")).IsTrue();
        home.WorkItems!.Detail.Selected = home.WorkItems.Groups[1].Rows[2];
        detail.Selected = home.PullRequests.CreatedByMe[0];
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Overview);

        detail.Selected = first;
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Comments);
    }

    [Test]
    public async Task One_selection_across_pull_requests_and_work_items()
    {
        var (fixtures, test, home) = await OpenAsync();
        using var _ = fixtures;
        using var __ = test;
        using var ___ = home;

        // The first row of the page (a pull request) is selected at first.
        await Assert.That(home.PullRequests!.Detail.Selected!.Id).IsEqualTo(4830);
        await Assert.That(home.ShowsPullRequest).IsTrue();
        await Assert.That(home.ShowsWorkItem).IsFalse();

        var row = home.WorkItems!.Groups[1].Rows[2];
        home.WorkItems.Detail.Selected = row;

        await Assert.That(home.PullRequests.Detail.Selected).IsNull();
        await Assert.That(home.ShowsWorkItem).IsTrue();
        await Assert.That(home.ShowsPullRequest).IsFalse();
        await Assert.That(home.Selected).IsSameReferenceAs(row);

        home.PullRequests.Detail.Selected = home.PullRequests.CreatedByMe[0];

        await Assert.That(home.WorkItems.Detail.Selected).IsNull();
        await Assert.That(home.ShowsPullRequest).IsTrue();
    }

    [Test]
    public async Task Approvals_waiting_for_me_come_first_in_the_one_selection_and_take_their_own_actions()
    {
        var (fixtures, test, home) = await OpenAsync(withApprovals: true);
        using var _ = fixtures;
        using var __ = test;
        using var ___ = home;
        var approvals = home.Approvals!;

        // The page starts on the approval waiting longest; the footer names A and X instead of T.
        await Assert.That(approvals.IsShown).IsTrue();
        await Assert.That(approvals.Rows.Select(r => r.Title)).IsEquivalentTo(["orders-api Deploy", "web Deploy"], CollectionOrdering.Matching);
        await Assert.That(home.Selected).IsSameReferenceAs(approvals.Rows[0]);
        await Assert.That(home.ShowsApproval).IsTrue();
        await Assert.That(home.ShowsWorkItemKeys).IsFalse();

        // j/k: from the last approval into the pull requests, and back.
        approvals.Detail.Selected = approvals.Rows[^1];
        await Assert.That(home.MoveSelection(1)).IsSameReferenceAs(home.PullRequests!.NeedsMyReview[0]);
        await Assert.That(home.ShowsApproval).IsFalse();
        await Assert.That(home.MoveSelection(-1)).IsSameReferenceAs(approvals.Rows[^1]);
        await Assert.That(home.PullRequests.Detail.Selected).IsNull();

        // The palette offers the approval's commands only.
        var shell = new ShellBuilder();
        PullRequestsFeature.Register(shell);
        PipelinesFeature.Register(shell);
        var context = new FeatureContext(test.Services, new RecordingNavigator { CurrentPage = home });
        var titles = shell.Registry.CommandSources.SelectMany(source => source(context))
            .Concat(shell.Registry.SubjectCommandSources.SelectMany(source => source(context, home.SubjectContent!)))
            .Select(c => c.Title).Where(t => !t.StartsWith("Pull requests: view ", StringComparison.Ordinal)).ToList();
        await Assert.That(titles.Where(t => !t.EndsWith(" beside", StringComparison.Ordinal))).IsEquivalentTo(
            ["Deploy approval: approve", "Deploy approval: reject", "Deploy approval: open the run in browser", "Deploy approval: copy id", "Deploy approval: copy link"], CollectionOrdering.Matching);

        // Its links (the run, and the newer run when there is one) open beside from the palette.
        await Assert.That(titles.Count(t => t.StartsWith("Deploy approval: open ", StringComparison.Ordinal) && t.EndsWith(" beside", StringComparison.Ordinal))).IsEqualTo(approvals.Detail.Links.Count);

        // The superseded one, then Reject: the dialog warns, and sending refreshes the approvals and the runs.
        await Assert.That(home.StartAction(ApprovalPanel.SelectSupersededAction)).IsTrue();
        await Assert.That(approvals.Detail.Selected!.HasNewer).IsTrue();
        await Assert.That(approvals.Detail.Selected!.NewerText).IsEqualTo("Later run");
        var approvalsRefreshed = approvals.Lists.Source.ParkedAsync(0);
        await approvalsRefreshed;
        var runsSource = home.PipelineRuns!.Lists.Source;
        var runsParked = runsSource.ParkedAsync(0);
        await runsParked;
        var approvalsAgain = approvals.Lists.Source.ParkedAsync(approvalsRefreshed.Result.Number);
        var runsAgain = runsSource.ParkedAsync(runsParked.Result.Number);
        await Assert.That(home.StartAction(ApprovalActions.Reject.Name)).IsTrue();
        var dialog = await test.Services.Actions.WhenConfirmingAsync();
        // The pipeline's words until home's deploy targets are read, the targets' words once they are: either
        // names the newer run 9132.
        await Assert.That(dialog.Warning is { } warning
            && (warning.StartsWith("A run queued later, web Deploy release-20261214.3", StringComparison.Ordinal)
                || warning.StartsWith("main @ 0b1c2d3 also waits for approval at web · Prod (run 9132) and was queued later", StringComparison.Ordinal))).IsTrue();
        await Assert.That(dialog.IsDestructive).IsTrue();
        test.Services.Actions.Confirm();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await approvalsAgain;
        await runsAgain;
        await Assert.That(fixtures.Bodies.Single(b => b.Method == "PATCH").Body).Contains("\"status\":\"rejected\"");
    }

    [Test]
    public async Task J_and_k_move_from_the_pull_requests_through_the_runs_into_the_work_items_and_back()
    {
        var (fixtures, test, home) = await OpenAsync();
        using var _ = fixtures;
        using var __ = test;
        using var ___ = home;
        home.PullRequests!.Detail.Selected = home.PullRequests.CreatedByMe[^1];

        var run = home.MoveSelection(1);

        await Assert.That(run).IsSameReferenceAs(home.PipelineRuns!.Running[0]);
        await Assert.That(home.ShowsPipelineRun).IsTrue();
        await Assert.That(home.ShowsPullRequest).IsFalse();
        home.PipelineRuns.Detail.Selected = home.PipelineRuns.Rejected[^1]; // the last run: Rejected follows Failed

        var next = home.MoveSelection(1);

        await Assert.That(next).IsSameReferenceAs(home.WorkItems!.Groups[0].Rows[0]);
        await Assert.That(home.ShowsWorkItem).IsTrue();
        await Assert.That(home.PipelineRuns.Detail.Selected).IsNull();
        await Assert.That(home.MoveSelection(-1)).IsSameReferenceAs(home.PipelineRuns.Rejected[^1]);
        await Assert.That(home.WorkItems.Detail.Selected).IsNull();
        home.PipelineRuns.Detail.Selected = home.PipelineRuns.Running[0];
        await Assert.That(home.MoveSelection(-1)).IsSameReferenceAs(home.PullRequests.CreatedByMe[^1]);
        await Assert.That(home.PipelineRuns.Detail.Selected).IsNull();
    }

    [Test]
    public async Task Work_item_actions_start_on_the_selected_work_item_and_pull_request_ones_on_a_pull_request()
    {
        var (fixtures, test, home) = await OpenAsync();
        using var _ = fixtures;
        using var __ = test;
        using var ___ = home;

        await Assert.That(home.StartAction(WorkItemActions.NextState.Name)).IsFalse();
        await Assert.That(home.StartAction(WorkItemPanel.SelectAction)).IsTrue();
        await Assert.That(home.WorkItems!.Detail.Selected!.Id).IsEqualTo(4101);

        await Assert.That(home.StartAction(WorkItemActions.NextState.Name)).IsTrue();
        await Assert.That((await test.Services.Actions.WhenConfirmingAsync()).Title).IsEqualTo("Move User Story 4101 to Closed?");
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun;

        await Assert.That(home.StartAction("approve")).IsFalse();
        // A move to a state that is not completed or removed is direct: sent at once, with Undo.
        await Assert.That(home.StartAction("state:active")).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Moved User Story 4101 from Ready to verify to Active.");
        await Assert.That(test.Services.Actions.PendingUndo).IsNotNull();
    }

    [Test]
    public async Task The_palette_offers_only_the_actions_of_what_is_selected()
    {
        var (fixtures, test, home) = await OpenAsync();
        using var _ = fixtures;
        using var __ = test;
        using var ___ = home;
        var shell = new ShellBuilder();
        PullRequestsFeature.Register(shell);
        WorkItemsFeature.Register(shell);
        PipelinesFeature.Register(shell);
        var context = new FeatureContext(test.Services, new RecordingNavigator { CurrentPage = home });
        List<PaletteCommand> Commands() =>
        [
            .. shell.Registry.CommandSources.SelectMany(source => source(context)),
            .. home.SubjectContent is { } subject ? shell.Registry.SubjectCommandSources.SelectMany(source => source(context, subject)) : Enumerable.Empty<PaletteCommand>(),
        ];

        // A pull request is selected: its commands, none for work items.
        await Assert.That(Commands().Select(c => c.Title)).Contains("Pull request: approve");
        await Assert.That(Commands().Any(c => c.Title.StartsWith("Work item:", StringComparison.Ordinal))).IsFalse();
        Commands().Single(c => c.Title == "Pull request: open in browser").Run();
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).EndsWith("/pullrequest/4830");

        // A work item is selected: its commands, none for pull requests, and open opens the work item.
        await Assert.That(home.StartAction(WorkItemPanel.SelectAction)).IsTrue();
        await Assert.That(Commands().Any(c => c.Title.StartsWith("Pull request:", StringComparison.Ordinal))).IsFalse();
        Commands().Single(c => c.Title == "Work item: open in browser").Run();
        await Assert.That(test.Launcher.Opened[^1].AbsoluteUri).EndsWith("/_workitems/edit/4101");
        await Assert.That(Commands().Any(c => c.Title.StartsWith("Pipeline run:", StringComparison.Ordinal))).IsFalse();

        // A run is selected: its commands only, and open opens the run's results page.
        await Assert.That(home.StartAction(PipelineRunPanel.SelectFailedAction)).IsTrue();
        await Assert.That(Commands().Select(c => c.Title).Where(t => !t.StartsWith("Pull requests: view ", StringComparison.Ordinal) && !t.EndsWith(" beside", StringComparison.Ordinal))).IsEquivalentTo(
            ["Pipeline run: rerun failed jobs", "Pipeline run: cancel", "Pipeline run: run new…", "Pipeline run: new tag…", "Pipeline run: open in browser", "Pipeline run: copy id", "Pipeline run: copy link", "Pipeline run: send the failed job to Claude", "Pipeline run: hide from My work", "Pipeline run: open the job log",
             "Stages: expand all jobs", "Stages: collapse all jobs", "Pipeline run: show stages", "Pipeline run: show tests", "Pipeline run: show coverage"], CollectionOrdering.Matching);
        await Assert.That(Commands().First(c => c.Title.StartsWith("Pipeline run:", StringComparison.Ordinal)).Detail).IsEqualTo("search-indexer CI 20261214.1");
        Commands().Single(c => c.Title == "Pipeline run: open in browser").Run();
        await Assert.That(test.Launcher.Opened[^1].AbsoluteUri).EndsWith("/_build/results?buildId=9117");
    }

    [Test]
    public async Task The_detail_offers_the_types_other_states_with_the_next_one_first_in_line()
    {
        var (fixtures, test, home) = await OpenAsync();
        using var _ = fixtures;
        using var __ = test;
        using var ___ = home;
        var detail = home.WorkItems!.Detail;

        detail.Selected = home.WorkItems.Groups[1].Rows.Single(r => r.Id == 4113);

        await Assert.That(detail.StateOptions.Select(o => o.Name)).IsEquivalentTo(["Active", "In review", "Resolved", "Ready to verify", "Closed"], CollectionOrdering.Matching);
        await Assert.That(detail.StateOptions.Single(o => o.IsNext).Name).IsEqualTo("Active");
        await Assert.That(detail.StateOptions.Single(o => o.Name == "In review").Colour).IsEqualTo(new HexColour(0x77, 0x3b, 0x93));
        await Assert.That(detail.AssignToMeAction.UnavailableReason).IsEqualTo("It is already assigned to you.");
        await Assert.That(detail.AssignToMeAction.Command.CanExecute(null)).IsFalse();

        detail.Selected = home.WorkItems.Groups[1].Rows.Single(r => r.Id == 4110);

        await Assert.That(detail.AssignToMeAction.UnavailableReason).IsNull();
        await Assert.That(detail.AssignToMeAction.Command.CanExecute(null)).IsTrue();
    }

    [Test]
    public async Task A_refresh_keeps_the_selected_work_item()
    {
        var (fixtures, test, home) = await OpenAsync();
        using var _ = fixtures;
        using var __ = test;
        using var ___ = home;
        var row = home.WorkItems!.Groups[2].Rows[1];
        home.WorkItems.Detail.Selected = row;
        var source = home.WorkItems.Lists.Source;
        var parked = source.ParkedAsync(0);
        await parked;
        var refreshed = source.ParkedAsync(parked.Result.Number);

        home.Refresh();
        await refreshed;

        await Assert.That(home.WorkItems.Detail.Selected).IsSameReferenceAs(row);
        await Assert.That(home.WorkItems.Groups[2].Rows[1]).IsSameReferenceAs(row);
    }

    [Test]
    public async Task My_pipeline_runs_sit_between_the_pull_requests_and_the_work_items_and_take_their_own_actions()
    {
        var (fixtures, test, home) = await OpenAsync();
        using var _ = fixtures;
        using var __ = test;
        using var ___ = home;
        var runs = home.PipelineRuns!;

        await Assert.That(runs.Running.Select(r => r.Id)).IsEquivalentTo([9121, 9120], CollectionOrdering.Matching);
        await Assert.That(runs.Failed.Select(r => r.Id)).IsEquivalentTo([9117, 9116, 9124, 9114, 9113], CollectionOrdering.Matching);
        await Assert.That(runs.Rejected.Select(r => r.Id)).IsEquivalentTo([9125], CollectionOrdering.Matching);
        await Assert.That(runs.Running[1].StageBadge).IsEqualTo("Test");
        await Assert.That(runs.Failed[4].Branch).IsEqualTo("!4821");
        await Assert.That(home.ShowsPullRequest).IsTrue(); // the page still starts on the first pull request

        await Assert.That(home.StartAction(PipelineActions.RerunFailedJobs.Name)).IsFalse();
        await Assert.That(home.StartAction(PipelineRunPanel.SelectFailedAction)).IsTrue();
        await Assert.That(home.ShowsPipelineRun).IsTrue();
        await Assert.That(home.ShowsPullRequest).IsFalse();
        await Assert.That(home.StartAction("approve")).IsFalse();
        await Assert.That(home.StartAction(PipelineActions.Cancel.Name)).IsFalse();

        await Assert.That(home.StartAction(PipelineActions.RerunFailedJobs.Name)).IsTrue();
        await Assert.That((await test.Services.Actions.WhenConfirmingAsync()).Title).IsEqualTo("Rerun the failed jobs of search-indexer CI 20261214.1?");
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun;
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_refresh_keeps_the_selected_run()
    {
        var (fixtures, test, home) = await OpenAsync();
        using var _ = fixtures;
        using var __ = test;
        using var ___ = home;
        var row = home.PipelineRuns!.Failed[1];
        home.PipelineRuns.Detail.Selected = row;
        var source = home.PipelineRuns.Lists.Source;
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);

        home.Refresh();
        await refreshed;

        await Assert.That(home.PipelineRuns.Detail.Selected).IsSameReferenceAs(row);
        await Assert.That(home.ShowsPipelineRun).IsTrue();
    }
}
