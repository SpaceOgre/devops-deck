using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>What one stage of a run can be asked to run again, what may follow it, and the words for both.</summary>
public class StageRerunRulesTests
{
    private static readonly PipelineRunSnapshot _run = new(
        1, 11, "shop Deploy", "1", RunState.Completed, RunResult.Failed, "refs/tags/v1.0.0", null, null, null, "Robin Sample", "Manual", null, null, null, null, []);

    private static JobSnapshot Job(string name, StageResult result) => new(Guid.NewGuid(), name, 0, StageState.Completed, result, null, null, null, null, []);

    private static StageSnapshot Stage(string name, StageResult result, int order = 1, params JobSnapshot[] jobs) =>
        new(name, name, order, StageState.Completed, result, [.. jobs.Where(j => j.Result == StageResult.Failed).Select(j => new FailedJobSnapshot(j.Name, null))]) { Jobs = jobs.Length == 0 ? null : jobs };

    private static StageCheckSnapshot Stopped(StageCheckOutcome outcome) => new(outcome, "a check", null, null, null, []);

    private static string Of(StageSnapshot stage, RunState state = RunState.Completed) => StageRerunRules.Of(_run with { State = state, Stages = [stage] }, stage.RefName) switch
    {
        StageRerunChoices choices => string.Join(", ", choices.Kinds),
        NoStageRerun no => no.Reason,
    };

    [Test]
    public async Task A_stage_that_ended_can_be_run_again_as_it_ended()
    {
        await Assert.That(Of(Stage("a", StageResult.Failed))).IsEqualTo("FailedJobs, WholeStage");
        await Assert.That(Of(Stage("a", StageResult.Succeeded))).IsEqualTo("WholeStage");
        await Assert.That(Of(Stage("a", StageResult.SucceededWithIssues))).IsEqualTo("WholeStage");
        await Assert.That(Of(Stage("a", StageResult.Canceled))).IsEqualTo("WholeStage");
        await Assert.That(Of(Stage("a", StageResult.Skipped))).IsEqualTo("a was skipped: there is nothing to run again.");
        foreach (var result in new[] { StageResult.None, StageResult.Abandoned, StageResult.Unknown })
        {
            await Assert.That(Of(Stage("a", result))).IsEqualTo("How a ended is not known.");
        }
    }

    [Test]
    public async Task A_stage_a_check_stopped_has_the_one_choice_to_retry_it()
    {
        foreach (var outcome in Enum.GetValues<StageCheckOutcome>())
        {
            await Assert.That(Of(Stage("a", StageResult.Failed) with { StoppedBy = Stopped(outcome) })).IsEqualTo("Retry");
        }
    }

    [Test]
    public async Task Nothing_is_offered_while_the_run_goes_on_for_an_implicit_stage_or_one_that_did_not_finish()
    {
        await Assert.That(Of(Stage("a", StageResult.Failed), RunState.Running)).IsEqualTo("The run has not finished; a stage can be run again once it has.");
        await Assert.That(Of(Stage("__default", StageResult.Failed))).IsEqualTo("This pipeline has no stages.");
        await Assert.That(Of(Stage("a", StageResult.None) with { State = StageState.Pending })).IsEqualTo("a has not finished.");
        await Assert.That(StageRerunRules.Of(_run with { Stages = null }, "a") is NoStageRerun { Reason: "The run's stages are not loaded yet." }).IsTrue();
        await Assert.That(StageRerunRules.Of(_run with { Stages = [] }, "a") is NoStageRerun { Reason: "The run has no such stage." }).IsTrue();
    }

    [Test]
    public async Task The_words_name_few_jobs_and_count_many()
    {
        var two = Stage("a", StageResult.Failed, 1, Job("one", StageResult.Failed), Job("two", StageResult.Succeeded));
        await Assert.That(StageRerunRules.Jobs(two, StageRerunKind.FailedJobs)).IsEqualTo("1 of 2 jobs: one");
        await Assert.That(StageRerunRules.Jobs(two, StageRerunKind.WholeStage)).IsEqualTo("Both jobs, also the one that succeeded");
        await Assert.That(StageRerunRules.RunsAgain(two, StageRerunKind.FailedJobs)).IsEqualTo("one");
        await Assert.That(StageRerunRules.RunsAgain(two, StageRerunKind.WholeStage)).IsEqualTo("one and two");

        var waited = Stage("a", StageResult.Failed, 1, Job("one", StageResult.Failed), Job("two", StageResult.Skipped));
        await Assert.That(StageRerunRules.Jobs(waited, StageRerunKind.FailedJobs)).IsEqualTo("1 of 2 jobs: one, and jobs that may wait for it");

        var many = Stage("a", StageResult.Failed, 1, [.. Enumerable.Range(1, 5).Select(i => Job($"j{i}", StageResult.Failed)), Job("good", StageResult.Succeeded)]);
        await Assert.That(StageRerunRules.Jobs(many, StageRerunKind.FailedJobs)).IsEqualTo("5 of 6 jobs");
        await Assert.That(StageRerunRules.RunsAgain(many, StageRerunKind.FailedJobs)).IsEqualTo("5 failed jobs of a");
        await Assert.That(StageRerunRules.RunsAgain(many, StageRerunKind.WholeStage)).IsEqualTo("All 6 jobs of a");

        // Jobs that were not read are not counted.
        await Assert.That(StageRerunRules.Jobs(Stage("a", StageResult.Failed), StageRerunKind.FailedJobs)).IsEqualTo("Which jobs failed is not known");
        await Assert.That(StageRerunRules.Jobs(Stage("a", StageResult.Succeeded), StageRerunKind.WholeStage)).IsEqualTo("All its jobs");
        await Assert.That(StageRerunRules.Jobs(Stage("a", StageResult.Succeeded, 1, Job("one", StageResult.Succeeded)), StageRerunKind.WholeStage)).IsEqualTo("Its only job: one");
    }

