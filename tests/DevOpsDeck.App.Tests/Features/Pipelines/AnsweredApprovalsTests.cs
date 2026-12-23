using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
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
        var connection = test.Services.Connection.Current!;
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
    public async Task A_stage_waiting_for_an_approval_I_answered_is_no_longer_waiting()
    {
        using var fixtures = new DefaultFixtures();
        var answered = AnsweredApprovals.For(fixtures.Connection);
        var stage = new DeployStageSnapshot("deploy_test", "Deploy to Test", DeployStageState.Waiting, null, null, 1, _plain);
        var run = new DeployRunSnapshot(1, 51, "p", "n", RunState.Running, "refs/heads/main", null, null, null, null, [], new Dictionary<string, string>(), "x", Stages: [stage]);
        var list = new DeploymentList([run], [], DeploymentList.CurrentVersion);

        await Assert.That(DeploymentOverlay.WithAnswers(list, answered)).IsSameReferenceAs(list);
        answered.Accepted(_plain, new ApprovalAnswer(ApproverStatus.Rejected, ApproverStatus.Rejected, null, DateTimeOffset.UnixEpoch));

        var shown = DeploymentOverlay.WithAnswers(list, answered).Runs[0].Stages![0];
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
        var shown = DeploymentOverlay.WithAnswers(list, answered).Runs[0].Stages![0];
        await Assert.That((shown.State, shown.ApprovalId)).IsEqualTo((DeployStageState.Waiting, (Guid?)second));

        answered.Accepted(second, new ApprovalAnswer(ApproverStatus.Approved, ApproverStatus.Approved, null, DateTimeOffset.UnixEpoch));
        await Assert.That(DeploymentOverlay.WithAnswers(list, answered).Runs[0].Stages![0].State).IsEqualTo(DeployStageState.Running);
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
