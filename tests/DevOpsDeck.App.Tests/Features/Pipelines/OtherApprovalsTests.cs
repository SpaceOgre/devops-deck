using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// The deploy approvals waiting for others: the rule for who may answer one, what the list reads with their group closed
/// and open, the words of their rows and dialogs, and the answer, read again before it is sent.
/// </summary>
public class OtherApprovalsTests
{
    private static readonly Guid _a115 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a115");
    private static readonly Guid _a129 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a129");
    private static readonly Guid _a132 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a132");
    private static readonly Guid _me = DefaultFixtures.Me;
    private static readonly IdentityRef _meRef = Person(_me.ToString(), "Alex Example");
    private static readonly IdentityRef _robin = Person("5a3c1e00-0000-4000-8000-000000000002", "Robin Sample");
    private static readonly IdentityRef _group = Person("5a3c1e00-0000-4000-8000-000000000301", "[Sample Project]\\Release approvers") with { IsContainer = true };

    private static IdentityRef Person(string id, string name) => new(id, name, null, null, null);

    private static ApprovalStep Step(IdentityRef assigned, ApprovalPermissions permissions, ApprovalStatus status = ApprovalStatus.Pending, IdentityRef? actual = null) =>
        new(assigned, actual, status, null, null, null, 1, permissions);

    private static Approval Approval(ApprovalPermissions permissions, IReadOnlyList<IdentityRef>? blocked = null, params ApprovalStep[] steps) =>
        new(Guid.NewGuid(), ApprovalStatus.Pending, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, ApprovalExecutionOrder.AnyOrder, 1, null, blocked ?? [], steps, permissions, null);

    [Test]
    [Arguments(ApprovalPermissions.None, false)]
    [Arguments(ApprovalPermissions.View, false)]
    [Arguments(ApprovalPermissions.Reassign, false)]
    [Arguments(ApprovalPermissions.ResourceAdmin, false)]
    [Arguments(ApprovalPermissions.QueueBuild, false)]
    [Arguments(ApprovalPermissions.View | ApprovalPermissions.ResourceAdmin | ApprovalPermissions.Reassign, false)]
    [Arguments(ApprovalPermissions.Update, true)]
    [Arguments(ApprovalPermissions.View | ApprovalPermissions.Update, true)]
    public async Task Only_update_lets_me_answer_another_persons_approval(ApprovalPermissions permissions, bool may)
    {
        await Assert.That(ApprovalRules.CanApproveForOthers(Approval(permissions, steps: Step(_robin, ApprovalPermissions.View)), _me)).IsEqualTo(may);
        await Assert.That(ApprovalRules.CanApproveForOthers(Approval(ApprovalPermissions.View, steps: Step(_robin, permissions)), _me)).IsEqualTo(may);
    }

    [Test]
    public async Task Blocked_answered_not_my_turn_or_not_pending_is_only_see()
    {
        var update = ApprovalPermissions.View | ApprovalPermissions.Update;

        await Assert.That(ApprovalRules.CanApproveForOthers(Approval(update, [_meRef], Step(_robin, update)), _me)).IsFalse();
        var answered = Approval(update, steps: [Step(_group, update, ApprovalStatus.Approved, _meRef), Step(_robin, update)]);
        await Assert.That(ApprovalRules.CanApproveForOthers(answered, _me)).IsFalse();
        await Assert.That(ApprovalRules.IsForOthers(answered, _me)).IsTrue();
        var later = Approval(update, steps: [Step(_robin, update), Step(_meRef, update, ApprovalStatus.Uninitiated)]);
        await Assert.That(ApprovalRules.CanApproveForOthers(later, _me)).IsFalse();
        var done = Approval(update, steps: Step(_robin, update)) with { Status = ApprovalStatus.Approved };
        await Assert.That(ApprovalRules.CanApproveForOthers(done, _me)).IsFalse();
        await Assert.That(ApprovalRules.IsForOthers(done, _me)).IsFalse();

        // Update on a step already answered by someone else gives nothing.
        var spent = Approval(ApprovalPermissions.View, steps: [Step(_robin, update, ApprovalStatus.Approved, _robin), Step(_group, ApprovalPermissions.View)]);
        await Assert.That(ApprovalRules.CanApproveForOthers(spent, _me)).IsFalse();
    }

