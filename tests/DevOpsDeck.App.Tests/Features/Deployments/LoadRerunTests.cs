using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// What is read about a stage that was run again: the attempts before it, with one request a run and refresh, only while what a target runs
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
    [Arguments("succeeded", "v2.7.1")]
    [Arguments("failed", "v2.7.0")]
    public async Task Each_attempt_before_is_read_once_one_a_refresh_the_newest_first(string first, string runs)
    {
        using var fixtures = new DefaultFixtures();
        RunAgain(fixtures, attempts: 3);
        fixtures.Capture.AtOnce = uri => IsAttempt(uri, 2) ? Timeline("completed", "failed", 2) : IsAttempt(uri, 1) ? Timeline("completed", first, 1) : null;

        DeploymentList? list = null;
        var reads = new List<(int Second, int First)>();
        for (var i = 0; i < 3; i++)
        {
            list = await LoadDeployments.RunAsync(fixtures.Connection, list, CancellationToken.None);
            reads.Add((Reads(fixtures, 2), Reads(fixtures, 1)));
            await Assert.That(StateOf(fixtures, list).Current?.Label).IsEqualTo(i == 0 ? null : runs);
        }

        await Assert.That(reads).IsEquivalentTo([(1, 0), (1, 1), (1, 1)], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Two_stages_of_a_run_both_get_their_turn_also_when_the_first_gets_no_answer()
    {
        const string demo = "5a3c1e00-0000-4000-8000-0000000eb119";
        using var fixtures = new DefaultFixtures(runAgain: true);
        int DemoReads() => fixtures.Capture.Sent.Count(r => r.Uri.Contains($"/builds/9119/timeline/{demo}?", StringComparison.Ordinal));
        fixtures.Capture.MapBody = (uri, text) =>
        {
            if (!uri.Contains("/builds/9119/timeline?", StringComparison.Ordinal))
            {
                return text;
            }

            var root = JsonNode.Parse(text)!;
            var stage = root["records"]!.AsArray().Single(r => (string?)r!["identifier"] == "deploy_demo")!;
            (stage["attempt"], stage["result"], stage["startTime"], stage["finishTime"]) = (2, "failed", "2026-12-14T08:20:00Z", "2026-12-14T08:30:00Z");
            stage["previousAttempts"] = new JsonArray(new JsonObject { ["attempt"] = 1, ["timelineId"] = demo, ["recordId"] = Record });
            return root.ToJsonString();
        };
        fixtures.Capture.AtOnce = uri => uri.Contains($"/builds/9119/timeline/{demo}?", StringComparison.Ordinal) ? Timeline("completed", "succeeded", 1) : null;
        fixtures.Capture.Status = (_, uri) => IsEarlier(uri) ? HttpStatusCode.Forbidden : null;

        // Prod's comes first and gets no answer, so Demo's goes before it the next time.
        var first = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        await Assert.That((EarlierReads(fixtures), DemoReads())).IsEqualTo((1, 0));
        var second = await LoadDeployments.RunAsync(fixtures.Connection, first, CancellationToken.None);
        await Assert.That((EarlierReads(fixtures), DemoReads())).IsEqualTo((1, 1));
        await Assert.That(DeploymentRules.StateOfAll(second, fixtures.Connection.Profile).Single(t => t.Key == "orders-api/Demo").Current!.Label).IsEqualTo("v2.7.1");

        await LoadDeployments.RunAsync(fixtures.Connection, second, CancellationToken.None);
        await Assert.That((EarlierReads(fixtures), DemoReads())).IsEqualTo((2, 1));
    }

    [Test]
    public async Task The_fixtures_have_both_ends_one_not_known_and_one_known_after_all()
    {
        using var fixtures = new DefaultFixtures(runAgain: true);

        var list = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);

        await Assert.That(StateOf(fixtures, list).Now is NotKnownSinceRerun { Rerun.RunId: Again }).IsTrue();
        var demo = DeploymentRules.StateOfAll(list, fixtures.Connection.Profile).Single(t => t.Key == "orders-api/Demo");
        await Assert.That((demo.Current!.Label, demo.Failed!.Label, demo.Failed.Attempt)).IsEqualTo(("v2.7.0", "v2.7.0", 2));
    }

    [Test]
    public async Task Redeploy_chooses_nothing_while_what_runs_is_not_known_and_says_why()
    {
        using var fixtures = new DefaultFixtures(runAgain: true);
        var list = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var prod = StateOf(fixtures, list);
        var test = DeploymentRules.StateOfAll(list, fixtures.Connection.Profile).Single(t => t.Key == "orders-api/Test") with { Now = prod.Now, History = prod.History };

        foreach (var (target, name) in new[] { (prod, "Prod"), (test, (string?)null) })
        {
            var environment = target.Target.Environment;
            var form = new RedeployForm(fixtures.Connection, target, _ => null, () => null);
            await Assert.That((form.Source.Selected, form.Body)).IsEqualTo(((FormChoice?)null, (DevOpsDeck.AzureDevOps.Dtos.RunPipelineParameters?)null));
            await Assert.That(form.Problem).IsEqualTo(
                $"Pick the run to deploy again: none is chosen for you, as what {environment} runs now is not known since v2.7.1 was run again.");

            form.Source.Selected = form.Source.Options[0];
            await Assert.That((form.Problem, form.IsDestructive, form.RequiredName)).IsEqualTo(((string?)null, true, name));
            await Assert.That(form.Warning!).Contains($"What {environment} runs now is not known since v2.7.1 was run again: v2.7.0 may be older.");
        }

        // A success of the run that was run again is among the choices once one is known, also while a later attempt is not.
        var runs = list.Runs.Select(r => r.Id != Again ? r : r with
        {
            Stages = [.. r.Stages!.Select(s => s.Identifier != "deploy_prod" ? s : s with { Attempt = 3, Earlier = [new EarlierAttempt(1, DeployStageState.Succeeded, s.StartedAt)] })],
        });
        var known = StateOf(fixtures, list with { Runs = [.. runs] });
        await Assert.That(known.Now is NotKnownSinceRerun).IsTrue();
        await Assert.That(DeploymentActionRules.Sources(known).Select(s => s.RunId)).Contains(Again);
    }

    [Test]
    public async Task A_rerun_that_was_skipped_is_said_once_and_its_run_opens()
    {
        using var fixtures = new DefaultFixtures(runAgain: true);
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var lists = page.Targets.Lists!;
        var prod = lists.Target(Prod)!;
        var skipped = ((NotKnownSinceRerun)prod.Now.Value!).Rerun with { State = DeployStageState.NotRun };
        var target = prod with { Deployments = [], Incoming = [], Failed = null, History = [], Superseded = [], Unsure = [skipped], Now = new NotKnownSinceRerun([skipped], null) };

        await Assert.That(target.IsEmpty).IsFalse();
        await Assert.That(DeploymentPresenter.EmptyLineOrNone(target)).DoesNotContain("No run reached");
        await Assert.That(DeploymentCard.Of(target, skipped.Time, _ => ApprovalWaitsFor.NotKnown).RunId).IsEqualTo(Again);
        var link = page.Targets.Detail.LinksOf(target).Single();
        await Assert.That((link.Header, link.Link.Note)).IsEqualTo(("Run again", $"was asked for again and did not run · {skipped.RequestedFor}"));
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_rerun_whose_own_timeline_got_no_answer_is_read_again_until_it_is(bool isHidden)
    {
        using var fixtures = new DefaultFixtures();
        var known = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        RunAgain(fixtures);
        if (isHidden)
        {
            // No newest list has it any more: only its id finds it.
            var again = fixtures.Capture.MapBody!;
            DeployConfirmTests.Hide(fixtures);
            DeployConfirmTests.AnswerById(fixtures);
            var byId = fixtures.Capture.MapBody!;
            fixtures.Capture.MapBody = (uri, text) => byId(uri, again(uri, text));
        }

        int OwnReads() => fixtures.Capture.Sent.Count(r => r.Uri.Contains("/builds/9119/timeline?", StringComparison.Ordinal));
        fixtures.Capture.NoAnswer = (_, uri) => uri.Contains("/builds/9119/timeline?", StringComparison.Ordinal);
        var before = OwnReads();
        var lost = await LoadDeployments.RunAsync(fixtures.Connection, known, CancellationToken.None);
        await Assert.That(StateOf(fixtures, lost).Now is NotKnownRunUnread { Unread.RunId: Again, Last.Label: "v2.7.1" }).IsTrue();
        await Assert.That(StateOf(fixtures, lost).UnknownRuns.Any(r => r.RunId == Again)).IsTrue();

        // Kept in the stored list too, and through a second time without an answer.
        var stored = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(lost, DeploymentsJsonContext.Default.DeploymentList), DeploymentsJsonContext.Default.DeploymentList)!;
        var still = await LoadDeployments.RunAsync(fixtures.Connection, stored, CancellationToken.None);
        await Assert.That(StateOf(fixtures, still).Now is NotKnownRunUnread { Unread.RunId: Again, Last.Label: "v2.7.1" }).IsTrue();
        await Assert.That(OwnReads() - before).IsEqualTo(2);

        fixtures.Capture.NoAnswer = null;
        var read = await LoadDeployments.RunAsync(fixtures.Connection, still, CancellationToken.None);
        await Assert.That(StateOf(fixtures, read).Current!.Label).IsEqualTo("v2.7.1");
        await Assert.That(StateOf(fixtures, read).UnknownRuns.Any(r => r.RunId == Again)).IsFalse();
        await Assert.That(EarlierReads(fixtures)).IsEqualTo(0);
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

    [Test]
    public async Task A_rerun_the_app_sent_of_a_run_that_could_not_be_read_leaves_its_other_stages_unread()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var read = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var run = read.Runs.Single(r => r.Id == Again);
        var started = StartedRuns.For(fixtures.Connection);
        started.AddRetry(run, "deploy_test", 1, ["Test"]);
        var lost = read with { Runs = [.. read.Runs.Select(r => r.Id == Again ? r with { Stages = null, StagesBefore = r.Stages, TimelineError = "no answer" } : r)] };

        var shown = DeploymentOverlay.TargetsOf(lost, profile, started, _ => null).ToDictionary(t => t.Key);

        await Assert.That(shown["orders-api/Test"].Incoming.Single(d => d.RunId == Again).Attempt).IsEqualTo(2);
        await Assert.That(shown[Prod].Now is NotKnownRunUnread { Unread.RunId: Again, Last.Label: "v2.7.1" }).IsTrue();
        await Assert.That(shown[Prod].UnknownRuns.Any(r => r.RunId == Again)).IsTrue();
        await Assert.That(shown["orders-api/Test"].UnknownRuns.Any(r => r.RunId == Again)).IsFalse();
    }

    [Test]
    public async Task One_that_failed_and_changed_since_may_have_deployed_and_one_that_did_not_change_has_not()
    {
        using var known = new DefaultFixtures();
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.NoAnswer = (_, uri) => uri.Contains("/builds/9119/timeline?", StringComparison.Ordinal);
        var read = await LoadDeployments.RunAsync(known.Connection, null, CancellationToken.None);
        DeploymentList Before(DateTimeOffset? changed) => read with
        {
            Runs = [.. read.Runs.Select(r => r.Id != Again ? r : r with
            {
                LastChangedAt = changed,
                Stages = [.. r.Stages!.Select(s => s.Identifier != "deploy_prod" ? s : s with { State = DeployStageState.Failed, CheckUnread = true })],
            })],
        };
        var at = read.Runs.Single(r => r.Id == Again).LastChangedAt;

        var changed = await LoadDeployments.RunAsync(fixtures.Connection, Before(at!.Value.AddHours(-1)), CancellationToken.None);
        await Assert.That(StateOf(fixtures, changed).Now is NotKnownRunUnread { Unread.RunId: Again }).IsTrue();

        var same = await LoadDeployments.RunAsync(fixtures.Connection, Before(at), CancellationToken.None);
        await Assert.That(StateOf(fixtures, same).Current!.Label).IsEqualTo("v2.7.0");
        await Assert.That(same.Runs.Single(r => r.Id == Again).Stages!.Any(s => s.CheckUnread)).IsTrue();
    }

    [Test]
    public async Task A_run_Azure_DevOps_deleted_is_asked_for_once_and_stays_why_it_is_not_known()
    {
        using var fixtures = new DefaultFixtures();
        var read = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var list = read with { Runs = [.. read.Runs.Select(r => r.Id == Again ? r with { Stages = null, StagesBefore = r.Stages, TimelineError = "no answer" } : r)] };
        Delete(fixtures);
        int Asked() => fixtures.Capture.Sent.Count(r => r.Uri.Contains("9119", StringComparison.Ordinal));

        var before = Asked();
        for (var i = 0; i < 3; i++)
        {
            list = await LoadDeployments.RunAsync(fixtures.Connection, list, CancellationToken.None);
            await Assert.That(StateOf(fixtures, list).Now is NotKnownRunUnread { Unread: { RunId: Again, IsRunDeleted: true } }).IsTrue();
        }

        await Assert.That(Asked() - before).IsEqualTo(1);
    }

    [Test]
    public async Task What_the_list_before_this_one_knew_of_a_deleted_run_that_runs_there_is_carried_over()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None) with { Version = 2 };
        Delete(fixtures);

        for (var i = 0; i < 2; i++)
        {
            list = await LoadDeployments.RunAsync(fixtures.Connection, list, CancellationToken.None);
            await Assert.That(StateOf(fixtures, list).Current is { RunId: Again, IsRunDeleted: true }).IsTrue();
        }
    }

    // ---- Helpers ----

    // No list and no read by id has it any more.
    private static void Delete(DefaultFixtures fixtures)
    {
        DeployConfirmTests.Hide(fixtures);
        var hidden = fixtures.Capture.MapBody!;
        fixtures.Capture.MapUri = uri => uri.Replace("buildIds=9119%2C9129", "buildIds=9119", StringComparison.Ordinal);
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("buildIds=9119", StringComparison.Ordinal) ? """{"count":0,"value":[]}""" : hidden(uri, text);
    }

    private static bool IsEarlier(string uri) => uri.Contains($"/builds/9119/timeline/{Earlier}?", StringComparison.Ordinal);

    // Attempt 1's timeline is Earlier, attempt 2's has its own.
    private static string TimelineOf(int attempt) => attempt == 1 ? Earlier : "5a3c1e00-0000-4000-8000-0000000ec119";

    private static bool IsAttempt(string uri, int attempt) => uri.Contains($"/builds/9119/timeline/{TimelineOf(attempt)}?", StringComparison.Ordinal);

    private static int Reads(DefaultFixtures fixtures, int attempt) => fixtures.Capture.Sent.Count(r => IsAttempt(r.Uri, attempt));

    private static int EarlierReads(DefaultFixtures fixtures) => fixtures.Capture.Sent.Count(r => IsEarlier(r.Uri));

    private static TargetDeployments StateOf(DefaultFixtures fixtures, DeploymentList list) =>
        DeploymentRules.StateOfAll(list, fixtures.Connection.Profile).Single(t => t.Key == Prod);

    // v2.7.1's Prod stage, run again and failed; the run changed since.
    private static void RunAgain(DefaultFixtures fixtures, bool hasPrevious = true, int attempts = 2) => fixtures.Capture.MapBody = (uri, text) =>
    {
        if (!uri.Contains("/builds/9119/timeline?", StringComparison.Ordinal))
        {
            return uri.Contains("/build/builds?", StringComparison.Ordinal) ? text.Replace("2026-12-11T16:20:00Z", "2026-12-13T10:00:00Z", StringComparison.Ordinal) : text;
        }

        var root = JsonNode.Parse(text)!;
        var stage = root["records"]!.AsArray().Single(r => (string?)r!["identifier"] == "deploy_prod")!;
        (stage["attempt"], stage["result"], stage["startTime"], stage["finishTime"]) = (attempts, "failed", "2026-12-13T09:50:00Z", "2026-12-13T10:00:00Z");
        if (hasPrevious)
        {
            stage["previousAttempts"] = new JsonArray([.. Enumerable.Range(1, attempts - 1).Select(a => new JsonObject { ["attempt"] = a, ["timelineId"] = TimelineOf(a), ["recordId"] = Record })]);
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
