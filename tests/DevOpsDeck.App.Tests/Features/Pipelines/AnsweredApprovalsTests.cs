using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// An answered approval shows at once (<see cref="AnsweredApprovals"/>): the buttons are off with the reason, also when
/// the next read fails; a list read before the answer does not bring it back; it is not sent twice.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class AnsweredApprovalsTests
{
    private static readonly Guid _superseded = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130");
    private static readonly Guid _plain = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131");

    [Test]
    public async Task A_rejection_turns_the_tab_off_at_once_also_when_the_next_read_fails()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(_plain, fixtures.Connection, test.Services);
        tab.RefreshNow();
        await tab.WhenIdleAsync();
        var row = tab.Detail.Selected!;
        await Assert.That(row.MayAnswer).IsTrue();
        fixtures.Capture.NoAnswer = (method, uri) => method == "GET" && uri.Contains("/_apis/pipelines/approvals/", StringComparison.Ordinal);

        await RejectAsync(fixtures, row.Snapshot!, () => tab.RefreshNow());
        await tab.WhenIdleAsync();

        await Assert.That(row.MayAnswer).IsFalse();
        await Assert.That(tab.Detail.ApproveAction.CanRun).IsFalse();
        await Assert.That(tab.Detail.RejectAction.CanRun).IsFalse();
        await Assert.That(tab.Detail.UnavailableReason).IsEqualTo(AnsweredApprovals.For(fixtures.Connection).Answer(_plain)!.Text);
        await Assert.That(tab.Detail.UnavailableReason!).StartsWith("You rejected this at ");
        await Assert.That(row.HeaderText).IsEqualTo("Rejected by you");
    }

    [Test]
    public async Task A_list_read_before_the_answer_does_not_bring_it_back()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;
        using var lease = ApprovalLists.Acquire(connection, test.Services.Sync);
        var lists = lease.Value;
        lease.IsPageVisible = true;
        await lists.WhenLoadedAsync();
        var approval = lists.Rows.Single(r => r.Id == _plain).Snapshot!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        fixtures.Capture.Hold = uri => uri.Contains("/_apis/pipelines/approvals?", StringComparison.Ordinal) && !uri.Contains("state=", StringComparison.Ordinal)
            ? Task.CompletedTask
            : uri.Contains("state=pending", StringComparison.Ordinal) ? Held() : Task.CompletedTask;
        var reading = lists.Source.RefreshNowAsync();
        // Only asked for so far: without the wait the read may start after the answer.
        await Wait.UntilAsync(() => Volatile.Read(ref reads) > 0);

        await RejectAsync(connection, approval, null);
        await Assert.That(lists.Rows.Any(r => r.Id == _plain)).IsFalse();

        release.SetResult();
        await reading;
        await Assert.That(lists.Rows.Any(r => r.Id == _plain)).IsFalse();
        await Assert.That(lists.Rows.Any(r => r.Id == _superseded)).IsTrue();

        Task Held()
        {
            Interlocked.Increment(ref reads);
            return release.Task;
        }
    }

    [Test]
    public async Task It_cannot_be_sent_twice()
    {
        using var fixtures = new DefaultFixtures();
        var approval = (await LoadApprovals.RunAsync(fixtures.Connection, null, false, CancellationToken.None)).Approvals.Single(a => a.Id == _plain);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixtures.Capture.Hold = uri =>
        {
            if (!uri.Contains("/_apis/pipelines/approvals?", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            arrived.TrySetResult();
            return release.Task;
        };
        var first = new ActionPipeline();
        var sending = first.RunAsync(RejectDeployment.Create(fixtures.Connection, approval, null));
        first.Confirm();
        await arrived.Task;

        var answered = AnsweredApprovals.For(fixtures.Connection);
        await Assert.That(AnswerApproval.Check(answered.Apply(approval)).Reason).IsEqualTo("Your answer is being sent.");
        var second = new ActionPipeline();
        var again = second.RunAsync(ApproveDeployment.Create(fixtures.Connection, approval, null));
        second.Confirm();
        await Assert.That(await again).IsNotEqualTo(ActionOutcome.Sent);

        release.SetResult();
        await Assert.That(await sending).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(AnswerApproval.Check(answered.Apply(approval)).CanRun).IsFalse();
        await Assert.That(fixtures.Bodies.Count(b => b.Method == "PATCH")).IsEqualTo(1);
    }

    [Test]
    public async Task A_send_that_fails_can_be_tried_again()
    {
        using var fixtures = new DefaultFixtures();
        var approval = (await LoadApprovals.RunAsync(fixtures.Connection, null, false, CancellationToken.None)).Approvals.Single(a => a.Id == _plain);
        fixtures.Capture.Status = (method, _) => method == "PATCH" ? System.Net.HttpStatusCode.Forbidden : null;
        var pipeline = new ActionPipeline();
        var sending = pipeline.RunAsync(RejectDeployment.Create(fixtures.Connection, approval, null));
        pipeline.Confirm();

        await Assert.That(await sending).IsNotEqualTo(ActionOutcome.Sent);

        await Assert.That(AnswerApproval.Check(AnsweredApprovals.For(fixtures.Connection).Apply(approval)).CanRun).IsTrue();
    }

    [Test]
    public async Task A_sign_in_page_instead_of_an_answer_leaves_the_buttons_on()
    {
        using var fixtures = new DefaultFixtures();
        var approval = (await LoadApprovals.RunAsync(fixtures.Connection, null, false, CancellationToken.None)).Approvals.Single(a => a.Id == _plain);
        fixtures.Capture.Status = (method, _) => method == "PATCH" ? System.Net.HttpStatusCode.NonAuthoritativeInformation : null;
        var pipeline = new ActionPipeline();
        var sending = pipeline.RunAsync(RejectDeployment.Create(fixtures.Connection, approval, null));
        pipeline.Confirm();

        await Assert.That(await sending).IsNotEqualTo(ActionOutcome.Sent);

        var answered = AnsweredApprovals.For(fixtures.Connection);
        await Assert.That(answered.IsAnswered(_plain)).IsFalse();
        await Assert.That(AnswerApproval.Check(answered.Apply(approval)).CanRun).IsTrue();
    }

    [Test]
    public async Task A_sign_in_page_on_the_read_before_an_answer_for_others_sends_nothing_and_remembers_nothing()
    {
        using var fixtures = new DefaultFixtures();
        var approval = (await LoadApprovals.RunAsync(fixtures.Connection, null, false, CancellationToken.None)).Approvals.Single(a => a.Id == _plain)
            with
        { ForOthers = true };
        fixtures.Capture.Status = (method, uri) => method == "GET" && uri.Contains("/_apis/pipelines/approvals/", StringComparison.Ordinal)
            ? System.Net.HttpStatusCode.NonAuthoritativeInformation
            : null;
        var pipeline = new ActionPipeline();
        var sending = pipeline.RunAsync(RejectDeployment.Create(fixtures.Connection, approval, null));
        pipeline.Confirm();

        await Assert.That(await sending).IsNotEqualTo(ActionOutcome.Sent);

        await Assert.That(fixtures.Bodies.Count(b => b.Method == "PATCH")).IsEqualTo(0);
        await Assert.That(AnsweredApprovals.For(fixtures.Connection).IsAnswered(_plain)).IsFalse();
    }

    // A success that does not show my answer in this approval: nothing of it says it was recorded.
    [Test]
    [Arguments("""{"count":0,"value":[]}""")]
    [Arguments("""{"count":1,"value":[{"id":"5a3c1e00-0000-4000-8000-00000000a130","status":"approved"}]}""")]
    [Arguments("""{"count":1,"value":[{"id":"5a3c1e00-0000-4000-8000-00000000a131","status":"pending"}]}""")]
    [Arguments("""{"count":1,"value":[{"id":"5a3c1e00-0000-4000-8000-00000000a131","status":"approved","steps":[{"actualApprover":{"id":"5a3c1e00-0000-4000-8000-000000000002"},"status":"approved"}]}]}""")]
    [Arguments("""{"count":1,"value":[{"id":"5a3c1e00-0000-4000-8000-00000000a131","status":"pending","steps":[{"actualApprover":{"id":"5a3c1e00-0000-4000-8000-000000000001"},"status":"rejected"}]}]}""")]
    [Arguments("not what was expected")]
    public async Task An_answer_that_does_not_show_mine_says_it_is_not_known_and_reads_again(string body)
    {
        using var fixtures = new DefaultFixtures();
        var approval = (await LoadApprovals.RunAsync(fixtures.Connection, null, false, CancellationToken.None)).Approvals.Single(a => a.Id == _plain);
        fixtures.Capture.MapBody = (uri, read) => uri.Contains("/_apis/pipelines/approvals?api-version", StringComparison.Ordinal) ? body : read;
        var refreshed = 0;
        var pipeline = new ActionPipeline();
        var sending = pipeline.RunAsync(ApproveDeployment.Create(fixtures.Connection, approval, () => refreshed++));
        pipeline.Confirm();

        await Assert.That(await sending).IsEqualTo(ActionOutcome.Failed);

        await Assert.That(pipeline.LastResult!.Message).StartsWith("It is not known whether your answer was recorded: ");
        await Assert.That(refreshed).IsEqualTo(1);
        await Assert.That(AnsweredApprovals.For(fixtures.Connection).IsAnswered(_plain)).IsFalse();
        await Assert.That(fixtures.Bodies.Count(b => b.Method == "PATCH")).IsEqualTo(1);
    }

    [Test]
    public async Task An_answer_that_shows_mine_counts_while_others_are_still_asked()
    {
        using var fixtures = new DefaultFixtures();
        var approval = (await LoadApprovals.RunAsync(fixtures.Connection, null, false, CancellationToken.None)).Approvals.Single(a => a.Id == _plain);
        var pipeline = new ActionPipeline();
        var sending = pipeline.RunAsync(ApproveDeployment.Create(fixtures.Connection, approval, null));
        pipeline.Confirm();

        await Assert.That(await sending).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(AnsweredApprovals.For(fixtures.Connection).Answer(_plain)!.Text).EndsWith("waiting for 1 more approver.");
    }

    [Test]
    public async Task A_read_that_says_the_others_approved_ends_the_waiting_text()
    {
        using var fixtures = new DefaultFixtures();
        var approval = (await LoadApprovals.RunAsync(fixtures.Connection, null, false, CancellationToken.None)).Approvals.Single(a => a.Id == _plain);
        var answered = AnsweredApprovals.For(fixtures.Connection);
        answered.Accepted(_plain, new ApprovalAnswer(ApproverStatus.Approved, ApproverStatus.Pending, 1, DateTimeOffset.UnixEpoch));
        await Assert.That(answered.Apply(approval).Answer!.Text).EndsWith("waiting for 1 more approver.");

        var shown = answered.Apply(approval with { Status = ApproverStatus.Approved });

        await Assert.That(shown.Answer!.Text).DoesNotContain("waiting");
        await Assert.That(answered.Answer(_plain)!.Overall).IsEqualTo(ApproverStatus.Approved);
    }

    [Test]
    public async Task An_approval_that_needs_more_approvers_says_how_many()
    {
        var updated = new Approval(
            _plain,
            ApprovalStatus.Pending,
            null,
            null,
            ApprovalExecutionOrder.AnyOrder,
            2,
            null,
            null,
            [new ApprovalStep(null, null, ApprovalStatus.Approved, null, null, null, 1, ApprovalPermissions.None),
             new ApprovalStep(null, null, ApprovalStatus.Pending, null, null, null, 2, ApprovalPermissions.None)],
            ApprovalPermissions.None,
            null);
        var at = new DateTimeOffset(2026, 12, 14, 14, 44, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 14)));

        await Assert.That(AnsweredApprovals.From(updated, ApprovalStatus.Approved, at).Text)
            .IsEqualTo("You approved this at 14:44, waiting for 1 more approver.");
        await Assert.That(AnsweredApprovals.From(null, ApprovalStatus.Approved, at).Text).IsEqualTo("You approved this at 14:44.");
        await Assert.That(AnsweredApprovals.From(updated, ApprovalStatus.Rejected, at).Overall).IsEqualTo(ApproverStatus.Rejected);
    }

    [Test]
    public async Task How_many_more_are_needed_and_who_answered_come_from_the_latest_read_that_has_my_answer()
    {
        using var fixtures = new DefaultFixtures();
        var answered = AnsweredApprovals.For(fixtures.Connection);
        ApproverSnapshot By(string name, ApproverStatus status) => new(name, name, false, status, null, null);
        var before = SampleApproval.Pending with
        {
            MinRequiredApprovers = 3,
            Approvers = [By("Alex Example", ApproverStatus.Pending), By("Robin Sample", ApproverStatus.Pending), By("Noor Sample", ApproverStatus.Pending)],
        };
        IReadOnlyList<ApproverSnapshot> mine = [By("Alex Example", ApproverStatus.Approved), .. before.Approvers.Skip(1)];
        answered.Accepted(before.Id, new ApprovalAnswer(ApproverStatus.Approved, ApproverStatus.Pending, 2, DateTimeOffset.UnixEpoch) { Approvers = mine });

        // A read from before my answer: both from the answer.
        await Is(before, "waiting for 2 more approvers.", "1 of 3");

        // Another one approved since: both from the read, and still so when an older one is applied again.
        var later = before with { MyAnswer = ApproverStatus.Approved, Approvers = [.. mine.Take(1), By("Robin Sample", ApproverStatus.Approved), mine[2]] };
        await Is(later, "waiting for 1 more approver.", "2 of 3");
        await Is(before, "waiting for 1 more approver.", "2 of 3");
        await Is(answered.Apply(later), "waiting for 1 more approver.", "2 of 3");

        async Task Is(ApprovalSnapshot read, string end, string of)
        {
            var shown = answered.Apply(read);
            await Assert.That(shown.Answer!.Text).EndsWith(end);
            await Assert.That(ApprovalRules.ApprovedOf(shown)).IsEqualTo(of);
        }
    }

    [Test]
    [Arguments(ApproverStatus.Rejected, "It was rejected by Robin Sample.", "Rejected")]
    [Arguments(ApproverStatus.TimedOut, "It timed out.", "Timed out")]
    [Arguments(ApproverStatus.Canceled, "It was cancelled.", "Cancelled")]
    [Arguments(ApproverStatus.Skipped, "It was skipped.", "Skipped")]
    public async Task One_I_approved_that_ended_another_way_says_how_and_is_no_success(ApproverStatus end, string said, string header)
    {
        using var fixtures = new DefaultFixtures();
        var answered = AnsweredApprovals.For(fixtures.Connection);
        var read = SampleApproval.Pending with
        {
            Status = end,
            MyAnswer = ApproverStatus.Approved,
            Approvers = [new("Alex Example", "1", false, ApproverStatus.Approved, null, null), new("Robin Sample", "2", false, end, null, null)],
        };

        // Answered in the browser, then here.
        await Is($"You already answered it: approved. {said}");
        answered.Accepted(read.Id, new ApprovalAnswer(ApproverStatus.Approved, ApproverStatus.Pending, 1, DateTimeOffset.UnixEpoch));
        await Is($"You approved this at {DateTimeOffset.UnixEpoch.ToLocalTime():HH:mm}. {said}");
        await Assert.That(answered.Answer(read.Id)!.Overall).IsEqualTo(end);

        async Task Is(string text)
        {
            var shown = answered.Apply(read);
            var row = new ApprovalRowViewModel(read.Id);
            row.Update(shown, fixtures.Time.GetUtcNow());
            var box = ApprovalAttention.Of(shown, AnswerApproval.Check(shown).Reason, isKept: true)!;
            await Assert.That($"{box.Title} {box.Detail}").IsEqualTo(text);
            await Assert.That((box.Status, row.Status, row.HeaderText)).IsEqualTo((StatusKind.Neutral, StatusKind.Neutral, header));
            await Assert.That(row.WaitingForLine).IsEqualTo($"You approved. {said}");
        }
    }

    [Test]
    public async Task The_row_of_one_that_is_over_waits_for_nobody()
    {
        ApproverSnapshot alex = new("Alex Example", "1", false, ApproverStatus.Approved, null, null);
        var over = SampleApproval.Pending with { Status = ApproverStatus.Approved, Approvers = [alex] };
        await Assert.That(ApprovalRules.WaitingForLine(over, "1h")).IsEqualTo("1 of 1 approved: Alex Example.");
        await Assert.That(ApprovalRules.WaitingForLine(over with { Approvers = [] }, "1h")).IsEqualTo("It was approved.");
        await Assert.That(ApprovalRules.WaitingForLine(over with { Status = ApproverStatus.Rejected, MyAnswer = ApproverStatus.Rejected }, "1h")).IsEqualTo("You rejected.");
        await Assert.That(ApprovalRules.WaitingForLine(over with { Status = ApproverStatus.TimedOut, Approvers = [] }, "1h")).IsEqualTo("It timed out.");
    }

    [Test]
    public async Task Who_rejected_it_is_named_only_when_that_is_known()
    {
        ApproverSnapshot group = new("[Sample Project]\\Release approvers", "9", true, ApproverStatus.Rejected, null, null);
        await Assert.That(ApprovalRules.EndedText(ApproverStatus.Rejected, [])).IsEqualTo("It was rejected.");
        await Assert.That(ApprovalRules.EndedText(ApproverStatus.Rejected, [group])).IsEqualTo("It was rejected.");
        await Assert.That(ApprovalRules.EndedText(ApproverStatus.Rejected, [group with { AnsweredBy = "Noor Sample" }])).IsEqualTo("It was rejected by Noor Sample.");
        await Assert.That(ApprovalRules.EndedText(ApproverStatus.Approved, [])).IsNull();
        await Assert.That(ApprovalRules.EndedText(ApproverStatus.Pending, [])).IsNull();
    }

    [Test]
    public async Task After_my_answer_what_the_targets_judged_stands_also_that_nothing_supersedes_it()
    {
        using var fixtures = new DefaultFixtures();
        var queuedLater = new NewerRunSnapshot(9132, "orders-api Deploy 9132", NewerRunProgress.Waiting, null);
        var byVersion = queuedLater with { Warning = "v2.9.0 supersedes it.", IsByVersion = true };
        var guard = new ApprovalGuard("Prod", "Not compared.");
        var read = SampleApproval.Pending with { Newer = queuedLater };

        // The targets overruled the run queued later, or judged another; then they are released.
        await Is(null, null, new Targets { IsRead = true });
        await Is(byVersion, guard, new Targets { IsRead = true, Newer = byVersion, Guard = guard });

        // Never judged: the approval's own rule stands, with and without targets.
        await Is(queuedLater, null, null);
        await Is(queuedLater, null, new Targets { IsRead = false });

        async Task Is(NewerRunSnapshot? newer, ApprovalGuard? guarded, Targets? targets)
        {
            var one = read with { Id = Guid.NewGuid() };
            var shown = ApprovalRules.WithTargets(one, targets);
            var answered = AnsweredApprovals.For(fixtures.Connection);
            answered.Accepted(one.Id, new ApprovalAnswer(ApproverStatus.Approved, ApproverStatus.Pending, 1, DateTimeOffset.UnixEpoch)
            {
                IsJudged = shown.IsJudged,
                OwnNewer = shown.OwnNewer,
                Newer = shown.Newer,
                Guard = shown.Guard,
            });
            targets?.IsRead = false;
            var again = ApprovalRules.WithTargets(answered.Apply(one with { MyAnswer = ApproverStatus.Approved }), targets);
            await Assert.That((again.Newer, again.Guard)).IsEqualTo((newer, guarded));
        }
    }

    [Test]
    public async Task A_run_that_comes_after_my_answer_is_said_though_the_targets_are_read_no_more()
    {
        using var fixtures = new DefaultFixtures();
        var overruled = new NewerRunSnapshot(9132, "orders-api Deploy 9132", NewerRunProgress.Waiting, null);
        var later = overruled with { Id = 9140, Name = "orders-api Deploy 9140" };
        const string laterText = "A run queued later, orders-api Deploy 9140, is also waiting at Deploy to Test. Approving this one may deploy older code: approve the one you mean.";
        var judged = new NewerRunSnapshot(9135, "orders-api Deploy 9135", NewerRunProgress.Waiting, null, "v2.9.0 supersedes it.", IsByVersion: true);

        // Nothing superseded it when I answered, with and without a run that was overruled.
        foreach (var before in new[] { overruled, null })
        {
            await Is(before, null, before, null, null);
            await Is(before, null, later, later.Id, laterText);
        }

        // One was judged newer: it stays, with its button, and the later one is said under it.
        await Is(overruled, judged, overruled, judged.Id, "v2.9.0 supersedes it.");
        await Is(overruled, judged, judged with { Warning = null, IsByVersion = false }, judged.Id, "v2.9.0 supersedes it.");
        await Is(overruled, judged, later, judged.Id, $"v2.9.0 supersedes it. {laterText}");

        async Task Is(NewerRunSnapshot? own, NewerRunSnapshot? verdict, NewerRunSnapshot? ownSince, int? id, string? warning)
        {
            var targets = new Targets { IsRead = true, Newer = verdict };
            var one = SampleApproval.Pending with { Id = Guid.NewGuid(), Newer = own };
            var shown = ApprovalRules.WithTargets(one, targets);
            var answered = AnsweredApprovals.For(fixtures.Connection);
            answered.Accepted(one.Id, new ApprovalAnswer(ApproverStatus.Approved, ApproverStatus.Pending, 1, DateTimeOffset.UnixEpoch)
            {
                IsJudged = shown.IsJudged,
                OwnNewer = shown.OwnNewer,
                Newer = shown.Newer,
                Guard = shown.Guard,
            });
            targets.IsRead = false;

            // As read, and as a kept row is worked out again from what it shows.
            var again = ApprovalRules.WithTargets(answered.Apply(one with { MyAnswer = ApproverStatus.Approved, Newer = ownSince }), targets);
            foreach (var approval in new[] { again, ApprovalRules.WithTargets(answered.Apply(again), targets) })
            {
                var row = new ApprovalRowViewModel(one.Id);
                row.Update(approval, fixtures.Time.GetUtcNow());
                await Assert.That((approval.Newer?.Id, row.HasNewer)).IsEqualTo((id, id is not null));
                var box = ApprovalAttention.Of(approval, "You approved this.", isKept: true)!;
                await Assert.That((box.Detail?.Replace('\n', ' '), box.Status)).IsEqualTo((warning, warning is null ? StatusKind.Succeeded : StatusKind.Waiting));
            }
        }
    }

    [Test]
    public async Task One_answered_in_the_browser_says_that_it_was_not_compared_once_the_targets_are_read_no_more()
    {
        var read = SampleApproval.Pending with { MyAnswer = ApproverStatus.Approved };
        var released = ApprovalRules.WithTargets(read, new Targets());
        await Assert.That(ApprovalAttention.Of(released, "You already answered it: approved.", false)!.Detail!).Contains("What it deploys was not compared with what runs now.");
        var judged = ApprovalRules.WithTargets(read, new Targets { IsRead = true });
        await Assert.That(ApprovalAttention.Of(judged, "You already answered it: approved.", false)!.Detail!).DoesNotContain("not compared");
    }

    private sealed class Targets : IApprovalTargets
    {
        public event EventHandler? Changed
        {
            add { }
            remove { }
        }

        public bool IsRead { get; set; }

        public NewerRunSnapshot? Newer { get; init; }

        public ApprovalGuard? Guard { get; init; }

        public ApprovalReadState State => IsRead ? ApprovalReadState.Read : ApprovalReadState.Reading;

        public bool TryNewer(Guid approvalId, out NewerRunSnapshot? newer)
        {
            newer = Newer;
            return IsRead;
        }

        public ApprovalGuard? GuardOf(ApprovalSnapshot approval) => IsRead ? Guard : null;
    }

    [Test]
    public async Task A_stage_waiting_for_an_approval_I_answered_is_no_longer_waiting()
    {
        using var fixtures = new DefaultFixtures();
        var answered = AnsweredApprovals.For(fixtures.Connection);
        var stage = new DeployStageSnapshot("deploy_test", "Deploy to Test", DeployStageState.Waiting, null, null, 1, _plain);
        var run = new DeployRunSnapshot(1, 51, "p", "n", RunState.Running, "refs/heads/main", null, null, null, null, [], new Dictionary<string, string>(), "x", Stages: [stage]);
        var list = new DeploymentList([run], [], DeploymentList.CurrentVersion);

        await Assert.That(DeploymentOverlay.WithAnswers(list, answered.Answer)).IsSameReferenceAs(list);
        // Timed out after my answer: nothing was let through, so it does not run.
        answered.Accepted(_plain, new ApprovalAnswer(ApproverStatus.Approved, ApproverStatus.TimedOut, null, DateTimeOffset.UnixEpoch));
        await Assert.That(DeploymentOverlay.WithAnswers(list, answered.Answer)).IsSameReferenceAs(list);
        answered.Accepted(_plain, new ApprovalAnswer(ApproverStatus.Rejected, ApproverStatus.Rejected, null, DateTimeOffset.UnixEpoch));

        var shown = DeploymentOverlay.WithAnswers(list, answered.Answer).Runs[0].Stages![0];
        await Assert.That(shown.State).IsEqualTo(DeployStageState.Failed);
        await Assert.That(shown.StoppedBy).IsEqualTo(DeployStop.Rejected);
    }

    [Test]
    public async Task A_stage_with_two_approvals_waits_until_both_are_answered()
    {
        using var fixtures = new DefaultFixtures();
        var answered = AnsweredApprovals.For(fixtures.Connection);
        var second = Guid.NewGuid();
        var stage = new DeployStageSnapshot("deploy_test", "Deploy to Test", DeployStageState.Waiting, null, null, 1, _plain) { OtherApprovals = [second] };
        var run = new DeployRunSnapshot(1, 51, "p", "n", RunState.Running, "refs/heads/main", null, null, null, null, [], new Dictionary<string, string>(), "x", Stages: [stage]);
        var list = new DeploymentList([run], [], DeploymentList.CurrentVersion);

        answered.Accepted(_plain, new ApprovalAnswer(ApproverStatus.Approved, ApproverStatus.Approved, null, DateTimeOffset.UnixEpoch));
        var shown = DeploymentOverlay.WithAnswers(list, answered.Answer).Runs[0].Stages![0];
        await Assert.That((shown.State, shown.ApprovalId)).IsEqualTo((DeployStageState.Waiting, (Guid?)second));

        answered.Accepted(second, new ApprovalAnswer(ApproverStatus.Approved, ApproverStatus.Approved, null, DateTimeOffset.UnixEpoch));
        await Assert.That(DeploymentOverlay.WithAnswers(list, answered.Answer).Runs[0].Stages![0].State).IsEqualTo(DeployStageState.Running);
    }

    private static Task RejectAsync(DefaultFixtures fixtures, ApprovalSnapshot approval, Action? refresh) =>
        RejectAsync(fixtures.Connection, approval, refresh);

    private static async Task RejectAsync(ActiveConnection connection, ApprovalSnapshot approval, Action? refresh)
    {
        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(RejectDeployment.Create(connection, approval, refresh));
        pipeline.Confirm();
        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
    }
}