    [Test]
    public async Task A_group_I_may_answer_stays_mine_and_a_person_with_update_is_for_others()
    {
        var update = ApprovalPermissions.View | ApprovalPermissions.Update;

        await Assert.That(ApprovalRules.IsForOthers(Approval(update, steps: Step(_group, update)), _me)).IsFalse();
        await Assert.That(ApprovalRules.IsForOthers(Approval(update, steps: Step(_robin, update)), _me)).IsTrue();
        await Assert.That(ApprovalRules.IsForOthers(Approval(ApprovalPermissions.View, steps: Step(_group, ApprovalPermissions.View)), _me)).IsTrue();
    }

    [Test]
    public async Task Names_leave_out_a_groups_project_and_are_put_in_words()
    {
        await Assert.That(ApprovalRules.ShortName(_group.DisplayName!)).IsEqualTo("Release approvers");
        await Assert.That(ApprovalRules.ShortName("Robin Sample")).IsEqualTo("Robin Sample");
        await Assert.That(ApprovalRules.Names(["A"])).IsEqualTo("A");
        await Assert.That(ApprovalRules.Names(["A", "B"])).IsEqualTo("A and B");
        await Assert.That(ApprovalRules.Names(["A", "B", "C"])).IsEqualTo("A, B and C");
    }

    private static Task<ApprovalList> LoadAsync(DefaultFixtures fixtures, bool open, ApprovalList? previous = null) =>
        LoadApprovals.RunAsync(fixtures.Connection, previous, open, CancellationToken.None);

    [Test]
    public async Task With_the_group_closed_the_others_are_counted_without_a_request_more_than_mine()
    {
        using var mine = new DefaultFixtures();
        using var fixtures = new DefaultFixtures();
        await LoadApprovals.RunAsync(mine.Connection, null, CancellationToken.None);

        var list = await LoadAsync(fixtures, open: false);

        await Assert.That(list.Others!.Select(a => a.Id)).IsEquivalentTo([_a115, _a132, _a129], CollectionOrdering.Matching);
        await Assert.That(list.OthersTotal).IsEqualTo(3);
        await Assert.That(list.OthersRead).IsFalse();
        await Assert.That(list.Others!.All(a => a.ForOthers && a.Run is null)).IsTrue();
        await Assert.That(fixtures.Requests).IsEquivalentTo(mine.Requests, CollectionOrdering.Any);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(11);
    }

    [Test]
    public async Task With_the_group_open_their_runs_stages_and_checks_are_read_and_the_checks_only_once()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadAsync(fixtures, open: true);

        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
        await Assert.That(list.OthersRead).IsTrue();
        await Assert.That(list.OthersError).IsNull();
        await Assert.That(list.Approvals.Count).IsEqualTo(2);
        await Assert.That(list.Others!.Select(a => (a.RunName, a.StageText, a.Resource!, a.CanAnswer))).IsEquivalentTo(
        [
            ("20261209.0", "Deploy to Prod", "Prod", true),
            ("release-20261214.3", "Deploy to Prod", "Prod", false),
            ("20261214.4", "Deploy to Prod", "Prod", false),
        ], CollectionOrdering.Matching);
        await Assert.That(list.Others![0].TimeoutMinutes).IsNull();
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/checks/runs/", StringComparison.Ordinal))).IsEqualTo(5);

        var before = fixtures.Requests.Count;
        await LoadAsync(fixtures, open: true, list);
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/checks/", StringComparison.Ordinal))).IsFalse();

