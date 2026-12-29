using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;
using static DevOpsDeck.App.Tests.Features.Deployments.DeploymentActionsTests;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// What a roll back may reach besides its own target (<see cref="RollBackPlan"/>): a run or stages that are not known count as
/// production, and everything it may reach is compared again before the send.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class RollBackPlanTests
{
    [Test]
    public async Task A_run_that_was_not_read_is_not_a_finished_one_and_may_reach_production()
    {
        using var opened = await Opened.NewAsync();

        var plan = opened.Plan(null);

        await Assert.That(plan.Problem).IsEqualTo("Whether run 9105 has finished is not known: it could not be read. A stage of it can be retried once it has.");
        await Assert.That(plan.Names?.Text).IsEqualTo("Prod");
        await Assert.That(plan.IsOnProduction).IsTrue();
        await Assert.That(plan.Facts).Contains(f => f.StartsWith("Azure DevOps may run the stages after it again, and which those are is not known: the stages of run 9105 could not be read. They may take ", StringComparison.Ordinal)
            && f.Contains("web · Prod, production", StringComparison.Ordinal));
    }

    [Test]
    public async Task Stages_that_are_not_known_count_as_production()
    {
        using var opened = await Opened.NewAsync();
        var read = opened.Run(9105);

        foreach (var (run, why) in new[]
        {
            (read with { Stages = null }, "the stages of run 9105 could not be read"),
            (read with { Stages = [.. read.Stages!.Where(s => s.Identifier != opened.Target.Target.Stage)] }, $"run 9105 shows no stage {opened.Target.Target.Stage}"),
        })
        {
            var plan = opened.Plan(run);
            await Assert.That(plan.Problem!).Contains(why, StringComparison.OrdinalIgnoreCase);
            await Assert.That((plan.Names?.Text, plan.IsOnProduction)).IsEqualTo(("Prod", true));
            await Assert.That(plan.Facts).Contains(f => f.Contains($"which those are is not known: {why}.", StringComparison.Ordinal));
            await Assert.That(plan.Compared.Select(t => t.Key)).Contains("web/Prod");
        }

        // Known to be the last one: nothing after it, and no name.
        var last = opened.Plan(read with { Stages = [read.Stages!.Single(s => s.Identifier == opened.Target.Target.Stage)] });
        await Assert.That(last.Facts).Contains("That run has no stage after it.");
        await Assert.That(last.Names).IsNull();
        await Assert.That(last.Compared.Select(t => t.Key)).IsEquivalentTo(["web/Test"]);
    }

    [Test]
    public async Task A_target_that_shares_the_stage_counts_as_the_target_does()
    {
        using var opened = await Opened.NewAsync();
        var read = opened.Run(9105);
        var alone = read with { Stages = [read.Stages!.Single(s => s.Identifier == opened.Target.Target.Stage)] };

        var plan = opened.Plan(alone, opened.Target with { SharesStageWith = ["web/Prod"] });

        await Assert.That(plan.Names?.Text).IsEqualTo("Prod");
        await Assert.That(plan.Compared.Select(t => t.Key)).IsEquivalentTo(["web/Test", "web/Prod"]);
    }

    /// <summary>The run as it is right before the send: whatever is not as it was shown, or was not read, sends nothing.</summary>
    [Test]
    public async Task The_run_is_read_again_before_the_send()
    {
        using var opened = await Opened.NewAsync();
        var shown = opened.Run(9105);
        var plan = opened.Plan(shown);
        var own = opened.Target.Target.Stage;
        DeployRunSnapshot With(string stage, Func<DeployStageSnapshot, DeployStageSnapshot> change) => shown with { Stages = [.. shown.Stages!.Select(s => s.Identifier == stage ? change(s) : s)] };

        foreach (var (now, says) in new (RunAgain, string?)[]
        {
            (new RunAt(shown), null),
            (new RunAt(With(own, s => s with { Attempt = s.Attempt + 1 })), "run 9105 was run again meanwhile: "),
            (new RunAt(With("deploy_prod", s => s with { Attempt = s.Attempt + 1 })), "run 9105 was run again meanwhile: "),
            (new RunAt(With(own, s => s with { State = DeployStageState.Failed })), "is not as it was shown. Look at it, then start Roll back again."),
            (new RunAt(shown with { Status = RunState.Running }), "run 9105 was run again meanwhile, and has not finished."),
            (new RunAt(shown with { Stages = [.. shown.Stages!.SkipLast(1)] }), "run 9105 does not have the stages any more that were shown."),
            (new RunAt(shown with { Stages = null }), "run 9105 does not have the stages any more that were shown."),
            (new RunNotRead("No answer."), "run 9105 could not be read again just before the send. No answer."),
            (new RunGone(), "Azure DevOps does not have run 9105 any more."),
        })
        {
            var found = await LookAsync(plan, opened.Targets, now);
            await Assert.That(found is null).IsEqualTo(says is null);
            await Assert.That(found ?? string.Empty).Contains(says ?? string.Empty);
        }

        await Assert.That((plan.AttemptBefore, plan.StageAt)).IsEqualTo((shown.Stages!.Single(s => s.Identifier == own).Attempt, shown.Stages!.ToList().FindIndex(s => s.Identifier == own)));
    }

    /// <summary>One list for what is said, compared and shown as started: a target of the stage that this run cannot have deployed is in none.</summary>
    [Test]
    public async Task A_target_that_the_run_did_not_deploy_is_nowhere()
    {
        using var opened = await Opened.NewAsync();
        var target = opened.Target with { SharesStageWith = ["web/Demo", "search-indexer/Prod"] };
        var before = new RollBackPlan(opened.Connection, target, opened.Targets, opened.Run, null);
        await Assert.That(before.Warning!).Contains("web · Demo").And.Contains("search-indexer · Prod");

        var plan = opened.Plan(opened.Run(9105), target);
        await Assert.That(plan.Warning!).StartsWith("web · Demo shares the stage ").And.DoesNotContain("search-indexer");
        await Assert.That(string.Join(' ', plan.Warnings)).DoesNotContain("search-indexer");
        await Assert.That(plan.AlsoReached.Select(a => a.Target.Key)).DoesNotContain("search-indexer/Prod");
        plan.Announce(opened.Run(9105));
        await Assert.That(StartedRuns.For(opened.Connection).Sent.Single().Environments).IsEquivalentTo(["Test", "Demo"]);
    }

    /// <summary>What comes back is the higher version: that is no way back, and it is said of each target by what it runs itself.</summary>
    [Test]
    public async Task What_goes_forward_is_said_of_each_target()
    {
        using var opened = await Opened.NewAsync();
        var prod = opened.Targets.Single(t => t.Key == "orders-api/Prod");
        var back = DeploymentActionRules.RollbackRuns(prod).Single(d => d.RunId == 9109);
        IReadOnlyList<string> Forward(VersionNumber? comes) =>
            [.. new RollBackPlan(opened.Connection, prod, opened.Targets, opened.Run, back with { Version = comes }).Warnings.Where(w => w.Contains("forward", StringComparison.Ordinal))];

        // Prod runs v2.7.1, and Demo v2.7.0.
        await Assert.That(Forward(new(2, 7, 0))).IsEmpty();
        await Assert.That(Forward(null)).IsEmpty();
        await Assert.That(Forward(new(2, 7, 1))).IsEquivalentTo(["orders-api · Demo runs v2.7.0, and v2.7.0 is newer: this may take Demo forward, not back."]);
        await Assert.That(Forward(new(2, 9, 0)).Count).IsEqualTo(2);
        await Assert.That(Forward(new(2, 9, 0))[0]).StartsWith("orders-api · Prod runs v2.7.1, and ").And.EndsWith("this takes Prod forward, not back.");
        await Assert.That(new RollBackPlan(opened.Connection, prod, opened.Targets, opened.Run, back with { Version = new(2, 9, 0) }).Facts).Contains(f => f.Contains("takes Prod forward", StringComparison.Ordinal));
    }

    /// <summary>The menu says it when none of the runs can be used, and offers it while one can.</summary>
    [Test]
    public async Task None_of_the_runs_can_be_used()
    {
        using var opened = await Opened.NewAsync();
        await Assert.That(DeploymentActionRules.RollbackCheck(opened.Target, opened.Run).CanRun).IsTrue();
        await Assert.That(DeploymentActionRules.RollbackCheck(opened.Target, id => id == 9105 ? opened.Run(id) : null).CanRun).IsTrue();
        await Assert.That(DeploymentActionRules.RollbackCheck(opened.Target, _ => null).Reason!).Matches(@"\ANone of the \d+ earlier deployments of web · Test can be gone back to now\. Whether run \d+ has finished is not known");
    }

    /// <summary>What the phone types: the same as the dialog, and what is not known not to be production too.</summary>
    [Test]
    public async Task The_names_that_are_always_typed()
    {
        using var opened = await Opened.NewAsync();
        var read = opened.Run(9105);
        var own = read.Stages!.Single(s => s.Identifier == opened.Target.Target.Stage);
        var other = own with { Identifier = "smoke_test", Name = "Smoke test" };

        await Assert.That(opened.Plan(read).NamesAlways).IsEquivalentTo(["Prod"]);
        await Assert.That(opened.Plan(null).NamesAlways).IsEquivalentTo(["Prod"]);
        await Assert.That(opened.Plan(read with { Stages = null }).NamesAlways).IsEquivalentTo(["Prod"]);
        await Assert.That(opened.Plan(read with { Stages = [own] }).NamesAlways).IsEmpty();

        // A stage before it does not run again; one after it that is no target's may deploy anything.
        await Assert.That(opened.Plan(read with { Stages = [other, own] }).NamesAlways).IsEmpty();
        await Assert.That(opened.Plan(read with { Stages = [own, other] }).NamesAlways).IsEquivalentTo(["Test"]);
        var shared = opened.Plan(read with { Stages = [own] }, opened.Target with { SharesStageWith = ["web/Demo"] });
        await Assert.That(shared.AlsoReached.Select(a => (a.Target.Key, a.IsSure))).IsEquivalentTo([("web/Demo", true)]);
        await Assert.That(opened.Plan(read).AlsoReached.Select(a => (a.Target.Key, a.IsSure))).IsEquivalentTo([("web/Prod", false), ("web/Demo", false)]);
        await Assert.That(new RollBackPlan(opened.Connection, opened.Target, opened.Targets, opened.Run, null).NamesAlways).IsEmpty();
    }

    [Test]
    public async Task What_the_later_stages_deploy_is_compared_again()
    {
        using var opened = await Opened.NewAsync();
        var plan = opened.Plan(opened.Run(9105));
        await Assert.That(plan.Compared.Select(t => t.Key)).IsEquivalentTo(["web/Test", "web/Prod", "web/Demo"]);

        foreach (var (key, message) in new[] { ("web/Test", "what web · Test runs now is"), ("web/Prod", "what web · Prod runs now is"), ("web/Demo", "what web · Demo runs now is"), ("orders-api/Prod", null) })
        {
            var now = opened.Targets.Select(t => t.Key == key ? t with { Now = new NoSuccessRead() } : t).ToList();
            var found = await LookAsync(plan, now);
            await Assert.That(found is null).IsEqualTo(message is null);
            await Assert.That(found ?? string.Empty).Contains(message ?? string.Empty);
        }

        // One whose state was never read cannot be compared: it is said before anything is sent.
        var without = new RollBackPlan(opened.Connection, opened.Target, [opened.Target], opened.Run, opened.Back);
        await Assert.That(without.Problem).IsEqualTo("What web · Prod runs now is not known, and the rollback may reach it too.");
        await Assert.That(await LookAsync(without, opened.Targets)).IsEqualTo($"Nothing was sent: {without.Problem}");
    }

    [Test]
    public async Task The_dialog_sends_nothing_when_a_later_stages_target_changed()
    {
        using var opened = await Opened.NewAsync();
        IReadOnlyList<TargetDeployments> shown = [.. opened.Targets.Select(t => t.Key == "web/Prod" ? t with { Now = new NoSuccessRead() } : t)];
        var form = new RollBackForm(opened.Connection, opened.Target, shown, opened.Run, () => null);
        await Assert.That(form.Fill("run:9105")).IsTrue();

        var stopped = await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionNotSentException>();

        await Assert.That(stopped!.Message).StartsWith("Nothing was sent: web · Prod runs ");
        await Assert.That(Sent(opened.Fixtures)).IsEmpty();
    }

    [Test]
    public async Task The_dialog_sends_nothing_once_the_profile_changed()
    {
        using var opened = await Opened.NewAsync();
        var form = await StartAsync<RollBackForm>(opened.Test, opened.Page, "orders-api/Demo", "roll-back");
        await Assert.That(form.Fill("run:9080")).IsTrue();
        var profile = opened.Connection.Profile;
        await Assert.That(opened.Test.Services.Connection.ApplyProfile(
            profile with { Environments = [.. profile.EnvironmentList.Select(e => e.Name == "Demo" ? e with { Production = true } : e)] }, null)).IsTrue();

        var stopped = await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionNotSentException>();

        await Assert.That(stopped!.Message).IsEqualTo("Nothing was sent: the connection or its profile changed since this was opened. Start Roll back again.");
        await Assert.That(Sent(opened.Fixtures)).IsEmpty();
        opened.Test.Services.Actions.Cancel();
    }

    [Test]
    public async Task The_dialog_sends_nothing_when_a_colleague_ran_the_stage_again()
    {
        using var opened = await Opened.NewAsync();
        var held = opened.Run(9105);
        var before = held with { Stages = [.. held.Stages!.Select(s => s with { Attempt = s.Attempt + 1 })] };
        var form = new RollBackForm(opened.Connection, opened.Target, opened.Targets, _ => before, () => null);
        await Assert.That(form.Fill("run:9105")).IsTrue();

        var stopped = await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionNotSentException>();

        await Assert.That(stopped!.Message).StartsWith("Nothing was sent: run 9105 was run again meanwhile: ");
        await Assert.That(Sent(opened.Fixtures)).IsEmpty();
    }

    // The run is as it was shown, unless told.
    private static async Task<string?> LookAsync(RollBackPlan plan, IReadOnlyList<TargetDeployments> now, RunAgain? again = null) =>
        await DeployLastLook.RunAsync(plan, new Reads(plan.Connection, now, again ?? new RunAt(plan.RunRead!)), CancellationToken.None) switch
        {
            NothingChanged => null,
            SomethingChanged changed => changed.Message,
        };

    private sealed class Reads(ActiveConnection connection, IReadOnlyList<TargetDeployments> now, RunAgain again) : IDeploymentReads
    {
        public ActiveConnection? Connection => connection;

        public Task<TargetsAgain> TargetsAsync(bool readNow, CancellationToken cancellationToken) => Task.FromResult<TargetsAgain>(new TargetsRead(now));

        public Task<RunAgain> RunAsync(int run, CancellationToken cancellationToken) => Task.FromResult(again);

        public Task<BranchAgain> BranchAsync(string branch, CancellationToken cancellationToken) => throw new InvalidOperationException("A roll back has no branch.");

        public Task<TagAgain> TagAsync(string tag, CancellationToken cancellationToken) => throw new InvalidOperationException("A roll back has no tag.");
    }

    /// <summary>web's Test, and run 9105 to go back to: its stages deploy Test, then Prod, then Demo.</summary>
    private sealed class Opened(DefaultFixtures fixtures, TestServices test, DeploymentsViewModel page) : IDisposable
    {
        public static async Task<Opened> NewAsync()
        {
            var fixtures = new DefaultFixtures();
            var test = fixtures.Services();
            return new Opened(fixtures, test, await OpenAsync(test));
        }

        public DefaultFixtures Fixtures => fixtures;

        public TestServices Test => test;

        public DeploymentsViewModel Page => page;

        public ActiveConnection Connection { get; } = test.Services.Connection.Primary!;

        public IReadOnlyList<TargetDeployments> Targets { get; } = page.Targets.Lists!.Targets;

        public TargetDeployments Target => Targets.Single(t => t.Key == "web/Test");

        public Deployment Back => DeploymentActionRules.RollbackRuns(Target).Single(d => d.RunId == 9105);

        public DeployRunSnapshot Run(int id) => page.Targets.Lists!.Value!.Runs.Single(r => r.Id == id);

        public RollBackPlan Plan(DeployRunSnapshot? read, TargetDeployments? target = null) => new(Connection, target ?? Target, Targets, _ => read, Back);

        public void Dispose()
        {
            page.Dispose();
            test.Dispose();
            fixtures.Dispose();
        }
    }
}
