using System.Net;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

public class PipelineActionsTests
{
    private static readonly int[] _shownRuns = [9113, 9114, 9116, 9117, 9120, 9121, 9124, 9125];

    private static Task<PipelineRunList> LoadAsync(DefaultFixtures fixtures, PipelineRunList? previous = null) =>
        LoadPipelineRuns.RunAsync(fixtures.Connection, previous, fixtures.Time, CancellationToken.None);

    private static async Task<PipelineRunSnapshot> RunAsync(DefaultFixtures fixtures, int id) => (await LoadAsync(fixtures)).Runs.Single(r => r.Id == id);

    [Test]
    public async Task One_refresh_reads_two_lists_and_the_timeline_of_each_run_shown()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadAsync(fixtures);

        // 9110 failed, but 9111 (same pipeline and branch, later) succeeded; 9100 finished more than 3 days ago.
        await Assert.That(list.Runs.Select(r => r.Id)).IsEquivalentTo([9121, 9120, 9117, 9125, 9116, 9124, 9114, 9113], CollectionOrdering.Matching);
        await Assert.That(list.Runs.All(r => r.Stages is not null)).IsTrue();
        await Assert.That(fixtures.Requests.Take(2)).IsEquivalentTo(
        [
            "GET Sample Project/_apis/build/builds?requestedFor=5a3c1e00-0000-4000-8000-000000000001&queryOrder=queueTimeDescending&$top=50&api-version=7.1",
            "GET Sample Project/_apis/build/builds?requestedFor=5a3c1e00-0000-4000-8000-000000000001&statusFilter=completed&minTime=2026-12-11T22%3A00%3A00Z&queryOrder=finishTimeDescending&$top=100&api-version=7.1",
        ], CollectionOrdering.Any);
        // Then each run's timeline, and the approval of each approval check that stopped a stage (9124 and 9125).
        await Assert.That(fixtures.Requests.Skip(2).Where(r => r.Contains("/timeline", StringComparison.Ordinal)).Order()).IsEquivalentTo(
            _shownRuns.Select(id => $"GET Sample Project/_apis/build/builds/{id}/timeline?api-version=7.1"),
            CollectionOrdering.Matching);
        await Assert.That(fixtures.Requests.Skip(2).Where(r => !r.Contains("/timeline", StringComparison.Ordinal)).Order()).IsEquivalentTo(
        [
            "GET Sample Project/_apis/pipelines/approvals/5a3c1e00-0000-4000-8000-00000000a124?$expand=steps&api-version=7.1",
            "GET Sample Project/_apis/pipelines/approvals/5a3c1e00-0000-4000-8000-00000000a125?$expand=steps&api-version=7.1",
            // And the pull requests of the failed pull request runs (9098's is completed, 9113's open), which no list holds here.
            "GET Sample Project/_apis/git/pullrequests/4760?api-version=7.1",
            "GET Sample Project/_apis/git/pullrequests/4821?api-version=7.1",
        ], CollectionOrdering.Any);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task The_next_refresh_keeps_the_timelines_of_completed_runs_and_reads_the_running_ones_again()
    {
        using var fixtures = new DefaultFixtures();
        var first = await LoadAsync(fixtures);
        var before = fixtures.Requests.Count;

        var second = await LoadAsync(fixtures, first);

        await Assert.That(fixtures.Requests.Skip(before).Count(r => r.Contains("/timeline", StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(fixtures.Requests.Skip(before).Where(r => r.Contains("/timeline", StringComparison.Ordinal)).Order()).IsEquivalentTo(
            ["GET Sample Project/_apis/build/builds/9120/timeline?api-version=7.1", "GET Sample Project/_apis/build/builds/9121/timeline?api-version=7.1"],
            CollectionOrdering.Matching);
        await Assert.That(second.Runs.Single(r => r.Id == 9117).Stages).IsSameReferenceAs(first.Runs.Single(r => r.Id == 9117).Stages);
    }

    [Test]
    public async Task Runs_map_names_branches_commits_and_stages()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures);

        var running = list.Runs.Single(r => r.Id == 9120);
        await Assert.That(running.Name).IsEqualTo("orders-api CI 20261214.4");
        await Assert.That(running.State).IsEqualTo(RunState.Running);
        await Assert.That(running.CommitMessage).IsEqualTo("Add retries to the order client");
        await Assert.That(running.Reason).IsEqualTo("Push");
        await Assert.That(running.Stages!.Select(s => (s.Name, s.State))).IsEquivalentTo(
            [("Build", StageState.Completed), ("Test", StageState.Running), ("Deploy to Test", StageState.Pending)], CollectionOrdering.Matching);
        await Assert.That(PipelineRunRules.StageOfNote(running)!.Name).IsEqualTo("Test");

        var failed = list.Runs.Single(r => r.Id == 9117);
        await Assert.That(failed.FailedStages.Single().Name).IsEqualTo("Integration tests");
        await Assert.That(failed.FailedStages.Single().FailedJobs.Select(j => j.Name)).IsEquivalentTo(["Search API tests", "Indexer tests"], CollectionOrdering.Matching);
        await Assert.That(failed.FailedStages.Single().FailedJobs[0].Error).IsEqualTo("Process 'dotnet' exited with code 1.");

        var pullRequest = list.Runs.Single(r => r.Id == 9113);
        await Assert.That(pullRequest.PullRequestId).IsEqualTo(4821);
        await Assert.That(PipelineRunRules.BranchText(pullRequest.SourceBranch, pullRequest.PullRequestId)).IsEqualTo("!4821");
        await Assert.That(pullRequest.Reason).IsEqualTo("Pull request");
        await Assert.That(pullRequest.FailedStages.Single().FailedJobs.Single().Error).StartsWith("error CS8602");
    }

    [Test]
    public async Task Rerun_is_available_only_on_a_completed_run_with_a_failed_stage_and_its_timeline()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures);
        PipelineRunSnapshot Get(int id) => list.Runs.Single(r => r.Id == id);