        // Closed again: what was read is kept, and only mine are read.
        before = fixtures.Requests.Count;
        var closed = await LoadAsync(fixtures, open: false, list);
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(7);
        await Assert.That(closed.Others![0].Resource).IsEqualTo("Prod");
    }

    [Test]
    public async Task A_failure_to_read_the_others_says_so_and_keeps_mine()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Status = (_, uri) => uri.Contains("buildIds=9115", StringComparison.Ordinal)
            ? System.Net.HttpStatusCode.Forbidden
            : null;

        var list = await LoadAsync(fixtures, open: true);

        await Assert.That(list.OthersError).IsNotNull();
        await Assert.That(list.OthersRead).IsFalse();
        await Assert.That(list.Others!.Count).IsEqualTo(3);
        await Assert.That(list.Approvals.All(a => a.Run is not null)).IsTrue();
        await Assert.That(list.Others!.All(a => a.Details == ApprovalReadState.Failed)).IsTrue();

        // Mine were read first and only once.
        await Assert.That(fixtures.Requests.Count(r => r.Contains("buildIds=9130", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("builds/9130/timeline", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    [Arguments("builds/9115/timeline")]
    [Arguments("checks/runs/5a3c1e00-0000-4000-8000-00000000c115")]
    public async Task One_part_that_fails_leaves_that_approval_alone_unanswerable(string part)
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Status = (_, uri) => uri.Contains(part, StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;

        var list = await LoadAsync(fixtures, open: true);

        var a115 = list.Others!.Single(a => a.Id == _a115);
        await Assert.That(a115.Details).IsEqualTo(ApprovalReadState.Failed);
        await Assert.That(ApproveDeployment.Check(a115).Reason)
            .IsEqualTo("Its run and stage could not be read, so it cannot be answered here now. It is tried again within a minute, or open it in the browser.");
        await Assert.That(RejectDeployment.Check(a115).CanRun).IsFalse();
        await Assert.That(list.Others!.Where(a => a.Id != _a115).All(a => a.Details == ApprovalReadState.Read)).IsTrue();
    }

    [Test]
    public async Task A_cached_list_never_counts_as_read()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures, open: true);

        var json = System.Text.Json.JsonSerializer.Serialize(list, ApprovalsJsonContext.Default.ApprovalList);
        var cached = System.Text.Json.JsonSerializer.Deserialize(json, ApprovalsJsonContext.Default.ApprovalList)!;

        await Assert.That(cached.OthersRead).IsFalse();
        await Assert.That(cached.Others!.All(a => a.Details == ApprovalReadState.Reading && !a.ResourceRead)).IsTrue();
        await Assert.That(ApproveDeployment.Check(cached.Others![0]).Reason).IsEqualTo("Its run and stage are still being read.");
    }

    [Test]
    public async Task Approvers_in_order_are_named_in_turn()
    {
        using var fixtures = new DefaultFixtures();
        var a129 = (await LoadAsync(fixtures, open: true)).Others!.Single(a => a.Id == _a129);
        var inOrder = a129 with
        {
            InSequence = true,
            Approvers = [a129.Approvers[0] with { Status = ApproverStatus.Pending }, a129.Approvers[1] with { Status = ApproverStatus.NotYet }],
        };

        await Assert.That(ApprovalRules.Asked(inOrder)).IsEqualTo("Noor Sample");
        await Assert.That(ApprovalRules.WaitingForLine(inOrder, "1d")).IsEqualTo("Waiting for Noor Sample, then Ivo Sample, 1d ago");
        await Assert.That(ApprovalRules.AskedSentence(inOrder)).StartsWith("Asked: Noor Sample, then Ivo Sample.");
        await Assert.That(ApproveDeployment.Create(fixtures.Connection, inOrder, null).Title).IsEqualTo("Approve for Noor Sample?");
    }

    [Test]
    public async Task Notifications_hear_of_mine_only()
    {
        using var fixtures = new DefaultFixtures();
        var foreground = await LoadAsync(fixtures, open: true);

        var heard = await LoadApprovals.ForNotificationsAsync(fixtures.Connection, null, foreground, CancellationToken.None);

        await Assert.That(heard.Approvals.Any(a => a.ForOthers)).IsFalse();
        await Assert.That(heard.Approvals.Count).IsEqualTo(2);
        await Assert.That(heard.Others).IsNull();
    }

    [Test]
    public async Task Rows_say_the_target_who_is_waited_for_and_how_long()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures, open: true);
        var a115 = list.Others!.Single(a => a.Id == _a115);
        var a129 = list.Others!.Single(a => a.Id == _a129);

        await Assert.That(ApprovalRules.TargetLine(a115)).IsEqualTo("orders-api Deploy to Prod, v2.7.1");
        await Assert.That(ApprovalRules.WaitingForLine(a115, "5d")).IsEqualTo("Waiting for Lee Sample, 5d ago");
        await Assert.That(ApprovalRules.WaitingForLine(a129, "12h")).IsEqualTo("1 of 2 approved: Noor Sample. Waiting for Ivo Sample");
        await Assert.That(ApprovalRules.WaitingForLine(a115 with { MyAnswer = ApproverStatus.Approved }, "now"))
            .IsEqualTo("You approved. Waiting for Lee Sample, just now");
        await Assert.That(ApprovalRules.WaitingForLine(list.Approvals[0], "2d")).IsEqualTo("Requested by Robin Sample, 2d ago");
        await Assert.That(ApprovalRules.AskedSentence(a115)).IsEqualTo("Asked: Lee Sample. You are allowed to approve for them.");
        await Assert.That(ApprovalRules.AskedSentence(a129)).IsEqualTo("Asked: Ivo Sample. You can see this, but Azure DevOps does not let you answer it.");
    }

    [Test]
    public async Task Only_see_is_refused_with_its_reason()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures, open: true);
        var a132 = list.Others!.Single(a => a.Id == _a132);

        await Assert.That(ApproveDeployment.Check(a132).CanRun).IsFalse();
        await Assert.That(ApproveDeployment.Check(a132).Reason).StartsWith("Azure DevOps does not let you answer it");
        await Assert.That(RejectDeployment.Check(a132).CanRun).IsFalse();
    }

    [Test]
    public async Task Approving_for_others_names_them_reads_the_approval_again_and_sends_the_usual_fields()
    {
        using var fixtures = new DefaultFixtures();
        var approval = (await LoadAsync(fixtures, open: true)).Others!.Single(a => a.Id == _a115);
        var action = ApproveDeployment.Create(fixtures.Connection, approval, null);

        await Assert.That(action.Kind).IsEqualTo(ActionKind.Confirmed);
        await Assert.That(action.Title).IsEqualTo("Approve for Lee Sample?");
        await Assert.That(action.Consequence).StartsWith(
            "Your answer is recorded in your own name. If it completes the approval of Deploy to Prod of orders-api Deploy 20261209.0, Deploy to Prod starts on Prod");
        await Assert.That(action.Warning).StartsWith("A run queued later");
        await Assert.That(action.DetailsFor("")).Contains("""[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a115","status":"approved"}]""");

        var before = fixtures.Requests.Count;
        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(action);
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        var after = fixtures.Requests.Skip(before).ToList();
        await Assert.That(after.Count).IsEqualTo(2);
        await Assert.That(after[0]).StartsWith("GET Sample Project/_apis/pipelines/approvals/5a3c1e00-0000-4000-8000-00000000a115?");
        await Assert.That(fixtures.Bodies.Single(b => b.Method == "PATCH").Body)
            .IsEqualTo("""[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a115","status":"approved"}]""");
    }

    [Test]
    public async Task Rejecting_for_others_names_them_too()
    {
        using var fixtures = new DefaultFixtures();
        var approval = (await LoadAsync(fixtures, open: true)).Others!.Single(a => a.Id == _a115);

        var action = RejectDeployment.Create(fixtures.Connection, approval, null);

        await Assert.That(action.Kind).IsEqualTo(ActionKind.Confirmed);
        await Assert.That(action.Title).IsEqualTo("Reject for Lee Sample?");
        await Assert.That(action.IsDestructive).IsTrue();
        await Assert.That(action.Consequence).StartsWith("Your answer is recorded in your own name. Deploy to Prod fails");

        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(action);
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies.Single(b => b.Method == "PATCH").Body)
            .IsEqualTo("""[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a115","status":"rejected"}]""");
    }

    [Test]
    [Arguments("\"status\": \"pending\"", "\"status\": \"approved\"", "It is no longer pending")]
    [Arguments("view, update", "view", "Azure DevOps no longer lets you answer it")]
    public async Task An_approval_that_changed_in_between_is_not_answered(string from, string to, string says)
    {
        using var fixtures = new DefaultFixtures();
        var approval = (await LoadAsync(fixtures, open: true)).Others!.Single(a => a.Id == _a115);
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/approvals/5a3c1e00-0000-4000-8000-00000000a115", StringComparison.Ordinal)
            ? body.Replace(from, to, StringComparison.Ordinal)
            : body;
        var refreshed = 0;

        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(ApproveDeployment.Create(fixtures.Connection, approval, () => refreshed++));
        pipeline.Confirm();
        await running;

        await Assert.That(fixtures.Bodies.Any(b => b.Method == "PATCH")).IsFalse();
        await Assert.That(pipeline.LastResult!.Message).Contains(says);
        await Assert.That(refreshed).IsEqualTo(1);
    }
}
