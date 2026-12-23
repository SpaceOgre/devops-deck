using System.Net;
using System.Text.Json;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;
using static DevOpsDeck.App.Tests.Features.PullRequests.Dto;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// Re-queue on a pull request's check: when it is offered, the request it shows and sends, what it says when it fails;
/// why a failed build check failed (its run's timeline); and the summary line above the checks.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class RequeueCheckTests
{
    private const string Evaluation = "5a3c1e00-0000-4000-8000-000048090001";
    private const string EvaluationPath = $"Sample%20Project/_apis/policy/evaluations/{Evaluation}";
    private const string RequeueUri = $"https://dev.azure.com/fabrikam-sample/{EvaluationPath}?api-version=7.1-preview.1";

    // The PATCH as the fixture handler records it (path unescaped); that it carried no content is checked on Bodies.
    private const string RequeueSent = $"PATCH Sample Project/_apis/policy/evaluations/{Evaluation}?api-version=7.1-preview.1";

    private static CheckRow Row(PolicyEvaluationRecord evaluation) =>
        PullRequestPresenter.Checks(Snapshot.Sample(mine: true) with { Checks = PullRequestRules.Checks([evaluation], [], null), DetailsLoaded = true }).Single();

    private static PolicyEvaluationRecord Build(PolicyEvaluationStatus status, string? context = """{ "buildId": 9151 }""") =>
        Policy(PolicyTypes.Build, status, "orders-api CI") with { Context = context is null ? null : JsonElement.Parse(context) };

    private static CheckRow Failed => Row(Build(PolicyEvaluationStatus.Rejected) with { EvaluationId = Guid.Parse(Evaluation) });

    private static ActionAvailability Offered(CheckRow check) => RequeueCheck.Check(new CheckSubject(Snapshot.Sample(mine: true), check));

    private static CheckSubject Subject(CheckRow check) => new(Snapshot.Sample(mine: true) with { Id = 4809 }, check);

    // A connection whose answers come from routes (an error, an empty answer), not the fixtures.
    private static ActiveConnection Connection(RouteHandler routes) => new(
        new AdoHttp(new HttpClient(routes), AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(SampleJson.Token),
            new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask }),
        "Sample Project", SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId, DefaultFixtures.Me);

    private static async Task<(ActionOutcome Outcome, string Message)> ConfirmAsync(ActionRequest action)
    {
        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(action);
        pipeline.Confirm();
        var outcome = await running;
        return (outcome, pipeline.LastResult!.Message);
    }

    // The Pull requests panel on the fixtures with !4809 selected and everything it reads on selection read.
    private static async Task<PullRequestPanel> SelectedAsync(DefaultFixtures fixtures, TestServices test)
    {
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4809);
        await WhenReadAsync(panel.Detail);
        return panel;
    }

    private static async Task WhenReadAsync(PullRequestDetailViewModel detail)
    {
        await Wait.RoundsAsync(
            async () =>
            {
                await detail.AllLoaded;
                await detail.Checks.Failures.Loaded;
            },
            () => !detail.Checks.Failures.IsLoading);
    }

    private static void MoveCursorTo(PullRequestDetailViewModel detail, string check)
    {
        detail.ShowTab(PullRequestTab.Overview);
        detail.OverviewCursor.MoveTo(v => v is CheckLink link && link.Row.Name == check);
    }

    private static CheckSnapshot FailedRun(string name, int run, Guid? evaluation = null) =>
        new(name, CheckState.Failed, null, RunId: run, EvaluationId: evaluation ?? Guid.NewGuid(), IsBuild: true);

    // ── When it is offered ──

    [Test]
    public async Task It_is_offered_on_a_build_check_that_failed_or_expired()
    {
        await Assert.That(Offered(Row(Build(PolicyEvaluationStatus.Rejected))).CanRun).IsTrue();
        await Assert.That(Offered(Row(Build(PolicyEvaluationStatus.Broken))).CanRun).IsTrue();
        await Assert.That(Offered(Row(Build(PolicyEvaluationStatus.Queued, """{ "buildId": 9151, "isExpired": true }"""))).CanRun).IsTrue();
    }

    [Test]
    public async Task It_is_not_offered_on_a_check_that_runs_waits_passed_or_was_just_queued_again_and_says_why()
    {
        await Assert.That(Offered(Row(Build(PolicyEvaluationStatus.Running))).Reason).IsEqualTo("Its build is running.");
        await Assert.That(Offered(Row(Build(PolicyEvaluationStatus.Queued, null))).Reason).IsEqualTo("It is queued or waiting already.");
        await Assert.That(Offered(Row(Build(PolicyEvaluationStatus.Approved))).Reason).IsEqualTo("It passed.");
        await Assert.That(Offered(PullRequestPresenter.Queued(Failed)).Reason).IsEqualTo("It was just queued again; the next refresh shows its new run.");
    }

    [Test]
    public async Task A_status_check_another_policy_and_a_check_without_an_evaluation_are_not_re_queued()
    {
        var status = Row(Policy(PolicyTypes.Status, PolicyEvaluationStatus.Rejected, statusGenre: "quality", statusName: "coverage"));
        var posted = PullRequestPresenter.Checks(Snapshot.Sample(mine: true) with
        {
            Checks = PullRequestRules.Checks([], [new GitPullRequestStatus(1, GitStatusState.Failed, "Coverage dropped", new GitStatusContext("quality", "coverage"), null, null)], null),
        }).Single();
        var linking = Row(Policy(Guid.Parse("40e92b44-2fe1-4dd6-b3d8-74a9c21d0c6e"), PolicyEvaluationStatus.Rejected, "Work item linking"));
        var noId = Row(Build(PolicyEvaluationStatus.Rejected) with { EvaluationId = Guid.Empty });

        await Assert.That(Offered(status).Reason).IsEqualTo(RequeueCheck.StatusReason);
        await Assert.That(Offered(posted).Reason).IsEqualTo(RequeueCheck.StatusReason);
        await Assert.That(Offered(linking).Reason).IsEqualTo("Only a build validation can be queued again.");
        await Assert.That(Offered(noId).Reason).IsEqualTo(RequeueCheck.NoEvaluationReason);

        // The status check's row says so in its tooltip.
        await Assert.That(new CheckEntry(posted, null).ToolTip).IsEqualTo(RequeueCheck.StatusReason);
    }

    [Test]
    public async Task A_check_cached_by_the_previous_version_is_not_called_a_non_build_but_waits_for_the_refresh()
    {
        // A row from a snapshot written before EvaluationId, IsBuild and IsStatus were kept: all three read as their defaults.
        var cached = new CheckRow("orders-api CI", StatusKind.Failed, "failed · required") { RunId = 9151 };

        await Assert.That(Offered(cached).Reason).IsEqualTo(RequeueCheck.NoEvaluationReason);
        await Assert.That(RequeueCheck.NoEvaluationReason).Contains("a refresh reads it again");
    }

    [Test]
    public async Task It_is_not_offered_on_a_closed_pull_request_and_is_on_a_draft()
    {
        // A draft's build validation can be queued again (the web queues it too); a completed or abandoned one's cannot.
        var completed = Snapshot.Sample(mine: true) with { State = PullRequestState.Completed };
        var abandoned = Snapshot.Sample(mine: true) with { State = PullRequestState.Abandoned };
        var draft = Snapshot.Sample(mine: true) with { IsDraft = true };

        await Assert.That(RequeueCheck.Check(new CheckSubject(completed, Failed)).CanRun).IsFalse();
        await Assert.That(RequeueCheck.Check(new CheckSubject(abandoned, Failed)).CanRun).IsFalse();
        await Assert.That(RequeueCheck.Check(new CheckSubject(draft, Failed)).CanRun).IsTrue();
    }

    // ── The request ──

    [Test]
    public async Task The_confirm_names_the_check_and_the_pull_request_and_shows_the_patch_without_a_body()
    {
        using var fixtures = new DefaultFixtures();

        var action = RequeueCheck.Create(fixtures.Connection, Subject(Failed), null, null, null);

        await Assert.That(action.Title).IsEqualTo("Re-queue orders-api CI on !4809?");
        await Assert.That(action.Consequence).IsEqualTo(
            "Azure DevOps queues a new run of the orders-api CI build validation for !4809 (it failed), on the pull request's current "
            + "merge commit, and cancels a run of it still going. The check shows queued until the run starts.");
        await Assert.That(action.Details).IsEqualTo($"PATCH {RequeueUri}\n(no body)");
        await Assert.That(action.ConfirmText).IsEqualTo("Re-queue");
        await Assert.That(action.Name).IsEqualTo(RequeueCheck.RequestName);
        await Assert.That(action.IsDestructive).IsFalse();
    }

    [Test]
    [Arguments(50, "web · Test, web · Prod and web · Demo", "Prod")]
    [Arguments(54, "search-indexer · Test and search-indexer · Prod", "Prod")]
    [Arguments(999, null, null)]
    [Arguments(null, null, null)]
    public async Task A_pipeline_with_stages_that_deploy_has_the_deploy_rules(int? pipeline, string? targets, string? name)
    {
        using var fixtures = new DefaultFixtures();

        var action = RequeueCheck.Create(fixtures.Connection, Subject(Failed with { PipelineId = pipeline }), null, null, null);

        await Assert.That(action.Warning).IsEqualTo(targets is null ? null
            : $"Its pipeline has stages that deploy {targets}. If they run for a pull request, they put its code there, and what runs there now was not compared with it: that may be newer.");
        await Assert.That(action.RequiredName).IsEqualTo(name);
        await Assert.That(action.ConfirmsOnEnter).IsEqualTo(name is null);
        await Assert.That(action.IsDestructive).IsEqualTo(name is not null);

        // Without the name typed, nothing is sent.
        if (name is not null)
        {
            var actions = new ActionPipeline();
            _ = actions.RunAsync(action);
            actions.Confirm();
            await Assert.That(actions.IsConfirming).IsTrue();
            actions.Cancel();
            await Assert.That(fixtures.Requests.Any(r => r.StartsWith("PATCH ", StringComparison.Ordinal))).IsFalse();
        }
    }

    [Test]
    public async Task A_deploy_outside_production_warns_and_the_jobs_of_a_pipeline_without_stages_deploy_nothing()
    {
        using var fixtures = new DefaultFixtures();
        ActionRequest Requeue(string environment, string stage) => RequeueCheck.Create(
            new ActiveConnection(fixtures.Connection.Http, "Sample Project", SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId,
                profile: fixtures.Connection.Profile with { Deployments = new DeploymentSettings([new DeployTarget("shop-api", environment, [11], stage)], null) }),
            Subject(Failed with { PipelineId = 11 }), null, null, null);

        // Two production environments: both names, as on every other way.
        var both = RequeueCheck.Create(
            new ActiveConnection(fixtures.Connection.Http, "Sample Project", SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId,
                profile: fixtures.Connection.Profile with
                {
                    Environments = [new EnvironmentSettings("Prod-EU", Production: true), new EnvironmentSettings("Prod-US", Production: true)],
                    Deployments = new DeploymentSettings([new DeployTarget("shop-api", "Prod-EU", [11], "deploy_eu"), new DeployTarget("shop-api", "Prod-US", [11], "deploy_us")], null),
                }),
            Subject(Failed with { PipelineId = 11 }), null, null, null);
        await Assert.That((both.RequiredName, both.RequiredNameOf, both.ConfirmsOnEnter)).IsEqualTo(("Prod-EU and Prod-US", TypedNames.Several, false));

        var test = Requeue("Test", "deploy_test");
        await Assert.That(test.Warning!).StartsWith("Its pipeline has stages that deploy shop-api · Test.");
        await Assert.That((test.RequiredName, test.ConfirmsOnEnter)).IsEqualTo((null, true));

        var jobs = Requeue("Prod", "__default");
        await Assert.That(jobs.Warning).IsNull();
        await Assert.That((jobs.RequiredName, jobs.ConfirmsOnEnter)).IsEqualTo((null, true));
    }

    [Test]
    public async Task The_request_sent_is_the_one_shown()
    {
        // One object (GitClient.RequeuePolicyEvaluation) is shown and sent: the address that went out is the dialog's.
        var routes = new RouteHandler().Json(EvaluationPath, "{}");
        var action = RequeueCheck.Create(Connection(routes), Subject(Failed), null, null, null);
        var shown = action.Details.Split('\n')[0];

        await Assert.That((await ConfirmAsync(action)).Outcome).IsEqualTo(ActionOutcome.Sent);

        var sent = routes.Requests.Single();
        await Assert.That($"{sent.Method.Method} {sent.RequestUri!.AbsoluteUri}").IsEqualTo(shown);
        await Assert.That(sent.Content).IsNull();
    }

    [Test]
    public async Task Confirmed_it_sends_the_patch_with_no_body_then_shows_the_check_queued_and_refreshes()
    {
        using var fixtures = new DefaultFixtures();
        var queued = 0;
        var refreshed = 0;
        var action = RequeueCheck.Create(fixtures.Connection, Subject(Failed), () => Subject(Failed), () => queued++, () => refreshed++);

        var (outcome, message) = await ConfirmAsync(action);

        await Assert.That(outcome).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Requests.Where(r => r.StartsWith("PATCH ", StringComparison.Ordinal))).IsEquivalentTo([RequeueSent]);
        await Assert.That(fixtures.Bodies).IsEmpty();
        await Assert.That(queued).IsEqualTo(1);
        await Assert.That(refreshed).IsEqualTo(1);
        await Assert.That(message).IsEqualTo("Re-queued orders-api CI on !4809.");
    }

    [Test]
    [Arguments(HttpStatusCode.OK, "")]
    [Arguments(HttpStatusCode.NoContent, "")]
    [Arguments(HttpStatusCode.OK, "[1, 2, 3]")]
    [Arguments(HttpStatusCode.OK, """{ "status": 7, "evaluationId": "not a guid" }""")]
    public async Task Any_success_status_is_a_success_whatever_the_answer_holds(HttpStatusCode status, string body)
    {
        // The answer is never read: an empty one or one of another shape must not turn a queued build into "refused",
        // which would invite a second re-queue that cancels it.
        var routes = new RouteHandler().Respond(EvaluationPath, () => new HttpResponseMessage(status)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        });
        var queued = 0;
        var action = RequeueCheck.Create(Connection(routes), Subject(Failed), null, () => queued++, null);

        var (outcome, message) = await ConfirmAsync(action);

        await Assert.That(outcome).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(message).IsEqualTo("Re-queued orders-api CI on !4809.");
        await Assert.That(queued).IsEqualTo(1);
    }

    [Test]
    [Arguments(HttpStatusCode.BadRequest, "orders-api CI was not re-queued: Azure DevOps refused it (HTTP 400); the policy may no longer apply, or the pull request changed.")]
    [Arguments(HttpStatusCode.Forbidden, "orders-api CI was not re-queued: it needs permission to contribute to pull requests in this repository.")]
    [Arguments(HttpStatusCode.NotFound, "orders-api CI was not re-queued: Azure DevOps no longer has this check's evaluation, so the policy may no longer apply.")]
    [Arguments(HttpStatusCode.Conflict, "orders-api CI was not re-queued: Azure DevOps refused it as a conflict (the evaluation changed meanwhile).")]
    public async Task A_refusal_says_the_check_was_not_re_queued_and_why(HttpStatusCode status, string words)
    {
        var routes = new RouteHandler().Status(EvaluationPath, status);
        var queued = 0;
        var action = RequeueCheck.Create(Connection(routes), Subject(Failed), null, () => queued++, null);

        var (outcome, message) = await ConfirmAsync(action);

        await Assert.That(outcome).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(message).StartsWith(words);
        await Assert.That(queued).IsEqualTo(0);
    }

    [Test]
    [Arguments(HttpStatusCode.InternalServerError, "had an error of its own (HTTP 500)")]
    [Arguments(HttpStatusCode.BadGateway, "had an error of its own (HTTP 502)")]
    [Arguments(HttpStatusCode.RequestTimeout, "")]
    public async Task A_server_error_or_a_timeout_says_the_outcome_is_not_known(HttpStatusCode status, string why)
    {
        // The call is not idempotent: the build may have been queued, and a second re-queue would cancel it.
        var routes = new RouteHandler().Status(EvaluationPath, status);
        var action = RequeueCheck.Create(Connection(routes), Subject(Failed), null, null, null);

        var (outcome, message) = await ConfirmAsync(action);

        await Assert.That(outcome).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(message).StartsWith("It is not known whether orders-api CI was queued again: Azure DevOps ");
        await Assert.That(message).Contains(why);
        await Assert.That(message).Contains("Refresh and look at the check before trying again");
        await Assert.That(message).DoesNotContain("was not re-queued");
    }

    [Test]
    public async Task A_rate_limit_is_a_refusal_as_everywhere_else()
    {
        var routes = new RouteHandler().Status(EvaluationPath, HttpStatusCode.TooManyRequests);
        var action = RequeueCheck.Create(Connection(routes), Subject(Failed), null, null, null);

        var (outcome, message) = await ConfirmAsync(action);

        await Assert.That(outcome).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(message).StartsWith("orders-api CI was not re-queued: Azure DevOps asked to slow down.");
    }

    [Test]
    public async Task No_answer_at_all_says_the_outcome_is_not_known()
    {
        var routes = new RouteHandler().Throw(EvaluationPath, new HttpRequestException("The connection was reset."));
        var action = RequeueCheck.Create(Connection(routes), Subject(Failed), null, null, null);

        var (outcome, message) = await ConfirmAsync(action);

        await Assert.That(outcome).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(message).StartsWith("It is not known whether orders-api CI was queued again: Azure DevOps did not answer.");
    }

    [Test]
    public async Task When_the_check_changed_while_the_dialog_was_open_nothing_is_sent()
    {
        using var fixtures = new DefaultFixtures();
        var latest = (CheckSubject?)Subject(Failed);
        var action = RequeueCheck.Create(fixtures.Connection, Subject(Failed), () => latest, null, null);

        // A refresh while the dialog is open: the check now runs (a build someone else queued).
        latest = Subject(Row(Build(PolicyEvaluationStatus.Running) with { EvaluationId = Guid.Parse(Evaluation) }));
        var running = await ConfirmAsync(action);

        // Or the pull request was completed, or the check is gone.
        latest = new CheckSubject(Snapshot.Sample(mine: true) with { Id = 4809, State = PullRequestState.Completed }, Failed);
        var completed = await ConfirmAsync(action);
        latest = null;
        var gone = await ConfirmAsync(action);

        await Assert.That(running).IsEqualTo((ActionOutcome.Failed, "Nothing was sent: orders-api CI changed while this was open. Its build is running."));
        await Assert.That(completed.Message).StartsWith("Nothing was sent: orders-api CI changed while this was open. !4809 is completed");
        await Assert.That(gone).IsEqualTo((ActionOutcome.Failed, "Nothing was sent: orders-api CI is no longer among !4809's checks. Refresh and look again."));
        await Assert.That(fixtures.Requests.Any(r => r.StartsWith("PATCH ", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task The_client_sends_a_patch_to_the_evaluation_with_the_preview_version_and_no_body()
    {
        using var fixtures = new DefaultFixtures();
        var call = GitClient.RequeuePolicyEvaluation("Sample Project", Guid.Parse(Evaluation));

        await fixtures.Connection.Git.RequeuePolicyEvaluationAsync(call);

        await Assert.That(call).IsEqualTo(new PolicyEvaluationRequeue(EvaluationPath, "7.1-preview.1"));
        await Assert.That(fixtures.Requests).IsEquivalentTo([RequeueSent]);
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    // ── On the page: Q, the button, the palette ──

    [Test]
    public async Task The_selected_pull_request_shows_why_its_check_failed_and_Q_re_queues_the_check_under_the_cursor()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var ci = detail.Checks.Entries.Single(c => c.Row.Name == "orders-api CI");
        var tests = detail.Checks.Entries.Single(c => c.Row.Name == "orders-api integration tests");

        await Assert.That(ci.FailureText).IsEqualTo(
            "Unit tests / Run tests: OrderStateTests.Renamed_states_keep_their_numbers: expected Shipped (4), found Dispatched (5).");
        await Assert.That(ci.CanRequeue).IsTrue();
        await Assert.That(tests.CanRequeue).IsFalse();
        await Assert.That(detail.Selected!.ChecksSummaryText).IsEqualTo("1 of 1 required check failed · 1 optional check waiting · Merge conflicts");

        // Q on the check under the cursor: the confirm names it, and nothing is sent until Confirm.
        MoveCursorTo(detail, "orders-api CI");
        var beforeKey = fixtures.Requests.Count;
        await Assert.That(detail.StartAction(PullRequestActions.RequeueCheck.Name)).IsTrue();
        var asked = await test.Services.Actions.WhenConfirmingAsync();
        await Assert.That(asked.Title).IsEqualTo("Re-queue orders-api CI on !4809?");
        await Assert.That(fixtures.Requests.Count).IsEqualTo(beforeKey);

        // Cancelled: nothing is sent then either.
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun;
        await Assert.That(fixtures.Requests.Count).IsEqualTo(beforeKey);

        // Again, confirmed: one PATCH, the check shows queued at once and is not offered again.
        await Assert.That(detail.StartAction(PullRequestActions.RequeueCheck.Name)).IsTrue();
        await test.Services.Actions.WhenConfirmingAsync();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(beforeKey);
        test.Services.Actions.Confirm();
        await test.Services.Actions.LastRun;

        await Assert.That(fixtures.Requests.Skip(beforeKey).Where(r => r.StartsWith("PATCH ", StringComparison.Ordinal))).IsEquivalentTo([RequeueSent]);
        var shown = detail.Selected!.Checks.Single(c => c.Name == "orders-api CI");
        await Assert.That(shown.Status).IsEqualTo(StatusKind.Waiting);
        await Assert.That(shown.Metadata).IsEqualTo("queued again · required");
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();

        // The refresh the send started brings the fixtures' failed check again: it stays queued, not offered.
        await panel.RefreshAndWaitAsync();
        await WhenReadAsync(detail);
        await Assert.That(detail.Selected!.Checks.Single(c => c.Name == "orders-api CI").IsQueuedAgain).IsTrue();
        await Assert.That(detail.Checks.Entries.Single(c => c.Row.Name == "orders-api CI").CanRequeue).IsFalse();
    }

    [Test]
    public async Task The_row_s_button_asks_first_and_sends_nothing_before_confirm()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var before = fixtures.Requests.Count;

        detail.Checks.RequeueEntryCommand.Execute(detail.Checks.Entries.Single(c => c.Row.Name == "orders-api CI"));
        var asked = await test.Services.Actions.WhenConfirmingAsync();
        var whileAsking = fixtures.Requests.Count;
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun;

        await Assert.That(asked.Title).IsEqualTo("Re-queue orders-api CI on !4809?");
        await Assert.That(whileAsking).IsEqualTo(before);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task The_palette_lists_one_re_queue_per_check_that_can_run_again_and_it_names_the_check_by_its_evaluation()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var row = detail.Selected!;
        var commands = PullRequestsFeature.SubjectCommands(null!, detail).Where(c => c.Title.Contains("re-queue", StringComparison.Ordinal)).ToList();
        await Assert.That(commands.Select(c => c.Title)).IsEquivalentTo(["Pull request: re-queue orders-api CI"]);

        // A refresh between listing and Enter puts another failed check first: the command still asks about its own.
        var pr = row.Snapshot!;
        row.Update(pr with { Checks = [FailedRun("billing-web CI", 9151), .. pr.Checks] }, DateTimeOffset.UtcNow);
        await WhenReadAsync(detail);
        var before = fixtures.Requests.Count;
        commands.Single().Run();
        var asked = await test.Services.Actions.WhenConfirmingAsync();
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun;
        await Assert.That(asked.Title).IsEqualTo("Re-queue orders-api CI on !4809?");
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);

        // Once that check passed, Enter starts nothing and says why; once it is gone, says so.
        row.Update(pr with { Checks = [.. pr.Checks.Select(c => c.Name == "orders-api CI" ? c with { State = CheckState.Succeeded } : c)] }, DateTimeOffset.UtcNow);
        commands.Single().Run();
        await Assert.That(test.Services.Actions.IsConfirming).IsFalse();
        await Assert.That(detail.Checks.RequeueNotice).IsEqualTo("orders-api CI cannot be queued again now: It passed.");

        row.Update(pr with { Checks = [.. pr.Checks.Where(c => c.Name != "orders-api CI")] }, DateTimeOffset.UtcNow);
        commands.Single().Run();
        await Assert.That(test.Services.Actions.IsConfirming).IsFalse();
        await Assert.That(detail.Checks.RequeueNotice).IsEqualTo("orders-api CI is no longer among the pull request's checks; nothing was started.");
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task The_place_names_of_action_runs_still_work_and_a_place_that_cannot_run_starts_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var ci = detail.Checks.Entries.Single(c => c.Row.Name == "orders-api CI");
        var tests = detail.Checks.Entries.Single(c => c.Row.Name == "orders-api integration tests");

        await Assert.That(detail.StartAction(PullRequestActions.RequeueCheckPrefix + tests.Place)).IsFalse();
        await Assert.That(detail.StartAction(PullRequestActions.RequeueCheckPrefix + "9")).IsFalse();
        await Assert.That(detail.StartAction(PullRequestActions.RequeueCheckPrefix + ci.Place)).IsTrue();
        await test.Services.Actions.WhenConfirmingAsync();
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun;
    }

    [Test]
    public async Task Q_does_nothing_on_another_tab_where_the_overview_s_cursor_is_not_shown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        MoveCursorTo(detail, "orders-api CI");
        await Assert.That(detail.Checks.RequeueAction.CanRun).IsTrue();

        detail.ShowTab(PullRequestTab.Files);
        await WhenReadAsync(detail);

        await Assert.That(detail.StartAction(PullRequestActions.RequeueCheck.Name)).IsFalse();
        await Assert.That(test.Services.Actions.IsConfirming).IsFalse();
        await Assert.That(detail.Checks.RequeueAction.CanRun).IsFalse();
    }

    // ── Queued again, through refreshes ──

    [Test]
    public async Task Queued_again_stays_through_a_refresh_with_the_old_state_until_Azure_DevOps_shows_it_moved_on()
    {
        var pr = Snapshot.Sample(mine: true) with { DetailsLoaded = true, Checks = [FailedRun("orders-api CI", 9151, Guid.Parse(Evaluation))] };
        var sent = new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);
        var row = new PullRequestRowViewModel(pr.Id);
        row.Update(pr, sent);

        row.MarkQueued(Guid.Parse(Evaluation), sent);
        await Assert.That(row.Checks.Single().IsQueuedAgain).IsTrue();

        // A refresh that was already on its way answers with the failed check: still queued, and not offered.
        row.Update(pr, sent.AddSeconds(5));
        await Assert.That(row.Checks.Single().IsQueuedAgain).IsTrue();
        await Assert.That(RequeueCheck.Check(new CheckSubject(pr, row.Checks.Single())).CanRun).IsFalse();

        // Azure DevOps shows the new run: that is shown, and the guard is over.
        row.Update(pr with { Checks = [pr.Checks[0] with { State = CheckState.Running, RunId = 9160 }] }, sent.AddSeconds(30));
        await Assert.That(row.Checks.Single().Status).IsEqualTo(StatusKind.Running);
        await Assert.That(row.Checks.Single().IsQueuedAgain).IsFalse();

        // And it failed again later: shown failed, offered again.
        var failedAgain = pr with { Checks = [pr.Checks[0] with { RunId = 9160 }] };
        row.Update(failedAgain, sent.AddMinutes(1));
        await Assert.That(row.Checks.Single().Status).IsEqualTo(StatusKind.Failed);
        await Assert.That(RequeueCheck.Check(new CheckSubject(failedAgain, row.Checks.Single())).CanRun).IsTrue();
    }

    [Test]
    public async Task Queued_again_ends_after_the_guard_when_the_old_state_still_comes_back()
    {
        var pr = Snapshot.Sample(mine: true) with { DetailsLoaded = true, Checks = [FailedRun("orders-api CI", 9151, Guid.Parse(Evaluation))] };
        var sent = new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);
        var row = new PullRequestRowViewModel(pr.Id);
        row.Update(pr, sent);
        row.MarkQueued(Guid.Parse(Evaluation), sent);

        row.Update(pr, sent + PullRequestRowViewModel.QueuedAgainGuard);

        await Assert.That(row.Checks.Single().IsQueuedAgain).IsFalse();
        await Assert.That(row.Checks.Single().Status).IsEqualTo(StatusKind.Failed);
    }

    // ── Why it failed ──

    [Test]
    public async Task A_run_s_failure_is_its_first_failed_job_its_failed_step_and_the_job_s_first_error()
    {
        using var fixtures = new DefaultFixtures();

        var failure = await RunFailure.ReadAsync(fixtures.Connection, 9151, CancellationToken.None);
        var none = RunFailure.Of([]);

        await Assert.That(failure).IsEqualTo(new RunFailure(
            "Unit tests", "Run tests", "OrderStateTests.Renamed_states_keep_their_numbers: expected Shipped (4), found Dispatched (5)."));
        await Assert.That(failure!.Where).IsEqualTo("Unit tests / Run tests");
        await Assert.That(none).IsNull();
    }

    [Test]
    [Arguments("\u001b[31mBuild failed\u001b[0m: 3 errors", "Build failed: 3 errors")]
    [Arguments("##[error]Process 'dotnet' exited with code 1.", "Process 'dotnet' exited with code 1.")]
    [Arguments("first part\rsecond part", "first part")]
    [Arguments("\r\n  \n\tTabbed\tline  ", "Tabbed line")]
    [Arguments("Name ‮gnp.exe‬ here​", "Name gnp.exe here")]
    [Arguments("bell\u0007 and \u001b]0;title\u0007 osc", "bell and osc")]
    [Arguments("\u0000\u0001", null)]
    public async Task The_build_s_text_is_cleaned_to_one_line(string text, string? shown)
    {
        await Assert.That(RunFailure.Clean(text, RunFailure.MaxError)).IsEqualTo(shown);
    }

    [Test]
    public async Task A_long_error_is_cut_with_an_ellipsis_and_never_between_the_halves_of_a_character()
    {
        var cut = RunFailure.Clean(new string('x', 500), RunFailure.MaxError)!;
        var emoji = RunFailure.Clean(new string('x', RunFailure.MaxError - 2) + "😀" + new string('y', 50), RunFailure.MaxError)!;

        await Assert.That(cut.Length).IsEqualTo(RunFailure.MaxError);
        await Assert.That(cut).EndsWith("…");
        await Assert.That(emoji.Length).IsLessThanOrEqualTo(RunFailure.MaxError);
        await Assert.That(emoji.Count(char.IsHighSurrogate)).IsEqualTo(emoji.Count(char.IsLowSurrogate));
    }

    [Test]
    public async Task The_job_and_step_names_and_the_error_from_a_timeline_are_cleaned()
    {
        // The timeline's text is the build's own: colour codes, control characters and bidi marks, a long error.
        var long_ = new string('z', 400);
        var timeline = $$"""
            { "records": [
              { "id": "5a3c1e00-0000-4000-8000-0000000f7701", "parentId": null, "type": "Stage", "name": "Build", "identifier": "build", "order": 1, "state": "completed", "result": "failed" },
              { "id": "5a3c1e00-0000-4000-8000-0000000f7702", "parentId": "5a3c1e00-0000-4000-8000-0000000f7701", "type": "Phase", "name": "Build", "identifier": "build.__default", "order": 1, "state": "completed", "result": "failed" },
              { "id": "5a3c1e00-0000-4000-8000-0000000f7703", "parentId": "5a3c1e00-0000-4000-8000-0000000f7702", "type": "Job", "name": "\u001b[1mUnit\u001b[0m tests‮", "identifier": "build.Unit", "order": 1, "state": "completed", "result": "failed",
                "issues": [ { "type": "error", "message": "##[error]boom\r\nsecond line" } ] },
              { "id": "5a3c1e00-0000-4000-8000-0000000f7704", "parentId": "5a3c1e00-0000-4000-8000-0000000f7703", "type": "Task", "name": "Run\u0007 tests", "order": 1, "state": "completed", "result": "failed" }
            ] }
            """;
        var withLong = timeline.Replace("##[error]boom", long_, StringComparison.Ordinal);
        var routes = new RouteHandler()
            .Json("Sample%20Project/_apis/build/builds/77/timeline", timeline)
            .Json("Sample%20Project/_apis/build/builds/78/timeline", withLong);

        var failure = await RunFailure.ReadAsync(Connection(routes), 77, CancellationToken.None);
        var cut = await RunFailure.ReadAsync(Connection(routes), 78, CancellationToken.None);

        await Assert.That(failure).IsEqualTo(new RunFailure("Unit tests", "Run tests", "boom"));
        await Assert.That(cut!.Error!.Length).IsEqualTo(RunFailure.MaxError);
    }

    [Test]
    public async Task Two_failed_checks_with_one_run_gone_show_the_other_and_never_read_the_gone_one_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();

        // Run 9998's timeline answers 404 (sent to a pull request the fixtures do not have); 9997 has no answer (501).
        fixtures.Capture.MapUri = uri => uri.Contains("/builds/9998/timeline", StringComparison.Ordinal)
            ? "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/git/pullrequests/4999?api-version=7.1"
            : uri;
        using var panel = await SelectedAsync(fixtures, test);
        var detail = panel.Detail;
        var row = detail.Selected!;
        static bool IsTimeline(string r, int run) => r.Contains($"_apis/build/builds/{run}/timeline", StringComparison.Ordinal)
            || (run == 9998 && r.Contains("_apis/git/pullrequests/4999", StringComparison.Ordinal));
        var withThree = row.Snapshot! with { Checks = [FailedRun("gone CI", 9998), FailedRun("orders-api CI", 9151), FailedRun("broken CI", 9997)] };
        var before = fixtures.Requests.Count;

        row.Update(withThree, DateTimeOffset.UtcNow);
        await WhenReadAsync(detail);

        // 9151 is shown though 9998 is gone and 9997 failed; the error line says one could not be read.
        await Assert.That(detail.Checks.Entries.Single(c => c.Row.Name == "orders-api CI").FailureText).StartsWith("Unit tests / Run tests: ");
        await Assert.That(detail.Checks.Entries.Single(c => c.Row.Name == "gone CI").HasFailureText).IsFalse();
        await Assert.That(detail.Checks.Failures.Error).StartsWith("Could not read why a check failed: ");
        await Assert.That(row.CheckFailuresGone).IsEquivalentTo([9998]);
        var first = fixtures.Requests.Skip(before).ToList();
        await Assert.That(first.Count(r => IsTimeline(r, 9998))).IsEqualTo(1);
        await Assert.That(first.Count(r => IsTimeline(r, 9997))).IsEqualTo(1);

        // Another pull request, then this one again: 9997 is read again, 9998 (gone) and 9151 (read) are not.
        detail.Selected = panel.CreatedByMe.First(r => r.Id != 4809);
        await WhenReadAsync(detail);
        var again = fixtures.Requests.Count;
        detail.Selected = row;
        await WhenReadAsync(detail);
        row.Update(withThree, DateTimeOffset.UtcNow);
        await WhenReadAsync(detail);
        var second = fixtures.Requests.Skip(again).ToList();
        await Assert.That(second.Count(r => IsTimeline(r, 9997))).IsEqualTo(1);
        await Assert.That(second.Count(r => IsTimeline(r, 9998))).IsEqualTo(0);
        await Assert.That(second.Count(r => IsTimeline(r, 9151))).IsEqualTo(0);
    }

    // ── The summary line ──

    [Test]
    public async Task The_summary_line_counts_required_and_optional_checks_and_says_the_merge_state()
    {
        await Assert.That(PullRequestPresenter.ChecksSummaryLine([Check(StatusKind.Failed), Check(StatusKind.Failed), Check(StatusKind.Succeeded), Check(StatusKind.Running), Check(StatusKind.Succeeded), Check(StatusKind.Succeeded, false)], true, true))
            .IsEqualTo("2 of 5 required checks failed · 1 waiting · Optional check passed · No merge conflicts");
        await Assert.That(PullRequestPresenter.ChecksSummaryLine([Check(StatusKind.Succeeded), Check(StatusKind.Succeeded), Check(StatusKind.Failed, false)], false, true))
            .IsEqualTo("All 2 required checks passed · 1 optional check failed · Merge conflicts");
        await Assert.That(PullRequestPresenter.ChecksSummaryLine([Check(StatusKind.Waiting)], null, true)).IsEqualTo("1 of 1 required check waiting");
        await Assert.That(PullRequestPresenter.ChecksSummaryLine([Check(StatusKind.Succeeded)], null, true)).IsEqualTo("The required check passed");
        await Assert.That(PullRequestPresenter.ChecksSummaryLine([], null, true)).IsNull();
        await Assert.That(PullRequestPresenter.ChecksSummaryLine([Check(StatusKind.Failed)], true, false)).IsNull();
    }

    [Test]
    public async Task An_expired_check_counts_as_expired_whatever_its_old_status()
    {
        // An expired build's evaluation may still say passed or queued: it needs queueing again before it counts.
        await Assert.That(PullRequestPresenter.ChecksSummaryLine([Check(StatusKind.Succeeded, expired: true), Check(StatusKind.Succeeded)], null, true))
            .IsEqualTo("1 of 2 required checks expired");
        await Assert.That(PullRequestPresenter.ChecksSummaryLine([Check(StatusKind.Failed), Check(StatusKind.Waiting, expired: true), Check(StatusKind.Running)], null, true))
            .IsEqualTo("1 of 3 required checks failed · 1 expired · 1 waiting");
        await Assert.That(PullRequestPresenter.ChecksSummaryLine([Check(StatusKind.Succeeded), Check(StatusKind.Succeeded, false, expired: true)], null, true))
            .IsEqualTo("The required check passed · 1 optional check expired");
    }

    [Test]
    public async Task A_not_applicable_policy_or_status_is_not_counted_at_all()
    {
        var notApplicable = Build(PolicyEvaluationStatus.NotApplicable);
        var passed = Build(PolicyEvaluationStatus.Approved) with { EvaluationId = Guid.NewGuid() };
        var notApplicableStatus = new GitPullRequestStatus(2, GitStatusState.NotApplicable, "n/a", new GitStatusContext("quality", "coverage"), null, null);
        var pr = Snapshot.Sample(mine: true) with { DetailsLoaded = true, Checks = PullRequestRules.Checks([notApplicable, passed], [notApplicableStatus], null) };

        await Assert.That(PullRequestPresenter.ChecksSummaryLine(PullRequestPresenter.Checks(pr), null, true)).IsEqualTo("The required check passed");
    }

    private static CheckRow Check(StatusKind status, bool blocking = true, bool expired = false) =>
        new("c", status, string.Empty) { IsBlocking = blocking, IsExpired = expired };
}
