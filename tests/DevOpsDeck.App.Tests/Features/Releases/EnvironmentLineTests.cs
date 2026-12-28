using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Releases;

/// <summary>
/// A version's cell in the list, worked out per target of its environment and then put together
/// (<see cref="EnvironmentLine"/>), and that it says what the version pane says of the same deployments.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class EnvironmentLineTests
{
    private const string Tag = "v2.0.0";
    private const string Higher = "v2.1.0";

    [Test]
    public async Task A_rejection_a_timeout_and_a_failed_check_have_the_panes_word_and_colour()
    {
        (DeployStop? Stop, string Word, StatusKind Status)[] cases =
        [
            (null, "failed", StatusKind.Failed), (DeployStop.Rejected, "rejected", StatusKind.Neutral),
            (DeployStop.TimedOut, "approval timed out", StatusKind.Waiting), (DeployStop.CheckFailed, "check failed", StatusKind.Waiting),
        ];
        foreach (var (stop, word, status) in cases)
        {
            var row = Row(On("api", DeployStageState.Failed, 2, stop));
            var cell = row.Cells.Single();
            await Assert.That((cell.Text, cell.Status, cell.ToolTip, cell.Ran)).IsEqualTo((word, status, $"Test: v2.0.0 {word}", true));
            await Assert.That(row.Status).IsEqualTo(status).Because(word);
            await Assert.That(row.ToolTip).EndsWith($". Test: {word}").Because(word);
        }
    }

    [Test]
    public async Task A_failure_after_a_success_counts_on_another_target_only()
    {
        // Again on the same target: it still has it.
        await Check("deployed", StatusKind.Succeeded, "deployed", On("api", DeployStageState.Succeeded, 2), On("api", DeployStageState.Failed, 3));

        foreach (var (api, web) in new[] { (2, 3), (3, 2) })
        {
            await Check("failed", StatusKind.Failed, "failed on web, deployed on api", On("api", DeployStageState.Succeeded, api), On("web", DeployStageState.Failed, web));
            await Check(
                "rejected", StatusKind.Neutral, "rejected on web, deployed on api",
                On("api", DeployStageState.Succeeded, api), On("web", DeployStageState.Failed, web, DeployStop.Rejected));
        }

        await Check("deployed", StatusKind.Succeeded, "deployed", On("api", DeployStageState.Succeeded, 2), On("web", DeployStageState.Succeeded, 3));
    }

    [Test]
    public async Task The_target_that_needs_attention_most_speaks_for_the_environment()
    {
        (VersionDeployment Api, string Word)[] order =
        [
            (On("api", DeployStageState.Failed, 2), "failed"), (On("api", DeployStageState.Failed, 2, DeployStop.TimedOut), "approval timed out"),
            (On("api", DeployStageState.Running, 2), "deploying"), (On("api", DeployStageState.Queued, 2), "queued"),
            (On("api", DeployStageState.Waiting, 2), "waiting for approval"), (On("api", DeployStageState.Failed, 2, DeployStop.Rejected), "rejected"),
            (On("api", DeployStageState.Canceled, 2), "cancelled"), (On("api", DeployStageState.Succeeded, 2), "deployed"),
        ];
        for (var i = 0; i < order.Length; i++)
        {
            for (var j = i + 1; j < order.Length; j++)
            {
                foreach (var day in new[] { 1, 3 })
                {
                    var later = order[j].Api.Deployment;
                    var web = On("web", later.State, day, later.StoppedBy);
                    var line = Line(order[i].Api, web);
                    await Assert.That((line.Word, line.Sentence)).IsEqualTo((order[i].Word, $"{order[i].Word} on api, {order[j].Word} on web"));
                }
            }
        }
    }

    [Test]
    public async Task What_a_higher_version_has_passed_on_its_target_speaks_only_when_no_other_has_the_version()
    {
        VersionDeployment[] passed = [On("web", DeployStageState.Failed, 2), Sample.Ran("Test", Higher, 20, DeployStageState.Succeeded, 4, app: "web")];
        await Check("failed", StatusKind.Failed, "failed (a higher version was deployed since)", passed);
        await Check("deployed", StatusKind.Succeeded, "deployed on api, failed on web (a higher version was deployed since)", [On("api", DeployStageState.Succeeded, 3), .. passed]);

        // The higher one on the other target passes nothing on this one.
        await Check(
            "failed", StatusKind.Failed, "failed on web, deployed on api",
            On("api", DeployStageState.Succeeded, 2), On("web", DeployStageState.Failed, 2), Sample.Ran("Test", Higher, 20, DeployStageState.Succeeded, 4));

        // A cancelled one is passed as a failed one is.
        await Check(
            "deployed", StatusKind.Succeeded, "deployed on api, cancelled on web (a higher version was deployed since)",
            On("api", DeployStageState.Succeeded, 3), On("web", DeployStageState.Canceled, 2), passed[1]);
    }

    [Test]
    public async Task A_wait_is_superseded_only_by_a_higher_version_on_its_own_target()
    {
        var waits = On("web", DeployStageState.Waiting, 3);
        await Check("superseded", StatusKind.Neutral, "superseded (a higher version is already deployed)", waits, Sample.Ran("Test", Higher, 20, DeployStageState.Succeeded, 2, app: "web"));
        await Check(
            "waiting for approval", StatusKind.Waiting, "waiting for approval on web, not in the runs read on api",
            waits, Sample.Ran("Test", Higher, 20, DeployStageState.Succeeded, 2));
    }

    [Test]
    public async Task A_target_without_the_version_leaves_the_cell_as_it_is_and_is_named_in_its_tooltip()
    {
        var api = On("api", DeployStageState.Succeeded, 2);

        // Its runs read reach back to the tag, do not, or show that it went past it.
        await Check("deployed", StatusKind.Succeeded, "deployed on api, not deployed on web", api, Sample.Ran("Test", "v1.0.0", 9, DeployStageState.Succeeded, -2, app: "web"));
        await Check("deployed", StatusKind.Succeeded, "deployed on api, not in the runs read on web", api, Sample.Ran("Test", "v1.0.0", 9, DeployStageState.Succeeded, 1, app: "web"));

        // Several of them, and a run that need not go there.
        var may = Sample.Ran("Test", Tag, 13, DeployStageState.Queued, 3, app: "web");
        await Check(
            "deployed", StatusKind.Succeeded, "deployed on api and docs; queued, and may go there on web",
            api, On("docs", DeployStageState.Succeeded, 2), may with { State = DeployAttemptState.MayCome, Deployment = may.Deployment with { MayGoTo = "Test" } });

        // Some parts only: said, as the pane says it.
        await Check("deployed", StatusKind.Succeeded, "deployed · API only", Sample.Ran("Test", Tag, 12, DeployStageState.Succeeded, 2, parts: "API"));
    }

    [Test]
    public async Task With_nothing_of_it_on_any_target_the_environment_is_looked_at_as_a_whole()
    {
        VersionDeployment[] others =
        [
            Sample.Ran("Test", "v2.0.0", 8, DeployStageState.Succeeded, -3), Sample.Ran("Test", "v2.0.0", 8, DeployStageState.Succeeded, -3, app: "web"),
            Sample.Ran("Test", "v2.0.2", 9, DeployStageState.Succeeded, 3, app: "web"),
        ];
        var skipped = Line("v2.0.1", others);
        await Assert.That((skipped.State, skipped.Ran, skipped.Status)).IsEqualTo((ReleaseCellState.Skipped, false, StatusKind.Neutral));
        await Assert.That(Line("v2.0.1", others[..2]).Sentence).IsEqualTo("not deployed");

        // One target's runs read start after the tag.
        await Assert.That(Line("v2.0.1", others[0], Sample.Ran("Test", "v2.0.0", 8, DeployStageState.Succeeded, 2, app: "web")).State).IsEqualTo(ReleaseCellState.NotInRunsRead);
    }

    /// <summary>
    /// Many mixes of three targets, each with up to three deployments of this version and of a higher one, in every state and
    /// at every time: the cell is what the pane's lines and its box amount to, and what the deployments themselves say.
    /// </summary>
    [Test]
    public async Task The_cell_and_the_pane_agree_whatever_the_targets_did()
    {
        var random = new Random(4711);
        var seen = new Dictionary<string, int>();
        var problems = new List<string>();
        for (var i = 0; i < 4000; i++)
        {
            var given = Mix(random);
            var row = Row([.. given]);
            var cell = row.Cells.Single();
            var box = ReleaseAttention.Of(row.Next, row.RunNews, [cell.Line], null);
            var failures = ReleaseAttention.Failures([cell.Line]);
            var said = string.Join(" | ", given.Select(d => $"{d.Target.App} {d.Version} {d.State} {d.Deployment.StoppedBy} day {d.Deployment.Time.Day}"));
            seen[cell.Text] = seen.GetValueOrDefault(cell.Text) + 1;

            void Holds(bool rule, string what)
            {
                if (!rule)
                {
                    problems.Add($"{what}: cell {cell.Text} {cell.Status}, box {box}, from {said}");
                }
            }

            // From the deployments alone, without the rules: each target's newest of this version, what is on its way and what failed.
            bool HigherOn(VersionDeployment one, DateTimeOffset after) => given.Any(d =>
                d.Target.App == one.Target.App && d.Version > _version && d.State == DeployAttemptState.Succeeded && d.Deployment.Time > after);
            var newest = given.Where(d => d.Version == _version).GroupBy(d => d.Target.App).Select(g => (Latest: g.MaxBy(d => d.Deployment.Time)!, Had: g.Any(d => d.State == DeployAttemptState.Succeeded))).ToList();
            var broken = newest.Where(t => t.Latest.State == DeployAttemptState.Failed && !t.Had && !HigherOn(t.Latest, t.Latest.Deployment.Time)).Select(t => t.Latest).ToList();
            var isOnlyRejected = broken.All(d => d.Deployment.StoppedBy == DeployStop.Rejected);
            var isOpen = newest.Any(t => t.Latest.State == DeployAttemptState.Running
                || (t.Latest.State is DeployAttemptState.Queued or DeployAttemptState.Waiting && !HigherOn(t.Latest, DateTimeOffset.MinValue)));

            // What is still open is never hidden by a decision already taken, nor by a target that has it.
            Holds(!isOpen || !isOnlyRejected || cell.Status is StatusKind.Running or StatusKind.Waiting, "something is on its way");
            Holds(!isOpen || !isOnlyRejected || cell.Text is "deploying" or "queued" or "waiting for approval", "the word for what is on its way");

            // Else the box tells of a failure: the cell has the word and colour of the first one, and otherwise shows none beside a target that has it.
            var hides = isOpen && isOnlyRejected;
            Holds(failures.Count == 0 || hides || (cell.Text, cell.Status) == (failures[0].Word, failures[0].Status), "a failure the box tells of");
            Holds(failures.Count == 0 || hides || box!.Title.Contains(cell.Text, StringComparison.OrdinalIgnoreCase), "the box's own words");
            Holds(failures.Count > 0 || cell.State != ReleaseCellState.Failed || cell.Line.Targets.All(t => t.State is not ReleaseCellState.Succeeded and not ReleaseCellState.Running), "a failure the box is silent on");
            Holds(cell.Text != "waiting for approval" || (box!.Status == StatusKind.Waiting && $"{box.Title}\n{box.Detail}".Contains("Waits for approval", StringComparison.Ordinal)), "a wait");

            Holds(broken.Count > 0 == failures.Count > 0, "what failed");
            Holds(!broken.Any(d => d.Deployment.StoppedBy is null) || cell.Status == StatusKind.Failed, "red for what broke");
            Holds(cell.Status != StatusKind.Succeeded || (broken.Count == 0 && newest.Any(t => t.Had) && newest.All(t => t.Latest.State != DeployAttemptState.Running)), "green only when nothing speaks against it");
            Holds(cell.Ran == (newest.Count > 0), "whether it ran");
        }

        await Assert.That(problems.Take(5)).IsEmpty();

        // Every word came up, so none of the rules above was idle.
        await Assert.That(seen.Keys).IsEquivalentTo(
            [
                "failed", "rejected", "approval timed out", "check failed", "deploying", "queued", "waiting for approval", "cancelled", "deployed", "superseded",
                "not deployed", ReleaseWords.TextOf(ReleaseCellState.NotInRunsRead),
            ], CollectionOrdering.Any);
    }

    [Test]
    public async Task On_the_page_the_list_says_rejected_and_names_the_target_that_differs()
    {
        // Prod has a second target, with a stage of its own, which failed on v2.7.1's run; Demo's stage of it was rejected.
        using var fixtures = new DefaultFixtures(withApprovals: false, profile: p => p with
        {
            Deployments = p.Deployments! with
            {
                Targets = [.. p.Targets.Where(t => t.App == "orders-api").Select(t => t with { App = "api" }), new DeployTarget("site", "Prod", [51, 53], "deploy_site", RunTag: "Prod", Runs: 10)],
            },
        });
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/9119/timeline", StringComparison.Ordinal) ? WithARejectionAndAFailure(body) : body;
        using var test = fixtures.Services();
        using var page = new ReleasesViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();

        var cells = page.Board.VisibleRows().Single(r => r.Name == "v2.7.1").Cells;
        await Assert.That(cells.Select(c => (c.ToolTip, c.Status))).IsEquivalentTo(
            [
                ("Test: v2.7.1 deployed, runs now", StatusKind.Succeeded), ("Prod: v2.7.1 failed on site, deployed on api", StatusKind.Failed),
                ("Demo: v2.7.1 rejected", StatusKind.Neutral),
            ], CollectionOrdering.Matching);
        await Assert.That(page.StartAction("select-version:v2.7.1")).IsTrue();
        await Assert.That(page.Board.Detail.Top.Attention!.Title).IsEqualTo("In Test, but failed on Prod (site), rejected on Demo");
        await Assert.That(page.Board.Detail.EnvironmentLines.Select(l => l.Text)).IsEquivalentTo(
            ["deployed", "api: deployed, Fri 11 Dec 16:02 UTC; site: failed, Fri 11 Dec 16:20 UTC", "rejected"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_rejection_never_hides_a_deploy_that_is_still_open()
    {
        var rejected = On("web", DeployStageState.Failed, 3, DeployStop.Rejected);
        await Check("waiting for approval", StatusKind.Waiting, "waiting for approval on api, rejected on web", On("api", DeployStageState.Waiting, 2), rejected);
        await Check("deploying", StatusKind.Running, "deploying on api, rejected on web", On("api", DeployStageState.Running, 2), rejected);

        // The row goes by the same order over its environments, and the box still tells of the failures in its own.
        await Assert.That(ReleaseWords.StatusOf([Line(rejected), Line(On("api", DeployStageState.Waiting, 2))])).IsEqualTo(StatusKind.Waiting);
        await Assert.That(ReleaseWords.StatusOf([Line(On("api", DeployStageState.Succeeded, 2)), Line(rejected)])).IsEqualTo(StatusKind.Neutral);
        var three = Line(rejected, On("api", DeployStageState.Failed, 1), On("docs", DeployStageState.Failed, 2, DeployStop.CheckFailed));
        await Assert.That(ReleaseAttention.Failures([three]).Select(r => r.Word)).IsEquivalentTo(["failed", "check failed", "rejected"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task On_the_page_a_run_that_could_not_be_read_leaves_nothing_claimed_of_the_versions_without_one()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = new ReleasesViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();

        foreach (var group in page.Board.Groups.Where(g => g.QuietText is not null).ToList())
        {
            group.ToggleQuietCommand.Execute(null);
        }

        // Everything was read: a real "not deployed" and "skipped".
        await Assert.That((Metadata("v2.6.7"), States("v2.6.7"))).IsEqualTo(("tagged Thu 10 Dec · no deploy run", "NotRun NotRun NotRun"));
        await Assert.That(States("v2.6.3")).IsEqualTo("NotRun Skipped NotRun");

        // Run 9131, on its way to Test and Prod, can no longer be read.
        fixtures.Capture.Status = (_, uri) => uri.Contains("/9131/timeline", StringComparison.Ordinal) ? System.Net.HttpStatusCode.InternalServerError : null;
        page.Board.Refresh();
        await test.Services.Sync.WhenSettledAsync();
        var blind = page.Board.TargetLists!.Targets.Where(t => t.Target.App == "orders-api" && t.UnknownRuns.Count > 0).Select(t => t.Target.Environment).ToList();
        await Assert.That(blind).Contains("Prod");
        foreach (var name in new[] { "v2.6.7", "v2.6.3" })
        {
            await Assert.That(Metadata(name)).DoesNotContain("no deploy run").Because(name);
            foreach (var cell in Row(name).Cells)
            {
                await Assert.That(cell.State == ReleaseCellState.NotInRunsRead).IsEqualTo(blind.Contains(cell.Environment)).Because($"{name} {cell.Environment}");
            }
        }

        await Assert.That(page.StartAction("select-version:v2.6.7")).IsTrue();
        await Assert.That(page.Board.Detail.Top.Attention).IsEqualTo(
            new PaneAttention(StatusKind.Neutral, "No deploy run among the runs read", "On some environment none was read, or one could not be."));
        await Assert.That(page.Board.Detail.EnvironmentLines.Single(l => l.Environment == "Prod").Text).IsEqualTo("not in the runs read");

        ReleaseRowViewModel Row(string name) => page.Board.VisibleRows().Single(r => r.Name == name);
        string Metadata(string name) => Row(name).Metadata;
        string States(string name) => string.Join(" ", Row(name).Cells.Select(c => c.State));
    }

    [Test]
    public async Task A_run_that_could_not_be_read_may_have_deployed_a_version_tagged_just_now()
    {
        var targets = Sample.Targets([Sample.Ran("Test", "v1.0.0", 9, DeployStageState.Succeeded, -3)], unread: "api/Test");
        var profile = new ConnectionProfile(Deployments: new DeploymentSettings([.. targets.Select(t => t.Target)]));
        var tagged = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        foreach (var (read, news) in new[] { (targets, RunNews.OutsideRunsRead), ([.. targets.Select(t => t with { UnknownRuns = [] })], RunNews.NotYet) })
        {
            await Assert.That(LineReleases.NewsOf(_version, tagged, ["Test"], [], ReleaseAttempts.Coverage(read, profile), tagged.AddHours(1))).IsEqualTo(news);
        }
    }

    // Run 9119's stages: deploy_site, which failed, and deploy_demo stopped by a rejected approval.
    private static string WithARejectionAndAFailure(string timeline)
    {
        var root = JsonNode.Parse(timeline)!;
        var records = root["records"]!.AsArray();
        var demo = records.Single(r => (string?)r!["identifier"] == "deploy_demo")!;
        var site = demo.DeepClone();
        (site["id"], site["name"], site["identifier"], site["order"]) = (Guid.NewGuid().ToString(), "Deploy the site", "deploy_site", 5);
        records.Add(site);
        var parent = demo;

        // The approval is the fixtures' own rejected one (a123), which is read to know that it was rejected.
        foreach (var (type, id) in new[] { ("Checkpoint", "c123"), ("Checkpoint.Approval", "a123") })
        {
            var check = demo.DeepClone();
            (check["id"], check["parentId"], check["type"], check["name"], check["identifier"]) = ("5a3c1e00-0000-4000-8000-00000000" + id, (string?)parent["id"], type, type, null);
            records.Add(check);
            parent = check;
        }

        return root.ToJsonString();
    }

    private static readonly VersionNumber _version = Sample.Tag(Tag).Version;

    private static List<VersionDeployment> Mix(Random random)
    {
        DeployStageState[] states =
            [DeployStageState.Succeeded, DeployStageState.Succeeded, DeployStageState.Failed, DeployStageState.Failed, DeployStageState.Canceled, DeployStageState.Running, DeployStageState.Queued, DeployStageState.Waiting];
        DeployStop?[] stops = [null, DeployStop.Rejected, DeployStop.TimedOut, DeployStop.CheckFailed];
        string[] apps = ["api", "docs", "web"];
        var made = new List<VersionDeployment>();
        foreach (var app in apps.Take(random.Next(1, 4)))
        {
            // Days of their own, so that "newest" is never a tie.
            var days = Enumerable.Range(1, 12).ToArray();
            random.Shuffle(days);
            for (var n = random.Next(0, 4); n > 0; n--)
            {
                var state = states[random.Next(states.Length)];
                made.Add(Sample.Ran(
                    "Test", random.Next(3) == 0 ? Higher : Tag, 10 + made.Count, state, days[n], state == DeployStageState.Failed ? stops[random.Next(stops.Length)] : null, app));
            }

            if (random.Next(2) == 0)
            {
                made.Add(Sample.Ran("Test", "v1.0.0", 9, DeployStageState.Succeeded, -3, app: app));
            }
        }

        return made;
    }

    private static async Task Check(string word, StatusKind status, string sentence, params VersionDeployment[] deployments)
    {
        var line = Line(deployments);
        await Assert.That((line.Word, line.Status, line.Sentence)).IsEqualTo((word, status, sentence));
    }

    private static VersionDeployment On(string app, DeployStageState state, int day, DeployStop? stop = null) => Sample.Ran("Test", Tag, 10 + day, state, day, stop, app);

    private static EnvironmentLine Line(params VersionDeployment[] deployments) => Line(Tag, deployments);

    private static EnvironmentLine Line(string tag, params VersionDeployment[] deployments)
    {
        var targets = Sample.Targets(deployments);
        var profile = new ConnectionProfile(Deployments: new DeploymentSettings([.. targets.Select(t => t.Target with { Source = DeploySource.Tag })]));
        var made = Sample.Tag(tag, "2026-11-30");
        return EnvironmentLine.Of(made.Version, made.Date, "Test", VersionDeployments.Of(targets, profile));
    }

    private static ReleaseRowViewModel Row(params VersionDeployment[] deployments)
    {
        var row = new ReleaseRowViewModel(Tag);
        row.Update(new ReleaseEntry(Sample.Tag(Tag, "2026-11-30"), [Line(deployments)], null), "Sprint 1", new VersioningSettings("orders-api", Sample.Pattern));
        return row;
    }
}
