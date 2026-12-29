using System.Net;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

public class BuildClientTests
{
    private static readonly Guid _me = Guid.Parse("5a3c1e00-0000-4000-8000-000000000001");

    [Test]
    public async Task ListRuns_sends_the_filters_and_escapes_the_project()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("builds.json");

        await new BuildClient(ado.Http).ListRunsAsync(
            "Sample Project",
            _me,
            BuildQueryOrder.FinishTimeDescending,
            100,
            BuildStatus.Completed,
            new DateTimeOffset(2026, 12, 11, 10, 30, 0, TimeSpan.FromHours(1)));

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/builds?requestedFor=5a3c1e00-0000-4000-8000-000000000001"
            + "&statusFilter=completed&minTime=2026-12-11T09%3A30%3A00Z&queryOrder=finishTimeDescending&$top=100&api-version=7.1");
    }

    [Test]
    public async Task ListRuns_without_a_status_or_time_leaves_them_out()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("builds.json");

        await new BuildClient(ado.Http).ListRunsAsync("Sample Project", _me, BuildQueryOrder.QueueTimeDescending, 50);

        await Assert.That(ado.SingleRequest.Uri.Query).IsEqualTo(
            "?requestedFor=5a3c1e00-0000-4000-8000-000000000001&queryOrder=queueTimeDescending&$top=50&api-version=7.1");
    }

    [Test]
    public async Task ListProjectRuns_sends_no_requester_and_orders_by_queue_time()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("builds.json");

        await new BuildClient(ado.Http).ListProjectRunsAsync("Sample Project", new DateTimeOffset(2026, 12, 7, 9, 30, 0, TimeSpan.Zero), 200);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/builds?minTime=2026-12-07T09%3A30%3A00Z"
            + "&queryOrder=queueTimeDescending&$top=200&api-version=7.1");
    }

    [Test]
    public async Task ListProjectRuns_names_the_pipelines_kept_in_ascending_order_once_each()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("builds.json");

        await new BuildClient(ado.Http).ListProjectRunsAsync("Sample Project", new DateTimeOffset(2026, 11, 14, 0, 0, 0, TimeSpan.Zero), 200, [52, 41, 1203, 41]);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/builds?definitions=41%2C52%2C1203"
            + "&minTime=2026-11-14T00%3A00%3A00Z&queryOrder=queueTimeDescending&$top=200&api-version=7.1");
        await Assert.That(BuildClient.DefinitionsText([])).IsNull();
        await Assert.That(BuildClient.DefinitionsText(null)).IsNull();
    }

    [Test]
    public async Task ListDefinitions_reads_every_page_by_name()
    {
        var ado = new TestAdo();
        ado.Handler
            .RespondJson(
                """{ "count": 2, "value": [ { "id": 41, "name": "orders-api CI", "path": "\\Services" }, { "id": 46, "name": "orders-api Merge queue" } ] }""",
                r => r.Headers.Add(AdoHttp.ContinuationTokenHeader, "next"))
            .RespondJson("""{ "count": 1, "value": [ { "id": 50, "name": "web Deploy", "path": "\\Deploy" } ] }""");

        var definitions = await new BuildClient(ado.Http).ListDefinitionsAsync("Sample Project");

        await Assert.That(definitions.Select(d => d.Id)).IsEquivalentTo([41, 46, 50], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(definitions[1].Name).IsEqualTo("orders-api Merge queue");
        await Assert.That(ado.Handler.Requests[0].Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/definitions?queryOrder=definitionNameAscending&api-version=7.1");
        await Assert.That(ado.Handler.Requests[1].Uri.Query).Contains("continuationToken=next");
    }

    [Test]
    public async Task ListDefinitionsWithLatestRuns_reads_each_pipelines_queue_status_and_latest_runs_in_one_request_per_page()
    {
        var ado = new TestAdo();
        ado.Handler
            .RespondJson(
                """
                { "count": 2, "value": [
                  { "id": 41, "name": "orders-api CI", "path": "\\Services", "queueStatus": "enabled",
                    "latestBuild": { "id": 9120, "buildNumber": "20261214.4", "status": "inProgress", "sourceBranch": "refs/heads/feature/retry-policy" },
                    "latestCompletedBuild": { "id": 9116, "buildNumber": "20261213.9", "status": "completed", "result": "failed" } },
                  { "id": 53, "name": "orders-api Redeploy", "path": "\\Deploy", "queueStatus": "paused" } ] }
                """,
                r => r.Headers.Add(AdoHttp.ContinuationTokenHeader, "next"))
            .RespondJson("""{ "count": 1, "value": [ { "id": 45, "name": "docs-site CI", "path": "\\Docs", "queueStatus": 2 } ] }""");

        var definitions = await new BuildClient(ado.Http).ListDefinitionsWithLatestRunsAsync("Sample Project");

        await Assert.That(ado.Handler.Requests[0].Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/definitions?queryOrder=definitionNameAscending&includeLatestBuilds=true&api-version=7.1");
        await Assert.That(ado.Handler.Requests[1].Uri.Query).Contains("continuationToken=next");
        await Assert.That(definitions.Select(d => (d.Id, d.Path ?? string.Empty, d.QueueStatus))).IsEquivalentTo(
            [(41, "\\Services", DefinitionQueueStatus.Enabled), (53, "\\Deploy", DefinitionQueueStatus.Paused), (45, "\\Docs", DefinitionQueueStatus.Disabled)],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That((definitions[0].LatestBuild!.Id, definitions[0].LatestBuild!.BuildNumber)).IsEqualTo((9120, "20261214.4"));
        await Assert.That(definitions[0].LatestCompletedBuild!.Id).IsEqualTo(9116);
        await Assert.That(definitions[1].LatestBuild).IsNull();
        await Assert.That(definitions[1].LatestCompletedBuild).IsNull();
    }

    [Test]
    public async Task ListDefinitionsWithLatestRuns_stops_at_the_cap()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(
            """{ "count": 2, "value": [ { "id": 41, "name": "orders-api CI" }, { "id": 42, "name": "billing-web CI" } ] }""",
            r => r.Headers.Add(AdoHttp.ContinuationTokenHeader, "next"));

        var definitions = await new BuildClient(ado.Http).ListDefinitionsWithLatestRunsAsync("Sample Project", max: 2);

        await Assert.That(definitions.Count).IsEqualTo(2);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
        await Assert.That(async () => await new BuildClient(ado.Http).ListDefinitionsWithLatestRunsAsync("Sample Project", max: 0)).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task GetDefinition_reads_the_queue_status_the_default_branch_and_the_variables()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""
            {
              "id": 41, "name": "orders-api CI", "path": "\\Services", "queueStatus": "paused", "revision": 3,
              "repository": { "name": "orders-api", "type": "TfsGit", "defaultBranch": "refs/heads/main" },
              "variables": {
                "buildConfiguration": { "value": "Release", "allowOverride": true, "isSecret": false },
                "packageFeed": { "value": "sample-feed" },
                "signingKey": { "isSecret": true, "allowOverride": true }
              }
            }
            """);

        var definition = await new BuildClient(ado.Http).GetDefinitionAsync("Sample Project", 41);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/definitions/41?api-version=7.1");
        await Assert.That(definition.QueueStatus).IsEqualTo(DefinitionQueueStatus.Paused);
        await Assert.That(definition.Repository!.DefaultBranch).IsEqualTo("refs/heads/main");
        await Assert.That(definition.Variables!["buildConfiguration"]).IsEqualTo(new BuildDefinitionVariable("Release", true, false));
        await Assert.That(definition.Variables["packageFeed"].AllowOverride).IsNull();
        await Assert.That(definition.Variables["packageFeed"].IsSecret).IsNull();
        await Assert.That(definition.Variables["signingKey"]).IsEqualTo(new BuildDefinitionVariable(null, true, true));
        await Assert.That(() => BuildClient.DefinitionPath("Sample Project", 0)).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task GetDefinition_reads_a_queue_status_given_as_a_number_or_unknown()
    {
        foreach (var (status, expected) in new[] { ("2", DefinitionQueueStatus.Disabled), ("\"archived\"", DefinitionQueueStatus.Unknown) })
        {
            var ado = new TestAdo();
            ado.Handler.RespondJson($$"""{ "id": 45, "name": "docs-site CI", "queueStatus": {{status}} }""");
            var definition = await new BuildClient(ado.Http).GetDefinitionAsync("Sample Project", 45);
            await Assert.That(definition.QueueStatus).IsEqualTo(expected);
            await Assert.That(definition.Variables).IsNull();
        }
    }

    [Test]
    public async Task ListProjectRuns_stops_at_top_without_following_the_continuation_token()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("builds.json", r => r.Headers.Add(AdoHttp.ContinuationTokenHeader, "next-page"));

        var runs = await new BuildClient(ado.Http).ListProjectRunsAsync("Sample Project", DateTimeOffset.UnixEpoch, 2);

        await Assert.That(runs.Count).IsEqualTo(2);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task ListRuns_stops_at_top_without_following_the_continuation_token()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("builds.json", r => r.Headers.Add(AdoHttp.ContinuationTokenHeader, "next-page"));

        var runs = await new BuildClient(ado.Http).ListRunsAsync("Sample Project", _me, BuildQueryOrder.QueueTimeDescending, 2);

        await Assert.That(runs.Count).IsEqualTo(2);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task ListRuns_maps_names_numbers_dates_and_links()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("builds.json");

        var runs = await new BuildClient(ado.Http).ListRunsAsync("Sample Project", _me, BuildQueryOrder.QueueTimeDescending, 50);

        var running = runs[0];
        await Assert.That(running.Id).IsEqualTo(9101);
        await Assert.That(running.BuildNumber).IsEqualTo("20261214.3");
        await Assert.That(running.Status).IsEqualTo(BuildStatus.InProgress);
        await Assert.That(running.Result).IsEqualTo(BuildResult.Unknown);
        await Assert.That(running.Reason).IsEqualTo(BuildReason.IndividualCI);
        await Assert.That(running.Definition!.Name).IsEqualTo("orders-api CI");
        await Assert.That(running.Definition.Path).IsEqualTo("\\Services");
        await Assert.That(running.RequestedFor!.Id).IsEqualTo(_me.ToString("D"));
        await Assert.That(running.TriggerInfo!["ci.message"].GetString()).IsEqualTo("Add retries to the order client\n\nLonger text.");
        await Assert.That(running.Links!.Web!.Href).IsEqualTo("https://dev.azure.com/contoso-test/5a3c1e00-0000-4000-8000-000000000101/_build/results?buildId=9101");
        await Assert.That(running.FinishTime).IsNull();

        var failed = runs[1];
        await Assert.That(failed.Status).IsEqualTo(BuildStatus.Completed);
        await Assert.That(failed.Result).IsEqualTo(BuildResult.Failed);
        await Assert.That(failed.Reason).IsEqualTo(BuildReason.PullRequest);
        await Assert.That(failed.QueueTime).IsEqualTo(new DateTimeOffset(2026, 12, 13, 15, 0, 0, TimeSpan.Zero));
        await Assert.That(failed.TriggerInfo!["some.number"].GetInt32()).IsEqualTo(3);
        await Assert.That(failed.Links).IsNull();
    }

    [Test]
    public async Task GetTimeline_maps_records_states_results_and_issues()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("timeline.json");

        var timeline = await new BuildClient(ado.Http).GetTimelineAsync("Sample Project", 9088);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/builds/9088/timeline?api-version=7.1");
        var records = timeline.Records!;
        await Assert.That(records.Count).IsEqualTo(6);
        var stage = records[1];
        await Assert.That(stage.Type).IsEqualTo("Stage");
        await Assert.That(stage.Identifier).IsEqualTo("integration_tests");
        await Assert.That(stage.ParentId).IsNull();
        await Assert.That(stage.Result).IsEqualTo(TaskResult.Failed);
        await Assert.That(records[2].State).IsEqualTo(TimelineRecordState.Completed);
        await Assert.That(records[2].Result).IsEqualTo(TaskResult.Failed);
        var job = records[3];
        await Assert.That(job.ParentId).IsEqualTo(records[2].Id);
        await Assert.That(job.Issues!.Select(i => i.Type)).IsEquivalentTo([IssueType.Error, IssueType.Warning]);
        await Assert.That(job.Issues![0].Message).IsEqualTo("3 tests failed.");
        await Assert.That(records[4].State).IsEqualTo(TimelineRecordState.Pending);
        await Assert.That(records[4].Result).IsEqualTo(TaskResult.Unknown);
        await Assert.That(records[5].Result).IsEqualTo(TaskResult.Unknown);
    }

    [Test]
    public async Task GetEarlierTimeline_asks_for_the_timeline_that_a_stages_earlier_attempt_names()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""
            {"records":[{"id":"5a3c1e00-0000-4000-8000-00000000e001","type":"Stage","state":"inProgress","attempt":2,
            "previousAttempts":[{"attempt":1,"timelineId":"5a3c1e00-0000-4000-8000-00000000e100","recordId":"5a3c1e00-0000-4000-8000-00000000e002"}]}]}
            """);

        var timeline = await new BuildClient(ado.Http).GetEarlierTimelineAsync("Sample Project", 9088, Guid.Parse("5a3c1e00-0000-4000-8000-00000000e100"));

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/builds/9088/timeline/5a3c1e00-0000-4000-8000-00000000e100?api-version=7.1");
        await Assert.That(timeline.Records!.Single().PreviousAttempts!.Single()).IsEqualTo(
            new TimelineAttempt(1, Guid.Parse("5a3c1e00-0000-4000-8000-00000000e100"), Guid.Parse("5a3c1e00-0000-4000-8000-00000000e002")));
    }

    [Test]
    public async Task Cancel_patches_the_run_with_the_cancelling_status()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"id":9101,"status":"cancelling"}""");

        await new BuildClient(ado.Http).CancelAsync("Sample Project", 9101);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/builds/9101?api-version=7.1");
        await Assert.That(request.ContentType).IsEqualTo("application/json");
        await Assert.That(request.Body).IsEqualTo("""{"status":"cancelling"}""");
    }

    [Test]
    public async Task RetryStage_patches_the_stage_by_its_reference_name()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK);

        await new BuildClient(ado.Http).RetryStageAsync("Sample Project", 9088, "integration tests");

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/builds/9088/stages/integration%20tests?api-version=7.1");
        await Assert.That(request.Body).IsEqualTo("""{"state":"retry","forceRetryAllJobs":false}""");
    }

    [Test]
    public async Task RetryStage_reports_a_refusal_as_an_AdoApiException()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.BadRequest, """{"message":"The stage cannot be retried.","typeKey":"InvalidRequestException"}""");

        var ex = await Assert.ThrowsAsync<AdoApiException>(() => new BuildClient(ado.Http).RetryStageAsync("Sample Project", 9088, "deploy"));

        await Assert.That(ex!.ServerMessage).IsEqualTo("The stage cannot be retried.");
    }

    [Test]
    public async Task ListRunsById_sends_the_ids_sorted_and_without_repeats()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("builds.json");

        var runs = await new BuildClient(ado.Http).ListRunsByIdAsync("Sample Project", [9131, 9101, 9131]);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/builds?buildIds=9101%2C9131&api-version=7.1");
        await Assert.That(runs.Count).IsGreaterThan(0);
    }

    [Test]
    public async Task ListRunsById_with_no_ids_sends_nothing()
    {
        var ado = new TestAdo();

        var runs = await new BuildClient(ado.Http).ListRunsByIdAsync("Sample Project", []);

        await Assert.That(runs).IsEmpty();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task ListPipelineRuns_asks_for_one_pipeline_newest_queued_first()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("builds.json");

        var runs = await new BuildClient(ado.Http).ListPipelineRunsAsync(
            "Sample Project", 44, new DateTimeOffset(2026, 12, 14, 8, 0, 0, TimeSpan.Zero), 1);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/builds?definitions=44&minTime=2026-12-14T08%3A00%3A00Z"
            + "&queryOrder=queueTimeDescending&$top=1&api-version=7.1");
        await Assert.That(runs.Count).IsEqualTo(1);
    }
}
