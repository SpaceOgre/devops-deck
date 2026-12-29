using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Features.Releases;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// What a target runs once a stage was run again (<see cref="RerunRules"/>): not known while an earlier attempt may have put
/// it there, on every screen and for every guard, and known again by what ended it.
/// </summary>
public class RerunRulesTests
{
    private static readonly DateTimeOffset _day = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid _approval = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a900");

    private static readonly DeployTarget _api = new("shop-api", "Prod", [11, 13], "deploy_prod", RunTag: "Prod");
    private static readonly DeployTarget _site = new("site", "Prod", [20], "deploy_site", RunTag: "Prod");

    private static readonly ConnectionProfile _profile = new(
        Environments: [new EnvironmentSettings("Prod", Production: true)],
        Deployments: new DeploymentSettings([_api, _site], Redeploy: new RedeploySettings(13, "environment", "redeployOf")),
        Versioning: new VersioningSettings("shop-api", "v{major}.{minor}.{patch}"));

    // ---- What runs there ----

    [Test]
    [Arguments(DeployStageState.Running)]
    [Arguments(DeployStageState.Waiting)]
    [Arguments(DeployStageState.Queued)]
    [Arguments(DeployStageState.Failed)]
    [Arguments(DeployStageState.Canceled)]
    [Arguments(DeployStageState.NotRun)]
    public async Task An_older_version_is_never_said_to_run_since_a_newer_one_was_run_again(DeployStageState again)
    {
        var target = State(Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24, again, attempt: 2));

        await Assert.That(target.Current).IsNull();
        await Assert.That(target.Now is NotKnownSinceRerun { Rerun.Label: "v2.7.1", Last.Label: "v2.7.0" }).IsTrue();
        await Assert.That(DeploymentPresenter.NowText(target)).IsEqualTo("not known since v2.7.1 was run again");
        await Assert.That(DeploymentPresenter.EmptyLineOrNone(target)).StartsWith(
            "What runs there now is not known since v2.7.1 was run again (run 2): it may have been deployed before that. Last known: v2.7.0, deployed ");
        await Assert.That(OpenDeployTarget.Check(target).Reason).IsEqualTo("What shop-api · Prod runs now is not known since v2.7.1 was run again.");
        var card = DeploymentCard.Of(target, _day.AddDays(3), _ => ApprovalWaitsFor.NotKnown);
        await Assert.That((card.Version, card.Since)).IsEqualTo(("not known", "since v2.7.1 was run again"));

