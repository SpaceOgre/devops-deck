using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>What the panes of a deploy approval and of a deploy target say above their sections, and what is left to More.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ApprovalPaneTopTests
{
    [Test]
    public async Task Mine_shows_what_runs_now_what_comes_and_no_box()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-approval")).IsTrue();
        var pane = page.Approvals!.Detail;

        await Assert.That(pane.Selected!.HeaderText).IsEqualTo("Waits for your approval");
        await Assert.That(pane.Top.Title).IsEqualTo("orders-api to Test");
        await Assert.That(pane.Top.Attention).IsNull();
        await Assert.That(pane.Top.IsApprovePrimary).IsTrue();
        var row = pane.Top.Targets.Single();
        await Assert.That((row.Now, row.Comes, row.ComesNote, row.Verdict, row.IsWarning)).IsEqualTo(("v2.7.1", "v2.8.0", "comes", null, false));

        // Once what is new is read, when it was tagged is known; the run's own facts keep their place.
        await pane.WhenReadAsync();
        await Assert.That(pane.Top.Targets.Single().ComesNote).StartsWith("tagged ");
        await Assert.That(pane.News.Blocks.Single().Already).IsEqualTo("Already in v2.7.1: 4103");
        await Assert.That(pane.Selected.Branch).IsEqualTo("v2.8.0");
        await Assert.That(pane.Selected.HasCommit).IsTrue();
    }

    [Test]
    public async Task A_newer_run_is_said_first_with_its_button_and_for_others_nothing_is_the_coloured_button()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-superseded-approval")).IsTrue();
        var pane = page.Approvals!.Detail;
        await Assert.That(pane.Top.Attention!.Status).IsEqualTo(StatusKind.Waiting);
        await Assert.That(Said(pane.Top.Attention)).StartsWith(Flat(ApprovalRules.NewerWarning(pane.Selected!.Snapshot!)!));
        await Assert.That(pane.NewerLink).IsNotNull();

        await Assert.That(page.StartAction("select-other-approval:1")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(pane.Selected!.Snapshot!.ForOthers).IsTrue();
        await Assert.That(pane.Top.IsApprovePrimary).IsFalse();
        await Assert.That((pane.Top.ApproveText, pane.Top.RejectText)).IsEqualTo(("Approve for them…", "Reject…"));
        await Assert.That(Said(pane.Top.Attention)).Contains("Asked: Lee Sample");
    }

    [Test]
    public async Task The_box_says_the_most_important_thing_first_and_leaves_nothing_out()
    {
        var newer = new NewerRunSnapshot(9132, "web Deploy release-9132", NewerRunProgress.Waiting, null, "Newer.");
        var open = SampleApproval.Pending;
        var warned = open with { Newer = newer, Guard = new ApprovalGuard("Prod", "Not compared.") };

        await Assert.That(ApprovalAttention.Of(open, null, false)).IsNull();
        await Assert.That(Said(ApprovalAttention.Of(warned, "Not read.", false))).IsEqualTo("Newer. Not read. Not compared.");
        await Assert.That(Said(ApprovalAttention.Of(warned, null, false))).IsEqualTo("Newer. Not compared.");
        await Assert.That(Said(ApprovalAttention.Of(open with { Details = ApprovalReadState.Failed }, "Not read.", false))).IsEqualTo("Not read.");

        // Answered by me while another approver can still let it through: the warnings stay, under my answer.
        var answered = warned with { Answer = new ApprovalAnswer(ApproverStatus.Approved, ApproverStatus.Pending, 1, DateTimeOffset.UnixEpoch) };
        foreach (var kept in new[] { false, true })
        {
            var box = ApprovalAttention.Of(answered, "You approved this.", kept);
            await Assert.That(Said(box)).IsEqualTo("You approved this. Newer. Not compared.");
            await Assert.That(box!.Status).IsEqualTo(StatusKind.Waiting);
        }

        await Assert.That(Said(ApprovalAttention.Of(warned with { IsSending = true }, "Being sent.", false))).IsEqualTo("Being sent. Newer. Not compared.");
        await Assert.That(Said(ApprovalAttention.Of(warned with { MyAnswer = ApproverStatus.Approved }, "You already answered it.", false)))
            .IsEqualTo("You already answered it. It waits for Alex Example. Newer. Not compared.");
        await Assert.That(ApprovalAttention.Of(open with { Answer = answered.Answer }, "You approved this.", false)!.Status).IsEqualTo(StatusKind.Succeeded);

        // Over: the rest does not matter any more.
        foreach (var status in new[] { ApproverStatus.Approved, ApproverStatus.Rejected, ApproverStatus.TimedOut })
        {
            await Assert.That(Said(ApprovalAttention.Of(warned with { Status = status }, "It is no longer pending.", false))).IsEqualTo("It is no longer pending.");
            await Assert.That(Said(ApprovalAttention.Of(answered with { Status = status }, "You approved this.", true))).IsEqualTo("You approved this.");
        }

        await Assert.That(Said(ApprovalAttention.Of(warned with { MyAnswer = ApproverStatus.Rejected }, "You rejected this.", true))).IsEqualTo("You rejected this.");
    }

    [Test]
    public async Task After_my_answer_the_newer_run_is_said_while_others_can_still_approve_and_not_once_it_is_over()
    {
        foreach (var isLast in new[] { false, true })
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            // Two approvers are asked, in the read and in the answer to mine.
            fixtures.Capture.MapBody = (uri, body) => isLast ? body
                : uri.Contains("/approvals/5a3c1e00-0000-4000-8000-00000000a130", StringComparison.Ordinal) ? WithOneMore(JsonNode.Parse(body)!).ToJsonString()
                : uri.Contains("/approvals?", StringComparison.Ordinal) && !uri.Contains("state=", StringComparison.Ordinal) ? Answered(body)
                : body;
            using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130"), fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            var pane = tab.Detail;
            var warning = Flat(ApprovalRules.NewerWarning(pane.Selected!.Snapshot!)!);
            await Assert.That(pane.NewerLink).IsNotNull();

            // Nothing is read after it: what shows is what the answer said.
            await ApproveDeployment.Create(fixtures.Connection, pane.Selected.Snapshot!, null).Send(CancellationToken.None);
            var answer = AnsweredApprovals.For(fixtures.Connection).Answer(tab.Id)!;
            var guard = answer.Guard?.Warning is { } more ? " " + Flat(more) : string.Empty;
            await Assert.That(Said(pane.Top.Attention)).IsEqualTo(isLast ? answer.Text : $"{answer.Text} {warning}{guard}");
            await Assert.That(pane.NewerLink is null).IsEqualTo(isLast);
            await Assert.That(answer.Text.Contains("waiting for 1 more approver", StringComparison.Ordinal)).IsEqualTo(!isLast);

            // The approvers agree with it before anything is read again.
            await Assert.That(pane.Top.Approvals).IsEqualTo(isLast ? "1 of 1" : "1 of 2");
        }

        static string Answered(string body)
        {
            var root = JsonNode.Parse(body)!;
            WithOneMore(root["value"]![0]!);
            return root.ToJsonString();
        }

        static JsonNode WithOneMore(JsonNode approval)
        {
            approval["status"] = "pending";
            approval["minRequiredApprovers"] = 2;
            var other = approval["steps"]![0]!.DeepClone();
            other["status"] = "pending";
            other.AsObject().Remove("actualApprover");
            approval["steps"]!.AsArray().Add(other);
            return approval;
        }
    }

    [Test]
    public async Task A_side_tab_says_a_run_that_came_after_my_answer_and_opens_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var pane = tab.Detail;
        await Assert.That(pane.NewerLink).IsNull();

        // The answer goes through with others still to approve, and the tab's next read knows of a run queued since.
        await ApproveDeployment.Create(fixtures.Connection, pane.Selected!.Snapshot!, null).Send(CancellationToken.None);
        await Assert.That(pane.Selected.HasNewer).IsFalse();
        var later = new NewerRunSnapshot(9140, "orders-api Deploy 9140", NewerRunProgress.Waiting, null);
        var read = AnsweredApprovals.For(fixtures.Connection).Apply(pane.Selected.Snapshot! with { IsJudged = false, OwnNewer = null, Newer = later });
        pane.Selected.Update(ApprovalRules.WithTargets(read, test.Services.DeployTargets.ApprovalsOf(fixtures.Connection)), fixtures.Time.GetUtcNow());

        await Assert.That(pane.Selected.HasNewer).IsTrue();
        await Assert.That(Said(pane.Top.Attention)).Contains("A run queued later, orders-api Deploy 9140, is also waiting");
        await Assert.That(pane.NewerLink).IsNotNull();
    }

    [Test]
    public async Task A_side_tab_has_the_icon_of_its_pane_also_when_it_timed_out()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a124"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        await Assert.That(tab.Detail.Selected!.Snapshot!.Status).IsEqualTo(ApproverStatus.TimedOut);
        await Assert.That((tab.Status, tab.Detail.Top.Status)).IsEqualTo((StatusKind.Neutral, StatusKind.Neutral));
    }

    [Test]
    public async Task The_new_work_items_are_links_only_while_their_card_shows()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var pane = tab.Detail;
        await pane.WhenReadAsync();
        await Assert.That(pane.StartAction(ApprovalDetailViewModel.ShowNewAction)).IsTrue();
        await Assert.That(pane.Links.Count).IsEqualTo(8);

        await ApproveDeployment.Create(fixtures.Connection, pane.Selected!.Snapshot!, null).Send(CancellationToken.None);

        await Assert.That(pane.Top.HasTargets).IsFalse();
        await Assert.That(pane.Links.Count).IsEqualTo(pane.RunLinks.Count);
        await Assert.That(pane.News.Blocks.All(b => b.Links.Count == 0)).IsTrue();
        await Assert.That(pane.StartAction(ApprovalDetailViewModel.ShowNewAction)).IsFalse();
    }

    [Test]
    public async Task The_time_stands_out_when_the_pane_is_older_than_its_list_or_a_read_failed()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var read = new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);
        var row = new ApprovalRowViewModel(SampleApproval.Pending.Id);
        row.Update(SampleApproval.Pending, read);
        row.RecordFetch(read);
        var host = new Host(fixtures.Connection) { LastRead = (read + PaneAttention.OldAfter, false) };
        using var pane = new ApprovalDetailViewModel(host, test.Services.Actions, test.Launcher, test.Services.Clipboard, () => [row])
        {
            DeployTargets = test.Services.DeployTargets,
            News = new ApprovalNews(fixtures.Connection, test.Services.ApprovalContents, fixtures.Time, new AppVisibility()),
        };
        pane.Selected = row;

        await Assert.That(pane.Top.IsReadOld).IsFalse();
        host.LastRead = (read + PaneAttention.OldAfter + TimeSpan.FromSeconds(1), false);
        await Assert.That(pane.Top.IsReadOld).IsTrue();
        row.RecordFetch(host.LastRead.At);
        await Assert.That(pane.Top.IsReadOld).IsFalse();
        host.LastRead = (read, true);
        await Assert.That(pane.Top.IsReadOld).IsTrue();

        // One that is over is not read again: its time is right however old it is.
        row.Update(SampleApproval.Pending with { Status = ApproverStatus.TimedOut }, read);
        await Assert.That(pane.Top.IsReadOld).IsFalse();
    }

    [Test]
    public async Task What_comes_is_never_called_newer_when_it_is_older_the_same_or_not_known()
    {
        var target = new ApprovalTarget("orders-api", "Test")
        {
            Now = new ApprovalVersion("v2.7.1", true),
            Comes = new ApprovalVersion("v2.6.4", true),
            Change = ApprovalChange.Older,
            HasContents = true,
            PartsNote = "API only",
        };
        var approval = SampleApproval.Pending with { Targets = [target] };

        await Assert.That(Row(target)).IsEqualTo(new ApprovalTargetRow(null, "v2.7.1", "runs now", "v2.6.4", "comes · API only", "Older than what runs now: it goes back to v2.6.4.", true));
        await Assert.That(Row(target with { Change = ApprovalChange.Same }).Verdict).IsEqualTo("The same version runs now.");
        await Assert.That(Row(target with { Change = ApprovalChange.Unknown }).IsWarning).IsTrue();
        await Assert.That(Row(target with { Now = null, LastKnown = target.Now, Change = ApprovalChange.Unknown }))
            .IsEqualTo(new ApprovalTargetRow(null, "Not known", "what runs now; v2.7.1 when last known", "v2.6.4", "comes · API only", "It could not be compared with what runs now: it may be older.", true));

        await Assert.That(Row(target with { Now = null, LastKnown = target.Now, NotKnownSince = "since v2.7.2 was run again", Change = ApprovalChange.Unknown }).NowNote)
            .IsEqualTo("since v2.7.2 was run again; v2.7.1 when last known");

        // Only a newer one is read for what is new, and none of it is shown before the approval is read in full.
        await Assert.That(ApprovalNews.PairsOf(approval)).IsEmpty();
        await Assert.That(ApprovalNews.PairsOf(approval with { Targets = [target with { Change = ApprovalChange.Newer, HasContents = false }] })).IsEmpty();
        await Assert.That(ApprovalNews.PairsOf(approval with { Targets = [target with { Change = ApprovalChange.Newer }] }).Count).IsEqualTo(1);
        await Assert.That(ApprovalTargetRow.Of(approval with { Details = ApprovalReadState.Failed }, _ => null)).IsEmpty();

        // Two targets in one stage: a row each, named.
        var two = ApprovalTargetRow.Of(approval with { Targets = [target, target with { App = "orders-api docs" }] }, _ => null);
        await Assert.That(two.Select(r => r.Name!)).IsEquivalentTo(["orders-api to Test", "orders-api docs to Test"]);

        ApprovalTargetRow Row(ApprovalTarget one) => ApprovalTargetRow.Of(approval with { Targets = [one] }, _ => null).Single();
    }

    [Test]
    public async Task Without_known_targets_the_pane_is_the_pipelines_and_stages()
    {
        using var fixtures = new DefaultFixtures(otherTeam: true);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var panel = new ApprovalPanel(test.Services.Connection.Primary!, test.Services);
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.VisibleRows()[0];
        await panel.Detail.WhenReadAsync();
        var top = panel.Detail.Top;

        await Assert.That(top.Title).IsEqualTo(panel.Detail.Selected.Snapshot!.Pipeline);
        await Assert.That(top.HasTargets).IsFalse();
        await Assert.That(panel.Detail.News.HasAny).IsFalse();
        await Assert.That(top.Attention?.Title).IsNotEqualTo(string.Empty);
        await Assert.That(panel.Detail.Selected.Branch).IsNotEmpty();
    }

    [Test]
    public async Task Every_action_of_both_panes_is_a_button_or_in_More()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-approval")).IsTrue();
        var approval = page.Approvals!.Detail;
        await Assert.That(Missing(ApprovalActions.All, [approval.ApproveAction, approval.RejectAction], approval.Top.More)).IsEmpty();

        await Assert.That(page.StartAction("select-target:web/Prod")).IsTrue();
        var target = page.Targets.Detail;
        await Assert.That(Missing(DeploymentActions.All, [target.DeployAction, target.RedeployAction, target.RollBackAction], target.More)).IsEmpty();

        static IEnumerable<string> Missing(IReadOnlyList<ActionDescriptor> all, BoundAction[] buttons, IReadOnlyList<MenuEntry> more) =>
            all.Where(a => buttons.All(b => b.Action.Name != a.Name) && more.All(m => m.Keys != a.Shortcut || !m.Text.StartsWith(a.Label.Split(' ')[0], StringComparison.Ordinal))).Select(a => a.Name);
    }

    [Test]
    public async Task A_targets_box_says_what_supersedes_then_the_attempt_that_did_not_deploy()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pane = page.Targets.Detail;

        await Assert.That(page.StartAction("select-target:web/Prod")).IsTrue();
        await Assert.That(pane.Attention!.Status).IsEqualTo(StatusKind.Waiting);
        foreach (var line in pane.SupersededLines)
        {
            await Assert.That(Said(pane.Attention)).Contains(Flat(line));
        }

        await Assert.That(pane.Attention.Detail!).Contains("The last attempt did not deploy: main @ 3c4d5e6");
        await Assert.That(pane.FailedLink).IsNull();

        await Assert.That(page.StartAction("select-target:orders-api/Demo")).IsTrue();
        await Assert.That(pane.Attention).IsEqualTo(new PaneAttention(StatusKind.Failed, "The last attempt did not deploy: v2.7.1", $"Failed {PipelineRunRules.At(pane.Selected!.Target!.Failed!.Time)} · Robin Sample"));
        await Assert.That(pane.FailedLink).IsNotNull();

        await Assert.That(page.StartAction("select-target:search-indexer/Prod")).IsTrue();
        await Assert.That(pane.Attention).IsNull();
    }

    private sealed class Host(ActiveConnection connection) : IPipelineDetailHost
    {
        public ActiveConnection Connection => connection;

        public DateTimeOffset Now => DateTimeOffset.UnixEpoch;

        public (DateTimeOffset? At, bool Failed) LastRead { get; set; }

        public void RefreshNow()
        {
        }
    }

    private static string Flat(string text) => text.Replace('\n', ' ');

    private static string Said(PaneAttention? box) => box is null ? string.Empty : Flat(box.Detail is null ? box.Title : $"{box.Title} {box.Detail}");

    private static async Task<DeploymentsViewModel> OpenAsync(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var page = new DeploymentsViewModel(test.Services.Connection.Primary!, test.Services, null);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }
}
