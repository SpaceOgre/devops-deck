using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features;

/// <summary>
/// Each slice's item tab (the side pane), with the default fixtures: opened from a list's row it reads nothing
/// of its own; opened by id it reads the item (the counts docs/agents/shell-and-panes.md states); a failed read is its error line; it reads
/// again when shown only once its answer is a minute old; dispose stops its read. Its content is the slice's own detail
/// view model with the one item selected.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ItemTabsTests
{
    private static readonly Guid _approval132 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a132");
    private static readonly Guid _approval131 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131");

    // --- Pull requests -------------------------------------------------------------------------------------------------

    [Test]
    public async Task After_an_action_a_tab_reads_once_its_list_has_refreshed()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var lease = PipelineRunLists.Acquire(fixtures.Connection, test.Services.Sync, test.Services.Settings);
        lease.IsPageVisible = true;
        await lease.Value.WhenLoadedAsync();
        var listed = lease.Value.Running.First();
        using var tab = new PipelineRunItemTab(listed.Id, fixtures.Connection, test.Services);
        tab.Refresh();
        await tab.Loaded;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixtures.Capture.Hold = uri => uri.Contains("/_apis/build/builds?", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        test.Time.Advance(TimeSpan.FromMinutes(1));
        var before = tab.Detail.Selected!.FetchedAt;

        tab.RefreshNow();

        // The list row is from before the action: the tab waits for the list's refresh instead of showing it again.
        await Assert.That(tab.Loaded.IsCompleted).IsFalse();
        release.SetResult();
        await tab.Loaded;
        await Assert.That(tab.Detail.Selected!.FetchedAt).IsNotEqualTo(before);
    }

    [Test]
    public async Task A_pull_request_in_my_lists_opens_from_its_row_with_no_read_of_its_own()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        await SettledAsync(fixtures, panel.Detail);
        var listed = panel.CreatedByMe.Single(r => r.Id == 4821);
        var before = fixtures.Requests.Count;

        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;
        await SettledAsync(fixtures, tab.Detail);

        // Exactly what selecting the row in the list loads (its cut description, threads, work item links and their
        // batch, the types' states): the tab itself reads nothing.
        var opened = fixtures.Requests.Skip(before).ToList();
        await Assert.That(opened).IsEquivalentTo(await RequestsOfSelectingInTheListAsync(4821));
        await Assert.That(opened.Any(r => r.Contains("searchCriteria", StringComparison.Ordinal))).IsFalse();
        await Assert.That(tab.ErrorText).IsNull();
        await Assert.That(tab.Content).IsSameReferenceAs(tab.Detail);
        await Assert.That(tab.Detail.Selected!.Id).IsEqualTo(4821);
        await Assert.That(tab.Detail.Selected).IsNotSameReferenceAs(listed);
        await Assert.That(tab.Title).IsEqualTo(listed.Title);
        await Assert.That(tab.Name).IsEqualTo("!4821");

        await Assert.That(tab.Detail.LinkedWorkItems.Select(w => w.Id)).IsEquivalentTo([4101, 4102, 4103]);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_pull_request_no_list_holds_is_read_by_id_in_four_requests()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();

        using var tab = new PullRequestItemTab(4760, fixtures.Connection, test.Services);
        await Assert.That(fixtures.Requests).IsEmpty(); // nothing until shown
        tab.OnShown();
        await Assert.That(tab.IsLoading).IsTrue();
        await tab.Loaded;
        await tab.Detail.AllLoaded;

        // The pull request first, then its threads, statuses and evaluations; then its pane's work item links (none linked).
        await Assert.That(fixtures.Requests.Count).IsEqualTo(5);
        await Assert.That(fixtures.Requests[0]).EndsWith("/_apis/git/pullrequests/4760?api-version=7.1");
        await Assert.That(fixtures.Requests.Skip(1).Take(3).Count(r => r.Contains("/4760/threads", StringComparison.Ordinal) || r.Contains("/4760/statuses", StringComparison.Ordinal) || r.Contains("policy/evaluations", StringComparison.Ordinal))).IsEqualTo(3);
        await Assert.That(fixtures.Requests[4]).Contains("/4760/workitems?");
        await Assert.That(tab.IsLoading).IsFalse();
        await Assert.That(tab.Title).IsEqualTo("Move the deployment guide under docs/operations");
        var row = tab.Detail.Selected!;
        await Assert.That(row.Snapshot!.DetailsLoaded).IsTrue();
        await Assert.That(row.Snapshot.Repository).IsEqualTo("docs-site");
        await Assert.That(row.Snapshot.CreatedByMe).IsFalse();
        await Assert.That(row.Threads).IsNotNull();
        await Assert.That(tab.Detail.NoWorkItemsText).IsEqualTo("No linked work items.");
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_pull_request_that_cannot_be_read_shows_the_error()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();

        using var tab = new PullRequestItemTab(4999, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;

        await Assert.That(tab.ErrorText).StartsWith("Could not load !4999: ");
        await Assert.That(tab.IsLoading).IsFalse();
        await Assert.That(tab.LoadedAt).IsNull();
        await Assert.That(tab.Detail.Selected).IsNull();
    }

    [Test]
    public async Task A_pull_request_tab_reads_again_when_shown_once_a_minute_old()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4760, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;
        var first = fixtures.Requests.Count;

        tab.OnShown();
        test.Time.Advance(TimeSpan.FromSeconds(59));
        tab.OnShown();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(first);

        test.Time.Advance(TimeSpan.FromSeconds(1));
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;

        // Its read again (4, its threads among them: shown, not read twice), then the pane reloads its work item links.
        await Assert.That(fixtures.Requests.Count - first).IsEqualTo(5);
        await Assert.That(fixtures.Requests.Skip(first).Count(r => r.Contains("/threads", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(tab.Detail.Selected!.Id).IsEqualTo(4760);
        await Assert.That(tab.LoadedAt).IsEqualTo(test.Time.GetUtcNow());
    }

    [Test]
    public async Task Disposing_a_pull_request_tab_stops_its_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = _ => release.Task;
        var tab = new PullRequestItemTab(4760, fixtures.Connection, test.Services);
        tab.OnShown();
        await Assert.That(tab.IsLoading).IsTrue();

        tab.Dispose();
        release.SetResult();
        await tab.Loaded;

        await Assert.That(tab.IsLoading).IsFalse();
        await Assert.That(tab.LoadedAt).IsNull();
        await Assert.That(tab.Detail.Selected).IsNull();
        tab.OnShown();
        tab.Refresh();
        await Assert.That(fixtures.Requests.Count).IsLessThanOrEqualTo(1); // only the one held before the dispose
    }

    // What the Pull requests page's own detail pane loads when the row is selected, after its lists loaded.
    private static async Task<IReadOnlyList<string>> RequestsOfSelectingInTheListAsync(int id)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        await SettledAsync(fixtures, panel.Detail);
        var before = fixtures.Requests.Count;
        panel.Detail.Selected = panel.CreatedByMe.Concat(panel.NeedsMyReview).Single(r => r.Id == id);
        await SettledAsync(fixtures, panel.Detail);
        return [.. fixtures.Requests.Skip(before)];
    }

    // AllLoaded is the loads running when it is read; a load one of them starts once it is done (the people mentioned,
    // read once the threads are in) is not in it. So wait until a wait for them sends nothing more.
    private static async Task SettledAsync(DefaultFixtures fixtures, PullRequestDetailViewModel detail)
    {
        var count = 0;
        await Wait.RoundsAsync(
            async () =>
            {
                count = fixtures.Requests.Count;
                await detail.AllLoaded;
                await Task.Yield();
            },
            () => fixtures.Requests.Count == count);
    }

    // --- Work items ----------------------------------------------------------------------------------------------------

    [Test]
    public async Task A_work_item_in_my_list_opens_from_its_row_with_no_request()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new WorkItemPanel(fixtures.Connection, test.Services);
        await panel.WhenLoadedAsync();
        var before = fixtures.Requests.Count;

        using var tab = new WorkItemItemTab(4114, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        // The tab reads nothing of its own; its pane reads what it reads for a selected row: the item's formatted texts
        // and relations (1) and its comments (1).
        var opened = fixtures.Requests.Skip(before).ToList();
        await Assert.That(opened.Count(r => !IsPaneRead(r))).IsEqualTo(0);
        await Assert.That(opened.Count(IsPaneRead)).IsEqualTo(2);
        await Assert.That(tab.Name).IsEqualTo("Task 4114");
        await Assert.That(tab.ShortLabel).IsEqualTo("4114");
        await Assert.That(tab.IconKey).IsEqualTo("Icon.Task");
        await Assert.That(tab.IconColour).IsNotNull();
        await Assert.That(tab.Detail.Selected!.Sprint).StartsWith("Sprint 23 · test");
        await Assert.That(tab.Detail.NextState).IsNotNull();
    }

    [Test]
    public async Task A_work_item_no_list_holds_is_read_by_id()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();

        using var tab = new WorkItemItemTab(4150, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        // One batch call, then the Task type's states and colour (not read in the last day); then its parent, which no
        // list holds: one more batch call and the User Story type's states and colour; and the team's backlog settings (2),
        // for the Sprint line, which no page has read yet. The pane then reads its formatted
        // texts and relations (1) and its comments (1).
        await Assert.That(fixtures.Requests.Count(r => !IsPaneRead(r))).IsEqualTo(8);
        await Assert.That(fixtures.Requests.Count(IsPaneRead)).IsEqualTo(2);
        await Assert.That(tab.ErrorText).IsNull();
        await Assert.That(tab.Name).IsEqualTo("Task 4150");
        await Assert.That(tab.Title).IsEqualTo("Write the rollback steps for the receipts service");
        await Assert.That(tab.Status).IsEqualTo(StatusKind.Neutral); // New: proposed
        var row = tab.Detail.Selected!;
        await Assert.That(row.AssignedTo).IsEqualTo("Robin Sample");
        await Assert.That(row.Sprint).IsEqualTo("Sprint 23");
        await Assert.That(row.Parent).IsEqualTo("User Story 4110 · Search orders by customer reference");
        await Assert.That(row.ParentIconKey).IsEqualTo("Icon.Story");
        await Assert.That(tab.Detail.AssignToMeAction.CanRun).IsTrue();
        await Assert.That(tab.Detail.NextState!.Name).IsEqualTo("Active");

        // Read again: the item and its parent (2), the types' states from the cache now.
        test.Time.Advance(ItemTabs.StaleAfter);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await Assert.That(fixtures.Requests.Count(r => !IsPaneRead(r))).IsEqualTo(10);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_work_item_azure_devops_does_not_return_shows_the_error()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();

        using var tab = new WorkItemItemTab(4999, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;

        await Assert.That(tab.ErrorText).StartsWith("Could not load Work item 4999: Azure DevOps returned no work item 4999");
        await Assert.That(tab.Detail.Selected).IsNull();
    }

    [Test]
    public async Task Disposing_a_work_item_tab_stops_its_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = _ => release.Task;
        var tab = new WorkItemItemTab(4150, fixtures.Connection, test.Services);
        tab.OnShown();

        tab.Dispose();
        release.SetResult();
        await tab.Loaded;

        await Assert.That(tab.LoadedAt).IsNull();
        await Assert.That(tab.Detail.Selected).IsNull();
    }

    // --- Pipeline runs -------------------------------------------------------------------------------------------------

    [Test]
    public async Task A_run_in_my_list_opens_from_its_row_reading_only_its_tests_and_coverage()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PipelineRunPanel(fixtures.Connection, test.Services);
        await panel.WhenLoadedAsync();
        var before = fixtures.Requests.Count;

        using var tab = new PipelineRunItemTab(9117, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;

        // The list read its stages: of the run only its YAML, for which stage waits for which. Its Tests and Coverage tabs read the build's test runs, the failed
        // results of its two test runs with failures, the first and last result of each of its four counted test runs (their
        // assemblies), and the coverage summary and modules.
        var after = fixtures.Requests.Skip(before).ToList();
        await Assert.That(after.Where(r => !DefaultFixtures.IsTestsRead(r)).Single()).Contains("/_apis/build/builds/9117/logs/1?");
        await Assert.That(after.Count).IsEqualTo(14);
        await Assert.That(tab.Detail.Tests.FailedTests.Count).IsEqualTo(6);
        await Assert.That(tab.Title).IsEqualTo("search-indexer CI");
        await Assert.That(tab.Status).IsEqualTo(StatusKind.Failed);
        await Assert.That(tab.Detail.Selected!.Stages.Count).IsGreaterThan(0);
        await Assert.That(tab.Detail.RerunFailedJobsAction.CanRun).IsTrue();
    }

    [Test]
    public async Task A_run_no_list_holds_is_read_by_id_then_its_timeline()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();

        using var tab = new PipelineRunItemTab(9132, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;

        // The run by id, then its timeline (the pane's, as for a selected row without stages); its tests and coverage
        // (three reads, none published) beside. Then its YAML, its stages being two or more.
        var requests = fixtures.RequestsWithoutTests;
        await Assert.That(requests.Count).IsEqualTo(3);
        await Assert.That(requests[2]).Contains("/_apis/build/builds/9132/logs/1?");
        await Assert.That(requests[0]).Contains("/_apis/build/builds?buildIds=9132");
        await Assert.That(requests[1]).Contains("/_apis/build/builds/9132/timeline?");
        await Assert.That(fixtures.Requests.Count(DefaultFixtures.IsTestsRead)).IsEqualTo(3);
        await Assert.That(tab.Name).IsEqualTo("web Deploy release-20261214.3");
        await Assert.That(tab.ShortLabel).IsEqualTo("9132");
        await Assert.That(tab.Title).IsEqualTo("web Deploy");
        await Assert.That(tab.Detail.Selected!.Snapshot!.RequestedFor).IsEqualTo("Kim Sample");
        await Assert.That(tab.Detail.Selected.Stages.Count).IsGreaterThan(0);
        await Assert.That(tab.Detail.CancelAction.CanRun).IsTrue();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_run_read_by_id_shows_its_stages_without_the_no_stages_line()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9132, fixtures.Connection, test.Services);

        // What a binding shows: the line's value each time the pane says it changed (before: the line was worked out
        // when the run's snapshot arrived, before its stage rows, and never again).
        string? shown = null;
        var notified = 0;
        tab.Detail.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PipelineRunDetailViewModel.NoStagesText))
            {
                notified++;
                shown = tab.Detail.NoStagesText;
            }
        };
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;

        await Assert.That(tab.Detail.Selected!.Stages.Count).IsGreaterThan(0);
        await Assert.That(tab.Detail.NoStagesText).IsNull();
        await Assert.That(notified).IsGreaterThan(0);
        await Assert.That(shown).IsNull();
    }

    [Test]
    public async Task A_run_azure_devops_does_not_return_shows_the_error()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();

        using var tab = new PipelineRunItemTab(9999, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;

        await Assert.That(tab.ErrorText).StartsWith("Could not load Run 9999: ");
        await Assert.That(tab.Detail.Selected).IsNull();
    }

    [Test]
    public async Task A_run_tab_reads_again_when_shown_once_a_minute_old()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9132, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;

        tab.OnShown();
        await Assert.That(fixtures.RequestsWithoutTests.Count).IsEqualTo(3);
        test.Time.Advance(ItemTabs.StaleAfter);
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;

        // The run again, and its timeline (a run read again comes without stages). Its tests are not read again while it
        // runs: only once it has finished.
        // The run has no YAML to give (it is running), so that is asked again too.
        await Assert.That(fixtures.RequestsWithoutTests.Count).IsEqualTo(6);
        await Assert.That(fixtures.Requests.Count(DefaultFixtures.IsTestsRead)).IsEqualTo(3);
    }

    [Test]
    public async Task Disposing_a_run_tab_stops_its_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = _ => release.Task;
        var tab = new PipelineRunItemTab(9132, fixtures.Connection, test.Services);
        tab.OnShown();

        tab.Dispose();
        release.SetResult();
        await tab.Loaded;

        await Assert.That(tab.LoadedAt).IsNull();
        await Assert.That(tab.Detail.Selected).IsNull();
    }

    // --- Deploy approvals ----------------------------------------------------------------------------------------------

    [Test]
    public async Task An_approval_waiting_for_me_opens_from_its_row_and_reads_only_the_deploy_targets()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new ApprovalPanel(fixtures.Connection, test.Services);
        await panel.WhenLoadedAsync();
        var before = fixtures.Requests.Count;

        using var tab = new ApprovalItemTab(_approval131, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;

        await Assert.That(fixtures.Requests.Skip(before).Where(r => r.Contains("/_apis/pipelines/approvals/", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(tab.Detail.ApproveAction.CanRun).IsFalse();
        await Assert.That(tab.Detail.UnavailableReason).IsEqualTo("What runs now where it deploys is still being read.");
        await tab.WhenIdleAsync();
        await Assert.That(tab.Title).IsEqualTo("orders-api Deploy");
        await Assert.That(tab.ShortLabel).IsEqualTo("Deploy to Test");
        await Assert.That(tab.Detail.ApproveAction.CanRun).IsTrue();
    }

    [Test]
    public async Task An_approval_not_mine_is_read_by_id_with_its_run_and_checks()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();

        using var tab = new ApprovalItemTab(_approval132, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;

        // The approval, its run, the pipeline's runs since, the run's timeline, its check suite and configuration.
        await Assert.That(fixtures.Requests.Count).IsEqualTo(6);
        await Assert.That(tab.ErrorText).IsNull();
        await Assert.That(tab.Title).IsEqualTo("web Deploy");
        await Assert.That(tab.Name).IsEqualTo("Deploy to Prod of web Deploy release-20261214.3");
        await Assert.That(tab.Status).IsEqualTo(StatusKind.Waiting);
        var approval = tab.Detail.Selected!.Snapshot!;
        await Assert.That(approval.Run!.Id).IsEqualTo(9132);
        await Assert.That(approval.Resource).IsEqualTo("Prod");
        await Assert.That(approval.Approvers.Select(a => a.Name)).IsEquivalentTo(["Lee Sample"]);

        // Not mine: Approve and Reject are off with their reason.
        await Assert.That(tab.Detail.ApproveAction.CanRun).IsFalse();
        await Assert.That(tab.Detail.UnavailableReason).IsNotNull();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task An_approval_that_cannot_be_read_shows_the_error()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();

        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a999"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;

        await Assert.That(tab.ErrorText).StartsWith("Could not load Approval: ");
        await Assert.That(tab.Detail.Selected).IsNull();
    }

    [Test]
    public async Task Disposing_an_approval_tab_stops_its_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = _ => release.Task;
        var tab = new ApprovalItemTab(_approval132, fixtures.Connection, test.Services);
        tab.OnShown();

        tab.Dispose();
        release.SetResult();
        await tab.Loaded;

        await Assert.That(tab.LoadedAt).IsNull();
        await Assert.That(tab.Detail.Selected).IsNull();
    }

    /// <summary>A read of the work item pane's own (its formatted texts and relations, its comments: 7.2-preview).</summary>
    private static bool IsPaneRead(string request) => request.Contains("api-version=7.2-preview", StringComparison.Ordinal);
}
