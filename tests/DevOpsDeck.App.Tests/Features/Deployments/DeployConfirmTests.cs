using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// What a target runs now is known by its run, however far back it is, and is compared again just before anything that
/// deploys is sent: what changed since the dialog opened, or cannot be read, sends nothing.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DeployConfirmTests
{
    internal const int Now = 9119;
    private static readonly DateTimeOffset _later = new(2026, 12, 28, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid _a115 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a115");
    private static readonly Guid _a125 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a125");

    // ---- What runs now, kept by its run ----

    [Test]
    public async Task The_run_a_target_runs_is_read_by_id_once_later_runs_push_it_out_of_the_lists()
    {
        using var fixtures = new DefaultFixtures();
        var first = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        await Assert.That(first.Running!["orders-api/Prod"]).IsEqualTo(Now);
        Hide(fixtures);
        AnswerById(fixtures);
        var before = fixtures.Requests.Count;

        // Read by id with the waiting run, in the same call; its stages are kept.
        var second = await LoadDeployments.RunAsync(fixtures.Connection, first, CancellationToken.None);
        var reads = fixtures.Requests.Skip(before).ToList();
        await Assert.That(fixtures.Capture.Sent.Count(r => r.Uri.EndsWith("buildIds=9119%2C9129&api-version=7.1", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(reads.Any(r => r.Contains("builds/9119/timeline", StringComparison.Ordinal))).IsFalse();
        await Assert.That(CurrentOf(fixtures, second, "orders-api/Prod")).IsEqualTo(Now);
        await Assert.That(CurrentOf(fixtures, second, "orders-api/Test")).IsEqualTo(Now);

        // The ids alone are enough: a cache whose stages another version of the app wrote is not believed, but its ids are.
        var third = await LoadDeployments.RunAsync(fixtures.Connection, second with { Version = 0, Runs = [] }, CancellationToken.None);
        await Assert.That(CurrentOf(fixtures, third, "orders-api/Prod")).IsEqualTo(Now);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task The_run_a_target_runs_stays_when_it_cannot_be_read_or_is_deleted(bool refused)
    {
        using var fixtures = new DefaultFixtures();
        var first = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        Hide(fixtures);
        if (refused)
        {
            fixtures.Capture.Status = (_, uri) => uri.Contains("buildIds=", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        }
        else
        {
            fixtures.Capture.EmptyList = uri => uri.Contains("buildIds=", StringComparison.Ordinal);
        }

        var second = await LoadDeployments.RunAsync(fixtures.Connection, first, CancellationToken.None);
        await Assert.That(CurrentOf(fixtures, second, "orders-api/Prod")).IsEqualTo(Now);
        await Assert.That(second.Running!["orders-api/Prod"]).IsEqualTo(Now);
        var target = StateOf(fixtures, second, "orders-api/Prod");
        await Assert.That(DeploymentPresenter.NowText(target)).IsEqualTo(refused ? "v2.7.1 (run 9119)" : "v2.7.1 (run 9119, the run is no longer in Azure DevOps)");
        await Assert.That(DeploymentPresenter.DeploymentNote(target.Current!).EndsWith(" · the run is no longer in Azure DevOps", StringComparison.Ordinal)).IsEqualTo(!refused);

        // Known by its id alone: an unread one is asked for again, a deleted one is not.
        var third = await LoadDeployments.RunAsync(fixtures.Connection, first with { Version = 0, Runs = [] }, CancellationToken.None);
        await Assert.That(third.Running!["orders-api/Prod"] == Now).IsEqualTo(refused);
    }

    [Test]
    public async Task What_a_target_runs_is_not_known_once_runs_after_it_were_missed()
    {
        using var fixtures = new DefaultFixtures();
        var first = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var restore = fixtures.Capture.MapBody;

        // Not opened for two weeks: the Prod list holds only later runs, and it is as long as was asked for.
        FillProdList(fixtures, runs: 15, from: _later);
        var second = await LoadDeployments.RunAsync(fixtures.Connection, first, CancellationToken.None);
        var target = StateOf(fixtures, second, "orders-api/Prod");
        await Assert.That(target.Current).IsNull();
        await Assert.That(target.LastKnown!.RunId).IsEqualTo(Now);
        await Assert.That(DeploymentPresenter.CurrentLabel(target)).IsEqualTo("not known");
        await Assert.That(DeploymentPresenter.NowText(target)).StartsWith("not known (v2.7.1 on ");
        await Assert.That(DeploymentPresenter.NowText(target)).EndsWith(", later runs not all read)");
        await Assert.That(DeploymentPresenter.EmptyLineOrNone(target)).Contains("later runs were not all read");
        await Assert.That(OpenDeployTarget.Check(target).Reason!).Contains("later runs were not all read");
        var newer = second.Runs.Single(r => r.Id == 9131);
        await Assert.That(DeployGuards.AgeOf(newer, target, second, fixtures.Connection.Profile)).IsEqualTo(RunDeployAge.Unknown);
        // A second target of the environment that is known does not make it known.
        var other = target with { Now = new RunsThere(target.History[^1]) };
        await Assert.That(WorkItemEnvironmentsRule.Runs(fixtures.Connection.Profile, [other], second).Single(r => r.Environment == "Prod").Current).IsNotNull();
        await Assert.That(WorkItemEnvironmentsRule.Runs(fixtures.Connection.Profile, [target, other], second).Single(r => r.Environment == "Prod").Current).IsNull();

        // Test runs the same run, and its own list still holds it.
        await Assert.That(CurrentOf(fixtures, second, "orders-api/Test")).IsEqualTo(Now);

        // The next read misses nothing, yet the same run stays not known, also from a cache whose stages are not believed.
        var third = await LoadDeployments.RunAsync(fixtures.Connection, second, CancellationToken.None);
        await Assert.That(StateOf(fixtures, third, "orders-api/Prod").LastKnown!.RunId).IsEqualTo(Now);
        var cached = await LoadDeployments.RunAsync(fixtures.Connection, second with { Version = 0, Runs = [] }, CancellationToken.None);
        await Assert.That(CurrentOf(fixtures, cached, "orders-api/Prod")).IsNull();

        // A success in the list ends it.
        fixtures.Capture.MapBody = restore;
        var fourth = await LoadDeployments.RunAsync(fixtures.Connection, third, CancellationToken.None);
        await Assert.That(CurrentOf(fixtures, fourth, "orders-api/Prod")).IsEqualTo(Now);
        await Assert.That(fourth.Missed!).IsEmpty();
    }

    [Test]
    [Arguments(14, 0)]
    [Arguments(15, -30)]
    public async Task No_run_was_missed_when_the_list_is_not_full_or_reaches_back_to_the_last_read(int runs, int days)
    {
        using var fixtures = new DefaultFixtures();
        var first = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        FillProdList(fixtures, runs, _later.AddDays(days));

        var second = await LoadDeployments.RunAsync(fixtures.Connection, first, CancellationToken.None);

        await Assert.That(CurrentOf(fixtures, second, "orders-api/Prod")).IsEqualTo(Now);
        // A cache written before the time was kept goes by its newest run.
        var older = await LoadDeployments.RunAsync(fixtures.Connection, first with { ReadUntil = null }, CancellationToken.None);
        await Assert.That(CurrentOf(fixtures, older, "orders-api/Prod")).IsEqualTo(Now);
    }

    [Test]
    [Arguments("deploy")]
    [Arguments("redeploy")]
    public async Task Production_takes_the_name_once_runs_after_the_one_it_ran_were_missed(string action)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var known = await DeploymentActionsTests.StartAsync<ActionForm>(test, page, "orders-api/Prod", action);
        await Assert.That(known.RequiredName).IsNull();
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun!;
        FillProdList(fixtures, runs: 15, from: _later);
        await page.Targets.Lists!.Source.RefreshNowAsync();

        var form = await DeploymentActionsTests.StartAsync<ActionForm>(test, page, "orders-api/Prod", action);
        if (form is RedeployForm redeploy)
        {
            // What it goes back to is for the user to say.
            await Assert.That(redeploy.Source.Selected).IsNull();
            redeploy.Source.Selected = redeploy.Source.Options[0];
        }

        await Assert.That(form.RequiredName).IsEqualTo("Prod");
        await Assert.That(form.IsDestructive).IsTrue();
        await Assert.That(form.Warning!).Contains(action == "deploy"
            ? $"Prod is production. What it runs now is not known (v2.7.1 on {PipelineRunRules.At(page.Targets.Lists.Target("orders-api/Prod")!.LastKnown!.Time)}, later runs not all read), so v2.8.0 may be older."
            : "What Prod runs now is not known: v2.");
        await Assert.That(string.Join('\n', ((DeploymentForm)form).Facts)).Contains("later runs not all read");
        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task A_run_kept_for_a_target_the_profile_no_longer_has_is_given_up()
    {
        using var fixtures = new DefaultFixtures();
        var first = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        Hide(fixtures);
        AnswerById(fixtures);
        // The same run was kept for a target since removed, and for one whose pipelines never ran it.
        var running = new Dictionary<string, int>(first.Running!) { ["orders-api/Gone"] = Now, ["search-indexer/Prod"] = Now };

        var second = await LoadDeployments.RunAsync(fixtures.Connection, first with { Running = running }, CancellationToken.None);

        await Assert.That(second.Running!.ContainsKey("orders-api/Gone")).IsFalse();
        await Assert.That(second.Running["search-indexer/Prod"]).IsEqualTo(9160);
        await Assert.That(CurrentOf(fixtures, second, "orders-api/Prod")).IsEqualTo(Now);
    }

    [Test]
    public async Task A_newer_success_takes_the_place_of_the_run_kept_by_id()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var list = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);

        await Assert.That(LoadDeployments.RunningOf(list, new Dictionary<string, int> { ["orders-api/Prod"] = 9134 }, profile)["orders-api/Prod"]).IsEqualTo(Now);
        // Not while the run it ran could not be read, nor when no success was read.
        var unread = list with { Runs = [.. list.Runs.Select(r => r.Id == Now ? r with { Stages = null, TimelineError = "No answer." } : r)] };
        await Assert.That(LoadDeployments.RunningOf(unread, new Dictionary<string, int> { ["orders-api/Prod"] = Now }, profile)["orders-api/Prod"]).IsEqualTo(Now);
        await Assert.That(LoadDeployments.RunningOf(DeploymentList.Empty, new Dictionary<string, int> { ["orders-api/Prod"] = Now }, profile)["orders-api/Prod"]).IsEqualTo(Now);
    }

    [Test]
    public async Task A_run_read_by_id_does_not_stretch_how_far_back_the_lists_reach()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var list = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        await Assert.That(list.Runs.Single(r => r.Id == Now).IsOutsideTheLists).IsFalse();
        await Assert.That(list.Runs.Single(r => r.Id == 9129).IsOutsideTheLists).IsTrue();
        var day = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset Reach(bool outside)
        {
            var old = list with { Runs = [.. list.Runs.Select(r => r.Id == Now ? r with { QueuedAt = day, IsOutsideTheLists = outside } : r)] };
            return ReleaseAttempts.Coverage(DeploymentRules.StateOfAll(old, profile), profile).Since["Prod"];
        }

        await Assert.That(Reach(outside: true)).IsGreaterThan(day);
        await Assert.That(CoverageOfTarget(list, profile, day)).IsEqualTo(day);
    }

    [Test]
    public async Task What_no_run_read_tells_is_not_known_and_a_deploy_to_production_takes_the_name()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Hide(fixtures, 9119, 9134, 9109, 9112, 9080);
        fixtures.Capture.EmptyList = uri => uri.Contains("tagFilters=Prod", StringComparison.Ordinal);
        using var page = await DeploymentActionsTests.OpenAsync(test);
        await Assert.That(page.Targets.Lists!.Target("orders-api/Prod")!.Current).IsNull();
        await Assert.That(DeploymentPresenter.CurrentLabel(page.Targets.Lists!.Target("orders-api/Prod")!)).IsEqualTo("not known");

        var form = await DeploymentActionsTests.StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");

        await Assert.That(form.RequiredName).IsEqualTo("Prod");
        await Assert.That(form.IsDestructive).IsTrue();
        await Assert.That(form.Warning!).Contains("Prod is production. What it runs now is not known, so v2.8.0 may be older.");
        test.Services.Actions.Cancel();
    }

    // ---- Compared again at Confirm ----

    [Test]
    [Arguments("deploy", true)]
    [Arguments("deploy", false)]
    [Arguments("redeploy", true)]
    [Arguments("redeploy", false)]
    [Arguments("roll-back", true)]
    [Arguments("roll-back", false)]
    public async Task Nothing_is_sent_when_what_runs_there_changed_or_cannot_be_read_again(string action, bool changed)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Hide(fixtures);
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var pipeline = test.Services.Actions;
        var form = await DeploymentActionsTests.StartAsync<ActionForm>(test, page, "orders-api/Prod", action);
        if (action != "roll-back")
        {
            await DeploymentActionsTests.CheckAsync(form);
        }

        else
        {
            await Assert.That(form.Fill("run:9134")).IsTrue();
        }

        pipeline.TypedName = pipeline.PendingRequiredName ?? string.Empty;
        await Assert.That(pipeline.PendingReadyText).IsNull();
        await Assert.That(pipeline.CanConfirm).IsTrue();

        // Someone else's run finished there since, or Azure DevOps answers no more: seen at once, since it is production.
        fixtures.Capture.MapBody = null;
        fixtures.Capture.Status = (_, uri) => !changed && uri.Contains("tagFilters=", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        pipeline.Confirm();

        var outcome = await pipeline.LastRun!;
        await Assert.That(pipeline.LastResult!.Message).StartsWith("Nothing was sent: ");
        await Assert.That(outcome).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(pipeline.LastResult.Message).Contains(changed ? "orders-api · Prod runs v2.7.1 (run 9119) now, not v" : "could not be compared again");
        await Assert.That(DeploymentActionsTests.Sent(fixtures).Where(b => !b.Body.Contains("previewRun", StringComparison.Ordinal))).IsEmpty();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Nothing_is_sent_when_what_is_on_its_way_there_changed(bool added)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        void Queue(bool shown)
        {
            // The hotfix run on its way to Demo is found by the approval it waits for.
            fixtures.Capture.EmptyList = shown ? null : uri => uri.Contains("/_apis/pipelines/approvals?", StringComparison.Ordinal) || uri.Contains("buildIds=9129", StringComparison.Ordinal);
        }

        Queue(!added);
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var form = await DeploymentActionsTests.StartAsync<RedeployForm>(test, page, "orders-api/Demo", "redeploy");
        await DeploymentActionsTests.CheckAsync(form);
        Queue(added);
        test.Time.Advance(TimeSpan.FromMinutes(2));

        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun!).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(test.Services.Actions.LastResult!.Message).Contains(added
            ? "orders-api · Demo has v2.7.2 queued (run 9129) since"
            : "v2.7.2 (run 9129) is not on its way to orders-api · Demo any more");
        await Assert.That(DeploymentActionsTests.Sent(fixtures).Where(b => !b.Body.Contains("previewRun", StringComparison.Ordinal))).IsEmpty();
    }

    [Test]
    [Arguments("orders-api/Prod", 14)]
    [Arguments("orders-api/Demo", 0)]
    public async Task Confirm_reads_the_targets_again_for_production_and_elsewhere_only_after_a_minute(string key, int requests)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var form = await DeploymentActionsTests.StartAsync<RedeployForm>(test, page, key, "redeploy");
        await DeploymentActionsTests.CheckAsync(form);
        var before = fixtures.Capture.Sent.Count;

        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun!).IsEqualTo(ActionOutcome.Sent);
        var read = fixtures.Capture.Sent.Skip(before).TakeWhile(r => r.Method == "GET").Count();
        await Assert.That(read).IsEqualTo(requests);
    }

    [Test]
    public async Task A_rerun_is_compared_again_at_confirm()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        Hide(fixtures, 9118);
        // A page keeps the targets read, so the dialog's read is under a minute old at Confirm.
        using var page = DeploymentLists.Acquire(test.Services.Connection.Primary!, test.Services.Sync);
        using var tab = new PipelineRunItemTab(9125, test.Services.Connection.Primary!, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var pipeline = test.Services.Actions;

        // The same as when it opened: sent.
        async Task<ActionOutcome> ConfirmAsync(Action change)
        {
            await Assert.That(tab.StartAction("rerun-failed")).IsTrue();
            await tab.Detail.WhenPreparedAsync();
            await pipeline.WhenConfirmingAsync();
            pipeline.TypedName = pipeline.PendingRequiredName ?? string.Empty;
            change();
            pipeline.Confirm();
            return await pipeline.LastRun!;
        }

        // Production: read right then, however lately the targets were read.
        var refused = await ConfirmAsync(() => fixtures.Capture.MapBody = null);
        await Assert.That(refused).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(pipeline.LastResult!.Message).StartsWith("Nothing was sent: what this run would replace changed since the dialog opened (web · Prod runs ");
        var unread = await ConfirmAsync(() =>
        {
            fixtures.Capture.Status = (_, uri) => uri.Contains("tagFilters=", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
            test.Time.Advance(TimeSpan.FromMinutes(2));
        });
        await Assert.That(unread).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(fixtures.Capture.Sent.Count(r => r.Method == "PATCH")).IsEqualTo(0);

        fixtures.Capture.Status = null;
        await Assert.That(await ConfirmAsync(() => test.Time.Advance(TimeSpan.FromMinutes(2)))).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Capture.Sent.Count(r => r.Method == "PATCH")).IsEqualTo(1);
    }

    [Test]
    public async Task An_approval_is_compared_again_at_confirm_and_a_rejection_is_not()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Hide(fixtures);
        using var tab = new ApprovalItemTab(_a115, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var shown = tab.Detail.Selected!.Snapshot!;
        var source = test.Services.DeployTargets;

        // The same as shown: nothing to say.
        await source.RequireSameAsync(fixtures.Connection, shown, CancellationToken.None);

        // Production: read right then, however lately the targets were read.
        fixtures.Capture.MapBody = null;
        var approve = ApproveDeployment.Create(fixtures.Connection, shown, null, source);
        var changed = await Assert.That(() => approve.Send(CancellationToken.None)).Throws<ActionNotSentException>();
        await Assert.That(changed!.Message).StartsWith("Nothing was sent: what runs where it deploys changed since the dialog opened. Another run of v2.7.1 (run 9119) was deployed to orders-api · Prod");

        fixtures.Capture.Status = (_, uri) => uri.Contains("tagFilters=", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        test.Time.Advance(TimeSpan.FromMinutes(2));
        var unread = await Assert.That(() => approve.Send(CancellationToken.None)).Throws<ActionNotSentException>();
        await Assert.That(unread!.Message).Contains("could not be read again");
        fixtures.Capture.Status = null;
        await Assert.That(() => source.RequireSameAsync(fixtures.Connection, shown with { Id = Guid.NewGuid() }, CancellationToken.None)).Throws<ActionNotSentException>();
        await Assert.That(fixtures.Capture.Sent.Count(r => r.Method == "PATCH")).IsEqualTo(0);

        // The pane's own Approve compares; Reject starts nothing, so it does not.
        fixtures.Capture.Status = (method, uri) => method == "GET" && uri.Contains("tagFilters=", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        await RejectDeployment.Create(fixtures.Connection, shown, null).Send(CancellationToken.None);
        await Assert.That(fixtures.Capture.Sent.Count(r => r.Method == "PATCH")).IsEqualTo(1);
    }

    [Test]
    public async Task The_panes_approve_compares_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await Assert.That(tab.StartAction("approve-deployment")).IsTrue();
        await test.Services.Actions.WhenConfirmingAsync();
        fixtures.Capture.Status = (_, uri) => uri.Contains("tagFilters=", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        test.Time.Advance(TimeSpan.FromMinutes(2));

        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun!).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(fixtures.Capture.Sent.Count(r => r.Method == "PATCH")).IsEqualTo(0);
    }

    // ---- When an approval's targets count as read ----

    [Test]
    public async Task Targets_read_before_an_approval_came_are_read_again_before_it_is_guarded()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(_a115, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        using var targets = DeploymentApprovalTargets.For(fixtures.Connection, test.Services.Sync, test.Services.Settings)!;
        targets.IsNeeded = true;
        await targets.WhenReadAsync();
        var lists = DeploymentLists.Peek(fixtures.Connection)!;
        var parked = await lists.Source.ParkedAsync(0);
        var before = fixtures.Requests.Count;

        var late = tab.Detail.Selected!.Snapshot! with { Id = Guid.NewGuid() };
        var judged = ApprovalRules.WithTargets(late, targets);
        await Assert.That(judged.Guard).IsNull();
        await Assert.That(judged.Details).IsEqualTo(ApprovalReadState.Reading);
        await Assert.That(ApproveDeployment.Check(judged).CanRun).IsFalse();

        // Read at once, not at the next poll; then it is guarded.
        await lists.Source.ParkedAsync(parked.Number);
        await Assert.That(fixtures.Requests.Count).IsGreaterThan(before);
        judged = ApprovalRules.WithTargets(late, targets);
        await Assert.That(judged.Guard!.NameOf).IsEqualTo("stage");
        await Assert.That(judged.Details).IsEqualTo(ApprovalReadState.Read);
    }

    [Test]
    public async Task A_finished_approval_opened_beside_does_not_wait_for_the_targets()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => uri.Contains("tagFilters=", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        using var tab = new ApprovalItemTab(_a125, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        var row = tab.Detail.Selected!;
        await Assert.That(row.Snapshot!.TargetsNotRead).IsFalse();

        // Its badge while the targets are being read: a pending one waits for them.
        foreach (var (status, badge) in new[] { (ApproverStatus.Rejected, "Only see"), (ApproverStatus.Pending, "Reading…") })
        {
            var read = row.Snapshot with { Status = status, Details = ApprovalReadState.Read, CanAnswer = true, IAmBlocked = false, MyAnswer = null };
            row.Update(ApprovalRules.WithTargets(read, new NeverRead()), test.Time.GetUtcNow());
            await Assert.That(row.PermissionText).IsEqualTo(badge);
        }
    }

    // ---- Two production environments ----

    [Test]
    public async Task Two_production_environments_take_both_names()
    {
        await Assert.That(TypedNames.For(["Prod-EU", "Prod-US", "prod-eu"])).IsEqualTo(new TypedNames("Prod-EU and Prod-US", TypedNames.Several));
        await Assert.That(TypedNames.For(["Prod"])).IsEqualTo(new TypedNames("Prod", "environment"));
        await Assert.That(TypedNames.For([])).IsNull();
        await Assert.That(TypedNames.Ask(TypedNames.Several, "Prod-EU and Prod-US", "Roll back")).IsEqualTo("Type it exactly as written, Prod-EU and Prod-US, to enable Roll back.");

        // Demo is a second production environment here: a rerun, a roll back and a deploy that reach both.
        using var fixtures = new DefaultFixtures(profile: p => p with
        {
            Environments = [.. p.EnvironmentList.Select(e => e.Name == "Demo" ? e with { Production = true } : e)],
        });
        using var test = fixtures.Services();
        var pipeline = test.Services.Actions;
        var run = (await LoadPipelineRuns.RunAsync(fixtures.Connection, null, fixtures.Time, CancellationToken.None)).Runs.Single(r => r.Id == 9125);
        RunDeploy To(string environment) => new($"web · {environment}", environment, true, "v2 (run 2)", "v1", RunDeployAge.Older);
        var rerun = RerunFailedJobs.Create(fixtures.Connection, run, null, new RunDeploys.Read([To("Prod"), To("Demo")]));
        await Assert.That((rerun.RequiredName, rerun.RequiredNameOf)).IsEqualTo(("Prod and Demo", "environments"));

        using var page = new DeploymentsViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        var back = await DeploymentActionsTests.StartAsync<RollBackForm>(test, page, "web/Test", "roll-back");
        await Assert.That(back.Fill("run:9105")).IsTrue();
        await Assert.That((back.RequiredName, back.RequiredNameOf)).IsEqualTo(("Prod and Demo", "environments"));
        await Assert.That(pipeline.PendingReadyText).IsEqualTo("Type it exactly as written, Prod and Demo, to enable Roll back.");
        pipeline.TypedName = "Prod";
        await Assert.That(pipeline.CanConfirm).IsFalse();
        pipeline.TypedName = "Prod and Demo";
        await Assert.That(pipeline.CanConfirm).IsTrue();
        pipeline.Cancel();
        await pipeline.LastRun!;

        var deploy = await DeploymentActionsTests.StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");
        await Assert.That(deploy.Fill("version:v2.6.1") || deploy.Fill("version:v2.6.0")).IsTrue();
        await Assert.That((deploy.RequiredName, deploy.RequiredNameOf)).IsEqualTo(("Prod and Demo", "environments"));
        pipeline.Cancel();
    }

    // ---- No production environment ----

    [Test]
    public async Task A_profile_with_targets_and_no_production_environment_is_warned_about()
    {
        using var fixtures = new DefaultFixtures(profile: p => p with { Environments = [.. p.EnvironmentList.Select(e => e with { Production = false })] });
        using var test = fixtures.Services();

        await Assert.That(new DeploymentTargetPanel(fixtures.Connection, test.Services).Warning!).StartsWith("No environment is marked as production");
        using var marked = new DefaultFixtures();
        await Assert.That(marked.Connection.Profile.NoProductionWarning).IsNull();
        await Assert.That(ConnectionProfile.None.NoProductionWarning).IsNull();
        await Assert.That((marked.Connection.Profile with { Environments = null }).NoProductionWarning).IsNotNull();
    }

    // ---- Requests ----

    [Test]
    [Arguments("refs/pull/4821/merge")]
    [Arguments("refs/heads/topic")]
    public async Task An_unfinished_run_that_goes_nowhere_known_costs_its_timeline_while_it_runs_and_nothing_after(string branch)
    {
        using var fixtures = new DefaultFixtures();
        var isRunning = true;
        fixtures.Capture.MapBody = (uri, text) => isRunning && uri.Contains("statusFilter=", StringComparison.Ordinal) ? With(text, 9777, branch, "8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3", []) : text;
        // Its stages are pending, as run 9150's.
        fixtures.Capture.MapUri = uri => uri.Replace("builds/9777/", "builds/9150/", StringComparison.Ordinal);
        async Task<(DeploymentList List, int Requests, int Its)> ReadAsync(DeploymentList? previous)
        {
            var before = fixtures.Capture.Sent.Count;
            var list = await LoadDeployments.RunAsync(fixtures.Connection, previous, CancellationToken.None);
            var sent = fixtures.Capture.Sent.Skip(before).ToList();
            return (list, sent.Count, sent.Count(r => r.Uri.Contains("9777", StringComparison.Ordinal) || r.Uri.Contains("9150", StringComparison.Ordinal)));
        }

        var first = await ReadAsync(null);
        await Assert.That(first.List.Runs.Single(r => r.Id == 9777).Stages!.Any(s => s.State == DeployStageState.Queued)).IsTrue();
        await Assert.That((first.Requests, first.Its)).IsEqualTo((32, 1));
        var second = await ReadAsync(first.List);
        await Assert.That((second.Requests, second.Its)).IsEqualTo((15, 1));
        isRunning = false;
        var third = await ReadAsync(second.List);
        await Assert.That((third.Requests, third.Its)).IsEqualTo((14, 0));
    }

    // ---- Helpers ----

    private sealed class NeverRead : IApprovalTargets
    {
        public ApprovalReadState State => ApprovalReadState.Reading;

        public bool TryNewer(Guid approvalId, out NewerRunSnapshot? newer)
        {
            newer = null;
            return false;
        }

        public event EventHandler? Changed
        {
            add { }
            remove { }
        }
    }

    private static int? CurrentOf(DefaultFixtures fixtures, DeploymentList list, string key) => StateOf(fixtures, list, key).Current?.RunId;

    private static TargetDeployments StateOf(DefaultFixtures fixtures, DeploymentList list, string key) =>
        DeploymentRules.StateOfAll(list, fixtures.Connection.Profile).Single(t => t.Key == key);

    // The Prod list answers these later runs alone, which deploy nothing the targets count; the run kept is read by id.
    private static void FillProdList(DefaultFixtures fixtures, int runs, DateTimeOffset from)
    {
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("tagFilters=Prod", StringComparison.Ordinal)
            ? new JsonObject
            {
                ["value"] = new JsonArray([.. Enumerable.Range(0, runs).Select(i => new JsonObject
                {
                    ["id"] = 9900 - i,
                    ["definition"] = new JsonObject { ["id"] = 51 },
                    ["status"] = "completed",
                    ["queueTime"] = from.AddHours(runs - i).ToString("O"),
                    ["templateParameters"] = new JsonObject { ["deployApi"] = "false" },
                })]),
            }.ToJsonString()
            : text;
    }

    // How far back orders-api's Prod alone would reach with its current run queued on a day and found by a list.
    private static DateTimeOffset CoverageOfTarget(DeploymentList list, ConnectionProfile profile, DateTimeOffset day)
    {
        var old = list with { Runs = [.. list.Runs.Where(r => r.Id == Now).Select(r => r with { QueuedAt = day })] };
        var target = profile.Target("orders-api/Prod")!;
        var alone = profile with { Deployments = profile.Deployments! with { Targets = [target] } };
        return ReleaseAttempts.Coverage([DeploymentRules.StateOf(target, old, alone)], alone).Since["Prod"];
    }

    // The lists answer without these runs: later ones pushed them out, or they have not finished yet.
    internal static void Hide(DefaultFixtures fixtures, params int[] ids)
    {
        int[] hidden = ids.Length == 0 ? [Now] : ids;
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("$top=", StringComparison.Ordinal) && uri.Contains("/build/builds?", StringComparison.Ordinal)
            ? Only(text, id => !hidden.Contains(id))
            : text;
    }

    // The fixtures answer one run by id with the list that holds it: only that run of it.
    internal static void AnswerById(DefaultFixtures fixtures)
    {
        var lists = fixtures.Capture.MapBody!;
        fixtures.Capture.MapUri = uri => uri.Replace("buildIds=9119%2C9129", "buildIds=9119", StringComparison.Ordinal);
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("buildIds=9119", StringComparison.Ordinal) ? Only(text, id => id == Now) : lists(uri, text);
    }

    // The list with one more run of the deploy pipeline under way.
    internal static string With(string text, int id, string branch, string commit, JsonObject parameters)
    {
        var root = JsonNode.Parse(text)!.AsObject();
        root["value"]!.AsArray().Add(new JsonObject
        {
            ["id"] = id,
            ["definition"] = new JsonObject { ["id"] = 51 },
            ["status"] = "inProgress",
            ["sourceBranch"] = branch,
            ["sourceVersion"] = commit,
            ["queueTime"] = "2026-12-14T07:00:00Z",
            ["templateParameters"] = parameters.DeepClone(),
        });
        return root.ToJsonString();
    }

    // The run was changed since it was read, so its stages are read again.
    internal static string Changed(string text, int id)
    {
        var root = JsonNode.Parse(text)!.AsObject();
        foreach (var run in (root["value"] as JsonArray ?? []).Where(r => (int)r!["id"]! == id))
        {
            run!["lastChangedDate"] = "2026-12-20T08:00:00Z";
        }

        return root.ToJsonString();
    }

    private static string Only(string text, Func<int, bool> keep)
    {
        var root = JsonNode.Parse(text)!.AsObject();
        if (root["value"] is JsonArray runs)
        {
            root["value"] = new JsonArray([.. runs.Where(r => keep((int)r!["id"]!)).Select(r => r!.DeepClone())]);
        }

        return root.ToJsonString();
    }
}
