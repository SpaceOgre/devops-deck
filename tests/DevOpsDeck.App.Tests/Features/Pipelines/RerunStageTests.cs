using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// One chosen stage run again from the run pane, over the fixtures: the menu's lines, what the dialog says and asks for, the
/// one request, and what is sent when something changed. Run 9210 is v2.8.0, failed in its smoke tests; 9109 is v2.7.0, which
/// succeeded everywhere, and Prod runs v2.7.1.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class RerunStageTests
{
    private const string FailedJobs = """{"state":"retry","forceRetryAllJobs":false}""";
    private const string AllJobs = """{"state":"retry","forceRetryAllJobs":true,"retryDependencies":false}""";

    private static async Task<PipelineRunItemTab> OpenAsync(DefaultFixtures fixtures, TestServices test, int run)
    {
        var tab = new PipelineRunItemTab(run, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await tab.Detail.Picture.Loaded;
        return tab;
    }

    private static async Task<ActionRequest> AskAsync(PipelineRunItemTab tab, TestServices test, string action)
    {
        await Assert.That(tab.StartAction(action)).IsTrue();
        await tab.Detail.WhenPreparedAsync();
        return await test.Services.Actions.WhenConfirmingAsync();
    }

    private static async Task<ActionOutcome?> ConfirmAsync(TestServices test)
    {
        var actions = test.Services.Actions;
        actions.TypedName = actions.PendingRequiredName ?? string.Empty;
        await Assert.That(actions.CanConfirm).IsTrue();
        actions.Confirm();
        return await actions.LastRun;
    }

    private static IEnumerable<(string Uri, string Body)> Retries(DefaultFixtures fixtures) =>
        fixtures.Bodies.Where(b => b.Method == "PATCH").Select(b => (new Uri(b.Uri).AbsolutePath, b.Body));

    private static string Table(ActionRequest request) => string.Join("\n", request.Facts.Select(f => $"{f.Label} | {f.Text}"));

    [Test]
    public async Task The_menu_has_what_each_stage_can_be_asked_and_none_for_a_skipped_one()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9210);
        string Menu(string stage) => string.Join("; ", tab.Detail.Reruns.EntriesFor(stage).Select(e => $"{e.Text}: {e.Note}"));

        await Assert.That(Menu("smoke_tests")).IsEqualTo("Rerun failed jobs: 1 of 2 jobs: Smoke tests job 1; Rerun the whole stage: Both jobs, also the one that succeeded");
        await Assert.That(Menu("deploy_demo")).IsEqualTo("Rerun the whole stage: Both jobs");
        await Assert.That(Menu("deploy_prod")).IsEqualTo(string.Empty);
        await Assert.That(tab.Detail.Picture.Rows.Where(r => !r.CanRerun).Select(r => r.RefName)).IsEquivalentTo(["deploy_prod"]);

        using var stopped = await OpenAsync(fixtures, test, 9125);
        await Assert.That(stopped.Detail.Reruns.EntriesFor("deploy_prod").Single().Text).IsEqualTo("Retry stage");
        using var running = await OpenAsync(fixtures, test, 9200);
        await Assert.That(running.Detail.Picture.Rows.Any(r => r.CanRerun)).IsFalse();
        using var jobs = await OpenAsync(fixtures, test, 9146);
        await Assert.That(jobs.Detail.Picture.Rows.Any(r => r.CanRerun)).IsFalse();
    }

    [Test]
    public async Task The_failed_jobs_say_what_may_follow_and_what_each_environment_gets_and_send_one_request()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9210);

        var request = await AskAsync(tab, test, "rerun-stage-failed:Smoke tests");
        await Assert.That(request.Title).IsEqualTo("Rerun the failed jobs of Smoke tests?");
        await Assert.That(request.ConfirmText).IsEqualTo("Rerun failed jobs");
        await Assert.That(Table(request)).IsEqualTo("Runs again | Smoke tests job 1\nMay run after it | Deploy to Prod\norders-api · Prod (production) | v2.7.1 (run 9119) → v2.8.0");
        // Production: Enter never confirms. Newer than what runs there: no name.
        await Assert.That(request.ConfirmsOnEnter).IsFalse();
        await Assert.That(request.RequiredName).IsNull();

        await Assert.That(await ConfirmAsync(test)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(Retries(fixtures)).IsEquivalentTo([("/fabrikam-sample/Sample%20Project/_apis/build/builds/9210/stages/smoke_tests", FailedJobs)]);
    }

    [Test]
    public async Task A_stage_that_succeeded_has_every_guard_when_it_would_take_production_back()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9109);

        var request = await AskAsync(tab, test, "rerun-stage:Deploy to Prod");
        await Assert.That(request.Title).IsEqualTo("Rerun the whole stage Deploy to Prod?");
        await Assert.That(Table(request)).Contains("orders-api · Prod (production) | v2.7.1 (run 9119) → v2.7.0");
        await Assert.That(request.Warning!).Contains("v2.7.0 is older than what orders-api · Prod runs now, v2.7.1 (run 9119): this takes Prod back.");
        await Assert.That((request.RequiredName, request.RequiredNameOf, request.ConfirmsOnEnter, request.IsDestructive)).IsEqualTo(("Prod", "environment", false, true));
        await Assert.That(test.Services.Actions.CanConfirm).IsFalse();

        await Assert.That(await ConfirmAsync(test)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(Retries(fixtures).Single().Body).IsEqualTo(AllJobs);
        // Deployments knows at once: what it put back is not called current before it has been looked at.
        var sent = StartedRuns.For(fixtures.Connection).Sent.Single();
        await Assert.That((sent.Run.Id, sent.RetryStage)).IsEqualTo((9109, (string?)"deploy_prod"));
        await Assert.That(sent.Environments).Contains("Prod");
        var read = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var prod = DeploymentOverlay.TargetsOf(read, fixtures.Connection.Profile, StartedRuns.For(fixtures.Connection), _ => null).Single(t => t.Key == "orders-api/Prod");
        await Assert.That(prod.Current!.Label).IsEqualTo("v2.7.1");
        await Assert.That(prod.Incoming.Any(d => d.RunId == 9109)).IsTrue();
    }

    [Test]
    public async Task An_earlier_stage_that_succeeded_has_the_guards_of_production_after_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9109);

        // No YAML was read for it: every later stage may follow.
        var request = await AskAsync(tab, test, "rerun-stage:Build");
        await Assert.That(Table(request)).Contains("May run after it | Deploy to Test, Deploy to Prod and Deploy to Demo");
        await Assert.That(request.RequiredName).IsEqualTo("Prod");
        await Assert.That(request.Warning!).Contains("this may take Prod back").And.DoesNotContain("this takes").And.DoesNotContain("this run deploys there");
        test.Services.Actions.Cancel();
        await Assert.That(Retries(fixtures)).IsEmpty();
    }

    [Test]
    public async Task What_may_follow_an_earlier_stage_may_go_to_production_at_once_on_the_Deployments_page()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9109);

        await AskAsync(tab, test, "rerun-stage:Build");
        await Assert.That(await ConfirmAsync(test)).IsEqualTo(ActionOutcome.Sent);

        var started = StartedRuns.For(fixtures.Connection);
        await Assert.That(started.Sent.Single().MayFollow).IsEquivalentTo(["deploy_test", "deploy_prod", "deploy_demo"]);
        var read = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var prod = DeploymentOverlay.TargetsOf(read, fixtures.Connection.Profile, started, _ => null).Single(t => t.Key == "orders-api/Prod");
        await Assert.That(prod.Incoming.Single(d => d.RunId == 9109).MayGoTo).IsEqualTo("Prod");
        await Assert.That(prod.Current!.Label).IsEqualTo("v2.7.1");
    }

    [Test]
    public async Task A_stage_that_may_follow_and_fits_no_target_is_said_once_and_Enter_does_not_confirm()
    {
        // Test alone is a target of the run: Demo and Prod, which may follow it, fit none.
        using var fixtures = new DefaultFixtures(profile: p => p with
        {
            Deployments = p.Deployments! with { Targets = [.. p.Targets.Where(t => t.Stage is not ("deploy_prod" or "deploy_demo"))] },
        });
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9109);

        var request = await AskAsync(tab, test, "rerun-stage:Deploy to Test");
        await Assert.That(request.Warning!).Contains("Deploy to Prod and Deploy to Demo may run after it and fit none of the profile's deploy targets, so what they replace is not known.");
        await Assert.That((request.RequiredName, request.ConfirmsOnEnter)).IsEqualTo(((string?)null, false));
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun;

        // The last stage has none after it.
        request = await AskAsync(tab, test, "rerun-stage:Deploy to Demo");
        await Assert.That(request.Warning ?? string.Empty).DoesNotContain("may run after it");
        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task A_refresh_of_the_same_run_keeps_the_rows_and_a_changed_stage_alone_has_a_new_one()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9210);
        var picture = tab.Detail.Picture;
        foreach (var width in new[] { 900d, 380d })
        {
            picture.Width = width;
            var rows = picture.Rows;
            var run = tab.Detail.Selected!;
            run.ApplyStages(Copy(run.Snapshot!.Stages!), fixtures.Time.GetUtcNow());
            await Assert.That(ReferenceEquals(rows, picture.Rows)).IsTrue().Because($"{width} px");

            run.ApplyStages([.. Copy(run.Snapshot.Stages!).Select(s => s.RefName == "deploy_demo" ? s with { Result = StageResult.SucceededWithIssues } : s)], fixtures.Time.GetUtcNow());
            await Assert.That(picture.Rows.Where(r => !rows.Contains(r)).Select(r => r.RefName)).IsEquivalentTo(["deploy_demo"]);
            run.ApplyStages([.. Copy(run.Snapshot.Stages!).Select(s => s.RefName == "deploy_demo" ? s with { Result = StageResult.Succeeded } : s)], fixtures.Time.GetUtcNow());
        }

        // As another read gives them: new objects all through.
        static IReadOnlyList<StageSnapshot> Copy(IReadOnlyList<StageSnapshot> stages) =>
            [.. stages.Select(s => s with { FailedJobs = [.. s.FailedJobs], Jobs = s.Jobs is { } jobs ? [.. jobs.Select(j => j with { })] : null })];
    }

    [Test]
    public async Task Where_no_box_is_chosen_the_palette_is_about_the_stage_whose_button_has_the_keyboard()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9109);
        await Assert.That(tab.Detail.Reruns.ForChosen()).IsEmpty();
        tab.Detail.Reruns.Focused = "build";
        await Assert.That(tab.Detail.Reruns.ForChosen().Select(e => e.Title)).IsEquivalentTo(["Stage Build: rerun the whole stage"]);
    }

    [Test]
    public async Task A_stopped_stage_is_retried_from_its_checks_and_says_the_approval_is_asked_for_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9125);

        var request = await AskAsync(tab, test, "rerun-stage-failed:Deploy to Prod");
        await Assert.That((request.Title, request.ConfirmText)).IsEqualTo(("Retry Deploy to Prod?", "Retry stage"));
        await Assert.That(Table(request)).StartsWith("Runs again | Deploy to Prod, from its checks\nApproval | Asked for again");
        test.Services.Actions.Cancel();

        // It has no second choice, and a skipped stage has none.
        await Assert.That(tab.StartAction("rerun-stage:Deploy to Prod")).IsFalse();
        await Assert.That(tab.StartAction("rerun-stage:Deploy to Demo")).IsFalse();
        await Assert.That(tab.StartAction("rerun-stage:No such stage")).IsFalse();
    }

    [Test]
    public async Task What_runs_on_production_changing_while_the_dialog_is_open_sends_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9109);
        await AskAsync(tab, test, "rerun-stage:Deploy to Prod");

        // v2.7.1's run on Prod carries another tag now.
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("tagFilters=", StringComparison.Ordinal) ? body.Replace("refs/tags/v2.7.1", "refs/tags/v2.7.5", StringComparison.Ordinal) : body;
        await Assert.That(await ConfirmAsync(test)).IsNotEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("Nothing was sent: what this run would replace changed since the dialog opened");
        await Assert.That(Retries(fixtures)).IsEmpty();
        await Assert.That(StartedRuns.For(fixtures.Connection).Sent).IsEmpty();
    }

    [Test]
    public async Task The_run_having_run_again_while_the_dialog_is_open_sends_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9210);
        await AskAsync(tab, test, "rerun-stage-failed:Smoke tests");

        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/builds/9210/timeline", StringComparison.Ordinal) ? body.Replace("\"attempt\": 1", "\"attempt\": 2", StringComparison.Ordinal) : body;
        await Assert.That(await ConfirmAsync(test)).IsNotEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo(
            "Nothing was sent. Run 9210 was run again meanwhile: Tag run is not as it was shown. Look at it, then start the rerun again.");
        await Assert.That(Retries(fixtures)).IsEmpty();
    }

    [Test]
    public async Task A_second_confirm_sends_nothing_more()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9210);
        await AskAsync(tab, test, "rerun-stage-failed:Smoke tests");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixtures.Capture.Hold = uri => uri.Contains("/stages/", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;

        test.Services.Actions.Confirm();
        test.Services.Actions.Confirm();
        // Another start while the first is sent opens no dialog and changes nothing of it.
        tab.StartAction("rerun-stage:Deploy to Demo");
        release.SetResult();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(Retries(fixtures).Count()).IsEqualTo(1);
        await Assert.That(Retries(fixtures).Single().Uri).EndsWith("/9210/stages/smoke_tests");
    }

    [Test]
    public async Task No_answer_or_a_server_error_says_it_is_not_known_and_a_refusal_shows_Azure_DevOps_words()
    {
        foreach (var answer in new[] { "no answer", "500", "400" })
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var tab = await OpenAsync(fixtures, test, 9210);
            await AskAsync(tab, test, "rerun-stage-failed:Smoke tests");
            bool IsSend(string method, string uri) => method == "PATCH" && uri.Contains("/stages/", StringComparison.Ordinal);
            fixtures.Capture.NoAnswer = (method, uri) => answer == "no answer" && IsSend(method, uri);
            fixtures.Capture.Status = (method, uri) => answer != "no answer" && IsSend(method, uri) ? (System.Net.HttpStatusCode)int.Parse(answer, System.Globalization.CultureInfo.InvariantCulture) : null;

            await Assert.That(await ConfirmAsync(test)).IsEqualTo(ActionOutcome.Failed);
            var unclear = test.Services.Actions.LastResult!.Message.StartsWith("It is not known whether the rerun of Smoke tests started", StringComparison.Ordinal);
            await Assert.That(unclear).IsEqualTo(answer != "400").Because(answer);
            await Assert.That(fixtures.Capture.Sent.Count(r => IsSend(r.Method, r.Uri))).IsEqualTo(1);
            await Assert.That(StartedRuns.For(fixtures.Connection).Sent).IsEmpty();
        }
    }

    [Test]
    public async Task Targets_that_could_not_be_read_take_the_stages_name()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9109);
        fixtures.Capture.Status = (method, uri) => method == "GET" && uri.Contains("/_apis/build/builds?", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;

        var request = await AskAsync(tab, test, "rerun-stage:Deploy to Prod");
        await Assert.That(request.Warning!).StartsWith("What runs now where this run deploys could not be read");
        await Assert.That((request.RequiredName, request.RequiredNameOf, request.ConfirmsOnEnter)).IsEqualTo(("Deploy to Prod", "stage", false));
        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task What_the_profile_does_not_allow_is_said_of_a_stage_that_succeeded_too()
    {
        using var fixtures = new DefaultFixtures(profile: p => p with
        {
            Deployments = p.Deployments! with { Deploy = p.Deployments.Deploy! with { Modes = [new("Trial", "branch", Environments: ["Prod"], Branches: ["main"])] } },
        });
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9109);
        var request = await AskAsync(tab, test, "rerun-stage:Deploy to Prod");
        await Assert.That(request.Warning!).Contains("The profile does not allow this tag for Prod.");
        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task A_run_that_deploys_nothing_reads_nothing_and_asks_plainly()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9117);
        var before = fixtures.Requests.Count(r => r.Contains("tagFilters=", StringComparison.Ordinal));

        var request = await AskAsync(tab, test, "rerun-stage:Integration tests");
        await Assert.That((request.Warning, request.RequiredName, request.ConfirmsOnEnter)).IsEqualTo(((string?)null, (string?)null, true));
        await Assert.That(Table(request)).Contains("May run after it | Package");
        await Assert.That(fixtures.Requests.Count(r => r.Contains("tagFilters=", StringComparison.Ordinal))).IsEqualTo(before);
        await Assert.That(await ConfirmAsync(test)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(StartedRuns.For(fixtures.Connection).Sent).IsEmpty();
    }

    [Test]
    public async Task The_chosen_stage_is_marked_in_the_list_and_gives_the_palette_its_entries()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9210);
        var picture = tab.Detail.Picture;
        picture.Width = 900;
        await Assert.That(tab.Detail.Reruns.ForChosen()).IsEmpty();
        var rows = picture.Rows;

        picture.Choose("smoke_tests");
        await Assert.That(tab.Detail.Reruns.ForChosen().Select(e => e.Title)).IsEquivalentTo(["Stage Smoke tests: rerun failed jobs", "Stage Smoke tests: rerun the whole stage"]);
        await Assert.That(picture.Rows.Where(r => r.Head!.IsChosen).Select(r => r.RefName)).IsEquivalentTo(["smoke_tests"]);
        // The rows are the same: an open menu, or the keyboard in one, stays.
        await Assert.That(ReferenceEquals(rows, picture.Rows)).IsTrue();

        picture.Choose("deploy_prod");
        await Assert.That(tab.Detail.Reruns.ForChosen()).IsEmpty();
    }
}