    [Test]
    public async Task An_approval_is_said_to_be_asked_again_only_where_that_is_known()
    {
        var approved = Stage("a", StageResult.Failed) with { ApprovalAskedAt = DateTimeOffset.UnixEpoch };
        await Assert.That(StageRerunRules.AsksAgain(approved, StageRerunKind.WholeStage)).IsTrue();
        await Assert.That(StageRerunRules.AsksAgain(approved, StageRerunKind.FailedJobs)).IsFalse();
        await Assert.That(StageRerunRules.AsksAgain(Stage("a", StageResult.Succeeded), StageRerunKind.WholeStage)).IsFalse();
        await Assert.That(StageRerunRules.AsksAgain(Stage("a", StageResult.Failed) with { StoppedBy = Stopped(StageCheckOutcome.ApprovalRejected) }, StageRerunKind.Retry)).IsTrue();
        await Assert.That(StageRerunRules.AsksAgain(Stage("a", StageResult.Failed) with { StoppedBy = Stopped(StageCheckOutcome.CheckFailed) }, StageRerunKind.Retry)).IsFalse();
    }

    [Test]
    public async Task What_waits_for_the_stage_may_follow_it_also_through_others_and_without_the_graph_every_later_stage()
    {
        string[] names = ["build", "test", "smoke", "demo", "prod", "docs"];
        IReadOnlyList<StageSnapshot> stages = [.. names.Select((n, i) => Stage(n, StageResult.Succeeded, i + 1))];
        var declared = new DeclaredStages([new("build", []), new("test", ["build"]), new("smoke", ["test"]), new("demo", ["test"]), new("prod", ["smoke"]), new("docs", [])]);
        string May(int stage, DeclaredStages? by) => string.Join(" ", StagesRunAgain.Of(stages[stage], stages, by).MayFollow.Select(s => s.RefName));

        // A later stage that succeeded already counts as well.
        await Assert.That(May(0, declared)).IsEqualTo("test smoke demo prod");
        await Assert.That(May(1, declared)).IsEqualTo("smoke demo prod");
        await Assert.That(May(3, declared)).IsEqualTo(string.Empty);
        await Assert.That(May(3, null)).IsEqualTo("prod docs");
        // A YAML that is not this run's.
        await Assert.That(May(3, new DeclaredStages([new("build", []), new("other", [])]))).IsEqualTo("prod docs");

        // Two stages that Azure DevOps gives the same place: neither is taken for the earlier one.
        IReadOnlyList<StageSnapshot> same = [Stage("x", StageResult.Succeeded), Stage("y", StageResult.Succeeded)];
        await Assert.That(StagesRunAgain.Of(same[0], same, null).MayFollow.Single().RefName).IsEqualTo("y");
        await Assert.That(StagesRunAgain.Of(same[1], same, null).MayFollow.Single().RefName).IsEqualTo("x");
    }

    [Test]
    public async Task Every_finished_run_of_the_fixtures_reads_as_it_is_shown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var compared = 0;
        foreach (var id in new[] { 9210, 9125, 9124, 9118, 9109, 9119, 9117, 9113 })
        {
            using var tab = new PipelineRunItemTab(id, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            var shown = tab.Detail.Selected!.Snapshot!;
            var now = (await LoadDeployments.RunAgainAsync(fixtures.Connection, id, CancellationToken.None))!;
            await Assert.That(RunAsShown.Change(shown, now)).IsNull();
            compared++;

            await Assert.That(RunAsShown.Change(shown, now with { Status = RunState.Running })).Contains("has not finished");
            await Assert.That(RunAsShown.Change(shown, now with { Stages = [.. now.Stages!.Skip(1)] })).Contains("does not have the stages");
            await Assert.That(RunAsShown.Change(shown, now with { Stages = [now.Stages![0] with { Attempt = now.Stages[0].Attempt + 1 }, .. now.Stages.Skip(1)] })).Contains("was run again meanwhile");
            await Assert.That(RunAsShown.Change(shown, now with { Stages = [now.Stages![0] with { State = DeployStageState.Waiting }, .. now.Stages.Skip(1)] })).Contains("is not as it was shown");
        }

        await Assert.That(compared).IsEqualTo(8);
        await Assert.That(RunAsShown.Change(_run, null)).IsEqualTo("Azure DevOps does not have run 1 any more.");
    }
}
