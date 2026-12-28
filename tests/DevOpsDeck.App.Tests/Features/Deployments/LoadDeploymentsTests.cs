using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// The deploy targets read from the default fixtures (<see cref="LoadDeployments"/>): which lists are sent, each target's
/// state at the fixtures' clock (a run found by one environment's tag counting at the next, a hotfix run read by id from
/// the pending approvals, the superseded approvals), what a refresh keeps, the cache version rule, failing answers, and
/// that a connection without targets reads nothing.
/// </summary>
public class LoadDeploymentsTests
{
    private const string TimelineOf9119 = "GET Sample Project/_apis/build/builds/9119/timeline?api-version=7.1";

    private static async Task<(DeploymentList List, IReadOnlyList<TargetDeployments> Targets)> LoadAsync(DefaultFixtures fixtures, DeploymentList? previous = null)
    {
        var list = await LoadDeployments.RunAsync(fixtures.Connection, previous, CancellationToken.None);
        return (list, DeploymentRules.StateOfAll(list, fixtures.Connection.Profile));
    }

    private static TargetDeployments Target(IReadOnlyList<TargetDeployments> targets, string key) => targets.Single(t => t.Key == key);

    [Test]
    public async Task One_list_per_run_tag_and_one_per_untagged_pipeline()
    {
        using var fixtures = new DefaultFixtures();
        var queries = LoadDeployments.Queries(fixtures.Connection.Profile.Targets);

        await Assert.That(queries.Count).IsEqualTo(5);
        await Assert.That(queries[0]).IsEquivalentTo(new LoadDeployments.RunsQuery([51, 53], "Test", 15));
        await Assert.That(queries[0].Pipelines).IsEquivalentTo([51, 53], CollectionOrdering.Matching);
        await Assert.That(queries.Select(q => (q.Tag, q.Top))).IsEquivalentTo(
            [("Test", 15), ("Prod", 15), ("Demo", 10), ((string?)null, 20), ((string?)null, DeploymentRules.DefaultRuns)], CollectionOrdering.Matching);
        await Assert.That(queries[3].Pipelines).IsEquivalentTo([50]);
        await Assert.That(queries[4].Pipelines).IsEquivalentTo([54]);
    }

    /// <summary>
    /// Unfinished runs that nobody here started: what the page's list makes of them, which the phone app must too
    /// (its <c>TeamPagesTests</c> compares with the same rules).
    /// </summary>
    [Test]
    public async Task An_unfinished_run_goes_only_where_it_is_known_to_go()
    {
        using var fixtures = new DefaultFixtures(runsOnTheirWay: true);
        using var lease = DeploymentLists.Acquire(fixtures.Connection, fixtures.Sync);
        await lease.Value.WhenLoadedAsync();

        await Assert.That(lease.Value.Value!.Runs.Take(4).Select(r => r.Id)).IsEquivalentTo([9184, 9183, 9182, 9181], CollectionOrdering.Matching);
        var goes = lease.Value.Targets
            .SelectMany(t => t.Incoming.Concat(t.Superseded.Select(s => s.Deployment)).Select(d => (t.Key, d.RunId, d.State, d.MayGoTo)))
            .Where(d => d.RunId is >= 9181 and <= 9184);
        await Assert.That(goes).IsEquivalentTo(
        [
            ("orders-api/Prod", 9184, DeployStageState.Queued, "Prod"),
            ("orders-api/Demo", 9184, DeployStageState.Queued, (string?)null),
            ("orders-api docs/Test", 9183, DeployStageState.Queued, (string?)null),
        ]);
        await Assert.That(Target(lease.Value.Targets, "orders-api/Test").Incoming.Single().RunId).IsEqualTo(9131);
    }

