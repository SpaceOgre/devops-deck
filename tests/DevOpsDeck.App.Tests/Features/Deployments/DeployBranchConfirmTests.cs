using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;
using static DevOpsDeck.App.Tests.Features.Deployments.DeployFromBranchTests;
using static DevOpsDeck.App.Tests.Features.Deployments.DeploymentActionsTests;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// A chosen branch at Confirm, with everything that is compared again there: what runs on its environments is read first, the
/// branch last, and what the dialog says of a target whose run is not known, deleted or one of several production ones.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DeployBranchConfirmTests
{
    [Test]
    [Arguments("Prod", 14)]
    [Arguments("Demo", 0)]
    public async Task The_branch_is_read_last_before_the_send_after_what_runs_there(string environment, int targets)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, Mode("branch", ["Test", environment]));
        await ReadyAsync(test, page);
        var before = fixtures.Capture.Sent.Count;

        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun!).IsEqualTo(ActionOutcome.Sent);
        var sent = fixtures.Capture.Sent.Skip(before).ToList();
        var send = sent.FindIndex(r => r.Method == "POST");
        await Assert.That(send).IsEqualTo(targets + 1);
        await Assert.That(sent[send - 1].Uri).Contains("/refs?filter=heads%2Fmain&");
        await Assert.That(sent.Take(send - 1).Any(r => r.Uri.Contains("/refs?", StringComparison.Ordinal))).IsFalse();
        await Assert.That(Sent(fixtures)[^1].Body).Contains($"\"version\":\"{Main}\"");
    }

    [Test]
    public async Task A_branch_that_moves_while_what_runs_there_is_read_is_not_sent()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, Mode("branch", ["Test", "Prod"]));
        await ReadyAsync(test, page);
        var (asked, answer) = (Signal(), Signal());
        fixtures.Capture.Hold = uri =>
        {
            if (!uri.Contains("tagFilters=", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            asked.TrySetResult();
            return answer.Task;
        };

        test.Services.Actions.Confirm();
        await asked.Task.WaitAsync(TimeSpan.FromMinutes(1));
        MoveMain(fixtures);
        answer.SetResult();

        await AssertNotSentAsync(fixtures, test, "Nothing was sent: main has moved since the dry run, from 5d1e7a2 to 8a0b1c2.");
    }

    [Test]
    public async Task A_profile_applied_while_what_runs_there_is_read_sends_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, Mode("branch", ["Test", "Prod"]));
        var connection = test.Services.Connection.Primary!;
        var now = connection;
        var target = page.Targets.Lists!.Target("orders-api/Test")!;
        using var form = new DeployForm(connection, target, page.Targets.Lists.Targets, [], () => null, () => now);
        await form.WhenCheckedAsync();
        await CheckAsync(form);
        fixtures.Capture.MapBody = (uri, text) =>
        {
            now = uri.Contains("tagFilters=", StringComparison.Ordinal) ? null : now;
            return text;
        };

        var stopped = await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionNotSentException>();

        await Assert.That(stopped!.Message).StartsWith("Nothing was sent: the connection or its profile changed");
        await Assert.That(now).IsNull();
        await Assert.That(Sent(fixtures).Single().Body).Contains("previewRun");
    }

    [Test]
    [Arguments("runs", "orders-api · Prod runs v2.7.1 (run 9119) now, not v")]
    [Arguments("on its way", "orders-api · Prod has v2.7.2 waiting for approval (run 9129) since")]
    [Arguments("unread", "whether run 9119 deployed orders-api · Prod is not known, its stages could not be read")]
    [Arguments("refused", "what runs there now could not be compared again")]
    public async Task A_branch_is_not_sent_when_what_runs_there_changed(string change, string said)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        if (change == "on its way")
        {
            // The hotfix waiting at Prod is found by the approval it waits for.
            fixtures.Capture.EmptyList = uri => uri.Contains("/_apis/pipelines/approvals?", StringComparison.Ordinal) || uri.Contains("buildIds=9129", StringComparison.Ordinal);
        }

        if (change == "runs")
        {
            DeployConfirmTests.Hide(fixtures);
        }

        using var page = await OpenAsync(test, Mode("branch", ["Test", "Prod"]));
        var form = await ReadyAsync(test, page);
        fixtures.Capture.EmptyList = null;
        fixtures.Capture.MapBody = null;
        switch (change)
        {
            case "unread":
                // It changed since it was read (a rerun ended), so its stages are asked for again, and refused.
                fixtures.Capture.MapBody = (uri, text) => uri.Contains("/build/builds?", StringComparison.Ordinal) ? DeployConfirmTests.Changed(text, DeployConfirmTests.Now) : text;
                fixtures.Capture.Status = (_, uri) => uri.Contains("builds/9119/timeline", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
                break;
            case "refused":
                fixtures.Capture.Status = (_, uri) => uri.Contains("tagFilters=", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
                break;
        }

        var before = fixtures.Capture.Sent.Count;
        test.Services.Actions.Confirm();

        await AssertNotSentAsync(fixtures, test, "Nothing was sent: ");
        await Assert.That(test.Services.Actions.LastResult!.Message).Contains(said);
        await Assert.That(form.State).IsEqualTo(DryRunState.NotChecked);
        await Assert.That(fixtures.Capture.Sent.Skip(before).Any(r => r.Uri.Contains("/refs?filter=heads", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    [Arguments(true, "main @ 5d1e7a2 (run 9777) may go to orders-api · Demo since")]
    [Arguments(false, "main @ 5d1e7a2 (run 9777) does not go to orders-api · Demo any more")]
    public async Task A_run_that_only_may_go_there_is_said_to(bool added, string said)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var isShown = !added;
        // Queued elsewhere from main: both modes fit it, and only one of them names Demo. Its stages are pending, as run 9150's.
        fixtures.Capture.MapBody = (uri, text) => isShown && uri.Contains("statusFilter=", StringComparison.Ordinal)
            ? DeployConfirmTests.With(text, 9777, "refs/heads/main", Main, new() { ["environment"] = "Trial" })
            : text;
        fixtures.Capture.MapUri = uri => uri.Replace("builds/9777/", "builds/9150/", StringComparison.Ordinal);
        using var page = await OpenAsync(test, p =>
        {
            var one = Mode("branch", ["Test", "Demo"])(p);
            var deploy = one.Deployments!.Deploy!;
            return one with { Deployments = one.Deployments with { Deploy = deploy with { Modes = [deploy.Modes![0], deploy.Modes[0] with { Name = "Test only", Environments = ["Test"] }] } } };
        });
        await ReadyAsync(test, page);
        isShown = added;
        test.Time.Advance(TimeSpan.FromMinutes(2));

        test.Services.Actions.Confirm();

        await AssertNotSentAsync(fixtures, test, "Nothing was sent: ");
        await Assert.That(test.Services.Actions.LastResult!.Message).Contains(said);
    }

    [Test]
    public async Task What_the_dialog_says_of_a_branch_follows_what_is_known_there()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        // Demo is a second production environment here.
        using var page = await OpenAsync(test, p => Mode("branch", ["Test", "Prod", "Demo"])(p with
        {
            Environments = [.. p.EnvironmentList.Select(e => e.Name == "Demo" ? e with { Production = true } : e)],
        }));
        var lists = page.Targets.Lists!;
        var prod = lists.Target("orders-api/Prod")!;
        async Task<DeployForm> OpenWith(TargetDeployments changed)
        {
            var form = new DeployForm(test.Services.Connection.Primary!, lists.Target("orders-api/Test")!, [.. lists.Targets.Select(t => t.Key == changed.Key ? changed : t)], [], () => null);
            await form.WhenCheckedAsync();
            return form;
        }

        // Runs were missed since: not known, with what it ran before.
        using var missed = await OpenWith(prod with { Now = new NotKnownRunsMissed(prod.Current!) });
        await Assert.That((missed.RequiredName, missed.RequiredNameOf)).IsEqualTo(("Prod and Demo", TypedNames.Several));
        await Assert.That(missed.Warning!).StartsWith(
            $"Prod is production. What it runs now is not known (v2.7.1 on {PipelineRunRules.At(prod.Current!.Time)}, later runs not all read), so the branch main may be older.");

        // Its run was deleted: said, and still compared by its branch and commit.
        using var deleted = await OpenWith(prod with
        {
            Now = new RunsThere(prod.Current! with { IsRunDeleted = true, Version = null, Label = "main @ 5d1e7a2", SourceRef = "refs/heads/main", Commit = Main }),
        });
        await Assert.That(deleted.Warning!).StartsWith(
            "Prod is production. It runs this same commit of main already: main @ 5d1e7a2 (run 9119, the run is no longer in Azure DevOps).");
        await Assert.That(deleted.RequiredName).IsEqualTo("Prod and Demo");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task What_production_runs_not_being_known_takes_the_name_also_with_nothing_to_choose(bool isMissed)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, Mode("refs/heads/main", ["Test", "Prod"]));
        var connection = test.Services.Connection.Primary!;
        var targets = page.Targets.Lists!.Targets;
        var now = isMissed ? $"not known (v2.7.1 on {PipelineRunRules.At(targets.Single(t => t.Key == "orders-api/Prod").Current!.Time)}, later runs not all read)" : "not known";
        TargetDeployments[] unknown = [.. targets.Select(t => t.Environment!.Production ? t with { Now = isMissed ? new NotKnownRunsMissed(targets.Single(o => o.Key == "orders-api/Prod").Current!) : new NoSuccessRead() } : t)];
        DeployForm Fixed(IReadOnlyList<TargetDeployments> on) => new(connection, on.Single(t => t.Key == "orders-api/Test"), on, [], () => null);
        AppDeployForm Own(IReadOnlyList<TargetDeployments> on) =>
            new(connection, on.Single(t => t.Key == "search-indexer/Test"), connection.Profile.Deployments!.AppDeploys!.Single(a => a.App == "search-indexer"), on, () => null);

        // Known: the profile chose what is deployed, so no name.
        using var known = Fixed(targets);
        foreach (var form in new QueuedRunForm[] { known, Own(targets) })
        {
            await Assert.That((form.RequiredName, form.IsDestructive, form.ConfirmsOnEnter)).IsEqualTo((null, false, false));
        }

        using var ownRef = Fixed(unknown);
        foreach (var (form, what) in new (QueuedRunForm, string)[] { (ownRef, "refs/heads/main"), (Own(unknown), "what the pipeline's default branch has") })
        {
            await Assert.That((form.RequiredName, form.RequiredNameOf, form.IsDestructive)).IsEqualTo(("Prod", "environment", true));
            await Assert.That(form.Warning!).StartsWith($"Prod is production. What it runs now is {now}, so {what} may be older.");
        }
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The dialog open, its dry run passed and the name typed.
    private static async Task<DeployForm> ReadyAsync(TestServices test, DeploymentsViewModel page)
    {
        var pipeline = test.Services.Actions;
        var form = await TrialAsync(test, page);
        await CheckAsync(form);
        pipeline.TypedName = pipeline.PendingRequiredName ?? string.Empty;
        await Assert.That(pipeline.CanConfirm).IsTrue();
        return form;
    }

    private static async Task AssertNotSentAsync(DefaultFixtures fixtures, TestServices test, string message)
    {
        await Assert.That(await test.Services.Actions.LastRun!).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith(message);
        await Assert.That(Sent(fixtures).Where(b => !b.Body.Contains("previewRun", StringComparison.Ordinal))).IsEmpty();
    }
}
