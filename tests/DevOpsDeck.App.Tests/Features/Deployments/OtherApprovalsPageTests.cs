using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// The Deployments page's "Waiting for others" group: closed at first and free, open once asked and until the app closes,
/// one selection and j/k order with the rest of the page, kept through refreshes and moves between the groups.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class OtherApprovalsPageTests
{
    private static readonly Guid _a115 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a115");
    private static readonly Guid _a131 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131");
    private static readonly Guid _a132 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a132");

    [Test]
    public async Task The_group_starts_closed_with_its_count_and_reads_nothing_about_them()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.Approvals!.HasOthers).IsTrue();
        await Assert.That(page.Approvals!.OthersCount).IsEqualTo(3);
        await Assert.That(page.Approvals!.IsOthersOpen).IsFalse();
        await Assert.That(page.Approvals!.VisibleRows().Count).IsEqualTo(2);
        await Assert.That(fixtures.Requests.Any(r => r.Contains("c115", StringComparison.Ordinal) || r.Contains("buildIds=9115%2C9129", StringComparison.Ordinal))).IsFalse();

        // j goes from my approvals straight into the targets.
        page.MoveSelection(1);
        page.MoveSelection(1);
        await Assert.That(page.ShowsTarget).IsTrue();
    }

    [Test]
    public async Task Opening_the_group_reads_their_rows_and_puts_them_in_the_keys_order()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.FoldSelection(1)).IsTrue();
        await page.WhenLoadedAsync();

        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
        await Assert.That(page.Approvals!.VisibleRows().Count).IsEqualTo(5);
        await Assert.That(page.Approvals!.OtherRows.Select(r => (r.TargetLine, r.PermissionText))).IsEquivalentTo(
        [
            ("orders-api to Prod, v2.7.1", "You can approve"),
            ("web to Prod, release-20261214.3", "Only see"),
            ("orders-api to Prod, v2.7.2", "Only see"),
        ], CollectionOrdering.Matching);
        await Assert.That(page.Approvals!.OthersNote).IsNull();
        await Assert.That(page.Approvals!.OthersError).IsNull();

        page.MoveSelection(1);
        page.MoveSelection(1);
        await Assert.That(page.Approvals!.Detail.Selected!.Id).IsEqualTo(_a115);
        await Assert.That(page.ShowsApproval).IsTrue();
        await Assert.That(page.SubjectName).IsEqualTo("Deploy to Prod of orders-api Deploy 20261209.0");
        page.MoveSelection(1);
        page.MoveSelection(1);
        page.MoveSelection(1);
        await Assert.That(page.ShowsTarget).IsTrue();

        await Assert.That(page.FoldSelection(1)).IsFalse();
        await Assert.That(page.FoldSelection(-1)).IsTrue();
        await Assert.That(page.Approvals!.VisibleRows().Count).IsEqualTo(2);
    }

    [Test]
    public async Task The_group_stays_open_until_the_app_closes_and_is_read_only_while_its_page_shows()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using (var first = await OpenAsync(test))
        {
            await Assert.That(first.StartAction("show-other-approvals")).IsTrue();
            await first.WhenLoadedAsync();
        }

        using var page = await OpenAsync(test);

        await Assert.That(page.Approvals!.IsOthersOpen).IsTrue();
        await Assert.That(page.Approvals!.OtherRows.Count).IsEqualTo(3);

        page.OnHidden();
        var before = fixtures.Requests.Count;
        page.Refresh();
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("buildIds=9115", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task A_selected_approval_stays_selected_through_a_refresh()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.StartAction("select-other-approval:2")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.Approvals!.Detail.Selected!.Id).IsEqualTo(_a132);

        page.Refresh();
        await page.WhenLoadedAsync();
        await Assert.That(page.Approvals!.Detail.Selected!.Id).IsEqualTo(_a132);
        await Assert.That(page.StartAction("select-other-approval:9")).IsFalse();
    }

    [Test]
    public async Task My_selected_approval_that_moves_to_the_closed_group_opens_it_and_stays_selected()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-approval")).IsTrue();
        page.MoveSelection(-5);
        await Assert.That(page.Approvals!.Detail.Selected!.Id).IsEqualTo(_a131);

        // Meanwhile I approved a131 elsewhere: Robin Sample is still waited for.
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (!uri.Contains("/approvals?state=pending", StringComparison.Ordinal))
            {
                return body;
            }

            var json = System.Text.Json.Nodes.JsonNode.Parse(body)!;
            var step = json["value"]!.AsArray().Single(a => (string)a!["id"]! == _a131.ToString())!["steps"]![0]!;
            step["status"] = "approved";
            step["actualApprover"] = step["assignedApprover"]!.DeepClone();
            return json.ToJsonString();
        };
        page.Refresh();
        await Wait.UntilAsync(() => page.Approvals!.Rows.Count == 1 && page.Approvals!.IsOthersOpen);
        await page.WhenLoadedAsync();

        await Assert.That(page.Approvals!.IsOthersOpen).IsTrue();
        await Assert.That(page.Approvals!.Detail.Selected!.Id).IsEqualTo(_a131);
        await Assert.That(page.Approvals!.Detail.Selected.ForOthers).IsTrue();
        await Assert.That(page.Approvals!.Detail.Selected.PermissionText).IsEqualTo("Only see");
    }

    [Test]
    public async Task A_and_X_ask_for_one_I_may_answer_and_do_nothing_on_one_I_only_see()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        page.StartAction("select-other-approval:2");
        await page.WhenLoadedAsync();
        var detail = page.Approvals!.Detail;
        await Assert.That(detail.ApproveAction.Command.CanExecute(null)).IsFalse();
        await Assert.That(detail.RejectAction.Command.CanExecute(null)).IsFalse();
        await Assert.That(detail.UnavailableReason).StartsWith("Azure DevOps does not let you answer it");
        await Assert.That(page.StartAction("approve-deployment")).IsFalse();
        await Assert.That(page.StartAction("reject-deployment")).IsFalse();
        await Assert.That(test.Services.Actions.Pending).IsNull();

        page.StartAction("select-other-approval");
        await Assert.That(page.StartAction("approve-deployment")).IsTrue();
        await Assert.That(test.Services.Actions.Pending!.Title).IsEqualTo("Approve for Lee Sample?");
        test.Services.Actions.Cancel();
        await Wait.UntilAsync(() => !test.Services.Actions.IsBusy);
        await Assert.That(page.StartAction("reject-deployment")).IsTrue();
        await Assert.That(test.Services.Actions.Pending!.Title).IsEqualTo("Reject for Lee Sample?");
        test.Services.Actions.Cancel();
        await Assert.That(fixtures.Bodies.Any(b => b.Method == "PATCH")).IsFalse();
    }

    [Test]
    public async Task While_they_are_read_one_for_others_cannot_be_answered()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("buildIds=9115", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;

        await Assert.That(page.StartAction("select-other-approval")).IsTrue();

        await AssertOffAsync(page, test, "Reading…", "Its run and stage are still being read.");
        release.SetResult();
        await page.WhenLoadedAsync();
        await Wait.UntilAsync(() => page.Approvals!.Detail.Selected!.PermissionText == "You can approve");
        await Assert.That(page.Approvals!.Detail.ApproveAction.Command.CanExecute(null)).IsTrue();
    }

    [Test]
    public async Task A_cached_row_is_still_being_read_until_this_session_reads_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using (var first = await OpenAsync(test))
        {
            first.StartAction("show-other-approvals");
            await first.WhenLoadedAsync();
            await Assert.That(first.Approvals!.OtherRows[0].MayAnswer).IsTrue();
        }

        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/approvals?state=pending", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        test.Services.Connection.LoadSaved();
        using var page = new DeploymentsViewModel(test.Services.Connection.Current!, test.Services, null);
        page.OnShown();
        await Wait.UntilAsync(() => page.Approvals!.OtherRows.Count == 3);
        await Assert.That(page.StartAction("select-other-approval")).IsTrue();

        await AssertOffAsync(page, test, "Reading…", "Its run and stage are still being read.");
        release.SetResult();
        await Wait.UntilAsync(() => page.Approvals!.Detail.Selected!.PermissionText == "You can approve");
    }

    [Test]
    public async Task One_that_could_not_be_read_cannot_be_answered()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => uri.Contains("buildIds=9115", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        using var page = await OpenAsync(test);

        await Assert.That(page.StartAction("select-other-approval")).IsTrue();
        await page.WhenLoadedAsync();
        await Wait.UntilAsync(() => page.Approvals!.OthersError is not null);

        await AssertOffAsync(page, test, "Not read", "Its run and stage could not be read, so it cannot be answered here now. It is tried again within a minute, or open it in the browser.");
    }

    [Test]
    public async Task A_refresh_that_fails_takes_the_answer_away_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("select-other-approval");
        await page.WhenLoadedAsync();
        await Wait.UntilAsync(() => page.Approvals!.Detail.Selected!.MayAnswer);

        fixtures.Capture.Status = (_, uri) => uri.Contains("/approvals?state=pending", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        page.Refresh();
        await Wait.UntilAsync(() => !page.Approvals!.Detail.Selected!.MayAnswer);

        await AssertOffAsync(page, test, "Not read", "Its run and stage could not be read, so it cannot be answered here now. It is tried again within a minute, or open it in the browser.");
    }

    [Test]
    [Arguments(null, true)]
    [Arguments("builds/9115/timeline", false)]
    public async Task The_side_pane_tab_answers_only_what_it_read_in_full(string? fails, bool may)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => fails is not null && uri.Contains(fails, StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        test.Services.Connection.LoadSaved();
        using var tab = new ApprovalItemTab(_a115, test.Services.Connection.Current!, test.Services);

        tab.Refresh();
        await tab.WhenIdleAsync();

        await Assert.That(tab.Detail.ApproveAction.Command.CanExecute(null)).IsEqualTo(may);
        await Assert.That(tab.Detail.RejectAction.Command.CanExecute(null)).IsEqualTo(may);
        await Assert.That(tab.StartAction("approve-deployment")).IsEqualTo(may);
        test.Services.Actions.Cancel();
    }

    // A, X, the palette, the buttons and --action all go through these commands and StartAction.
    private static async Task AssertOffAsync(DeploymentsViewModel page, TestServices test, string badge, string reason)
    {
        var detail = page.Approvals!.Detail;
        await Assert.That(detail.Selected!.PermissionText).IsEqualTo(badge);
        await Assert.That(detail.ApproveAction.Command.CanExecute(null)).IsFalse();
        await Assert.That(detail.RejectAction.Command.CanExecute(null)).IsFalse();
        await Assert.That(detail.UnavailableReason).IsEqualTo(reason);
        await Assert.That(detail.Selected.AskedSentence).IsEqualTo("Asked: Lee Sample.");

        // The browser needs the run's id only, so the way out the reason names is open.
        await Assert.That(detail.OpenAction.Command.CanExecute(null)).IsTrue();
        await Assert.That(page.StartAction("approve-deployment")).IsFalse();
        await Assert.That(page.StartAction("reject-deployment")).IsFalse();
        await Assert.That(test.Services.Actions.Pending).IsNull();
    }

    [Test]
    public async Task With_nothing_waiting_for_others_there_is_no_group()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.Approvals!.HasOthers).IsFalse();
        await Assert.That(page.Approvals!.IsShown).IsFalse();
        await Assert.That(page.StartAction("show-other-approvals")).IsFalse();
        await Assert.That(page.FoldSelection(1)).IsFalse();
    }

    [Test]
    public async Task Home_has_no_group_for_others_even_after_it_was_opened()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.OtherApprovalsOpen = true;
        test.Services.Connection.LoadSaved();
        using var home = new ApprovalPanel(test.Services.Connection.Current!, test.Services) { IsPageVisible = true };
        await home.WhenLoadedAsync();

        await Assert.That(home.HasOthers).IsFalse();
        await Assert.That(home.IsOthersOpen).IsFalse();
        await Assert.That(home.VisibleRows().Count).IsEqualTo(2);
        await Assert.That(fixtures.Requests.Any(r => r.Contains("c115", StringComparison.Ordinal))).IsFalse();
    }

    private static async Task<DeploymentsViewModel> OpenAsync(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var page = new DeploymentsViewModel(test.Services.Connection.Current!, test.Services, null);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }
}
