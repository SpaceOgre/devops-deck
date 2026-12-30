using System.Text.Json;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// A deployment worked out from choices alone (<see cref="DeploymentPlan"/>), as an app without the desktop's dialogs does it:
/// the same words, checks and body as the dialog with the same choices.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DeployPlanTests
{
    [Test]
    public async Task A_plan_says_checks_and_sends_what_the_dialog_does()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var connection = test.Services.Connection.Primary!;
        var targets = page.Targets.Lists!.Targets;
        var versions = DeploymentActionRules.Versions([], targets);

        foreach (var version in versions)
        {
            var target = targets.Single(t => t.Key == "orders-api/Test");
            using var form = new DeployForm(connection, target, targets, versions, () => null);
            await Assert.That(form.Fill($"version:{version.Name}")).IsTrue();
            var plan = Version(connection, targets, version.Name);

            await Assert.That((plan.Subject, plan.Problem, plan.Warning, plan.IsDestructive)).IsEqualTo((form.Subject, form.Problem, form.Warning, form.IsDestructive));
            await Assert.That((plan.Names?.Text, plan.IsOnProduction)).IsEqualTo((form.RequiredName, !form.ConfirmsOnEnter));
            await Assert.That(plan.Facts).IsEquivalentTo(form.Facts);
            await Assert.That(Text(plan.Body!)).IsEqualTo(Text(form.Body!));
        }
    }

    [Test]
    public async Task Nothing_chosen_has_a_problem_and_no_body()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var connection = test.Services.Connection.Primary!;
        var targets = page.Targets.Lists!.Targets;
        var target = targets.Single(t => t.Key == "orders-api/Test");
        var mode = DeploymentActionRules.Modes(connection.Profile.Deployments!.Deploy!, "Test")[0];

        foreach (var (plan, problem) in new (QueuedRunPlan, string)[]
        {
            (new DeployPlan(connection, target, targets, [], null, new DeployChoice.None(), []), "Pick the mode."),
            (new DeployPlan(connection, target, targets, [], mode, new DeployChoice.None(), []), "Pick the version to deploy."),
            (new RedeployPlan(connection, target, _ => null, null, []), "Pick the run to deploy again."),
        })
        {
            await Assert.That(plan.Problem).IsEqualTo(problem);
            await Assert.That(plan.Body).IsNull();
        }

        await Assert.That(new RollBackPlan(connection, target, targets, _ => null, null).Problem).IsEqualTo("Pick the run to go back to: Roll back has no default.");
    }

    [Test]
    public async Task A_choice_the_mode_does_not_offer_is_a_problem_and_never_its_own_ref()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var connection = test.Services.Connection.Primary!;
        var targets = page.Targets.Lists!.Targets;
        var target = targets.Single(t => t.Key == "orders-api/Test");
        var deploy = connection.Profile.Deployments!.Deploy!;
        var mode = DeploymentActionRules.Modes(deploy, "Test")[0] with { Name = "Trial", Branches = ["main"] };
        var version = new DeployChoice.OfVersion(new DeployVersion("v2.8.0", new VersionNumber(2, 8, 0)));
        var branch = new DeployChoice.OfBranch(new DeployBranch("main", DeployFromBranchTests.Main), null, null);
        const string NoVersion = "The mode Trial does not deploy a version you pick, so v2.8.0 cannot be deployed with it.";
        const string NoBranch = "The mode Trial does not deploy a branch you pick, so main cannot be deployed with it.";

        foreach (var (from, choice, problem) in new (string, DeployChoice, string?)[]
        {
            ("refs/heads/main", version, NoVersion),
            ("refs/heads/main", branch, NoBranch),
            ("refs/heads/main", new DeployChoice.None(), null),
            ("branch", version, NoVersion),
            ("branch", branch, null),
            ("tag", version, null),
            ("tag", branch, NoBranch),
            ("any", version, null),
            ("any", branch, null),
        })
        {
            var chosen = mode with { Ref = from };
            var plan = new DeployPlan(connection, target, targets, [], chosen, choice, DeploymentActionRules.PartsOf(deploy, chosen, target.Target, new Dictionary<string, bool>()));
            await Assert.That(plan.Problem).IsEqualTo(problem);
            await Assert.That(plan.Body is null).IsEqualTo(problem is not null);
        }
    }

    /// <summary>
    /// A mode that always deploys one branch: the desktop sends the ref alone, as it always has, and a plan with the commit that was shown
    /// (the phone's) sends that too. No other branch goes with it, and no other mode takes such a choice.
    /// </summary>
    [Test]
    public async Task A_modes_own_branch_goes_as_before_and_with_its_commit_where_that_was_shown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var connection = test.Services.Connection.Primary!;
        var targets = page.Targets.Lists!.Targets;
        var target = targets.Single(t => t.Key == "orders-api/Test");
        var mode = new DeployMode("Nightly", "refs/heads/main", new Dictionary<string, string> { ["environment"] = "Trial" }, ["Test"]);
        DeployPlan Plan(DeployMode of, DeployChoice choice) =>
            new(connection, target, targets, [], of, choice, DeploymentActionRules.PartsOf(connection.Profile.Deployments!.Deploy!, of, target.Target, new Dictionary<string, bool>()));
        const string Rest = "\"templateParameters\":{\"environment\":\"Trial\",\"deployApi\":\"true\",\"deployWeb\":\"true\",\"includeDocs\":\"false\"}}";
        var main = new DeployBranch("main", DeployFromBranchTests.Main);

        await Assert.That(Text(Plan(mode, new DeployChoice.None()).Body!)).IsEqualTo($"{{\"resources\":{{\"repositories\":{{\"self\":{{\"refName\":\"refs/heads/main\"}}}}}},{Rest}");
        await Assert.That(Text(Plan(mode, new DeployChoice.OfModesBranch(main)).Body!)).IsEqualTo(
            $"{{\"resources\":{{\"repositories\":{{\"self\":{{\"refName\":\"refs/heads/main\",\"version\":\"{DeployFromBranchTests.Main}\"}}}}}},{Rest}");

        foreach (var (of, branch) in new[]
        {
            (mode, main with { Name = "Main" }),
            (mode, main with { Name = "release/2.8" }),
            (mode with { Ref = "refs/heads/release/2.8" }, main),
            (mode with { Ref = "refs/tags/main" }, main),
            (mode with { Ref = "branch", Branches = ["main"] }, main),
            (mode with { Ref = "tag" }, main),
        })
        {
            var plan = Plan(of, new DeployChoice.OfModesBranch(branch));
            await Assert.That((plan.Body, plan.Problem is null)).IsEqualTo((null, false));
        }
    }

    [Test]
    public async Task Parts_left_out_are_a_problem_and_not_the_pipelines_defaults()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var connection = test.Services.Connection.Primary!;
        var targets = page.Targets.Lists!.Targets;
        var target = targets.Single(t => t.Key == "orders-api/Test");
        var deploy = connection.Profile.Deployments!.Deploy!;
        var mode = DeploymentActionRules.Modes(deploy, "Test")[0];
        var version = new DeployChoice.OfVersion(new DeployVersion("v2.8.0", new VersionNumber(2, 8, 0)));
        var parts = DeploymentActionRules.PartsOf(deploy, mode, target.Target, new Dictionary<string, bool>());
        var source = DeploymentActionRules.FirstSource(target)!;
        await Assert.That(parts.Count).IsGreaterThan(1);

        foreach (var given in new IReadOnlyList<(DeployPart, bool)>[] { [], [.. parts.Skip(1)], [.. parts.Skip(1), (new DeployPart("other"), true)] })
        {
            foreach (var (plan, problem) in new (QueuedRunPlan, string)[]
            {
                (new DeployPlan(connection, target, targets, [], mode, version, given), $"The parts are not those of the mode {mode.Name}, so what the run would deploy is not known."),
                (new RedeployPlan(connection, target, _ => null, source, given), "The parts are not those the profile's redeploy has, so what the run would deploy is not known."),
            })
            {
                await Assert.That(plan.Problem).IsEqualTo(problem);
                await Assert.That(plan.Body).IsNull();
            }
        }
    }

    [Test]
    public async Task Redeploy_starts_at_what_runs_there_and_at_nothing_while_that_is_not_known()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var target = page.Targets.Lists!.Target("orders-api/Test")!;

        var first = DeploymentActionRules.FirstSource(target)!;
        await Assert.That(DeploymentActionRules.RunsNow(first, target)).IsTrue();
        await Assert.That(DeploymentActionRules.SourceNote(first, target)).IsEqualTo("now on Test");
        await Assert.That(DeploymentActionRules.FirstSource(target with { Now = new NoSuccessRead() })).IsNull();
    }

    /// <summary>The version called <paramref name="name"/> to the environments of the first mode that deploys orders-api's Test, with the parts as they start.</summary>
    internal static DeployPlan Version(ActiveConnection connection, IReadOnlyList<TargetDeployments> targets, string name, IReadOnlyList<DeployVersion>? tags = null)
    {
        var target = targets.Single(t => t.Key == "orders-api/Test");
        var deploy = connection.Profile.Deployments!.Deploy!;
        var mode = DeploymentActionRules.Modes(deploy, target.Target.Environment)[0];
        var versions = DeploymentActionRules.Versions(tags ?? [], targets);
        return new DeployPlan(
            connection,
            target,
            targets,
            versions,
            mode,
            new DeployChoice.OfVersion(versions.Single(v => v.Name == name)),
            DeploymentActionRules.PartsOf(deploy, mode, target.Target, new Dictionary<string, bool>()));
    }

    private static string Text(RunPipelineParameters body) => JsonSerializer.Serialize(body, AdoJsonContext.Default.RunPipelineParameters);
}
