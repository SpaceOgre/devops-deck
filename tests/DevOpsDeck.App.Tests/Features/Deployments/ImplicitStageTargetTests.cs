using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// A review finding: a deploy target whose pipeline has no stages names Azure DevOps's implicit <c>__default</c> stage
/// ("Stage __default of pipeline 61", "Reruns __default"). The app says "the pipeline's jobs" instead; only the request
/// itself still names the stage (its preview shows what is sent). A target with a real stage is unchanged.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ImplicitStageTargetTests
{
    private static TargetDeployments Target(string stage, RollbackPolicy rollback) => new(
        new DeployTarget("docs-site", "Test", [61], stage, RunTag: "Test"),
        null, [], new NoSuccessRead(), [], null, [], [], ["docs-api/Test"], rollback, 10, []);

    [Test]
    public async Task A_target_of_a_pipeline_without_stages_says_the_pipelines_jobs()
    {
        using var fixtures = new DefaultFixtures();
        var target = Target("__default", RollbackPolicy.RefusedSharedStage);

        await Assert.That(DeploymentPresenter.EmptyLine(target)).IsEqualTo("No run ran the pipeline's jobs in the last 10 runs tagged Test.");
        await Assert.That(DeploymentPresenter.SourceLine(target.Target)).IsEqualTo("The jobs of pipeline 61 (no stages) · runs found by the tag Test");
        await Assert.That(DeploymentPresenter.SharedStageLine(target)).IsEqualTo("Shares the pipeline's jobs with docs-api · Test: a rerun of them deploys both.");
        await Assert.That(DeploymentPresenter.RollbackLine(target)).Contains("another target shares the pipeline's jobs");
        await Assert.That(DeploymentActionRules.RollbackCheck(target).Reason!).StartsWith("docs-site · Test shares the pipeline's jobs with docs-api · Test: ");

        var rollBack = RollBackTarget.Create(fixtures.Connection, target with { Rollback = RollbackPolicy.Allowed }, [], _ => null, () => null, null, () => fixtures.Connection);
        await Assert.That(rollBack.Consequence).StartsWith("Reruns the pipeline's jobs on the earlier run you pick: Test gets that run's artifacts again.");
        await Assert.That(rollBack.SendingMessage).IsEqualTo("Asking Azure DevOps to rerun the jobs…");

        foreach (var text in new[] { DeploymentPresenter.EmptyLine(target), DeploymentPresenter.SourceLine(target.Target), DeploymentPresenter.SharedStageLine(target)!, DeploymentPresenter.RollbackLine(target), rollBack.Consequence })
        {
            await Assert.That(text).DoesNotContain("__default");
        }
    }

    [Test]
    public async Task A_target_with_a_real_stage_still_names_it()
    {
        using var fixtures = new DefaultFixtures();
        var target = Target("deploy_test", RollbackPolicy.RefusedSharedStage);

        await Assert.That(DeploymentPresenter.EmptyLine(target)).IsEqualTo("No run reached deploy_test in the last 10 runs tagged Test.");
        await Assert.That(DeploymentPresenter.SourceLine(target.Target)).IsEqualTo("Stage deploy_test of pipeline 61 · runs found by the tag Test");
        await Assert.That(DeploymentPresenter.SharedStageLine(target)).IsEqualTo("Shares its stage deploy_test with docs-api · Test: a rerun of it deploys both.");
        await Assert.That(RollBackTarget.Create(fixtures.Connection, target with { Rollback = RollbackPolicy.Allowed }, [], _ => null, () => null, null, () => fixtures.Connection).Consequence)
            .StartsWith("Reruns deploy_test, with all its jobs, on the earlier run you pick:");
    }
}