        await Assert.That(RerunFailedJobs.Check(Get(9117)).CanRun).IsTrue();
        await Assert.That(RerunFailedJobs.Check(Get(9120)).Reason).IsEqualTo("The run has not finished; its failed jobs can be rerun once it has.");
        await Assert.That(RerunFailedJobs.Check(Get(9116)).Reason).IsEqualTo("No stage of this run failed.");
        await Assert.That(RerunFailedJobs.Check(Get(9114)).Reason).IsEqualTo("No stage of this run failed.");
        await Assert.That(RerunFailedJobs.Check(Get(9117) with { Stages = null }).Reason).IsEqualTo("The run's stages are not loaded yet.");
    }

    [Test]
    public async Task Rerun_names_the_pipeline_run_and_stages_and_shows_each_request()
    {
        using var fixtures = new DefaultFixtures();
        var run = await RunAsync(fixtures, 9117);

        var action = RerunFailedJobs.Create(fixtures.Connection, run, null);

        await Assert.That(action.Title).IsEqualTo("Rerun the failed jobs of search-indexer CI 20261214.1?");
        await Assert.That(action.Consequence).Contains("the stage Integration tests run again");
        await Assert.That(action.IsDestructive).IsFalse();
        await Assert.That(action.ConfirmText).IsEqualTo("Rerun failed jobs");
        await Assert.That(action.Details).IsEqualTo(
            "PATCH https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/build/builds/9117/stages/integration_tests?api-version=7.1\n"
            + """{"state":"retry","forceRetryAllJobs":false}""");
        await Assert.That(action.Subject).IsEqualTo("search-indexer CI · 20261214.1 · feature/synonyms");

        await action.Send(CancellationToken.None);

        var sent = fixtures.Bodies.Single(b => b.Method == "PATCH");
        await Assert.That(sent.Uri).EndsWith("/_apis/build/builds/9117/stages/integration_tests?api-version=7.1");
        await Assert.That(sent.Body).IsEqualTo("""{"state":"retry","forceRetryAllJobs":false}""");
    }

    [Test]
    public async Task Rerun_of_several_stages_lists_every_request_in_stage_order()
    {
        using var fixtures = new DefaultFixtures();
        var run = await RunAsync(fixtures, 9117);
        var twoFailed = run with { Stages = [.. run.Stages!.Select(s => s.Name == "Package" ? s with { Result = StageResult.Failed } : s)] };

        var action = RerunFailedJobs.Create(fixtures.Connection, twoFailed, null);

        await Assert.That(action.Consequence).Contains("the stages Integration tests and Package run again, one request per stage in this order");
        var lines = action.Details.Split('\n');
        await Assert.That(lines[0]).EndsWith("/9117/stages/integration_tests?api-version=7.1");
        await Assert.That(lines[3]).EndsWith("/9117/stages/package?api-version=7.1");
    }

    [Test]
    public async Task When_a_later_stage_request_fails_it_says_which_were_sent_and_which_were_not()
    {
        var routes = new RouteHandler()
            .Json("Sample%20Project/_apis/build/builds/77/stages/build", "{}")
            .Status("Sample%20Project/_apis/build/builds/77/stages/test", HttpStatusCode.BadRequest)
            .Json("Sample%20Project/_apis/build/builds/77/stages/deploy", "{}");
        using var http = new HttpClient(routes);
        var connection = new ActiveConnection(
            new AdoHttp(http, AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(SampleJson.Token), new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask }),
            "Sample Project",
            SampleConnection.ProjectId,
            "Sample Project Team",
            SampleConnection.TeamId,
            DefaultFixtures.Me);
        StageSnapshot Failed(string name, int order) => new(name, name.ToLowerInvariant(), order, StageState.Completed, StageResult.Failed, []);
        var run = new PipelineRunSnapshot(
            77, 1, "orders-api CI", "20261214.9", RunState.Completed, RunResult.Failed, "refs/heads/main", null, null, null,
            "Alex Example", "Push", null, null, null, null, [Failed("Build", 1), Failed("Test", 2), Failed("Deploy", 3)]);
        var refreshed = 0;
        var pipeline = new ActionPipeline();

        var outcome = pipeline.RunAsync(RerunFailedJobs.Create(connection, run, () => refreshed++));
        await pipeline.WhenConfirmingAsync();
        pipeline.Confirm();

        await Assert.That(await outcome).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).StartsWith("Rerunning Build was sent; Test failed: ");
        await Assert.That(pipeline.LastResult.Message).EndsWith(" Not sent: Deploy.");
        await Assert.That(routes.Requests.Select(r => r.RequestUri!.AbsolutePath)).IsEquivalentTo(
            ["/sample-org/Sample%20Project/_apis/build/builds/77/stages/build", "/sample-org/Sample%20Project/_apis/build/builds/77/stages/test"],
            CollectionOrdering.Matching);
        await Assert.That(refreshed).IsEqualTo(1);
    }

    [Test]
    public async Task Cancel_is_a_danger_action_on_a_run_that_has_not_finished()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures);
        var running = list.Runs.Single(r => r.Id == 9120);

        await Assert.That(CancelPipelineRun.Check(running).CanRun).IsTrue();
        await Assert.That(CancelPipelineRun.Check(list.Runs.Single(r => r.Id == 9121)).CanRun).IsTrue();
        await Assert.That(CancelPipelineRun.Check(list.Runs.Single(r => r.Id == 9117)).Reason).StartsWith("It has finished");
        await Assert.That(CancelPipelineRun.Check(running with { State = RunState.Cancelling }).Reason).IsEqualTo("It is already being cancelled.");

        var action = CancelPipelineRun.Create(fixtures.Connection, running, null);

        await Assert.That(action.Title).IsEqualTo("Cancel orders-api CI 20261214.4?");
        await Assert.That(action.Consequence).IsEqualTo(
            "The job in progress is stopped and the run's remaining stages do not run. A cancelled run cannot be resumed, only run again.");
        await Assert.That(action.IsDestructive).IsTrue();
        await Assert.That(action.Details).IsEqualTo(
            "PATCH https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/build/builds/9120?api-version=7.1\n"
            + """{"status":"cancelling"}""");
        await Assert.That(action.Subject).IsEqualTo("orders-api CI · 20261214.4 · feature/retry-policy");

        await action.Send(CancellationToken.None);

        await Assert.That(fixtures.Bodies.Single(b => b.Method == "PATCH").Body).IsEqualTo("""{"status":"cancelling"}""");
    }

    [Test]
    public async Task Open_uses_the_runs_link_else_builds_the_results_page()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures);

        await Assert.That(OpenPipelineRunInBrowser.Url(fixtures.Connection, list.Runs.Single(r => r.Id == 9117)).AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/fabrikam-sample/5a3c1e00-0000-4000-8000-000000000101/_build/results?buildId=9117");
        await Assert.That(OpenPipelineRunInBrowser.Url(fixtures.Connection, list.Runs.Single(r => r.Id == 9113)).AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9113");
    }
}