    [Test]
    public async Task Each_target_shows_its_state_at_the_fixtures_clock()
    {
        using var fixtures = new DefaultFixtures();

        var (_, targets) = await LoadAsync(fixtures);

        await Assert.That(targets.Select(t => t.Key)).IsEquivalentTo(
            ["orders-api/Test", "orders-api/Prod", "orders-api/Demo", "orders-api docs/Test", "web/Test", "web/Prod", "web/Demo",
             "search-indexer/Test", "search-indexer/Prod"],
            CollectionOrdering.Matching);

        var test = Target(targets, "orders-api/Test");
        await Assert.That(test.Current!.Label).IsEqualTo("v2.7.1");
        await Assert.That(test.Current.RunId).IsEqualTo(9119);
        await Assert.That(test.Waiting.Single().RunId).IsEqualTo(9131);
        await Assert.That(test.Waiting.Single().Label).IsEqualTo("v2.8.0");
        await Assert.That(test.Waiting.Single().ApprovalId).IsEqualTo(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131"));
        await Assert.That(test.Failed!.RunId).IsEqualTo(9124);
        await Assert.That(test.Failed.Label).IsEqualTo("main @ 6d7e8f9");
        await Assert.That(test.Failed.StoppedBy).IsEqualTo(DeployStop.TimedOut);
        await Assert.That(test.Incoming.Single().RunId).IsEqualTo(9131);
        await Assert.That(test.History.Select(d => d.RunId)).IsEquivalentTo([9119, 9115, 9123, 9109, 9112, 9080], CollectionOrdering.Matching);
        await Assert.That(test.History.Select(d => d.Label)).IsEquivalentTo(
            ["v2.7.1", "v2.7.1", "main @ 3c4d5e6", "v2.7.0", "v2.6.1", "v2.6.2"], CollectionOrdering.Matching);
        await Assert.That(test.History[4].RedeployOf).IsEqualTo(9071);
        await Assert.That(test.Deployments.Any(d => d.RunId == 9126)).IsFalse();
        await Assert.That(test.SharesStageWith).IsEquivalentTo(["orders-api docs/Test"]);
        await Assert.That(test.Rollback).IsEqualTo(RollbackPolicy.RefusedSharedStage);

        var prod = Target(targets, "orders-api/Prod");
        await Assert.That(prod.Current!.Label).IsEqualTo("v2.7.1");
        await Assert.That(prod.Current.RunId).IsEqualTo(9119);
        await Assert.That(prod.Incoming.Select(d => (d.RunId, d.State))).IsEquivalentTo(
            [(9129, DeployStageState.Waiting), (9131, DeployStageState.Queued)], CollectionOrdering.Matching);
        await Assert.That(prod.Incoming[0].Label).IsEqualTo("v2.7.2");
        await Assert.That(prod.Incoming[0].PartsNote).IsEqualTo("API only");
        await Assert.That(prod.Failed!.RunId).IsEqualTo(9123);
        await Assert.That(prod.Failed.IsRejected).IsTrue();
        await Assert.That(prod.Environment!.Production).IsTrue();
        await Assert.That(prod.Rollback).IsEqualTo(RollbackPolicy.Allowed);

        var demo = Target(targets, "orders-api/Demo");
        await Assert.That(demo.Current!.Label).IsEqualTo("v2.7.0");
        await Assert.That(demo.Failed!.Label).IsEqualTo("v2.7.1");
        await Assert.That(demo.Incoming.Select(d => (d.RunId, d.State))).IsEquivalentTo(
            [(9129, DeployStageState.Queued), (9115, DeployStageState.Queued)], CollectionOrdering.Matching);

        var docs = Target(targets, "orders-api docs/Test");
        await Assert.That(docs.Current!.RunId).IsEqualTo(9126);
        await Assert.That(docs.Deployments.Count).IsEqualTo(1);
        await Assert.That(docs.Current.PartsNote).IsEqualTo("Docs site only");
        await Assert.That(docs.Rollback).IsEqualTo(RollbackPolicy.RefusedByProfile);

        var webTest = Target(targets, "web/Test");
        await Assert.That(webTest.Current!.RunId).IsEqualTo(9132);
        await Assert.That(webTest.Current.Label).IsEqualTo("main @ 0b1c2d3");
        await Assert.That(webTest.Incoming.Single().RunId).IsEqualTo(9133);
        await Assert.That(webTest.Incoming.Single().State).IsEqualTo(DeployStageState.Running);

        var webProd = Target(targets, "web/Prod");
        await Assert.That(webProd.Current!.RunId).IsEqualTo(9118);
        await Assert.That(webProd.Incoming.Select(d => d.RunId)).IsEquivalentTo([9133, 9132, 9130], CollectionOrdering.Matching);
        await Assert.That(webProd.Superseded.Select(s => (s.Deployment.RunId, s.By.RunId))).IsEquivalentTo(
            [(9132, 9133), (9130, 9132)], CollectionOrdering.Matching);
        await Assert.That(webProd.Superseded.All(s => s.ByInFlight)).IsTrue();
        await Assert.That(webProd.Failed!.RunId).IsEqualTo(9125);
        await Assert.That(webProd.Failed.StoppedBy).IsEqualTo(DeployStop.Rejected);
        await Assert.That(webProd.Failed.IsRejected).IsTrue();
        await Assert.That(DeploymentRules.SupersededApproval(targets, Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130"))!.By.RunId).IsEqualTo(9132);

        var webDemo = Target(targets, "web/Demo");
        await Assert.That(webDemo.Current!.RunId).IsEqualTo(9105);
        await Assert.That(webDemo.Failed!.RunId).IsEqualTo(9118);
        await Assert.That(webDemo.Failed.StoppedBy).IsNull();
        await Assert.That(webDemo.Incoming.Single().RunId).IsEqualTo(9133);

        // search-indexer, queued with its own pipeline (54): its latest runs, 9161 deployed Test and skipped Prod.
        var indexerTest = Target(targets, "search-indexer/Test");
        await Assert.That(indexerTest.Current!.RunId).IsEqualTo(9161);
        await Assert.That(indexerTest.Current.Label).IsEqualTo("main @ 4b5c6d7");
        await Assert.That(indexerTest.History.Select(d => d.RunId)).IsEquivalentTo([9161, 9160], CollectionOrdering.Matching);
        var indexerProd = Target(targets, "search-indexer/Prod");
        await Assert.That(indexerProd.Current!.RunId).IsEqualTo(9160);
        await Assert.That(indexerProd.Incoming).IsEmpty();
        await Assert.That(indexerProd.Failed).IsNull();
    }

    [Test]
    public async Task A_run_found_by_the_test_tag_counts_at_prod_in_the_state_of_its_prod_stage()
    {
        using var fixtures = new DefaultFixtures();

        var (list, targets) = await LoadAsync(fixtures);

        // 9115, 9123 and 9131 carry only the Test tag (the Prod tag comes from a job inside Prod's stage): the tag found
        // them, and Prod's stage says what each did there.
        foreach (var id in new[] { 9115, 9123, 9131 })
        {
            await Assert.That(list.Runs.Single(r => r.Id == id).Tags).IsEquivalentTo(["Test"]);
        }

        var prod = Target(targets, "orders-api/Prod");
        await Assert.That(prod.Deployments.Single(d => d.RunId == 9115).State).IsEqualTo(DeployStageState.Waiting);
        await Assert.That(prod.Deployments.Single(d => d.RunId == 9115).ApprovalId).IsEqualTo(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a115"));
        await Assert.That(prod.Deployments.Single(d => d.RunId == 9123).StoppedBy).IsEqualTo(DeployStop.Rejected);
        await Assert.That(prod.Deployments.Single(d => d.RunId == 9131).State).IsEqualTo(DeployStageState.Queued);
        await Assert.That(prod.Superseded.Select(s => (s.Deployment.RunId, s.By.RunId, s.ByInFlight))).IsEquivalentTo(
            [(9129, 9131, true), (9115, 9119, false)], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_hotfix_run_waiting_at_production_is_read_by_id_from_the_pending_approvals()
    {
        using var fixtures = new DefaultFixtures();

        var (list, targets) = await LoadAsync(fixtures);

        // 9129 carries only its mode's tag: no runs list finds it. a129, pending (someone else's), names it.
        var hotfix = list.Runs.Single(r => r.Id == 9129);
        await Assert.That(hotfix.Tags).IsEquivalentTo(["Hotfix"]);
        await Assert.That(fixtures.Requests).Contains("GET Sample Project/_apis/build/builds?buildIds=9129&api-version=7.1");
        await Assert.That(fixtures.Requests.Count(r => r.Contains("pipelines/approvals?", StringComparison.Ordinal))).IsEqualTo(1);
        var waiting = Target(targets, "orders-api/Prod").Waiting.Single(d => d.RunId == 9129);
        await Assert.That(waiting.ApprovalId).IsEqualTo(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a129"));
        await Assert.That(waiting.Label).IsEqualTo("v2.7.2");
    }

    [Test]
    public async Task Pending_approvals_name_only_the_runs_of_the_targets_pipelines_no_list_found()
    {
        using var fixtures = new DefaultFixtures();
        var targets = fixtures.Connection.Profile.Targets;
        static AzureDevOps.Dtos.Approval Pending(int pipeline, int run, AzureDevOps.Dtos.ApprovalStatus status = AzureDevOps.Dtos.ApprovalStatus.Pending) =>
            new(Guid.NewGuid(), status, null, null, AzureDevOps.Dtos.ApprovalExecutionOrder.AnyOrder, 1, null, null, null,
                AzureDevOps.Dtos.ApprovalPermissions.None, new(pipeline, "p", new(run, "r")));

        var ids = LoadDeployments.WaitingRunIds(
            [Pending(51, 9200), Pending(51, 9131), Pending(53, 9201), Pending(77, 9202), Pending(51, 9200), Pending(50, 9203, AzureDevOps.Dtos.ApprovalStatus.Approved)],
            targets,
            [9131]);

        await Assert.That(ids).IsEquivalentTo([9200, 9201], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Pending_approvals_that_cannot_be_read_leave_out_only_the_runs_they_name()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapUri = uri => uri.Replace("/pipelines/approvals?", "/pipelines/nowhere?", StringComparison.Ordinal);

        var (list, targets) = await LoadAsync(fixtures);

        await Assert.That(list.Runs.Any(r => r.Id == 9129)).IsFalse();
        await Assert.That(Target(targets, "orders-api/Prod").Current!.RunId).IsEqualTo(9119);
    }

    [Test]
    public async Task An_approval_waiting_at_a_target_gets_its_newer_run_from_the_targets()
    {
        using var fixtures = new DefaultFixtures();

        var (_, targets) = await LoadAsync(fixtures);

        // a130 (9130 at web Prod) is superseded by 9132 waiting at the same target (a waiting one before 9133 queued);
        // a132 by 9133, still deploying Test; a115 (9115 at orders-api Prod) by 9119's success; a129 (the hotfix at
        // orders-api Prod) by v2.8.0 queued there; a131 (9131 at orders-api Test) by nothing; an approval no target waits
        // for is left to the pipeline's own rule (null).
        static ApprovalVerdict? Verdict(IReadOnlyList<TargetDeployments> targets, string id) =>
            DeploymentRules.ApprovalVerdictOf(targets, Guid.Parse($"5a3c1e00-0000-4000-8000-00000000{id}"));
        var a130 = Verdict(targets, "a130");
        await Assert.That(a130!.Newer!.Id).IsEqualTo(9132);
        await Assert.That(a130.Newer.Progress).IsEqualTo(NewerRunProgress.Waiting);
        await Assert.That(a130.Newer.Warning).IsEqualTo(
            "main @ 0b1c2d3 also waits for approval at web · Prod (run 9132) and was queued later, which does not say that its code is newer. Approve the one you mean.");
        var a132 = Verdict(targets, "a132");
        await Assert.That((a132!.Newer!.Id, a132.Newer.Progress)).IsEqualTo((9133, NewerRunProgress.Queued));
        var a115 = Verdict(targets, "a115");
        await Assert.That((a115!.Newer!.Id, a115.Newer.Progress)).IsEqualTo((9119, NewerRunProgress.Deployed));
        await Assert.That(a115.Newer.Warning).IsEqualTo(
            $"Another run of v2.7.1 (run 9119) was deployed to orders-api · Prod: approving this one deploys the same version.");
        var a129 = Verdict(targets, "a129");
        await Assert.That((a129!.Newer!.Id, a129.Newer.Progress)).IsEqualTo((9131, NewerRunProgress.Queued));
        await Assert.That(a129.Newer.Warning).IsEqualTo(
            "v2.8.0 is on its way to orders-api · Prod (run 9131, at an earlier stage). Approving deploys v2.7.2 until v2.8.0 replaces it.");
        var a131 = DeploymentRules.ApprovalVerdictOf(targets, Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131"));
        await Assert.That(a131).IsNotNull();
        await Assert.That(a131!.Newer).IsNull();
        await Assert.That(DeploymentRules.ApprovalVerdictOf(targets, Guid.NewGuid())).IsNull();
    }

    [Test]
    public async Task An_approval_that_cannot_be_read_leaves_the_stage_failed_and_is_read_again()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapUri = uri => uri.Replace("00000000a125", "00000000f125", StringComparison.Ordinal);

        var first = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var webProd = Target(DeploymentRules.StateOfAll(first, fixtures.Connection.Profile), "web/Prod");

        // Never called rejected without knowing it: the stage stays plain failed, and the next refresh reads it again.
        await Assert.That(webProd.Failed!.RunId).IsEqualTo(9125);
        await Assert.That(webProd.Failed.StoppedBy).IsNull();
        fixtures.Capture.MapUri = null;
        var before = fixtures.Requests.Count;
        var second = await LoadDeployments.RunAsync(fixtures.Connection, first, CancellationToken.None);
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("builds/9125/timeline", StringComparison.Ordinal))).IsTrue();
        await Assert.That(Target(DeploymentRules.StateOfAll(second, fixtures.Connection.Profile), "web/Prod").Failed!.StoppedBy)
            .IsEqualTo(DeployStop.Rejected);
    }

    [Test]
    public async Task A_refresh_keeps_completed_runs_stages_and_the_redeploy_source()
    {
        using var fixtures = new DefaultFixtures();
        var (first, _) = await LoadAsync(fixtures);
        var before = fixtures.Requests.Count;

        var (second, targets) = await LoadAsync(fixtures, first);

        var reads = fixtures.Requests.Skip(before).ToList();
        await Assert.That(reads).DoesNotContain(TimelineOf9119);
        // The source is kept; the run a pending approval waits in is read again (it has not finished).
        await Assert.That(reads.Where(r => r.Contains("buildIds=", StringComparison.Ordinal)))
            .IsEquivalentTo(["GET Sample Project/_apis/build/builds?buildIds=9129&api-version=7.1"]);
        await Assert.That(second.Sources!.Single().Id).IsEqualTo(9071);
        await Assert.That(Target(targets, "orders-api/Test").History[4].Label).IsEqualTo("v2.6.1");
    }

    [Test]
    public async Task A_run_that_changed_since_is_read_again()
    {
        using var fixtures = new DefaultFixtures();
        var (first, _) = await LoadAsync(fixtures);
        var older = first with { Runs = [.. first.Runs.Select(r => r.Id == 9119 ? r with { LastChangedAt = r.LastChangedAt!.Value.AddHours(-1) } : r)] };
        var before = fixtures.Requests.Count;

        await LoadAsync(fixtures, older);

        await Assert.That(fixtures.Requests.Skip(before)).Contains(TimelineOf9119);
    }

    [Test]
    public async Task Stages_cached_by_another_version_are_read_again_and_not_shown()
    {
        using var fixtures = new DefaultFixtures();
        var (first, _) = await LoadAsync(fixtures);
        var other = first with { Version = DeploymentList.CurrentVersion + 1 };
        var absent = first with { Version = 0 };
        var before = fixtures.Requests.Count;

        var (refreshed, _) = await LoadAsync(fixtures, absent);
        await LoadAsync(fixtures, other);

        var reads = fixtures.Requests.Skip(before).ToList();
        await Assert.That(reads.Count(r => r == TimelineOf9119)).IsEqualTo(2);
        await Assert.That(reads.Count(r => r.Contains("buildIds=9071", StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(refreshed.Version).IsEqualTo(DeploymentList.CurrentVersion);
        await Assert.That(absent.IsCurrent).IsFalse();
        await Assert.That(other.IsCurrent).IsFalse();
    }

    [Test]
    public async Task The_cache_round_trips_with_enums_as_names()
    {
        using var fixtures = new DefaultFixtures();
        var (first, _) = await LoadAsync(fixtures);

        var json = System.Text.Json.JsonSerializer.Serialize(first, DeploymentsJsonContext.Default.DeploymentList);
        var read = System.Text.Json.JsonSerializer.Deserialize(json, DeploymentsJsonContext.Default.DeploymentList)!;

        await Assert.That(json).Contains("\"Waiting\"");
        await Assert.That(read.IsCurrent).IsTrue();
        await Assert.That(DeploymentRules.StateOfAll(read, fixtures.Connection.Profile).Single(t => t.Key == "web/Prod").Superseded.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_failed_timeline_leaves_that_run_unknown_and_the_rest_stands()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapUri = uri => uri.Replace("/builds/9119/timeline", "/builds/99119/timeline", StringComparison.Ordinal);

        var (list, targets) = await LoadAsync(fixtures);

        await Assert.That(list.Runs.Single(r => r.Id == 9119).TimelineError).IsNotNull();
        var test = Target(targets, "orders-api/Test");
        await Assert.That(test.UnknownRuns.Single().RunId).IsEqualTo(9119);
        await Assert.That(test.Current!.RunId).IsEqualTo(9115);
        await Assert.That(Target(targets, "web/Prod").UnknownRuns).IsEmpty();
    }

    [Test]
    public async Task A_failed_list_fails_the_refresh()
    {
        using var fixtures = new DefaultFixtures();
        // Sent where nothing answers (the fixtures fail an unmapped request loudly).
        fixtures.Capture.MapUri = uri => uri.Contains("tagFilters=Prod", StringComparison.Ordinal)
            ? uri.Replace("/_apis/build/builds?", "/_apis/build/nowhere?", StringComparison.Ordinal)
            : uri;

        await Assert.That(async () => await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None)).Throws<AdoApiException>();
    }

    [Test]
    public async Task Empty_answers_give_empty_targets()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.EmptyList = uri => uri.Contains("/_apis/build/builds?", StringComparison.Ordinal);

        var (list, targets) = await LoadAsync(fixtures);

        await Assert.That(list.Runs).IsEmpty();
        await Assert.That(targets.Count).IsEqualTo(9);
        await Assert.That(targets.All(t => t.IsEmpty && t.Current is null)).IsTrue();
        // The 5 lists are answered before the fixtures see them; the pending approvals name 9115 and 9129, whose read by
        // id is empty too; no timeline is asked for.
        await Assert.That(fixtures.Requests.Single()).StartsWith("GET Sample Project/_apis/pipelines/approvals?");
    }

    // Two lists for one target (an untagged one with two pipelines), each cut off at a run of its own age.
    [Test]
    [Arguments(1)]
    [Arguments(500)]
    public async Task A_target_of_several_lists_reaches_back_only_as_far_as_its_full_ones(int runs)
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var target = profile.Targets.Single(t => t.Key == "web/Test") with { Pipelines = [50, 54], Runs = runs };
        var connection = new ActiveConnection(fixtures.Connection.Http, "Sample Project", fixtures.Connection.ProjectId, "Sample Project Team", fixtures.Connection.TeamId, DefaultFixtures.Me,
            profile with { Deployments = profile.Deployments! with { Targets = [target] } });

        var list = await LoadDeployments.RunAsync(connection, null, CancellationToken.None);
        var reached = DeploymentRules.StateOfAll(list, connection.Profile).Single().ReachedSince;

        // With one run a list, pipeline 50's full list holds only its run of 08:30: the older one it left out.
        await Assert.That(reached).IsEqualTo(runs == 1 ? new DateTimeOffset(2026, 12, 14, 8, 30, 0, TimeSpan.Zero) : null);
    }

    [Test]
    public async Task A_connection_without_targets_reads_nothing()
    {
        using var fixtures = new DefaultFixtures();
        var bare = new ActiveConnection(fixtures.Connection.Http, "Sample Project", fixtures.Connection.ProjectId, "Sample Project Team", fixtures.Connection.TeamId, DefaultFixtures.Me, ConnectionProfile.None);
        var noTargets = new ActiveConnection(fixtures.Connection.Http, "Sample Project", fixtures.Connection.ProjectId, "Sample Project Team", fixtures.Connection.TeamId, DefaultFixtures.Me,
            fixtures.Connection.Profile with { Deployments = new DeploymentSettings([]) });

        var none = await LoadDeployments.RunAsync(bare, null, CancellationToken.None);
        var empty = await LoadDeployments.RunAsync(noTargets, null, CancellationToken.None);

        await Assert.That(none.Runs).IsEmpty();
        await Assert.That(empty.Runs).IsEmpty();
        await Assert.That(fixtures.Requests).IsEmpty();
    }

    [Test]
    public async Task The_shared_lists_work_out_each_target()
    {
        using var fixtures = new DefaultFixtures();
        using var lease = DeploymentLists.Acquire(fixtures.Connection, fixtures.Sync);
        var lists = lease.Value;
        lease.IsPageVisible = true;

        await lists.WhenLoadedAsync();

        await Assert.That(lists.Error).IsNull();
        await Assert.That(lists.Targets.Count).IsEqualTo(9);
        await Assert.That(lists.Target("ORDERS-API/test")!.Current!.Label).IsEqualTo("v2.7.1");
        await Assert.That(DeploymentLists.Peek(fixtures.Connection)).IsSameReferenceAs(lists);
        await Assert.That(LoadDeployments.SourceKey(fixtures.Connection)).IsEqualTo("deployments/5a3c1e00000040008000000000000101");
    }
}
