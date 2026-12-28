using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// What is read about a stage that was run again: the attempt before it, with one request a run, only while what a target runs
/// is not known without it, and never again once it is known.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class LoadRerunTests
{
    private const int Again = 9119;
    private const string Prod = "orders-api/Prod";
    private const string Earlier = "5a3c1e00-0000-4000-8000-0000000ea119";
    private const string Record = "5a3c1e00-0000-4000-8000-00d9119a0003";

    [Test]
    public async Task Nothing_more_is_read_while_no_stage_was_run_again()
    {
        using var fixtures = new DefaultFixtures();

        await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);

        await Assert.That(fixtures.Requests.Count(r => r.Contains("/timeline/", StringComparison.Ordinal))).IsEqualTo(0);
    }

    [Test]
    [Arguments("succeeded", "v2.7.1")]
    [Arguments("failed", "v2.7.0")]
    [Arguments("skipped", "v2.7.0")]
    public async Task The_attempt_before_is_read_once_and_says_what_runs_there(string earlier, string runs)
    {
        using var fixtures = new DefaultFixtures();
        RunAgain(fixtures);
        Answer(fixtures, earlier);

        var first = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        await Assert.That(StateOf(fixtures, first).Current!.Label).IsEqualTo(runs);
        await Assert.That(EarlierReads(fixtures)).IsEqualTo(1);

        // Kept for good, also in the stored list.
        var stored = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(first, DeploymentsJsonContext.Default.DeploymentList), DeploymentsJsonContext.Default.DeploymentList)!;
        var second = await LoadDeployments.RunAsync(fixtures.Connection, stored, CancellationToken.None);
        await Assert.That(StateOf(fixtures, second).Current!.Label).IsEqualTo(runs);
        await Assert.That(EarlierReads(fixtures)).IsEqualTo(1);
    }

    [Test]
    public async Task What_the_last_read_saw_needs_no_request()
    {
        using var fixtures = new DefaultFixtures();
        var before = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        RunAgain(fixtures);

        var after = await LoadDeployments.RunAsync(fixtures.Connection, before, CancellationToken.None);

        await Assert.That(StateOf(fixtures, after).Current!.Label).IsEqualTo("v2.7.1");
        await Assert.That(StateOf(fixtures, after).Failed!.Attempt).IsEqualTo(2);
        await Assert.That(EarlierReads(fixtures)).IsEqualTo(0);
    }

    [Test]
    public async Task One_that_is_gone_is_not_asked_for_again_and_one_that_failed_is()
    {
        using var fixtures = new DefaultFixtures();
        RunAgain(fixtures);
        fixtures.Capture.Status = (_, uri) => IsEarlier(uri) ? HttpStatusCode.Forbidden : null;
        var refused = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        await Assert.That(StateOf(fixtures, refused).Now is NotKnownSinceRerun { Rerun.RunId: Again, Last.Label: "v2.7.0" }).IsTrue();

        fixtures.Capture.Status = (_, uri) => IsEarlier(uri) ? HttpStatusCode.NotFound : null;
        var gone = await LoadDeployments.RunAsync(fixtures.Connection, refused, CancellationToken.None);
        await Assert.That(EarlierReads(fixtures)).IsEqualTo(2);
        var still = await LoadDeployments.RunAsync(fixtures.Connection, gone, CancellationToken.None);
        await Assert.That(EarlierReads(fixtures)).IsEqualTo(2);
        await Assert.That(StateOf(fixtures, still).Now is NotKnownSinceRerun).IsTrue();
    }

    [Test]
    [Arguments("inProgress", null, 1)]
    [Arguments("completed", "somethingNew", 1)]
    [Arguments("completed", "succeeded", 2)]
    public async Task An_answer_that_does_not_say_how_it_ended_is_not_believed(string state, string? result, int attempt)
    {
        using var fixtures = new DefaultFixtures();
        RunAgain(fixtures);
        fixtures.Capture.AtOnce = uri => IsEarlier(uri) ? Timeline(state, result, attempt) : null;

        var list = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);

        await Assert.That(StateOf(fixtures, list).Now is NotKnownSinceRerun).IsTrue();
    }

    [Test]
    public async Task Without_a_place_to_read_it_from_it_stays_not_known()
    {
        using var fixtures = new DefaultFixtures();
        RunAgain(fixtures, hasPrevious: false);

        var list = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);

        await Assert.That(StateOf(fixtures, list).Now is NotKnownSinceRerun).IsTrue();
        await Assert.That(EarlierReads(fixtures)).IsEqualTo(0);
    }

    [Test]
    public async Task The_run_that_was_run_again_is_read_by_id_once_no_list_holds_it()
    {
        using var fixtures = new DefaultFixtures();
        RunAgain(fixtures, hasPrevious: false);
        var first = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var again = fixtures.Capture.MapBody!;
        DeployConfirmTests.Hide(fixtures);
        var hidden = fixtures.Capture.MapBody!;
        fixtures.Capture.MapBody = (uri, text) => hidden(uri, again(uri, text));

        // No answer for it by id: it stays as it was read, and an older version is not said to run there.
        fixtures.Capture.Status = (_, uri) => uri.Contains("buildIds=", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        var second = await LoadDeployments.RunAsync(fixtures.Connection, first, CancellationToken.None);

        await Assert.That(fixtures.Capture.Sent.Any(r => r.Uri.Contains("buildIds=9119", StringComparison.Ordinal))).IsTrue();
        await Assert.That(StateOf(fixtures, second).Now is NotKnownSinceRerun { Rerun.RunId: Again }).IsTrue();
    }

    [Test]
    public async Task A_rerun_that_the_app_sent_loses_nothing_of_what_was_known()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var read = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var started = StartedRuns.For(fixtures.Connection);
        started.AddRetry(read.Runs.Single(r => r.Id == Again), "deploy_prod", 1, ["Prod"]);

        var shown = DeploymentOverlay.TargetsOf(read, profile, started, _ => null).Single(t => t.Key == Prod);

        await Assert.That(shown.Current!.Label).IsEqualTo("v2.7.1");
        await Assert.That(shown.Incoming.Single(d => d.RunId == Again).Attempt).IsEqualTo(2);

        // Another client's run came between: that is what runs there now.
        var other = read.Runs.Single(r => r.Id == Again) with { Id = 9190, QueuedAt = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero), SourceBranch = "refs/tags/v2.7.3" };
        other = other with { Stages = [.. other.Stages!.Select(s => s with { FinishedAt = new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero) })] };
        var after = DeploymentOverlay.TargetsOf(read with { Runs = [other, .. read.Runs] }, profile, started, _ => null).Single(t => t.Key == Prod);
        await Assert.That(after.Current!.Label).IsEqualTo("v2.7.3");
    }

    // ---- Helpers ----

    private static bool IsEarlier(string uri) => uri.Contains($"/builds/9119/timeline/{Earlier}?", StringComparison.Ordinal);

    private static int EarlierReads(DefaultFixtures fixtures) => fixtures.Capture.Sent.Count(r => IsEarlier(r.Uri));

    private static TargetDeployments StateOf(DefaultFixtures fixtures, DeploymentList list) =>
        DeploymentRules.StateOfAll(list, fixtures.Connection.Profile).Single(t => t.Key == Prod);

    // v2.7.1's Prod stage, run again and failed; the run changed since.
    private static void RunAgain(DefaultFixtures fixtures, bool hasPrevious = true) => fixtures.Capture.MapBody = (uri, text) =>
    {
        if (!uri.Contains("/builds/9119/timeline?", StringComparison.Ordinal))
        {
            return uri.Contains("/build/builds?", StringComparison.Ordinal) ? text.Replace("2026-12-11T16:20:00Z", "2026-12-13T10:00:00Z", StringComparison.Ordinal) : text;
        }

        var root = JsonNode.Parse(text)!;
        var stage = root["records"]!.AsArray().Single(r => (string?)r!["identifier"] == "deploy_prod")!;
        (stage["attempt"], stage["result"], stage["startTime"], stage["finishTime"]) = (2, "failed", "2026-12-13T09:50:00Z", "2026-12-13T10:00:00Z");
        if (hasPrevious)
        {
            stage["previousAttempts"] = new JsonArray(new JsonObject { ["attempt"] = 1, ["timelineId"] = Earlier, ["recordId"] = Record });
        }

        return root.ToJsonString();
    };

    private static void Answer(DefaultFixtures fixtures, string result) =>
        fixtures.Capture.AtOnce = uri => IsEarlier(uri) ? Timeline("completed", result, 1) : null;

    private static string Timeline(string state, string? result, int attempt) => new JsonObject
    {
        ["id"] = Earlier,
        ["records"] = new JsonArray(new JsonObject
        {
            ["id"] = Record,
            ["type"] = "Stage",
            ["name"] = "Deploy to Prod",
            ["identifier"] = "deploy_prod",
            ["state"] = state,
            ["result"] = result,
            ["finishTime"] = "2026-12-11T16:02:00Z",
            ["attempt"] = attempt,
        }),
    }.ToJsonString();
}
