using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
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
            await Assert.That(plan.Problem).IsNull();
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

    private static async Task<string?> LookAsync(DeploymentPlan plan, IReadOnlyList<TargetDeployments> now) =>
        await DeployLastLook.RunAsync(plan, new Reads(plan.Connection, now), CancellationToken.None) switch
        {
            NothingChanged => null,
            SomethingChanged changed => changed.Message,
        };

    private sealed class Reads(ActiveConnection connection, IReadOnlyList<TargetDeployments> now) : IDeploymentReads
    {
        public ActiveConnection? Connection => connection;

        public Task<TargetsAgain> TargetsAsync(bool readNow, CancellationToken cancellationToken) => Task.FromResult<TargetsAgain>(new TargetsRead(now));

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