        // A stage that was skipped the second time is no deployment, yet it is why.
        await Assert.That(target.Deployments.Count).IsEqualTo(again == DeployStageState.NotRun ? 1 : 2);
    }

    [Test]
    public async Task With_nothing_else_known_it_is_not_known_since_the_rerun_and_not_nothing_deployed()
    {
        var target = State(Run(2, "v2.7.1", 24, DeployStageState.NotRun, attempt: 2));

        await Assert.That(target.Now is NotKnownSinceRerun { Last: null }).IsTrue();
        await Assert.That(DeploymentPresenter.EmptyLineOrNone(target)).IsEqualTo(
            "What runs there now is not known since v2.7.1 was run again (run 2): it may have been deployed before that.");
        await Assert.That(State(Run(2, "v2.7.1", 24, DeployStageState.Failed)).Now is NoSuccessRead).IsTrue();
        await Assert.That(State().Now is NoSuccessRead).IsTrue();
    }

    [Test]
    public async Task It_is_known_again_once_the_rerun_succeeds_or_another_run_does_after_it_began()
    {
        var before = Run(1, "v2.7.0", 0);

        await Assert.That(State(before, Run(2, "v2.7.1", 24, attempt: 2)).Current!.RunId).IsEqualTo(2);
        await Assert.That(State(before, Run(2, "v2.7.1", 24, DeployStageState.Failed, attempt: 2), Run(3, "v2.7.2", 48)).Current!.RunId).IsEqualTo(3);

        // A rollback under way: with its earlier attempt known, what came after that runs there.
        await Assert.That(State(Run(1, "v2.7.0", 0, DeployStageState.Running, attempt: 2, began: 40, earlier: [Ended(1, DeployStageState.Succeeded, 2)]), Run(2, "v2.7.1", 24)).Current!.RunId).IsEqualTo(2);
    }

    [Test]
    [Arguments(DeployStageState.Failed)]
    [Arguments(DeployStageState.Running)]
    [Arguments(DeployStageState.Waiting)]
    public async Task A_run_that_was_only_queued_later_does_not_settle_what_a_late_approval_put_there(DeployStageState again)
    {
        // A is queued before B; B is deployed on Monday, A is approved late and deployed on Tuesday, and A's stage is run again.
        var b = Run(2, "v2.7.0", 10, finished: 24);
        DeployRunSnapshot A(params EarlierAttempt[] earlier) =>
            Run(1, "v2.7.1", 0, again, attempt: 2, finished: 73, began: again == DeployStageState.Waiting ? null : 72, earlier: earlier);

        var unknown = State(A(), b);
        await Assert.That(unknown.Now is NotKnownSinceRerun { Rerun.RunId: 1, Last.RunId: 2 }).IsTrue();
        await Assert.That(State(A(Ended(1, DeployStageState.Succeeded, 48)), b).Current!.RunId).IsEqualTo(1);
        await Assert.That(State(A(Ended(1, DeployStageState.Failed, 48)), b).Current!.RunId).IsEqualTo(2);

        // The calendar claims nothing of that time either.
        await Assert.That(EnvironmentHistory.Of(unknown, _day.AddDays(5))).IsEmpty();
    }

    [Test]
    public async Task A_rerun_whose_start_is_not_known_is_settled_by_no_other_run()
    {
        var rerun = Run(1, "v2.7.1", 0, DeployStageState.Queued, attempt: 2);

        await Assert.That(State(rerun, Run(2, "v2.7.2", 24)).Now is NotKnownSinceRerun).IsTrue();
    }

    [Test]
    public async Task A_run_that_could_not_be_read_since_leaves_no_older_version_there()
    {
        var older = Run(1, "v2.7.0", 0);

        foreach (var (run, last) in new[]
        {
            (Run(2, "v2.7.1", 24), "v2.7.1"),
            (Run(2, "v2.7.1", 24, DeployStageState.Failed, attempt: 2, earlier: [Ended(1, DeployStageState.Succeeded, 26)]), "v2.7.1"),
            (Run(2, "v2.7.1", 24, DeployStageState.Failed, attempt: 2, earlier: [Ended(1, DeployStageState.Failed, 26)]), "v2.7.0"),
        })
        {
            var target = State(older, Unread(run));
            await Assert.That(target.Now is NotKnownRunUnread { Unread.RunId: 2 }).IsTrue();
            await Assert.That((target.LastKnown!.Label, target.UnknownRuns.Single().RunId)).IsEqualTo((last, 2));
            await Assert.That(DeploymentPresenter.NowText(target)).IsEqualTo("not known since v2.7.1's run could not be read");
            await Assert.That(DeploymentPresenter.EmptyLineOrNone(target)).StartsWith("What runs there now is not known since v2.7.1's run could not be read (run 2)");
            await Assert.That(OpenDeployTarget.Check(target).Reason).EndsWith("not known since v2.7.1's run could not be read.");
            var card = DeploymentCard.Of(target, _day.AddDays(3), _ => ApprovalWaitsFor.NotKnown);
            await Assert.That((card.Version, card.Since, card.RunId)).IsEqualTo(("not known", "since v2.7.1's run could not be read", (int?)2));
            await Assert.That(card.Lines.Any(l => l.Text == "1 run could not be read")).IsTrue();
        }

    }

    [Test]
    [Arguments(DeployStageState.Failed)]
    [Arguments(DeployStageState.NotRun)]
    [Arguments(DeployStageState.Waiting)]
    [Arguments(DeployStageState.Running)]
    [Arguments(DeployStageState.Queued)]
    public async Task One_that_had_not_deployed_when_it_was_last_read_may_have_since(DeployStageState before)
    {
        var target = State(Run(1, "v2.7.0", 0), Unread(Run(2, "v2.7.1", 24, before)));

        await Assert.That(target.Now is NotKnownRunUnread { Unread.RunId: 2, Last.RunId: 1 }).IsTrue();
        await Assert.That(target.UnknownRuns.Single().RunId).IsEqualTo(2);
    }

    [Test]
    [Arguments(DeployStageState.Succeeded, 1)]
    [Arguments(DeployStageState.Failed, 1)]
    [Arguments(DeployStageState.Failed, 2)]
    public async Task Another_run_settles_one_that_is_never_read_again_once_it_deployed_after_its_last_change(DeployStageState state, int attempt)
    {
        // Changed at 40, and never read after that.
        var unread = Unread(Run(2, "v2.7.1", 24, state, attempt)) with { LastChangedAt = _day.AddHours(40) };

        await Assert.That(State(unread, Run(3, "v2.7.2", 30, finished: 39)).Now is NotKnownRunUnread or NotKnownSinceRerun).IsTrue();
        await Assert.That(State(unread, Run(3, "v2.7.2", 30, finished: 41)).Current!.RunId).IsEqualTo(3);
    }

    [Test]
    public async Task The_newest_attempt_that_is_not_known_is_read_next_until_a_success()
    {
        var places = Enumerable.Range(1, 3).Select(a => new AttemptBefore(a, Guid.NewGuid(), Guid.NewGuid())).ToList();
        int? Next(params EarlierAttempt[] earlier) => RerunRules.NextToRead(
            Run(2, "v2.7.1", 24, DeployStageState.Failed, attempt: 4).Stages![0] with { Before = places, Earlier = earlier })?.Attempt;

        await Assert.That(Next()).IsEqualTo(3);
        await Assert.That(Next(Ended(3, DeployStageState.Failed, 30))).IsEqualTo(2);
        await Assert.That(Next(Ended(3, DeployStageState.Failed, 30), Ended(2, DeployStageState.NotRun, 29))).IsEqualTo(1);
        await Assert.That(Next(Ended(3, DeployStageState.Failed, 30), Ended(2, DeployStageState.Succeeded, 29))).IsNull();

        // One before it settles nothing while a later one cannot be read.
        places[2] = places[2] with { IsUnreadable = true };
        await Assert.That(Next()).IsNull();
    }

    [Test]
    public async Task Nothing_changes_for_a_stage_that_was_not_run_again()
    {
        foreach (var state in new[] { DeployStageState.Running, DeployStageState.Waiting, DeployStageState.Failed, DeployStageState.Canceled, DeployStageState.NotRun })
        {
            await Assert.That(State(Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24, state)).Current!.RunId).IsEqualTo(1);
        }
    }

    [Test]
    public async Task A_rerun_leaves_only_the_targets_of_its_stage_not_known()
    {
        var site = Run(3, "v2.7.0", 0, stage: "deploy_site", pipeline: 20);
        var all = DeploymentRules.StateOfAll(List(Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24, DeployStageState.Failed, attempt: 2), site), _profile);

        await Assert.That(all.Select(t => t.Current?.RunId)).IsEquivalentTo([null, (int?)3], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_redeploy_that_was_run_again_is_named_by_what_it_deploys()
    {
        var redeploy = Run(5, "main", 48, DeployStageState.Running, attempt: 2, pipeline: 13) with
        {
            SourceBranch = "refs/heads/main",
            Parameters = new Dictionary<string, string> { ["redeployOf"] = "1" },
        };

        var target = State(Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24), redeploy);

        await Assert.That(DeploymentPresenter.NowText(target)).IsEqualTo("not known since v2.7.0 was run again");
        await Assert.That(target.LastKnown!.Label).IsEqualTo("v2.7.1");
    }

    // ---- What earlier attempts are known to have done ----

    [Test]
    [Arguments(DeployStageState.Running)]
    [Arguments(DeployStageState.Failed)]
    [Arguments(DeployStageState.NotRun)]
    public async Task An_earlier_success_that_is_known_still_runs_there(DeployStageState again)
    {
        var target = State(Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24, again, attempt: 2, earlier: [Ended(1, DeployStageState.Succeeded, 26)]));

        var current = target.Current!;
        await Assert.That((current.RunId, current.Label, current.Attempt, current.LatestAttempt, current.State))
            .IsEqualTo((2, "v2.7.1", 1, 2, DeployStageState.Succeeded));
        await Assert.That(current.Time).IsEqualTo(_day.AddHours(26));
        await Assert.That(target.History.Select(d => d.RunId)).IsEquivalentTo([2, 1], CollectionOrdering.Matching);
        await Assert.That(DeploymentActionRules.RollbackRuns(target).Select(d => d.RunId)).IsEquivalentTo([1]);
        await Assert.That(target.Failed is not null).IsEqualTo(again == DeployStageState.Failed);
        await Assert.That(ReleaseAttempts.RunningNow([target], _profile)["Prod"].ToString()).IsEqualTo("2.7.1");
    }

    [Test]
    public async Task What_ran_before_still_runs_there_when_no_earlier_attempt_succeeded()
    {
        var target = State(Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24, DeployStageState.Running, attempt: 3,
            earlier: [Ended(1, DeployStageState.Failed, 26), Ended(2, DeployStageState.Canceled, 27)]));

        await Assert.That(target.Current!.RunId).IsEqualTo(1);
    }

    [Test]
    public async Task An_attempt_that_is_not_known_after_the_last_success_leaves_it_not_known()
    {
        // Attempt 2 is missing: v2.7.1 may have been put back over what came between.
        await Assert.That(State(Run(2, "v2.7.1", 24, DeployStageState.Running, attempt: 3, earlier: [Ended(1, DeployStageState.Succeeded, 26)])).Current).IsNull();
        await Assert.That(State(Run(2, "v2.7.1", 24, DeployStageState.Running, attempt: 3, earlier: [Ended(2, DeployStageState.Failed, 26)])).Current).IsNull();
        await Assert.That(State(Run(2, "v2.7.1", 24, DeployStageState.Running, attempt: 3, earlier: [Ended(2, DeployStageState.Succeeded, 26)])).Current!.Attempt).IsEqualTo(2);
    }

    [Test]
    public async Task What_a_later_rollback_put_there_is_not_hidden_by_an_earlier_attempt()
    {
        // v2.7.1 at 26, then back to v2.7.0 at 30, then v2.7.1 again, which fails.
        var target = State(Run(1, "v2.7.0", 0, attempt: 2, finished: 30), Run(2, "v2.7.1", 24, DeployStageState.Failed, attempt: 2, earlier: [Ended(1, DeployStageState.Succeeded, 26)]));

        await Assert.That(target.Current!.RunId).IsEqualTo(1);
    }

    [Test]
    public async Task What_a_stage_was_seen_to_do_is_remembered_once_it_is_run_again()
    {
        var first = Run(2, "v2.7.1", 24).Stages![0];
        var second = first with { State = DeployStageState.Failed, Attempt = 2, FinishedAt = _day.AddHours(30) };
        var third = first with { State = DeployStageState.Running, Attempt = 3, FinishedAt = null };

        var remembered = RerunRules.Remember(third, RerunRules.Remember(second, first));

        await Assert.That(remembered.Earlier!).IsEquivalentTo([Ended(1, DeployStageState.Succeeded, 26), Ended(2, DeployStageState.Failed, 30)], CollectionOrdering.Matching);
        await Assert.That(RerunRules.Remember(first, null)).IsEqualTo(first);

        // One that still ran, or did not run as far as is known, is not said to have ended.
        foreach (var state in new[] { DeployStageState.Running, DeployStageState.Waiting, DeployStageState.Queued, DeployStageState.NotRun })
        {
            await Assert.That(RerunRules.Remember(second, first with { State = state }).Earlier).IsNull();
        }
    }

    // ---- Every guard, and what else is said ----

    [Test]
    public async Task Approving_over_what_is_not_known_takes_the_name_and_says_why()
    {
        var waiting = Run(3, "v2.7.0", 20, DeployStageState.Waiting) with { };
        var list = List(Run(1, "v2.6.0", 0), Run(2, "v2.7.1", 24, DeployStageState.Failed, attempt: 2), waiting);
        var targets = DeploymentRules.StateOfAll(list, _profile);

        var guard = DeployGuards.ApprovalGuardOf(targets, _approval, list, _profile)!;
        await Assert.That(guard.Name).IsEqualTo("Prod");
        await Assert.That(guard.Warning).IsEqualTo(
            "v2.7.0 could not be compared with what shop-api · Prod runs now, not known since v2.7.1 was run again: it may be older.");
        var shown = ApprovalTargetRules.TargetsOf(_approval, targets, _profile).Single();
        await Assert.That((shown.Now, shown.LastKnown!.Label, shown.NotKnown, shown.Change))
            .IsEqualTo(((ApprovalVersion?)null, "v2.6.0", "not known since v2.7.1 was run again", ApprovalChange.Unknown));
        await Assert.That(DeployGuards.AgeOf(new RunSource("v9.0.0", new VersionNumber(9, 0, 0), null), targets[0])).IsEqualTo(RunDeployAge.Unknown);
    }

    [Test]
    public async Task A_run_that_supersedes_one_that_waits_is_not_said_to_run_while_that_is_not_known()
    {
        var target = State(
            Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24, DeployStageState.Failed, attempt: 2), Run(3, "v2.6.9", -10, DeployStageState.Waiting));

        await Assert.That(DeploymentRules.SupersededWarning(target, target.Superseded.Single())).EndsWith(
            " (run 1). What runs there now is not known since v2.7.1 was run again. Approving deploys v2.6.9 over it.");
    }

    [Test]
    public async Task Roll_back_and_redeploy_stay_offered_to_what_is_known_to_have_been_deployed()
    {
        var target = State(Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24, DeployStageState.Failed, attempt: 2));

        await Assert.That(DeploymentActionRules.RollbackCheck(target).Reason).IsNull();
        await Assert.That(DeploymentActionRules.RollbackRuns(target).Select(d => d.RunId)).IsEquivalentTo([1]);
        await Assert.That(DeploymentPresenter.RollbackLine(target)).IsEqualTo("Roll back: allowed, to the earlier successful deployment under History.");
        await Assert.That(DeploymentActionRules.Sources(target).Select(s => s.RunId)).IsEquivalentTo([1]);
    }

    [Test]
    public async Task A_version_run_again_where_it_runs_is_said_to_run_there_by_the_card_the_cell_and_its_page()
    {
        (DeployStageState Again, string Word, string Card)[] cases =
        [
            (DeployStageState.Failed, "failed", "failed"), (DeployStageState.Canceled, "cancelled", "was cancelled"),
            (DeployStageState.Running, "deploying", "is deploying"), (DeployStageState.Queued, "queued", "is queued"),
            (DeployStageState.Waiting, "waiting for approval", "waits for approval"), (DeployStageState.NotRun, "", ""),
        ];
        foreach (var (again, word, said) in cases)
        {
            var target = State(Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24, again, attempt: 2, began: 40, finished: 41, earlier: [Ended(1, DeployStageState.Succeeded, 26)]));
            var card = DeploymentCard.Of(target, _day.AddDays(3), _ => ApprovalWaitsFor.NotKnown);
            await Assert.That(card.Version).IsEqualTo("v2.7.1").Because(word);

            var line = EnvironmentLine.Of(new VersionNumber(2, 7, 1), _day, "Prod", VersionDeployments.Of([target], _profile));
            await Assert.That((line.State, line.RunsNow, line.Word)).IsEqualTo((ReleaseCellState.Succeeded, true, "deployed")).Because(word);
            var cell = new ReleaseCellViewModel(line, "v2.7.1");
            await Assert.That(cell.IsNow).IsTrue().Because(word);
            var older = EnvironmentLine.Of(new VersionNumber(2, 7, 0), _day, "Prod", VersionDeployments.Of([target], _profile));
            await Assert.That((older.State, older.RunsNow)).IsEqualTo((ReleaseCellState.Succeeded, false)).Because(word);
            if (word.Length == 0)
            {
                await Assert.That(cell.ToolTip).IsEqualTo("Prod: v2.7.1 deployed, runs now");
                await Assert.That(line.Lines.Count).IsEqualTo(1);
                continue;
            }

            await Assert.That(card.Lines.Any(l => l.Text == said)).IsTrue().Because($"{word}: {card.Shown}");
            await Assert.That(cell.ToolTip).IsEqualTo($"Prod: v2.7.1 deployed, runs now; later attempt: {word}");
            await Assert.That(line.Lines.Count).IsEqualTo(2);
            await Assert.That(line.Lines[0].Text).StartsWith("deployed, ");
            await Assert.That(line.Lines[1].Text).StartsWith($"Later attempt: {word}, ");

            // It counts as reached, and one that waits is still said to.
            var elsewhere = new EnvironmentLine("Demo", ReleaseCellState.Failed)
            {
                Targets = [new TargetFact(null, ReleaseCellState.Failed) { Runs = [new RunLine(null, ReleaseCellState.Failed, Sample.Ran("Demo", "v2.7.1", 9, DeployStageState.Failed, 5))] }],
            };
            await Assert.That(ReleaseAttention.Of(null, RunNews.Ran, [elsewhere, line], null)!.Title).StartsWith("In Prod, but failed on Demo");
            await Assert.That(ReleaseAttention.Waiting([line]).Count).IsEqualTo(again == DeployStageState.Waiting ? 1 : 0);
        }
    }

    [Test]
    public async Task A_rollback_on_its_way_is_not_said_to_run_there()
    {
        var target = State(Run(1, "v2.7.0", 0, DeployStageState.Running, attempt: 2, began: 40, earlier: [Ended(1, DeployStageState.Succeeded, 2)]), Run(2, "v2.7.1", 24));
        var read = VersionDeployments.Of([target], _profile);

        await Assert.That(EnvironmentLine.Of(new VersionNumber(2, 7, 0), _day, "Prod", read).State).IsEqualTo(ReleaseCellState.Running);
        await Assert.That(EnvironmentLine.Of(new VersionNumber(2, 7, 1), _day, "Prod", read).RunsNow).IsTrue();
    }

    [Test]
    public async Task Confirm_sends_nothing_when_it_became_not_known_or_not_known_for_another_reason()
    {
        var known = State(Run(1, "v2.7.0", 0));
        var rerun = State(Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24, DeployStageState.Failed, attempt: 2));
        var other = State(Run(1, "v2.7.0", 0), Run(3, "v2.7.2", 30, DeployStageState.Failed, attempt: 2));

        await Assert.That(DeployLastLook.Changes(known, rerun)).IsEquivalentTo(
            ["what shop-api · Prod runs now is not known since v2.7.1 was run again, and was v2.7.0 (run 1)"]);
        await Assert.That(DeployLastLook.Changes(rerun, known)).IsEquivalentTo(
            ["shop-api · Prod runs v2.7.0 (run 1) now, which was not known since v2.7.1 was run again"]);
        await Assert.That(DeployLastLook.Changes(rerun, other).Single()).StartsWith("what shop-api · Prod runs now is still not known, but for another reason: ");
        await Assert.That(DeployLastLook.Changes(rerun, rerun)).IsEmpty();
    }

    [Test]
    public async Task A_work_items_environment_is_not_known_while_one_of_its_targets_is_not()
    {
        var alone = State(Run(2, "v2.7.1", 24, DeployStageState.Running, attempt: 2));
        var known = State(Run(1, "v2.7.0", 0));

        var run = WorkItemEnvironmentsRule.Runs(_profile, [known, alone], null).Single();

        await Assert.That(run.Current).IsNull();
        await Assert.That(run.Label).IsEqualTo("not known since v2.7.1 was run again");
        await Assert.That(LoadWorkItemEnvironments.Notes([], 0, 0, false, [run])).IsEquivalentTo(["What runs on Prod is not known since v2.7.1 was run again."]);
        await Assert.That(WorkItemEnvironmentsRule.Runs(_profile, [known], null).Single().Current!.RunId).IsEqualTo(1);
    }

    [Test]
    public async Task The_releases_page_says_now_of_no_version_and_the_calendar_leaves_the_time_empty()
    {
        var now = _day.AddDays(3);
        var unknown = State(Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24, DeployStageState.Failed, attempt: 2));

        await Assert.That(ReleaseAttempts.RunningNow([unknown], _profile)).IsEmpty();
        await Assert.That(EnvironmentHistory.Of(unknown, now).Select(h => (h.Run.RunId, h.To))).IsEquivalentTo([(1, _day.AddHours(24))]);

        // Skipped the second time leaves it as empty.
        await Assert.That(EnvironmentHistory.Of(State(Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24, DeployStageState.NotRun, attempt: 2)), now).Single().To).IsEqualTo(_day.AddHours(24));

        // With the earlier attempt known there is no gap.
        var known = State(Run(1, "v2.7.0", 0), Run(2, "v2.7.1", 24, DeployStageState.Failed, attempt: 2, earlier: [Ended(1, DeployStageState.Succeeded, 26)]));
        await Assert.That(EnvironmentHistory.Of(known, now).Select(h => (h.Run.RunId, h.To))).IsEquivalentTo([(1, _day.AddHours(26)), (2, now)], CollectionOrdering.Matching);
    }

    // ---- Helpers ----

    private static TargetDeployments State(params DeployRunSnapshot[] runs) => DeploymentRules.StateOf(_api, List(runs), _profile);

    private static DeploymentList List(params DeployRunSnapshot[] runs) => new(runs, [], DeploymentList.CurrentVersion);

    private static EarlierAttempt Ended(int attempt, DeployStageState state, int hours) => new(attempt, state, _day.AddHours(hours));

    private static DeployRunSnapshot Unread(DeployRunSnapshot run) => run with { Stages = null, StagesBefore = run.Stages, TimelineError = "no answer" };

    // A run queued some hours in, whose stage finished two hours later.
    private static DeployRunSnapshot Run(
        int id,
        string tag,
        int hours,
        DeployStageState state = DeployStageState.Succeeded,
        int attempt = 1,
        int? finished = null,
        int? began = null,
        string stage = "deploy_prod",
        int pipeline = 11,
        IReadOnlyList<EarlierAttempt>? earlier = null)
    {
        var isUnder = state is DeployStageState.Running or DeployStageState.Queued or DeployStageState.Waiting;
        return new DeployRunSnapshot(
            id, pipeline, "shop Deploy", $"run {id}", isUnder ? RunState.Running : RunState.Completed, $"refs/tags/{tag}", null,
            _day.AddHours(hours), null, null, ["Prod"], new Dictionary<string, string>(), "Robin Sample",
            Stages:
            [
                new DeployStageSnapshot(
                    stage, stage, state, attempt > 1 && isUnder ? (began is { } b ? _day.AddHours(b) : null) : _day.AddHours(began ?? hours + 1), isUnder ? null : _day.AddHours(finished ?? hours + 2), attempt,
                    state == DeployStageState.Waiting ? _approval : null) { Earlier = earlier },
            ]);
    }
}
