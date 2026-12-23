using System.Net;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// The Test area's reads (<see cref="TestClient"/>): every address is the organisation's own, built from typed parts; the
/// answers are read with every field optional; an answer over the cap is refused; and an address on another host (the
/// test results service <c>vstmr.dev.azure.com</c>, which this client does not use) is never sent the token.
/// </summary>
public class TestClientTests
{
    [Test]
    public async Task ListRunsForBuild_asks_for_the_builds_test_runs_with_their_details_on_the_own_host()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("test-runs.json");

        var runs = await new TestClient(ado.Http).ListRunsForBuildAsync("Sample Project", 9117);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/test/runs?buildUri=vstfs%3A%2F%2F%2FBuild%2FBuild%2F9117"
            + "&includeRunDetails=true&$top=100&api-version=7.1");
        await Assert.That(runs.Count).IsEqualTo(2);
        var first = runs[0];
        await Assert.That(first.Id).IsEqualTo(30452);
        await Assert.That(first.Name).IsEqualTo("Search API tests");
        await Assert.That(first.State).IsEqualTo("Completed");
        await Assert.That(first.TotalTests).IsEqualTo(145);
        await Assert.That(first.PassedTests).IsEqualTo(141);
        await Assert.That(first.UnanalyzedTests).IsEqualTo(4);
        await Assert.That(first.RunStatistics!.Select(s => (s.Outcome, s.Count)))
            .IsEquivalentTo([((string?)"Passed", (int?)141), ("Failed", 4)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        // Where it was published from, with each attempt (a rerun raises them); the second run has no reference.
        await Assert.That(first.PipelineReference!.PhaseReference!.PhaseName).IsEqualTo("SearchApi");
        await Assert.That(first.PipelineReference.JobReference!.Attempt).IsEqualTo(2);
        await Assert.That(first.PipelineReference.StageReference!.Attempt).IsEqualTo(1);
        await Assert.That(runs[1].PipelineReference).IsNull();
        await Assert.That(first.StartedDate).IsEqualTo(new DateTimeOffset(2026, 12, 14, 7, 4, 2, TimeSpan.Zero));
        await Assert.That(first.WebAccessUrl).IsEqualTo("https://dev.azure.com/contoso-test/Sample%20Project/_TestManagement/Runs?runId=30452&_a=runCharts");
    }

    [Test]
    public async Task A_sparse_test_run_reads_with_every_field_missing_but_its_id()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "count": 1, "value": [ { "id": 7 } ] }""");

        var run = (await new TestClient(ado.Http).ListRunsForBuildAsync("Sample Project", 1)).Single();

        await Assert.That(run.Id).IsEqualTo(7);
        await Assert.That(run.Name).IsNull();
        await Assert.That(run.State).IsNull();
        await Assert.That(run.TotalTests).IsNull();
        await Assert.That(run.PassedTests).IsNull();
        await Assert.That(run.RunStatistics).IsNull();
        await Assert.That(run.CompletedDate).IsNull();
        await Assert.That(run.WebAccessUrl).IsNull();
    }

    [Test]
    public async Task ListFailedResults_asks_one_page_of_the_failed_outcomes()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("test-results.json");

        var results = await new TestClient(ado.Http).ListFailedResultsAsync("Sample Project", 30452, 50);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/test/Runs/30452/results?outcomes=Failed%2CError%2CTimeout%2CAborted"
            + "&$top=50&api-version=7.1");
        await Assert.That(results.Count).IsEqualTo(2);
        await Assert.That(results[0].AutomatedTestName).IsEqualTo("Sample.Search.Tests.SynonymSearchTests.Finds_couch_for_sofa");
        await Assert.That(results[0].AutomatedTestStorage).IsEqualTo("Sample.Search.Tests.dll");
        await Assert.That(results[0].Outcome).IsEqualTo("Failed");
        await Assert.That(results[0].DurationInMs).IsEqualTo(812.5);
        await Assert.That(results[0].ErrorMessage).IsEqualTo("Expected 3 results, got 0.");
        await Assert.That(results[0].StackTrace).StartsWith("   at Sample.Search.Tests.SynonymSearchTests");

        // A result with only its id and outcome.
        await Assert.That(results[1].TestCaseTitle).IsNull();
        await Assert.That(results[1].AutomatedTestName).IsNull();
        await Assert.That(results[1].DurationInMs).IsNull();
        await Assert.That(results[1].ErrorMessage).IsNull();
        await Assert.That(results[1].StackTrace).IsNull();
    }

    [Test]
    [Arguments(0)]
    [Arguments(1001)]
    public async Task ListFailedResults_refuses_a_page_size_outside_one_to_a_thousand(int top)
    {
        var ado = new TestAdo();

        await Assert.That(() => new TestClient(ado.Http).ListFailedResultsAsync("Sample Project", 30452, top)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task ListResults_asks_the_first_results_whatever_their_outcome()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("test-results.json");

        var results = await new TestClient(ado.Http).ListResultsAsync("Sample Project", 30495, 1, 0);

        // No outcome filter: one result of a green test run names its assembly too; no $skip for the first.
        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/test/Runs/30495/results?$top=1&api-version=7.1");
        await Assert.That(results[0].AutomatedTestStorage).IsEqualTo("Sample.Search.Tests.dll");

        // The last result: $skip (documented on Results - List 7.1) before $top.
        ado.Handler.RespondFixture("test-results.json");
        await new TestClient(ado.Http).ListResultsAsync("Sample Project", 30495, 1, 417);
        await Assert.That(ado.Handler.Requests[^1].Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/test/Runs/30495/results?$skip=417&$top=1&api-version=7.1");
        await Assert.That(() => new TestClient(ado.Http).ListResultsAsync("Sample Project", 30495, 0, 0)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => new TestClient(ado.Http).ListResultsAsync("Sample Project", 30495, 1, -1)).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task GetCoverageSummary_asks_without_flags_at_its_preview_version()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("codecoverage-summary.json");

        var summary = await new TestClient(ado.Http).GetCoverageSummaryAsync("Sample Project", 9117);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/test/codecoverage?buildId=9117&api-version=7.1-preview.1");
        var stats = summary.CoverageData!.Single().CoverageStats!;
        await Assert.That(stats.Select(s => (s.Label, s.Covered, s.Total)))
            .IsEquivalentTo([((string?)"Lines", (int?)18342, (int?)23710), ("Blocks", 27311, 36004)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(summary.CoverageData!.Single().BuildFlavor).IsEqualTo("Release");
    }

    [Test]
    public async Task A_coverage_summary_without_data_reads_as_empty()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "status": "noCoverageData" }""");

        var summary = await new TestClient(ado.Http).GetCoverageSummaryAsync("Sample Project", 9117);

        await Assert.That(summary.CoverageData).IsNull();
        await Assert.That(summary.Status).IsEqualTo("noCoverageData");
    }

    [Test]
    public async Task GetCoverageModules_asks_for_modules_only()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("codecoverage-modules.json");

        var builds = await new TestClient(ado.Http).GetCoverageModulesAsync("Sample Project", 9117);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/test/codecoverage?buildId=9117&flags=1&api-version=7.1");
        await Assert.That(builds.Single().Configuration!.Flavor).IsNotNull();
        var modules = builds.Single().Modules!;
        await Assert.That(modules.Count).IsEqualTo(2);
        await Assert.That(modules[0].Name).IsEqualTo("Sample.Search.dll");
        await Assert.That(modules[0].Statistics!.LinesCovered).IsEqualTo(900);
        await Assert.That(modules[0].Statistics!.LinesNotCovered).IsEqualTo(80);
        await Assert.That(modules[0].Statistics!.LinesPartiallyCovered).IsEqualTo(20);

        // A module with blocks only, and one with no statistics.
        await Assert.That(modules[1].Statistics!.LinesCovered).IsNull();
        await Assert.That(modules[1].Statistics!.BlocksCovered).IsEqualTo(30);
    }

    [Test]
    public async Task An_answer_over_the_cap_is_refused_whether_declared_or_streamed()
    {
        var ado = new TestAdo();
        var big = new byte[TestClient.MaxResultBytes + 1];
        ado.Handler.Respond(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(big) });
        ado.Handler.Respond(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new UndeclaredContent(big) });
        var client = new TestClient(ado.Http);

        var declared = await Assert.That(() => client.ListRunsForBuildAsync("Sample Project", 9117)).Throws<AdoApiException>();
        var streamed = await Assert.That(() => client.ListRunsForBuildAsync("Sample Project", 9117)).Throws<AdoApiException>();

        await Assert.That(declared!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
        await Assert.That(streamed!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
        await Assert.That(declared.Message).Contains("larger than 4 MB");
    }

    [Test]
    public async Task A_403_is_forbidden()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.Forbidden, """{ "message": "Access denied." }""");

        var error = await Assert.That(() => new TestClient(ado.Http).ListRunsForBuildAsync("Sample Project", 9117)).Throws<AdoApiException>();

        await Assert.That(error!.Kind).IsEqualTo(AdoErrorKind.Forbidden);
    }

    [Test]
    [Arguments("https://vstmr.dev.azure.com/contoso-test/Sample%20Project/_apis/testresults/resultsummarybybuild?buildId=9117")]
    [Arguments("https://vstmr.dev.azure.com/contoso-test/Sample%20Project/_apis/testresults/codecoverage?buildId=9117")]
    public async Task A_test_results_address_on_another_host_is_never_sent_the_token(string url)
    {
        var ado = new TestAdo();

        // The organisation does not own it, a file read refuses it, and a path cannot name another host.
        await Assert.That(ado.Http.Organization.Owns(new Uri(url))).IsFalse();
        await Assert.That(() => ado.Http.GetFileAsync(new Uri(url), 1024)).Throws<ArgumentException>();
        await Assert.That(() => ado.Http.BuildUri(url)).Throws<ArgumentException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task The_project_is_escaped_as_one_segment_and_ids_must_be_positive()
    {
        await Assert.That(TestClient.RunsPath("Sample Project/../other")).IsEqualTo("Sample%20Project%2F..%2Fother/_apis/test/runs");
        await Assert.That(TestClient.ResultsPath("Sample Project", 1)).IsEqualTo("Sample%20Project/_apis/test/Runs/1/results");
        await Assert.That(() => TestClient.ResultsPath("Sample Project", 0)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => TestClient.RunsQuery(0)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => TestClient.RunsQuery(1, 0)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => TestClient.CoverageSummaryQuery(-1)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(TestClient.BuildUri(9117)).IsEqualTo("vstfs:///Build/Build/9117");
    }

    // Content whose length is not declared, so the cap is found while reading.
    private sealed class UndeclaredContent(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => stream.WriteAsync(bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
