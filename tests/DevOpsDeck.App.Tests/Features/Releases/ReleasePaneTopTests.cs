using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Releases;

/// <summary>What a version's pane shows above its contents, and how the contents hang under each other.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ReleasePaneTopTests
{
    [Test]
    public async Task One_that_failed_somewhere_says_so_first_and_its_run_opens_beside()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        var navigator = new RecordingNavigator();
        using var page = await OpenAsync(test, new PaneFocus { Opener = navigator });
        var pane = await SelectAsync(page, "v2.7.1");

        await Assert.That(pane.Context).IsEqualTo("Sprint 22 · v2.7");
        await Assert.That(pane.Top.Tagged).IsEqualTo("Tagged Wed 9 Dec 06:40 UTC");
        await Assert.That(pane.Top.TagKind).IsEqualTo("A lightweight tag");
        await Assert.That(pane.Top.Commit).IsEqualTo("1dcb83f2");
        await Assert.That(pane.Top.Attention).IsEqualTo(new PaneAttention(StatusKind.Failed, "In Prod, but failed on Demo", "Fri 11 Dec 16:20 UTC"));
        await Assert.That(pane.EnvironmentLines.Select(l => $"{l.Environment}: {l.Text}, {l.Note}")).IsEquivalentTo(
            ["Test: deployed, Wed 9 Dec 08:30 UTC", "Prod: deployed, Fri 11 Dec 16:02 UTC", "Demo: failed, Fri 11 Dec 16:20 UTC"], CollectionOrdering.Matching);

        // The box's run and each fact's: opened with nothing read here.
        var before = fixtures.Requests.Count;
        await Assert.That(pane.Top.FailedRun).IsSameReferenceAs(pane.EnvironmentLines[2].Runs[0].Link);
        await pane.RunLinks.OpenAsync(pane.Top.FailedRun!);
        await pane.RunLinks.OpenAsync(pane.EnvironmentLines[0].Runs[0].Link!);
        await Assert.That(navigator.OpenedBeside.Select(r => r.Id)).IsEquivalentTo(["9119", "9119"]);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task One_that_waits_is_not_tagged_or_went_nowhere_says_that_and_offers_no_run()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        (string Name, PaneAttention? Box)[] cases =
        [
            ("v2.8.0", new(StatusKind.Waiting, "Waits for approval on Test", "Run queued Mon 14 Dec 06:20 UTC")),
            ("v2.7.0", null),
            ("v2.6.7", new(StatusKind.Neutral, "No deploy run went out from it", "The runs read reach back to its tag.")),
            ("v2.8.1", new(StatusKind.Neutral, "Not tagged yet", "Below is what release/2.8 has since v2.8.0.")),
            ("v2.9.0", new(StatusKind.Neutral, "Not tagged yet", "Expected Mon 28 Dec · w53, at its sprint's freeze.\nBelow is what main has since v2.8.0.")),
        ];
        foreach (var (name, box) in cases)
        {
            var pane = await SelectAsync(page, name);
            await Assert.That(pane.Top.Attention).IsEqualTo(box).Because(name);
            await Assert.That(pane.Top.FailedRun).IsNull().Because(name);
        }

        // A next version has no tag, so none of its facts.
        var next = page.Board.Detail;
        await Assert.That((next.Top.Tagged, next.Top.TagKind, next.Top.Commit)).IsEqualTo((null, null, null));
        await Assert.That(next.EnvironmentLines).IsEmpty();
    }

    [Test]
    public async Task Each_fact_opens_its_own_run_and_the_box_the_one_that_failed()
    {
        var pane = Pane("v2.0.0", Ran("Test", "v2.0.0", 11, DeployStageState.Succeeded, 1), Ran("Prod", "v2.0.0", 12, DeployStageState.Succeeded, 2), Ran("Demo", "v2.0.0", 13, DeployStageState.Failed, 3));

        await Assert.That(pane.EnvironmentLines.Select(l => $"{l.Environment} {IdOf(l.Runs[0].Link)}")).IsEquivalentTo(["Test 11", "Prod 12", "Demo 13"], CollectionOrdering.Matching);
        await Assert.That(IdOf(pane.Top.FailedRun)).IsEqualTo("13");
        await Assert.That(pane.Top.Attention!.Title).IsEqualTo("In Prod, but failed on Demo");
    }

    [Test]
    public async Task It_is_in_an_environment_only_while_that_is_known_to_run_it()
    {
        VersionDeployment[] own = [Ran("Prod", "v2.0.0", 12, DeployStageState.Succeeded, 2), Ran("Demo", "v2.0.0", 13, DeployStageState.Failed, 3)];

        // A higher version since, and a rollback to a lower one.
        foreach (var other in new[] { "v2.1.0", "v1.0.0" })
        {
            var pane = Pane("v2.0.0", [.. own, Ran("Prod", other, 14, DeployStageState.Succeeded, 4)]);
            await Assert.That(pane.Top.Attention).IsEqualTo(new PaneAttention(StatusKind.Failed, "Failed on Demo", "Thu 3 Dec 09:00 UTC")).Because(other);
            await Assert.That(pane.EnvironmentLines[1].Text).IsEqualTo("deployed").Because(other);
        }

        // Runs were missed since: what it runs now is not known.
        await Assert.That(Pane("v2.0.0", own, missed: "Prod").Top.Attention!.Title).IsEqualTo("Failed on Demo");
    }

    [Test]
    public async Task A_failure_where_a_higher_version_was_deployed_since_is_only_in_its_fact()
    {
        var failed = Ran("Demo", "v2.0.0", 13, DeployStageState.Failed, 3);
        var passed = Pane("v2.0.0", failed, Ran("Demo", "v2.1.0", 14, DeployStageState.Succeeded, 4));
        await Assert.That(passed.Top.Attention).IsNull();
        await Assert.That(passed.Top.FailedRun).IsNull();
        await Assert.That((passed.EnvironmentLines[2].Text, passed.EnvironmentLines[2].Note, IdOf(passed.EnvironmentLines[2].Runs[0].Link)))
            .IsEqualTo(("failed", "Thu 3 Dec 09:00 UTC\na higher version was deployed since", "13"));

        // Before it, somewhere else, or a lower one (a rollback): it still matters.
        VersionDeployment[] others =
        [
            Ran("Demo", "v2.1.0", 14, DeployStageState.Succeeded, 2), Ran("Prod", "v2.1.0", 14, DeployStageState.Succeeded, 4),
            Ran("Demo", "v2.1.0", 14, DeployStageState.Failed, 4), Ran("Demo", "v1.0.0", 14, DeployStageState.Succeeded, 4),
        ];
        foreach (var other in others)
        {
            await Assert.That(Pane("v2.0.0", failed, other).Top.Attention!.Title).IsEqualTo("Failed on Demo").Because($"{other}");
        }
    }

    [Test]
    public async Task A_deployed_fact_has_the_time_and_run_of_the_success_and_tells_of_a_later_attempt()
    {
        var success = Ran("Prod", "v2.0.0", 12, DeployStageState.Succeeded, 2);
        (DeployStageState State, DeployStop? Stop, string Word, StatusKind Status)[] later =
        [
            (DeployStageState.Failed, null, "failed", StatusKind.Failed), (DeployStageState.Canceled, null, "cancelled", StatusKind.Neutral),
            (DeployStageState.Failed, DeployStop.Rejected, "rejected", StatusKind.Neutral),
        ];
        foreach (var (state, stop, word, status) in later)
        {
            var pane = Pane("v2.0.0", success, Ran("Prod", "v2.0.0", 15, state, 5, stop));
            var fact = pane.EnvironmentLines[1];
            await Assert.That(Shown(fact)).IsEquivalentTo(["12: deployed, Wed 2 Dec 09:00 UTC", $"15: Later attempt: {word}, Sat 5 Dec 09:00 UTC"], CollectionOrdering.Matching).Because(word);
            await Assert.That((fact.Note, fact.Runs[1].Status)).IsEqualTo((null, status)).Because(word);
            await Assert.That(((ItemLink)fact.Runs[1].Link!.Value).ToolTip).Contains($"Prod · {word}").Because(word);
            await Assert.That(pane.Top.Attention).IsNull().Because(word);
        }

        // An attempt before the success is not told of.
        var alone = Pane("v2.0.0", success, Ran("Prod", "v2.0.0", 11, DeployStageState.Failed, 1)).EnvironmentLines[1];
        await Assert.That(Shown(alone)).IsEquivalentTo(["12: deployed"]);
        await Assert.That(alone.Note).IsEqualTo("Wed 2 Dec 09:00 UTC");
    }

    [Test]
    public async Task One_that_waits_says_when_its_run_was_queued_not_since_when_it_waits()
    {
        // Its stage started, or its run was queued, long before the approval was asked for.
        var pane = Pane("v2.0.0", Ran("Test", "v2.0.0", 11, DeployStageState.Waiting, 3));

        await Assert.That(pane.Top.Attention).IsEqualTo(new PaneAttention(StatusKind.Waiting, "Waits for approval on Test", "Run queued Thu 3 Dec 08:00 UTC"));
        await Assert.That(pane.EnvironmentLines[0].Note).IsEqualTo("Run queued Thu 3 Dec 08:00 UTC");
        await Assert.That(Pane("v2.0.0", Ran("Test", "v2.0.0", 11, DeployStageState.Waiting, 3), Ran("Demo", "v2.0.0", 12, DeployStageState.Waiting, 3)).Top.Attention)
            .IsEqualTo(new PaneAttention(StatusKind.Waiting, "Waits for approval on Test and Demo", "Run queued Thu 3 Dec 08:00 UTC"));
    }

    [Test]
    public async Task What_was_rejected_timed_out_or_stopped_by_a_check_is_not_called_failed()
    {
        (DeployStop Stop, string Word, StatusKind Status)[] stops =
        [
            (DeployStop.Rejected, "rejected", StatusKind.Neutral), (DeployStop.TimedOut, "approval timed out", StatusKind.Waiting), (DeployStop.CheckFailed, "check failed", StatusKind.Waiting),
        ];
        foreach (var (stop, word, status) in stops)
        {
            var pane = Pane("v2.0.0", Ran("Test", "v2.0.0", 11, DeployStageState.Succeeded, 1), Ran("Prod", "v2.0.0", 12, DeployStageState.Failed, 2, stop));
            await Assert.That(pane.Top.Attention).IsEqualTo(new PaneAttention(status, $"In Test, but {word} on Prod", "Wed 2 Dec 09:00 UTC"));
            await Assert.That((pane.EnvironmentLines[1].Text, pane.EnvironmentLines[1].Runs[0].Status)).IsEqualTo((word, status));
            await Assert.That(IdOf(pane.Top.FailedRun)).IsEqualTo("12").Because(word);
        }
    }

    [Test]
    public async Task Several_are_named_each_with_what_is_broken_first()
    {
        var all = Pane(
            "v2.0.0", Ran("Test", "v2.0.0", 11, DeployStageState.Failed, 1, DeployStop.Rejected), Ran("Prod", "v2.0.0", 12, DeployStageState.Failed, 2),
            Ran("Demo", "v2.0.0", 13, DeployStageState.Waiting, 3));
        await Assert.That(all.Top.Attention).IsEqualTo(new PaneAttention(
            StatusKind.Failed, "Failed on Prod, rejected on Test", "Prod: Wed 2 Dec 09:00 UTC\nTest: Tue 1 Dec 09:00 UTC\nWaits for approval on Demo"));
        await Assert.That(IdOf(all.Top.FailedRun)).IsEqualTo("12");

        var both = Pane("v2.0.0", Ran("Test", "v2.0.0", 11, DeployStageState.Failed, 1), Ran("Prod", "v2.0.0", 12, DeployStageState.Failed, 2));
        await Assert.That(both.Top.Attention!.Title).IsEqualTo("Failed on Test and Prod");

        // A rejection alone is quiet; an approval that waits beside it is not.
        var waits = Pane("v2.0.0", Ran("Test", "v2.0.0", 11, DeployStageState.Failed, 1, DeployStop.Rejected), Ran("Demo", "v2.0.0", 13, DeployStageState.Waiting, 3));
        await Assert.That(waits.Top.Attention!.Status).IsEqualTo(StatusKind.Waiting);
    }

    [Test]
    public async Task A_failure_is_passed_only_by_a_higher_version_on_the_same_target()
    {
        var web = Ran("Demo", "v2.0.0", 13, DeployStageState.Failed, 3, app: "web");
        var higherApi = Ran("Demo", "v2.1.0", 14, DeployStageState.Succeeded, 4);
        var pane = Pane("v2.0.0", web, higherApi);
        await Assert.That(pane.Top.Attention).IsEqualTo(new PaneAttention(StatusKind.Failed, "Failed on Demo (web)", "Thu 3 Dec 09:00 UTC"));
        await Assert.That(IdOf(pane.Top.FailedRun)).IsEqualTo("13");
        await Assert.That(Shown(pane.EnvironmentLines[2])).IsEquivalentTo([": api: not in the runs read", "13: web: failed, Thu 3 Dec 09:00 UTC"], CollectionOrdering.Matching);

        var passed = Pane("v2.0.0", web, higherApi, Ran("Demo", "v2.1.0", 15, DeployStageState.Succeeded, 5, app: "web"));
        await Assert.That(passed.Top.Attention).IsNull();
        await Assert.That(Shown(passed.EnvironmentLines[2])).IsEquivalentTo(
            [": api: not in the runs read", "13: web: failed, Thu 3 Dec 09:00 UTC, a higher version was deployed since"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Two_targets_of_one_environment_are_told_apart_in_whichever_order_they_finish()
    {
        foreach (var (api, web) in new[] { (2, 3), (3, 2) })
        {
            var order = $"api on day {api}, web on day {web}";
            var pane = Pane(
                "v2.0.0", Ran("Test", "v2.0.0", 11, DeployStageState.Succeeded, 1), Ran("Demo", "v2.0.0", 12, DeployStageState.Succeeded, api),
                Ran("Demo", "v2.0.0", 13, DeployStageState.Failed, web, app: "web"));
            var fact = pane.EnvironmentLines[2];
            await Assert.That(fact.State).IsEqualTo(ReleaseCellState.Succeeded).Because(order);
            await Assert.That(fact.Runs.Select(l => $"{l.App} {l.Word} {IdOf(l.Link)} {l.IsLater}")).IsEquivalentTo(["api deployed 12 False", "web failed 13 False"], CollectionOrdering.Matching).Because(order);
            await Assert.That(fact.Note).IsNull();
            await Assert.That(pane.Top.Attention!.Title).IsEqualTo("In Test, but failed on Demo (web)").Because(order);
            await Assert.That(IdOf(pane.Top.FailedRun)).IsEqualTo("13").Because(order);
        }

        var both = Pane("v2.0.0", Ran("Demo", "v2.0.0", 12, DeployStageState.Failed, 2), Ran("Demo", "v2.0.0", 13, DeployStageState.Failed, 3, app: "web"));
        await Assert.That(both.Top.Attention!.Title).IsEqualTo("Failed on Demo (api and web)");

        // A later attempt is one on the same target.
        var again = Pane(
            "v2.0.0", Ran("Demo", "v2.0.0", 12, DeployStageState.Succeeded, 2), Ran("Demo", "v2.0.0", 13, DeployStageState.Succeeded, 3, app: "web"),
            Ran("Demo", "v2.0.0", 14, DeployStageState.Failed, 4, app: "web"));
        await Assert.That(Shown(again.EnvironmentLines[2])).IsEquivalentTo(
            ["12: api: deployed, Wed 2 Dec 09:00 UTC", "13: web: deployed, Thu 3 Dec 09:00 UTC", "14: web, later attempt: failed, Fri 4 Dec 09:00 UTC"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_target_that_has_nothing_of_it_says_so_beside_the_one_that_has_it()
    {
        // The other target is before and after the one that had it; its runs read reach back before the tag, or do not, or one could not be read.
        foreach (var app in new[] { "admin", "web" })
        {
            var had = Ran("Demo", "v2.0.1", 12, DeployStageState.Succeeded, 2);
            var before = Ran("Demo", "v1.0.0", 9, DeployStageState.Succeeded, -2, app: app);
            await Check("not deployed", had, before);
            await Check("not in the runs read", had, Ran("Demo", "v1.0.0", 9, DeployStageState.Succeeded, 1, app: app));
            await Check("skipped, it went straight to a higher patch", had, Ran("Demo", "v2.0.0", 9, DeployStageState.Succeeded, -2, app: app), Ran("Demo", "v2.0.2", 14, DeployStageState.Succeeded, 3, app: app));
            await Assert.That(Pane("v2.0.1", [had, before], unread: $"{app}/Demo").EnvironmentLines[2].Text).Contains($"{app}: not in the runs read");

            async Task Check(string word, params VersionDeployment[] deployments)
            {
                var pane = Pane("v2.0.1", deployments);
                string[] lines = [$": {app}: {word}", "12: api: deployed, Wed 2 Dec 09:00 UTC"];
                await Assert.That(Shown(pane.EnvironmentLines[2])).IsEquivalentTo(app == "admin" ? lines : lines.Reverse(), CollectionOrdering.Matching).Because($"{app} {word}");
                await Assert.That(pane.EnvironmentLines[2].RunsNow).IsFalse().Because($"{app} {word}");
                await Assert.That(pane.RunLinks.Items.Select(i => IdOf(i)!)).IsEquivalentTo(["12"]).Because($"{app} {word}");
            }
        }

        // None of them had it: the environment's own word, as with one target.
        var none = Pane("v2.0.1", Ran("Demo", "v1.0.0", 9, DeployStageState.Succeeded, -2), Ran("Demo", "v1.0.0", 9, DeployStageState.Succeeded, -2, app: "web")).EnvironmentLines[2];
        await Assert.That((none.Text, none.Ran)).IsEqualTo(("not deployed", false));
    }

    [Test]
    public async Task Some_parts_again_after_the_whole_of_it_leave_the_whole_of_it_there()
    {
        var failed = Ran("Demo", "v2.0.0", 13, DeployStageState.Failed, 1);
        var whole = Ran("Prod", "v2.0.0", 12, DeployStageState.Succeeded, 2);
        var part = Ran("Prod", "v2.0.0", 15, DeployStageState.Succeeded, 5, parts: "API");

        // A failed run between them, of any version, changes nothing.
        foreach (var between in new VersionDeployment[][] { [], [Ran("Prod", "v2.0.0", 14, DeployStageState.Failed, 4)], [Ran("Prod", "v2.1.0", 14, DeployStageState.Failed, 4)] })
        {
            var pane = Pane("v2.0.0", [failed, whole, part, .. between]);
            await Assert.That(Shown(pane.EnvironmentLines[1])).IsEquivalentTo(["12: deployed"]);
            await Assert.That(pane.EnvironmentLines[1].Note).IsEqualTo("Wed 2 Dec 09:00 UTC");
            await Assert.That(pane.Top.Attention!.Title).IsEqualTo("In Prod, but failed on Demo");
        }

        // The other order: the newest is the whole.
        var last = Pane("v2.0.0", failed, Ran("Prod", "v2.0.0", 11, DeployStageState.Succeeded, 1, parts: "API"), whole);
        await Assert.That(Shown(last.EnvironmentLines[1])).IsEquivalentTo(["12: deployed"]);
        await Assert.That(last.Top.Attention!.Title).IsEqualTo("In Prod, but failed on Demo");

        // Something else went there in between: a higher version, a lower one, some parts of one, or a build without a version.
        var other = Ran("Prod", "v2.1.0", 14, DeployStageState.Succeeded, 4);
        foreach (var between in new[]
        {
            other, Ran("Prod", "v1.0.0", 14, DeployStageState.Succeeded, 4), Ran("Prod", "v2.1.0", 14, DeployStageState.Succeeded, 4, parts: "Web"),
            other with { Deployment = other.Deployment with { Version = null, Label = "main @ 1a2b3c4" } },
        })
        {
            var pane = Pane("v2.0.0", failed, whole, between, part);
            await Assert.That(Shown(pane.EnvironmentLines[1])).IsEquivalentTo(["15: deployed · API only"]).Because(between.Deployment.Label);
            await Assert.That(pane.Top.Attention!.Title).IsEqualTo("Failed on Demo").Because(between.Deployment.Label);
        }
    }

    [Test]
    public async Task A_deployment_of_some_parts_says_which_and_never_passes_a_failure_of_the_others()
    {
        var api = Ran("Prod", "v2.0.0", 12, DeployStageState.Succeeded, 2, parts: "API");
        await Assert.That((Pane("v2.0.0", api).EnvironmentLines[1].Text, Pane("v2.0.0", api).EnvironmentLines[1].Note)).IsEqualTo(("deployed · API only", "Wed 2 Dec 09:00 UTC"));

        // In both orders with the whole of it on another target.
        foreach (var web in new[] { 1, 3 })
        {
            var pane = Pane("v2.0.0", api, Ran("Prod", "v2.0.0", 13, DeployStageState.Succeeded, web, app: "web"));
            await Assert.That(pane.EnvironmentLines[1].Text).Contains("api: deployed · API only, ").Because($"{web}");
        }

        var whole = Ran("Prod", "v2.0.0", 12, DeployStageState.Failed, 2);
        var higher = Ran("Prod", "v2.1.0", 14, DeployStageState.Succeeded, 4, parts: "API");
        await Assert.That(Pane("v2.0.0", whole, higher).Top.Attention!.Title).IsEqualTo("Failed on Prod");
        await Assert.That(Pane("v2.0.0", Ran("Prod", "v2.0.0", 12, DeployStageState.Failed, 2, parts: "API"), higher).Top.Attention).IsNull();
    }

    [Test]
    public async Task The_page_tells_two_real_targets_apart_and_does_not_say_what_an_unread_run_may_have_changed()
    {
        // Demo has a second target, with a stage of its own, which failed on v2.7.1's run; v2.8.0 then went to the first only.
        using var fixtures = new DefaultFixtures(withApprovals: false, profile: p => p with
        {
            Deployments = p.Deployments! with
            {
                Targets = [.. p.Targets.Select(t => t.App == "orders-api" ? t with { App = "api" } : t).Where(t => t.App == "api"),
                    new DeployTarget("site", "Demo", [51, 53], "deploy_site", RunTag: "Demo", Runs: 10)],
            },
        });
        fixtures.Capture.MapBody = (uri, body) =>
            uri.Contains("/9119/timeline", StringComparison.Ordinal) ? WithStages(body, ("deploy_site", "failed", "2026-12-11T16:10:00Z"))
            : uri.Contains("/9131/timeline", StringComparison.Ordinal) ? WithStages(body, ("deploy_demo", "succeeded", "2026-12-14T09:20:00Z"))
            : body;
        using var test = fixtures.Services();
        using var page = new ReleasesViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        var pane = await SelectAsync(page, "v2.7.1");

        await Assert.That(pane.EnvironmentLines[2].Runs.Select(l => $"{l.App}: {l.Word}, passed {l.IsPassed}, run {IdOf(l.Link)}")).IsEquivalentTo(
            ["api: failed, passed True, run 9119", "site: failed, passed False, run 9119"], CollectionOrdering.Matching);
        await Assert.That(pane.Top.Attention).IsEqualTo(new PaneAttention(StatusKind.Failed, "In Prod, but failed on Demo (site)", "Fri 11 Dec 16:10 UTC"));

        // v2.8.0 went to one of Demo's targets only, and the other's runs read reach back to its tag.
        var one = (await SelectAsync(page, "v2.8.0")).EnvironmentLines[2];
        await Assert.That(Shown(one)).IsEquivalentTo(["9131: api: deployed, Mon 14 Dec 09:20 UTC", ": site: not deployed"], CollectionOrdering.Matching);
        await SelectAsync(page, "v2.7.1");

        // The stages of a newer run that goes to Prod can no longer be read.
        fixtures.Capture.Status = (_, uri) => uri.Contains("/9131/timeline", StringComparison.Ordinal) ? System.Net.HttpStatusCode.InternalServerError : null;
        page.Board.Refresh();
        await test.Services.Sync.WhenSettledAsync();
        await Assert.That(page.Board.TargetLists!.Targets.Single(t => t.Key == "api/Prod").UnknownRuns.Select(r => r.RunId)).IsEquivalentTo([9131]);
        await Assert.That(pane.Top.Attention!.Title).StartsWith("Failed on Demo");
    }

    [Test]
    public async Task What_an_environment_runs_now_is_known_only_when_all_its_targets_run_the_same()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var profile = page.Board.Connection.Profile;
        var prod = page.Board.TargetLists!.Targets.Where(t => t.Target.Environment == "Prod" && ReleaseAttempts.Counted(profile).Contains(t.Target)).ToList();
        await Assert.That(ReleaseAttempts.RunningNow(prod, profile)["Prod"].ToString()).IsEqualTo("2.7.1");

        var unknown = prod[0] with { Current = null };
        var other = prod[0] with { Current = prod[0].History[^1] };
        var parts = prod[0].Current! with { OnlyParts = ["API"] };
        var partial = prod[0] with { Current = parts, Deployments = [parts] };

        // A run whose stages could not be read may have deployed last, whatever its number.
        foreach (var id in new[] { 9200, 9000 })
        {
            await Assert.That(ReleaseAttempts.RunningNow([prod[0] with { UnknownRuns = [new UnknownRun(id, "no", IsFinished: true)] }], profile)).IsEmpty();
        }

        await Assert.That(ReleaseAttempts.RunningNow([partial], profile)).IsEmpty();
        await Assert.That(ReleaseAttempts.RunningNow([unknown], profile)).IsEmpty();
        await Assert.That(ReleaseAttempts.RunningNow([prod[0], unknown], profile)).IsEmpty();
        await Assert.That(ReleaseAttempts.RunningNow([prod[0], other], profile)).IsEmpty();
        await Assert.That(ReleaseAttempts.RunningNow([prod[0], prod[0]], profile).Count).IsEqualTo(1);
    }

    [Test]
    public async Task When_the_runs_read_have_none_of_it_nothing_more_is_claimed()
    {
        await Assert.That(ReleaseAttention.Of(Row(RunNews.OutsideRunsRead), [], new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero))).IsEqualTo(
            new PaneAttention(StatusKind.Neutral, "No deploy run among the runs read", "They reach back to Mon 30 Nov · w49 only."));
        await Assert.That(ReleaseAttention.Of(Row(RunNews.OutsideRunsRead), [], null)!.Detail).IsEqualTo("On some environment none was read.");
        await Assert.That(ReleaseAttention.Of(Row(RunNews.NotYet), [], null)).IsEqualTo(new PaneAttention(StatusKind.Neutral, "No deploy run yet"));
        await Assert.That(ReleaseAttention.Of(Row(), [], null)).IsNull();

        static ReleaseRowViewModel Row(RunNews news = RunNews.Ran)
        {
            var made = new ReleaseRowViewModel("v1.0.0");
            made.Update(new ReleaseEntry(Sample.Tag("v1.0.0", "2026-12-01"), [], null, news), "Sprint 1", new VersioningSettings("orders-api", Sample.Pattern));
            return made;
        }
    }

    [Test]
    public async Task Every_action_is_in_More_with_the_browser_last()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pane = await SelectAsync(page, "v2.8.1");

        await Assert.That(pane.Top.More.Select(m => m.Name!)).IsEquivalentTo(
            [ReleaseActions.CopyId.Name, ReleaseActions.CopyLink.Name, ReleaseActions.Open.Name], CollectionOrdering.Matching);
        await Assert.That(pane.Top.More.Select(m => m.Name!).Order()).IsEquivalentTo(ReleaseActions.All.Select(a => a.Name).Order(), CollectionOrdering.Matching);
        await Assert.That(pane.Top.More[^1].Text).IsEqualTo("Open in browser");
        await Assert.That(pane.Top.More[0].Reason).IsEqualTo("v2.8.1 is not tagged yet, so it has no tag to copy.");
    }

    [Test]
    public async Task Its_time_stands_out_after_a_read_that_failed()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pane = await SelectAsync(page, "v2.7.0");
        await Assert.That(pane.Top.IsReadOld).IsFalse();
        var said = 0;
        pane.Top.PropertyChanged += (_, e) => said += e.PropertyName == nameof(ReleasePaneTop.IsReadOld) ? 1 : 0;

        // The contents.
        fixtures.Capture.MapUri = uri => uri.Replace("/commitsbatch", "/commitsbatch-missing", StringComparison.Ordinal);
        await Assert.That((await SelectAsync(page, "v2.8.0")).Top.IsReadOld).IsTrue();
        await Assert.That(said).IsGreaterThan(0);

        // The versions.
        await SelectAsync(page, "v2.7.0");
        fixtures.Capture.MapUri = uri => uri.Replace("/refs?", "/refs-missing?", StringComparison.Ordinal);
        page.Board.Refresh();
        await test.Services.Sync.WhenSettledAsync();
        await Assert.That(page.Board.Lists!.Error).IsNotNull();
        await Assert.That(pane.Top.IsReadOld).IsTrue();
    }

    [Test]
    public async Task What_hangs_under_what_is_shown_by_its_place_and_said_in_the_tooltip()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pane = await SelectAsync(page, "v2.7.1");

        var links = pane.Links.Items.Select(i => (ItemLink)i.Value).ToList();
        await Assert.That(links.Select(l => (l.IsUnder ? ">" : string.Empty) + l.Ref.Id)).IsEquivalentTo(
            ["4101", ">4102", ">4103", ">4130", "4110", ">4111", ">4112", "4124", "4139"], CollectionOrdering.Matching);
        await Assert.That(links[1].Note).IsEqualTo("Closed");
        await Assert.That(links[1].ToolTip).IsEqualTo("Task 4102: Write the CSV writer, under User Story 4101 (Closed). Opens beside; Ctrl+click opens it in the browser.");
        await Assert.That(links[0].Note).IsEqualTo("Ready to verify · not in this version itself");
        await Assert.That(pane.ContentsSummary).IsEqualTo("8 work items · 10 commits");
        await Assert.That(pane.UnlinkedText).IsEqualTo("2 commits are linked to no work item.");
    }

    [Test]
    public async Task The_teams_own_levels_say_what_hangs_under_what_once_they_are_known_with_only_the_new_heads_read()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pane = await SelectAsync(page, "v2.7.1");
        var connection = page.Board.Connection;
        var items = pane.Contents!.WorkItemCount;
        var before = fixtures.Requests.Count;

        // A team whose requirement level is another type: nothing here hangs under a story any more.
        TeamBacklog.Remember(connection, new TeamBacklog(["Order line"], ["Task"], null, "Sample Project", null, []));
        await SelectAsync(page, "v2.7.0");
        var other = fixtures.Requests.Count;
        await SelectAsync(page, "v2.7.1");

        await Assert.That(pane.Contents!.Groups.All(g => g.Children.Count == 0 && g.IsLinked)).IsTrue();
        await Assert.That(pane.Contents.WorkItemCount).IsEqualTo(items);
        await Assert.That(pane.Links.Items.Any(i => ((ItemLink)i.Value).IsUnder)).IsFalse();
        await Assert.That(fixtures.Requests.Skip(other).Any(r => r.Contains("commitsbatch", StringComparison.Ordinal))).IsFalse();
        await Assert.That(other).IsGreaterThan(before);

        // Known now: selecting it again reads nothing.
        await SelectAsync(page, "v2.7.0");
        var known = fixtures.Requests.Count;
        await SelectAsync(page, "v2.7.1");
        await Assert.That(fixtures.Requests.Count).IsEqualTo(known);
    }

    [Test]
    public async Task Work_items_that_are_not_shown_to_me_are_counted_under_the_list()
    {
        LinkedWorkItem[] none = [];
        await Assert.That(VersionContentsRules.NotShown([1], none)).IsEqualTo("1 work item of these commits could not be read: deleted, or not shown to you.");
        await Assert.That(VersionContentsRules.NotShown([], none)).IsNull();
    }

    [Test]
    public async Task Without_deploy_targets_there_is_no_fact_and_no_box_about_runs()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false, withDeployments: false);
        using var test = fixtures.Services();
        using var page = new ReleasesViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        foreach (var name in new[] { "v2.8.0", "v2.7.1", "v2.6.7" })
        {
            var pane = await SelectAsync(page, name);
            await Assert.That(pane.EnvironmentLines).IsEmpty();
            await Assert.That(pane.Top.Attention).IsNull();
            await Assert.That(pane.Top.IsReadOld).IsFalse();
        }
    }

    private static IEnumerable<string> Shown(EnvironmentLine fact) => fact.Lines.Select(l => $"{IdOf(l.Run?.Link)}: {l.Text}");

    // The timeline with these stages completed so, added where it has none.
    private static string WithStages(string timeline, params (string Name, string Result, string At)[] stages)
    {
        var root = JsonNode.Parse(timeline)!;
        var records = root["records"]!.AsArray();
        foreach (var (name, result, at) in stages)
        {
            if (records.FirstOrDefault(r => (string?)r!["identifier"] == name) is not { } stage)
            {
                stage = records.First(r => (string?)r!["type"] == "Stage")!.DeepClone();
                (stage["id"], stage["name"], stage["identifier"], stage["order"]) = (Guid.NewGuid().ToString(), name, name, 9);
                records.Add(stage);
            }

            (stage["state"], stage["result"], stage["startTime"], stage["finishTime"]) = ("completed", result, at, at);
        }

        return root.ToJsonString();
    }

    private static string? IdOf(CursorItem? run) => (run?.Value as ItemLink)?.Ref.Id;

    private static VersionNumber Number(string tag) => Sample.Tag(tag, "2026-12-01").Version;

    // Finished (or started) on that day of December (0 and below: of November) at 09:00, its run queued an hour before.
    private static VersionDeployment Ran(string environment, string tag, int run, DeployStageState state, int day, DeployStop? stop = null, string app = "api", string? parts = null)
    {
        var at = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero).AddDays(day - 1);
        return new VersionDeployment(new DeployTarget(app, environment, [50], app), Number(tag), ReleaseAttempts.StateOf(state)!.Value, new Deployment(
            run, $"{run}", 50, "orders-api deploy", state, at, at.AddHours(-1), tag, Number(tag), null, 1, null, "Alex Example", null, null, environment, null, stop, parts is null ? null : [parts]));
    }

    private static ReleaseDetailViewModel Pane(string tag, params VersionDeployment[] deployments) => Pane(tag, deployments, null);

    // The real pane over these deployments, on Test, Prod and Demo, each target with its real state but for what its runs
    // did: an environment where runs were missed, and a target with a run that could not be read.
    private static ReleaseDetailViewModel Pane(string tag, VersionDeployment[] given, string? missed = null, string? unread = null)
    {
        var profileTargets = given.Select(d => d.Target).DistinctBy(t => t.Key).OrderBy(t => t.App, StringComparer.Ordinal).ToList();
        using var fixtures = new DefaultFixtures(withApprovals: false, profile: p => p with { Deployments = p.Deployments! with { Targets = profileTargets } });
        using var test = fixtures.Services();
        var profile = fixtures.Connection.Profile;
        var targets = profileTargets.Select(target =>
        {
            Deployment[] all = [.. given.Where(d => d.IsTo(target.Key)).Select(d => d.Deployment).OrderByDescending(d => d.Time)];
            Deployment[] successes = [.. all.Where(d => d.State == DeployStageState.Succeeded)];
            return new TargetDeployments(
                target, null, all, target.Environment == missed ? null : successes.FirstOrDefault(), [], null, successes, [], [], RollbackPolicy.Allowed, 10,
                target.Key == unread ? [new UnknownRun(99, "no")] : []);
        }).ToList();
        var deployments = ReleaseAttempts.Of(targets, profile);
        var host = new Host(fixtures.Connection, deployments, ReleaseAttempts.RunningNow(targets, profile), ReleaseAttempts.TargetsReadSince(targets));
        var row = new ReleaseRowViewModel(tag);
        var attempts = ReleaseAttempts.Attempts(deployments);
        row.Update(
            new ReleaseEntry(Sample.Tag(tag, "2026-11-30"), [.. host.Environments.Select(e => new ReleaseCell(e, LineReleases.Cell(Number(tag), e, attempts)))], null, RunNews.Ran),
            "Sprint 1",
            fixtures.Connection.Profile.Versioning!);
        var pane = new ReleaseDetailViewModel(host, test.Services.Actions, test.Services.Launcher, test.Services.Clipboard, () => [row]);
        pane.Selection.Selected = row;
        return pane;
    }

    private sealed class Host(ActiveConnection connection, IReadOnlyList<VersionDeployment> deployments, IReadOnlyDictionary<string, VersionNumber> running, IReadOnlyDictionary<string, DateTimeOffset> since)
        : IReleaseDetailHost
    {
        public ActiveConnection Connection => connection;

        public IItemOpener? Opener => null;

        public ReleaseLists? Lists => null;

        public IReadOnlyList<VersionDeployment> Deployments => deployments;

        public IReadOnlyDictionary<string, VersionNumber> RunningNow => running;

        public IReadOnlyDictionary<string, DateTimeOffset> TargetsReadSince => since;

        public IReadOnlyList<string> Environments { get; } = ["Test", "Prod", "Demo"];

        public DateTimeOffset? RunsReadSince => null;

        public bool IsReadFailed => false;
    }

    private static async Task<ReleaseDetailViewModel> SelectAsync(ReleasesViewModel page, string name)
    {
        await Assert.That(page.StartAction("select-version:" + name)).IsTrue();
        await page.WhenLoadedAsync();
        return page.Board.Detail;
    }

    private static async Task<ReleasesViewModel> OpenAsync(TestServices test, PaneFocus? panes = null)
    {
        test.Services.Connection.LoadSaved();
        var page = new ReleasesViewModel(test.Services.Connection.Current!, test.Services, panes);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }
}
