using System.Net;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// The pending approvals, their runs and timelines are read once a round for the approvals and the deploy targets, without
/// either ever getting an answer older than it says, or one from before F5 or an answered approval.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ApprovalRoundTests
{
    private readonly object _approvals = new();
    private readonly object _targets = new();

    [Test]
    public async Task Two_lists_that_poll_every_30_seconds_share_every_round_whatever_the_time_between_them()
    {
        foreach (var offset in new[] { 0, 1, 14, 15, 16, 29 })
        {
            using var fixtures = new DefaultFixtures();
            var rounds = ApprovalRounds.For(fixtures.Connection, fixtures.Time);
            var seen = new HashSet<ApprovalRound> { rounds.Join(_approvals).Round };
            for (var poll = 0; poll < 10; poll++)
            {
                fixtures.Time.Advance(TimeSpan.FromSeconds(offset));
                seen.Add(rounds.Join(_targets).Round);
                fixtures.Time.Advance(TimeSpan.FromSeconds(30 - offset));
                seen.Add(rounds.Join(_approvals).Round);
            }

            // 21 reads in 11 rounds at most: one each 30 s.
            await Assert.That(seen.Count).IsLessThanOrEqualTo(11).Because($"offset {offset} s");
        }
    }

    [Test]
    public async Task A_list_never_gets_the_same_round_twice_and_one_joined_says_when_it_started()
    {
        using var fixtures = new DefaultFixtures();
        var rounds = ApprovalRounds.For(fixtures.Connection, fixtures.Time);
        var started = fixtures.Time.GetUtcNow();
        var (first, own) = rounds.Join(_approvals);
        fixtures.Time.Advance(TimeSpan.FromSeconds(5));
        var (joined, readAt) = rounds.Join(_targets);
        var (again, _) = rounds.Join(_targets);

        await Assert.That(own).IsNull();
        await Assert.That(joined).IsSameReferenceAs(first);
        await Assert.That(readAt).IsEqualTo(started);
        await Assert.That(again).IsNotSameReferenceAs(first);
    }

    [Test]
    public async Task After_outdate_and_for_an_approval_it_does_not_hold_a_round_is_not_joined()
    {
        using var fixtures = new DefaultFixtures();
        var rounds = ApprovalRounds.For(fixtures.Connection, fixtures.Time);
        var (first, _) = rounds.Join(_approvals);
        rounds.Outdate();
        var (second, _) = rounds.Join(_targets);
        await Assert.That(second).IsNotSameReferenceAs(first);

        var pending = await second.PendingAsync(CancellationToken.None);
        rounds.OutdateWithout(pending[0].Id);
        await Assert.That(rounds.Join(_approvals).Round).IsSameReferenceAs(second);
        rounds.OutdateWithout(Guid.NewGuid());
        await Assert.That(rounds.Join(new object()).Round).IsNotSameReferenceAs(second);
    }

    [Test]
    public async Task A_failed_read_reaches_both_and_is_not_kept()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Status = (_, uri) => uri.Contains("/approvals?state=pending", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        var rounds = ApprovalRounds.For(fixtures.Connection, fixtures.Time);
        var first = rounds.Join(_approvals).Round;
        var second = rounds.Join(_targets).Round;
        await Assert.That(async () => await first.PendingAsync(CancellationToken.None)).Throws<AdoApiException>();

        fixtures.Capture.Status = null;
        var next = rounds.Join(new object()).Round;

        await Assert.That(second).IsSameReferenceAs(first);
        await Assert.That(next).IsNotSameReferenceAs(first);
        await Assert.That((await next.PendingAsync(CancellationToken.None)).Count).IsGreaterThan(0);
    }

    [Test]
    public async Task A_runs_timeline_is_read_once_while_it_runs_and_anew_once_it_has_finished()
    {
        using var fixtures = new DefaultFixtures();
        var round = new ApprovalRound(fixtures.Connection, fixtures.Time);

        await round.TimelineAsync(9130, isCompleted: false, CancellationToken.None);
        await round.TimelineAsync(9130, isCompleted: false, CancellationToken.None);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(1);

        // The deploy targets keep a finished run's stages for good: never those from before it finished.
        await round.TimelineAsync(9130, isCompleted: true, CancellationToken.None);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Runs_a_round_has_are_not_read_again_and_a_failed_read_of_them_is()
    {
        using var fixtures = new DefaultFixtures();
        var round = new ApprovalRound(fixtures.Connection, fixtures.Time);
        fixtures.Capture.Status = (_, _) => HttpStatusCode.Forbidden;
        await Assert.That(async () => await round.RunsAsync([9130, 9131], CancellationToken.None)).Throws<AdoApiException>();
        fixtures.Capture.Status = null;
        await round.RunsAsync([9130, 9131], CancellationToken.None);
        var sent = fixtures.Requests.Count;

        await Assert.That((await round.RunsAsync([9131], CancellationToken.None)).Select(r => r.Id)).IsEquivalentTo([9131]);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(sent);
    }

    [Test]
    public async Task The_deployments_page_says_the_time_of_the_part_another_list_read_and_F5_reads_both()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;
        using var approvals = ApprovalLists.Acquire(connection, test.Services.Sync);
        await approvals.Value.WhenLoadedAsync();
        await test.Sync.WhenSettledAsync();
        var read = test.Time.GetUtcNow();
        test.Time.Advance(TimeSpan.FromSeconds(10));

        using var targets = DeploymentLists.Acquire(connection, test.Services.Sync);
        await targets.Value.WhenLoadedAsync();
        await Assert.That(Pending()).IsEqualTo(1);
        await Assert.That(targets.Value.Source.LastUpdated).IsEqualTo(read);

        await test.Sync.RefreshedAsync(() =>
        {
            approvals.Value.RefreshNow();
            targets.Value.RefreshNow();
        });
        await Assert.That(Pending()).IsEqualTo(2);
        await Assert.That(targets.Value.Source.LastUpdated).IsEqualTo(test.Time.GetUtcNow());
        await Assert.That(approvals.Value.Source.LastUpdated).IsEqualTo(test.Time.GetUtcNow());

        int Pending() => fixtures.Requests.Count(r => r.Contains("/approvals?state=pending", StringComparison.Ordinal));
    }

    [Test]
    public async Task An_answered_approval_leaves_at_once_and_ends_the_round()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;
        using var approvals = ApprovalLists.Acquire(connection, test.Services.Sync);
        await approvals.Value.WhenLoadedAsync();
        await test.Sync.WhenSettledAsync();
        var id = approvals.Value.Rows[0].Id;
        var answered = AnsweredApprovals.For(connection);

        answered.TryStart(id);
        answered.Accepted(id, new ApprovalAnswer(ApproverStatus.Approved, ApproverStatus.Approved, null, test.Time.GetUtcNow()));

        await Assert.That(approvals.Value.Rows.Select(r => r.Id)).DoesNotContain(id);
        await Assert.That(ApprovalRounds.For(connection, test.Time).Join(_targets).ReadAt).IsNull();
    }

    [Test]
    [Arguments("select-run:9120", "cancel-run")]
    [Arguments("select-run:9144", "rerun-failed")]
    public async Task A_cancel_or_a_rerun_from_the_run_pane_ends_the_round(string select, string action)
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await PipelinesPageTests.OpenAsync(test);
        await Assert.That(page.StartAction(select)).IsTrue();
        await page.WhenLoadedAsync();
        var rounds = ApprovalRounds.For(test.Services.Connection.Primary!, test.Time);
        rounds.Join(_approvals);

        await Assert.That(page.StartAction(action)).IsTrue();
        await test.Services.Actions.WhenConfirmingAsync();
        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(rounds.Join(_targets).ReadAt).IsNull();
    }

    [Test]
    public async Task Another_connection_never_joins_a_round_of_the_one_before()
    {
        using var one = new DefaultFixtures();
        using var other = new DefaultFixtures();
        var (first, _) = ApprovalRounds.For(one.Connection, one.Time).Join(_approvals);

        await Assert.That(ApprovalRounds.For(other.Connection, other.Time).Join(_targets).Round).IsNotSameReferenceAs(first);
    }
}
