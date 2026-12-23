using System.Text.Json;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;
using static DevOpsDeck.App.Tests.Features.PullRequests.Dto;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>Checks as links: a build policy's run, a status's target URL, and the Overview's cursor over them.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class CheckLinksTests
{
    private const string Org = "https://dev.azure.com/fabrikam-sample/";

    // A build policy with its context as Azure DevOps sends it (raw JSON), or none.
    private static PolicyEvaluationRecord Build(PolicyEvaluationStatus status, string? context, string name = "orders-api CI") =>
        Policy(PolicyTypes.Build, status, name) with { Context = context is null ? null : JsonElement.Parse(context) };

    [Test]
    public async Task A_build_policy_carries_the_run_its_context_names()
    {
        var check = PullRequestRules.Checks([Build(PolicyEvaluationStatus.Rejected, """{ "buildId": 9113, "isExpired": false }""")], [], null).Single();

        await Assert.That(check.RunId).IsEqualTo(9113);
        await Assert.That(check.NoRunReason).IsNull();
        await Assert.That(check.State).IsEqualTo(CheckState.Failed);
    }

    [Test]
    public async Task An_expired_build_or_one_not_queued_has_no_run_and_says_why()
    {
        var expired = PullRequestRules.Checks([Build(PolicyEvaluationStatus.Queued, """{ "buildId": 9113, "isExpired": true }""")], [], null).Single();
        var notRun = PullRequestRules.Checks([Build(PolicyEvaluationStatus.Queued, null)], [], null).Single();
        var noId = PullRequestRules.Checks([Build(PolicyEvaluationStatus.Queued, "{ }")], [], null).Single();

        await Assert.That(expired.RunId).IsNull();
        await Assert.That(expired.NoRunReason).StartsWith("Its build expired");
        await Assert.That(notRun.RunId).IsNull();
        await Assert.That(notRun.NoRunReason).StartsWith("No run yet");
        await Assert.That(noId.NoRunReason).StartsWith("No run yet");
    }

    [Test]
    [Arguments(PolicyEvaluationStatus.Approved)]
    [Arguments(PolicyEvaluationStatus.Rejected)]
    [Arguments(PolicyEvaluationStatus.Running)]
    [Arguments(PolicyEvaluationStatus.Broken)]
    public async Task A_build_policy_past_queued_without_a_run_id_says_the_run_is_not_known(PolicyEvaluationStatus status)
    {
        // Only a queued policy has not run yet; one that passed, failed or runs has a run the context did not name.
        var check = PullRequestRules.Checks([Build(status, """{ "buildId": "run-9113" }""")], [], null).Single();

        await Assert.That(check.RunId).IsNull();
        await Assert.That(check.NoRunReason).IsEqualTo("The run is not known: Azure DevOps did not say which run this check is.");
    }

    [Test]
    public async Task A_run_on_older_source_says_so_in_its_link()
    {
        using var fixtures = new DefaultFixtures();
        var older = PullRequestRules.Checks([Build(PolicyEvaluationStatus.Approved, """{ "buildId": 9113, "buildIsNotCurrent": true }""")], [], null).Single();
        var current = PullRequestRules.Checks([Build(PolicyEvaluationStatus.Approved, """{ "buildId": 9113, "buildIsNotCurrent": false }""")], [], null).Single();
        var pr = Snapshot.Sample() with { Checks = [older, current with { Name = "current" }] };
        var rows = PullRequestPresenter.Checks(pr);

        await Assert.That(older.RunIsNotCurrent).IsTrue();
        await Assert.That(current.RunIsNotCurrent).IsFalse();
        await Assert.That(CheckLinks.Of(rows[0], fixtures.Connection)!.ToolTip)
            .IsEqualTo("Opens run 9113 beside: an older run, on older source than the pull request has now (Shift+Enter: in the browser)");
        await Assert.That(CheckLinks.Of(rows[1], fixtures.Connection)!.ToolTip).IsEqualTo("Opens run 9113 beside (Shift+Enter: in the browser)");
    }

    [Test]
    public async Task A_policy_without_a_run_carries_no_link_and_no_reason()
    {
        // Work item linking is a check without a run (reviewers and comment resolution are not checks at all).
        var workItemLinking = Guid.Parse("40e92b44-2fe1-4dd6-b3d8-74a9c21d0c6e");
        var checks = PullRequestRules.Checks(
            [Policy(workItemLinking, PolicyEvaluationStatus.Rejected, "Work items linked"), MinimumReviewers(null), Policy(PolicyTypes.CommentRequirements, PolicyEvaluationStatus.Rejected)],
            [],
            null);

        var check = checks.Single();
        await Assert.That(check.Name).IsEqualTo("Work items linked");
        await Assert.That(check.RunId is null && check.TargetUrl is null && check.NoRunReason is null).IsTrue();
    }

    [Test]
    public async Task A_status_and_a_status_policy_carry_the_latest_post_s_target_url()
    {
        var statuses = new[]
        {
            Status(1, "sonar", "quality-gate", GitStatusState.Pending) with { TargetUrl = "https://quality.example.com/old" },
            Status(2, "sonar", "quality-gate", GitStatusState.Succeeded) with { TargetUrl = "https://quality.example.com/new" },
            Status(3, "security", "scan", GitStatusState.Failed) with { TargetUrl = $"{Org}Sample%20Project/_build/results?buildId=9117" },
        };
        var statusPolicy = Policy(PolicyTypes.Status, PolicyEvaluationStatus.Rejected, "Security scan", statusGenre: "security", statusName: "scan");

        var checks = PullRequestRules.Checks([statusPolicy], statuses, null);

        await Assert.That(checks.Single(c => c.Name == "Security scan").TargetUrl).IsEqualTo($"{Org}Sample%20Project/_build/results?buildId=9117");
        await Assert.That(checks.Single(c => c.Name == "sonar/quality-gate").TargetUrl).IsEqualTo("https://quality.example.com/new");
    }

    [Test]
    public async Task A_run_id_opens_the_run_beside_and_its_results_page_in_the_browser()
    {
        using var fixtures = new DefaultFixtures();
        var link = CheckLinks.Of(new CheckRow("orders-api CI", StatusKind.Failed, "failed · required") { RunId = 9113 }, fixtures.Connection)!;

        await Assert.That(link.Run).IsEqualTo(new ItemRef(PipelinesFeature.RunItemKind, "9113"));
        await Assert.That(link.Browser.AbsoluteUri).IsEqualTo($"{Org}Sample%20Project/_build/results?buildId=9113");
        await Assert.That(link.ToolTip).IsEqualTo("Opens run 9113 beside, at its failed job when a job failed (Shift+Enter: in the browser)");
    }

    [Test]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9120&view=results", "9120", "https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9120&view=results")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/notes", null, "https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/notes")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Other/_build/results?buildId=9120", null, "https://dev.azure.com/fabrikam-sample/Other/_build/results?buildId=9120")]
    [Arguments("https://quality.example.com/dashboard?id=orders-api", null, "https://quality.example.com/dashboard?id=orders-api")]
    [Arguments("https://dev.azure.com.example.net/fabrikam-sample/Sample%20Project/_build/results?buildId=9120", null, "https://dev.azure.com.example.net/fabrikam-sample/Sample%20Project/_build/results?buildId=9120")]
    [Arguments("HTTPS://DEV.AZURE.COM/fabrikam-sample/Sample%20Project/_build/results?buildId=9120", "9120", "https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9120")]
    [Arguments("https://someone@dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9120", null, "https://someone@dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9120")]
    [Arguments("http://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9120", null, "http://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9120")]
    [Arguments("https://dev.azure.com:8443/fabrikam-sample/Sample%20Project/_build/results?buildId=9120", null, "https://dev.azure.com:8443/fabrikam-sample/Sample%20Project/_build/results?buildId=9120")]
    public async Task A_status_url_opens_a_run_of_this_project_beside_and_anything_else_in_the_browser(string url, string? run, string browser)
    {
        using var fixtures = new DefaultFixtures();

        var link = CheckLinks.Of(new CheckRow("status", StatusKind.Running, "running") { TargetUrl = url }, fixtures.Connection)!;

        // User info, http and another port are not the organisation's (AdoOrganization.Owns): never beside, only the browser.
        await Assert.That(link.Run?.Id).IsEqualTo(run);
        await Assert.That(link.Browser.AbsoluteUri).IsEqualTo(browser);
        if (url.Contains(":8443", StringComparison.Ordinal))
        {
            await Assert.That(link.ToolTip).IsEqualTo("Opens dev.azure.com:8443 in the browser");
        }
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("javascript:alert(1)")]
    [Arguments("file:///C:/build.log")]
    [Arguments("/_build/results?buildId=9120")]
    [Arguments("ftp://quality.example.com/report")]
    public async Task A_check_without_a_run_or_a_web_address_links_nowhere(string? url)
    {
        using var fixtures = new DefaultFixtures();

        await Assert.That(CheckLinks.Of(new CheckRow("status", StatusKind.Neutral, "optional") { TargetUrl = url }, fixtures.Connection)).IsNull();
    }

    [Test]
    public async Task The_overview_lists_the_checks_that_link_first_on_its_cursor_and_opens_a_run_beside()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services, opener);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var detail = (PullRequestDetailViewModel)tab.Content;

        // !4821: orders-api CI (its run 9120), the quality gate (another host's page), then the policies with no run.
        var checks = detail.Checks.Entries;
        await Assert.That(checks.Where(c => c.IsLink).Select(c => c.Row.Name)).IsEquivalentTo(["orders-api CI", "sonar/quality-gate"]);
        await Assert.That(checks.Where(c => !c.IsLink).All(c => c.ToolTip is null)).IsTrue();
        await Assert.That(checks.Single(c => c.Row.Name == "orders-api CI").ToolTip).IsEqualTo("Opens run 9120 beside (Shift+Enter: in the browser)");
        await Assert.That(detail.WorkItemCursorItems.Count).IsEqualTo(detail.OverviewCursor.Count - 2);

        // Enter on the first opens run 9120 beside; it is running, so no job is opened.
        var links = tab.Links!;
        await Assert.That(links.Move(1)).IsTrue();
        await Assert.That(checks.Single(c => c.Row.Name == "orders-api CI").Link!.IsCursor).IsTrue();
        await Assert.That(links.OpenCurrent()).IsTrue();
        await Assert.That(opener.Opened).IsEquivalentTo([new ItemRef(PipelinesFeature.RunItemKind, "9120")]);

        // Shift+Enter: its results page in the browser (nothing is sent).
        await Assert.That(links.OpenCurrentInBrowser()).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).IsEqualTo($"{Org}Sample%20Project/_build/results?buildId=9120");

        // The quality gate's page is on another host: Enter opens it in the browser only, nothing beside.
        await Assert.That(links.Move(1)).IsTrue();
        await Assert.That(links.OpenCurrent()).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Launcher.Opened.Last().AbsoluteUri).IsEqualTo("https://quality.example.com/dashboard?id=orders-api&pullRequest=4821");
        await Assert.That(opener.Opened.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_refresh_keeps_the_cursor_on_the_same_check()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services, new RecordingOpener());
        tab.OnShown();
        await tab.WhenIdleAsync();
        var detail = (PullRequestDetailViewModel)tab.Content;
        tab.Links!.Move(1);
        tab.Links!.Move(1);

        tab.Refresh();
        await tab.WhenIdleAsync();

        await Assert.That(((CheckLink)detail.OverviewCursor.Current!.Value).Row.Name).IsEqualTo("sonar/quality-gate");
        await Assert.That(detail.Checks.Entries.Single(c => c.Row.Name == "sonar/quality-gate").Link!.IsCursor).IsTrue();
    }

    [Test]
    public async Task A_failed_check_opens_its_run_beside_through_the_window_at_the_first_failed_job()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, detail) = await PullRequestPageAsync(fixtures, test);
        var passed = CheckLinks.Of(new CheckRow("orders-api PR", StatusKind.Succeeded, "succeeded · required") { RunId = 9113 }, fixtures.Connection)!;
        var failed = passed with { Row = passed.Row with { Status = StatusKind.Failed } };

        await detail.Checks.OpenAsync(passed);
        var run = (PipelineRunItemTab)shell.SidePane.ActiveTab!;
        await run.WhenIdleAsync();
        await Assert.That(run.Detail.IsLogOpen).IsFalse();

        await detail.Checks.OpenAsync(failed);
        await Assert.That(ReferenceEquals(shell.SidePane.ActiveTab, run)).IsTrue();
        await Assert.That(run.Detail.IsLogOpen).IsTrue();
        await Assert.That(run.Detail.JobLog.Job!.Job.Result).IsEqualTo(StageResult.Failed);
        await Assert.That(detail.Checks.OpenError).IsNull();
    }

    [Test]
    public async Task A_failed_check_whose_run_has_no_failed_job_opens_the_run_and_no_log()
    {
        // Run 9120 is running with no failed job (as a cancelled run, or a failure outside any job, would be): open-job would
        // open its running job's log; a failed check shows the run itself.
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, detail) = await PullRequestPageAsync(fixtures, test);
        var failed = CheckLinks.Of(new CheckRow("orders-api CI", StatusKind.Failed, "failed · required") { RunId = 9120 }, fixtures.Connection)!;

        await detail.Checks.OpenAsync(failed);
        var run = (PipelineRunItemTab)shell.SidePane.ActiveTab!;

        await Assert.That(run.Ref).IsEqualTo(new ItemRef(PipelinesFeature.RunItemKind, "9120"));
        await Assert.That(run.Detail.IsLogOpen).IsFalse();
        await Assert.That(run.StartAction(PipelineRunDetailViewModel.OpenFailedJobAction)).IsFalse();
        await Assert.That(PipelineRunRules.FirstJobToOpen(run.Detail.Selected!.Snapshot!.Stages)).IsNotNull();
    }

    [Test]
    public async Task A_failed_job_does_not_open_once_the_user_has_moved_on()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, detail) = await PullRequestPageAsync(fixtures, test);
        var failed = CheckLinks.Of(new CheckRow("orders-api PR", StatusKind.Failed, "failed · required") { RunId = 9113 }, fixtures.Connection)!;

        // The run's tab opens, and before it has read its run another tab is shown beside.
        var opening = detail.Checks.OpenAsync(failed);
        var run = (PipelineRunItemTab)shell.SidePane.ActiveTab!;
        shell.OpenBeside(new ItemRef("workitem", "4101"));
        await opening;
        await run.WhenIdleAsync();

        await Assert.That(run.Detail.IsLogOpen).IsFalse();
        await Assert.That(shell.SidePane.ActiveTab!.Ref).IsEqualTo(new ItemRef("workitem", "4101"));
    }

    [Test]
    public async Task A_run_that_cannot_be_read_says_so_under_the_checks()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, detail) = await PullRequestPageAsync(fixtures, test);
        var failed = CheckLinks.Of(new CheckRow("orders-api PR", StatusKind.Failed, "failed · required") { RunId = 9998 }, fixtures.Connection)!;

        await detail.Checks.OpenAsync(failed);

        await Assert.That(shell.SidePane.ActiveTab!.ErrorText).IsNotNull();
        await Assert.That(detail.Checks.OpenError).StartsWith("Could not open run 9998's failed job: ");

        // Another selection clears it.
        detail.Selected = detail.Selection.Rows().First(r => r.Id != 4821);
        await Assert.That(detail.Checks.OpenError).IsNull();
    }

    [Test]
    public async Task Two_checks_with_one_name_keep_the_cursor_on_the_same_one_through_a_refresh_and_a_rerun()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services, new RecordingOpener());
        tab.OnShown();
        await tab.WhenIdleAsync();
        var detail = (PullRequestDetailViewModel)tab.Content;
        var row = detail.Selected!;
        CheckSnapshot Build(int run) => new("Build", CheckState.Running, "required", RunId: run);
        var now = DateTimeOffset.UtcNow;

        row.Update(row.Snapshot! with { Checks = [Build(9101), Build(9102)] }, now);
        tab.Links!.Move(1);
        tab.Links!.Move(1);
        await Assert.That(((CheckLink)detail.OverviewCursor.Current!.Value).Run?.Id).IsEqualTo("9102");

        // The same checks again: the second "Build" keeps the cursor (by its run), not the first one so named.
        row.Update(row.Snapshot! with { Checks = [Build(9101), Build(9102)] }, now);
        await Assert.That(((CheckLink)detail.OverviewCursor.Current!.Value).Run?.Id).IsEqualTo("9102");
        await Assert.That(detail.Checks.Entries[1].Link!.IsCursor).IsTrue();

        // Both run again (new run ids): the second keeps it by its place among the checks named "Build".
        row.Update(row.Snapshot! with { Checks = [Build(9103), Build(9104)] }, now);
        await Assert.That(((CheckLink)detail.OverviewCursor.Current!.Value).Run?.Id).IsEqualTo("9104");
    }

    // The Pull requests page in a window, !4821 selected: its checks open beside through the window, as a click does.
    private static async Task<(MainWindowViewModel Shell, PullRequestDetailViewModel Detail)> PullRequestPageAsync(DefaultFixtures fixtures, TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start(PullRequestsFeature.PageKey);
        await shell.WhenIdleAsync();
        await Assert.That(shell.StartAction("select-pull-request:4821")).IsTrue();
        await shell.WhenIdleAsync();
        var detail = ((PullRequestsViewModel)shell.CurrentPage!).Panel.Detail;
        await detail.AllLoaded;
        return (shell, detail);
    }

    [Test]
    public async Task The_fixture_s_check_opens_its_running_run_with_its_stages_and_no_job()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RunOpener(fixtures, test);
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services, opener);
        tab.OnShown();
        await tab.WhenIdleAsync();

        await Assert.That(tab.Links!.Move(1)).IsTrue();
        await ((PullRequestDetailViewModel)tab.Content).Checks.OpenAsync((CheckLink)((PullRequestDetailViewModel)tab.Content).OverviewCursor.Current!.Value);
        var run = opener.Tabs.Single();
        await run.WhenIdleAsync();

        await Assert.That(run.Title).IsEqualTo("orders-api CI");
        await Assert.That(run.Detail.Selected!.Stages.Count).IsGreaterThan(0);
        await Assert.That(run.Detail.IsLogOpen).IsFalse();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Without_an_opener_a_run_opens_in_the_browser()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        await Assert.That(tab.Links!.Move(1)).IsTrue();
        await Assert.That(tab.Links!.OpenCurrent()).IsTrue();
        await test.Services.Actions.LastRun;

        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).IsEqualTo($"{Org}Sample%20Project/_build/results?buildId=9120");
    }

    private sealed class RecordingOpener : IItemOpener
    {
        public List<ItemRef> Opened { get; } = [];

        public IItemTab? OpenBeside(ItemRef item)
        {
            Opened.Add(item);
            return null;
        }
    }

    // Opens a run as the window does: a run tab, shown.
    private sealed class RunOpener(DefaultFixtures fixtures, TestServices test) : IItemOpener
    {
        public List<PipelineRunItemTab> Tabs { get; } = [];

        public IItemTab? OpenBeside(ItemRef item)
        {
            var tab = new PipelineRunItemTab(int.Parse(item.Id, System.Globalization.CultureInfo.InvariantCulture), fixtures.Connection, test.Services);
            tab.OnShown();
            Tabs.Add(tab);
            return tab;
        }
    }
}
