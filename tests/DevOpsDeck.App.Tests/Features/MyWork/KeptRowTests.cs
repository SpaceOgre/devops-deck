using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.MyWork;

/// <summary>
/// What the user reads on home stays until they choose something else (<see cref="RowSelection{TRow}.Kept"/>): each kind
/// that leaves its list, by an action here or by a refresh, with its reason, its reads and its actions.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class KeptRowTests
{
    [Test]
    public async Task Approving_then_setting_auto_complete_on_the_same_pull_request_with_a_refresh_between()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        Change(fixtures, IsReviewing, 4826, pr => pr.AsObject().Remove("autoCompleteSetBy"));
        EditOne(fixtures, 4826, pr => pr.AsObject().Remove("autoCompleteSetBy"));
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PullRequests!;
        var row = panel.NeedsMyReview.Single(r => r.Id == 4826);
        Select(panel.Detail.Selection, row);
        await Assert.That(home.StartAction("tab:files")).IsTrue();
        await panel.Detail.AllLoaded;
        var place = panel.NeedsMyReview.IndexOf(row);
        var listed = panel.NeedsMyReview.Listed;
        var statuses = ReadsOf(fixtures, "/pullRequests/4826/statuses");

        var parked = await panel.Lists.ReviewingSource.ParkedAsync();
        Change(fixtures, IsReviewing, 4826, pr => Vote(pr, 10));
        await RunAsync(test, home, "approve");
        await panel.Lists.ReviewingSource.ParkedAsync(parked.Number);
        await home.WhenLoadedAsync();

        await Assert.That(home.Selected).IsSameReferenceAs(row);
        await Assert.That(panel.NeedsMyReview.IndexOf(row)).IsEqualTo(place);
        await Assert.That(row.KeptReason).IsEqualTo("Approved by you");
        await Assert.That(row.IsMuted).IsTrue();
        await Assert.That(panel.NeedsMyReview.Listed).IsEqualTo(listed - 1);
        await Assert.That(panel.Detail.Tab).IsEqualTo(PullRequestTab.Files);

        // My lists still have it (home only does not show it there): the pane reads its details as for any row, once.
        await Assert.That(ReadsOf(fixtures, "/pullRequests/4826/statuses") - statuses).IsLessThanOrEqualTo(1);

        await RunAsync(test, home, "autocomplete");
        await Assert.That(fixtures.Bodies[^1].Uri).Contains("/pullRequests/4826");
        await Assert.That(fixtures.Bodies[^1].Body).Contains("autoCompleteSetBy");
        await Assert.That(home.Selected).IsSameReferenceAs(row);
    }

    [Test]
    public async Task The_first_row_chosen_by_itself_is_the_users_once_they_acted_on_it()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PullRequests!;
        var first = panel.NeedsMyReview[0];
        await Assert.That(home.Selected).IsSameReferenceAs(first);

        var parked = await panel.Lists.ReviewingSource.ParkedAsync();
        Change(fixtures, IsReviewing, first.Id, pr => Vote(pr, 10));
        await RunAsync(test, home, "approve");
        await panel.Lists.ReviewingSource.ParkedAsync(parked.Number);

        await Assert.That(home.Selected).IsSameReferenceAs(first);
        await Assert.That(first.KeptReason).IsEqualTo("Approved by you");
    }

    [Test]
    public async Task The_first_row_chosen_by_itself_still_gives_way()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PullRequests!;
        var first = panel.NeedsMyReview[0];

        Drop(fixtures, IsReviewing, first.Id);
        await RefreshAsync(panel.Lists.ReviewingSource);

        await Assert.That(panel.NeedsMyReview).DoesNotContain(first);
        await Assert.That(home.Selected).IsSameReferenceAs(panel.NeedsMyReview[0]);
        await Assert.That(first.IsKept).IsFalse();
    }

    [Test]
    public async Task Someone_else_completes_what_is_read_and_it_is_read_once_by_id_and_no_more()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PullRequests!;
        var row = panel.NeedsMyReview.Single(r => r.Id == 4826);
        Select(panel.Detail.Selection, row);
        await panel.Detail.AllLoaded;
        await RefreshAsync(panel.Lists.ReviewingSource);
        var reads = ReadsOf(fixtures, "/pullrequests/4826");

        Drop(fixtures, IsReviewing, 4826);
        Complete(fixtures, 4826);
        await RefreshAsync(panel.Lists.ReviewingSource);
        await home.WhenLoadedAsync();

        await Assert.That(home.Selected).IsSameReferenceAs(row);
        await Assert.That(row.KeptReason).IsEqualTo("Completed");
        await Assert.That(row.Snapshot!.State).IsEqualTo(PullRequestState.Completed);
        await Assert.That(ReadsOf(fixtures, "/pullrequests/4826")).IsEqualTo(reads + 1);
        await Assert.That(home.StartAction("approve")).IsFalse();

        // Completed is final: later refreshes read nothing more.
        await RefreshAsync(panel.Lists.ReviewingSource);
        await RefreshAsync(panel.Lists.ReviewingSource);
        await home.WhenLoadedAsync();
        await Assert.That(ReadsOf(fixtures, "/pullrequests/4826")).IsEqualTo(reads + 1);

        // Another row is selected: it goes, and is read no more.
        _ = home.MoveSelection(1);
        await Assert.That(panel.NeedsMyReview).DoesNotContain(row);
        await Assert.That(row.IsKept).IsFalse();
    }

    [Test]
    public async Task A_kept_pull_request_is_read_after_each_refresh_while_it_is_active_but_not_while_the_window_is_hidden()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PullRequests!;
        var row = panel.NeedsMyReview.Single(r => r.Id == 4826);
        Select(panel.Detail.Selection, row);
        await panel.Detail.AllLoaded;
        Drop(fixtures, IsReviewing, 4826);
        await RefreshAsync(panel.Lists.ReviewingSource);
        await home.WhenLoadedAsync();
        var reads = ReadsOf(fixtures, "/pullrequests/4826");
        await RefreshAsync(panel.Lists.ReviewingSource);
        await home.WhenLoadedAsync();
        await Assert.That(ReadsOf(fixtures, "/pullrequests/4826")).IsEqualTo(reads + 1);

        test.Services.Sync.Visibility.IsWindowVisible = false;
        await RefreshAsync(panel.Lists.ReviewingSource);
        await home.WhenLoadedAsync();
        await Assert.That(ReadsOf(fixtures, "/pullrequests/4826")).IsEqualTo(reads + 1);
        await Assert.That(home.Selected).IsSameReferenceAs(row);
    }

    [Test]
    public async Task A_kept_pull_request_that_cannot_be_read_stays_as_it_was_shown()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PullRequests!;
        var row = panel.NeedsMyReview.Single(r => r.Id == 4826);
        Select(panel.Detail.Selection, row);
        await panel.Detail.AllLoaded;
        var shown = row.Snapshot;
        Drop(fixtures, IsReviewing, 4826);
        fixtures.Capture.Status = (_, uri) => uri.Contains("/pullrequests/4826?", StringComparison.Ordinal) ? System.Net.HttpStatusCode.InternalServerError : null;
        await RefreshAsync(panel.Lists.ReviewingSource);
        await home.WhenLoadedAsync();

        await Assert.That(panel.Detail.Selection.KeptRead.Failed).IsTrue();
        await Assert.That(home.Selected).IsSameReferenceAs(row);
        await Assert.That(row.Snapshot).IsSameReferenceAs(shown);
        await Assert.That(row.KeptReason).IsEqualTo("No longer waits for you");
    }

    [Test]
    public async Task Notifications_and_headings_do_not_count_what_is_kept()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        using var service = new NotificationService([.. PullRequestNotifications.Feeds()], test.Services, new RecordingNavigator());
        service.Start();
        test.Services.Settings.Update(s => s with { Notifications = new NotificationSettings(true) });
        await service.WhenIdleAsync();
        var panel = home.PullRequests!;
        Select(panel.Detail.Selection, panel.NeedsMyReview.Single(r => r.Id == 4826));
        var listed = panel.NeedsMyReview.Listed;
        List<string?> told = [];
        ((System.ComponentModel.INotifyPropertyChanged)panel.NeedsMyReview).PropertyChanged += (_, e) => told.Add(e.PropertyName);

        Drop(fixtures, IsReviewing, 4826);
        for (var i = 0; i < 2; i++)
        {
            await RefreshAsync(panel.Lists.ReviewingSource);
            await home.WhenLoadedAsync();
            await service.WhenIdleAsync();
        }

        await Assert.That(panel.Detail.Selection.Kept?.Id).IsEqualTo(4826);
        await Assert.That(panel.NeedsMyReview.Listed).IsEqualTo(listed - 1);
        await Assert.That(told).Contains(nameof(panel.NeedsMyReview.Listed));
        await Assert.That(panel.Lists.NeedsMyReview.Any(r => r.Id == 4826)).IsFalse();
        await Assert.That(test.Notifier.Shown).IsEmpty();
    }

    [Test]
    public async Task F5_reads_what_is_kept_once_by_id_with_its_checks_and_threads()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PullRequests!;
        var row = panel.NeedsMyReview.Single(r => r.Id == 4826);
        Select(panel.Detail.Selection, row);
        Drop(fixtures, IsReviewing, 4826);
        await RefreshAsync(panel.Lists.ReviewingSource);
        await home.WhenLoadedAsync();
        await Assert.That(row.IsKept).IsTrue();
        var before = Reads();

        await PaneF5.RunAsync(test.Sync, panel.Refresh, panel.Detail, home.WhenLoadedAsync);

        await Assert.That(Reads()).IsEquivalentTo(before.Select(n => n + 1));

        int[] Reads() => [ReadsOf(fixtures, "/pullrequests/4826"), ReadsOf(fixtures, "/pullRequests/4826/statuses"), ReadsOf(fixtures, "/pullRequests/4826/threads")];
    }

    [Test]
    [Arguments(1)]
    [Arguments(-1)]
    public async Task J_and_k_go_on_from_its_place(int delta)
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PullRequests!;
        var row = panel.NeedsMyReview[1];
        var next = panel.NeedsMyReview[1 + delta];
        Select(panel.Detail.Selection, row);
        Drop(fixtures, IsReviewing, row.Id);
        await RefreshAsync(panel.Lists.ReviewingSource);
        await Assert.That(panel.NeedsMyReview[1]).IsSameReferenceAs(row);

        await Assert.That(home.MoveSelection(delta)).IsSameReferenceAs(next);
        await Assert.That(panel.NeedsMyReview).DoesNotContain(row);
    }

    [Test]
    public async Task The_last_row_of_a_group_stays_and_the_empty_group_says_so_once_it_is_left()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PullRequests!;
        var row = panel.NeedsMyReview[1];
        Select(panel.Detail.Selection, row);
        foreach (var id in panel.NeedsMyReview.Select(r => r.Id).ToList())
        {
            Drop(fixtures, IsReviewing, id);
        }

        await RefreshAsync(panel.Lists.ReviewingSource);
        await Assert.That(panel.NeedsMyReview.Single()).IsSameReferenceAs(row);
        await Assert.That(panel.NeedsMyReview.Listed).IsEqualTo(0);
        await Assert.That(panel.IsNeedsMyReviewEmpty).IsFalse();

        await Assert.That(home.MoveSelection(1)).IsSameReferenceAs(panel.CreatedByMe[0]);
        await Assert.That(panel.NeedsMyReview).IsEmpty();
        await Assert.That(panel.IsNeedsMyReviewEmpty).IsTrue();
    }

    [Test]
    public async Task A_kept_row_that_comes_back_is_in_its_list_once_and_is_an_ordinary_row_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PullRequests!;
        var row = panel.NeedsMyReview.Single(r => r.Id == 4826);
        Select(panel.Detail.Selection, row);
        var listed = panel.NeedsMyReview.Listed;
        var before = fixtures.Capture.MapBody;
        Drop(fixtures, IsReviewing, 4826);
        await RefreshAsync(panel.Lists.ReviewingSource);
        await home.WhenLoadedAsync();
        await Assert.That(row.IsKept).IsTrue();

        fixtures.Capture.MapBody = before;
        await RefreshAsync(panel.Lists.ReviewingSource);

        await Assert.That(panel.NeedsMyReview.Count(r => r.Id == 4826)).IsEqualTo(1);
        await Assert.That(panel.NeedsMyReview.Listed).IsEqualTo(listed);
        await Assert.That(home.Selected).IsSameReferenceAs(panel.NeedsMyReview.Single(r => r.Id == 4826));
        await Assert.That(((PullRequestRowViewModel)home.Selected!).IsKept).IsFalse();
    }

    [Test]
    public async Task Leaving_the_page_lets_it_go_and_nothing_is_kept_or_read_while_it_is_hidden()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PullRequests!;
        var row = panel.NeedsMyReview.Single(r => r.Id == 4826);
        Select(panel.Detail.Selection, row);
        Drop(fixtures, IsReviewing, 4826);
        await RefreshAsync(panel.Lists.ReviewingSource);
        await home.WhenLoadedAsync();
        await Assert.That(home.Selected).IsSameReferenceAs(row);
        var reads = ReadsOf(fixtures, "/pullrequests/4826");

        home.OnHidden();
        await Assert.That(panel.NeedsMyReview).DoesNotContain(row);
        home.OnShown();
        await home.WhenLoadedAsync();

        await Assert.That(home.Selected).IsSameReferenceAs(panel.NeedsMyReview[0]);
        await Assert.That(ReadsOf(fixtures, "/pullrequests/4826")).IsEqualTo(reads);
    }

    [Test]
    public async Task An_answered_approval_stays_with_the_answer_and_can_never_be_answered_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.Approvals!;
        var row = panel.Rows[^1];
        Select(panel.Detail.Selection, row);
        await home.WhenLoadedAsync();
        var place = panel.Rows.IndexOf(row);
        var listed = panel.Rows.Listed;

        await RunAsync(test, home, "approve-deployment");
        await home.WhenLoadedAsync();
        await RefreshAsync(panel.Lists.Source);
        await home.WhenLoadedAsync();

        await Assert.That(home.Selected).IsSameReferenceAs(row);
        await Assert.That(panel.Rows.IndexOf(row)).IsEqualTo(place);
        await Assert.That(panel.Rows.Listed).IsEqualTo(listed - 1);
        await Assert.That(row.KeptReason).IsEqualTo("Approved by you");
        await Assert.That(home.StartAction("approve-deployment")).IsFalse();
        await Assert.That(home.StartAction("reject-deployment")).IsFalse();
        await Assert.That(fixtures.Bodies.Count(b => b.Method == "PATCH")).IsEqualTo(1);
    }

    [Test]
    public async Task An_approval_I_approved_that_another_rejects_says_so_on_the_row_and_in_the_pane()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.Approvals!;
        var row = panel.Rows[0];
        Select(panel.Detail.Selection, row);
        await home.WhenLoadedAsync();
        await RunAsync(test, home, "approve-deployment");
        await home.WhenLoadedAsync();

        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (!uri.Contains($"/approvals/{row.Id}", StringComparison.Ordinal))
            {
                return body;
            }

            var read = JsonNode.Parse(body)!;
            read["status"] = "rejected";
            foreach (var step in read["steps"]!.AsArray())
            {
                step!["status"] = (string?)step["assignedApprover"]!["displayName"] == "Alex Example" ? "approved" : "rejected";
                step["actualApprover"] = step["assignedApprover"]!.DeepClone();
            }

            return read.ToJsonString();
        };
        await RefreshAsync(panel.Lists.Source);
        await home.WhenLoadedAsync();

        await Assert.That(home.Selected).IsSameReferenceAs(row);
        await Assert.That((row.KeptReason, row.HeaderText, row.Status)).IsEqualTo(("Rejected", "Rejected", StatusKind.Neutral));
        await Assert.That(panel.Detail.Top.Attention!.Detail).IsEqualTo("It was rejected by Robin Sample.");
        await Assert.That(panel.Detail.Top.Attention.Status).IsEqualTo(StatusKind.Neutral);
    }

    [Test]
    public async Task An_approval_someone_else_answered_stays_and_can_not_be_answered()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.Approvals!;
        var row = panel.Rows[0];
        Select(panel.Detail.Selection, row);
        Edit(fixtures, uri => uri.Contains("/approvals?", StringComparison.Ordinal), list => Remove(list, a => (string?)a!["id"] == row.Id.ToString()));
        await RefreshAsync(panel.Lists.Source);

        var targets = row.Snapshot!.Targets;

        // At once, before it was read by id, and after.
        await Assert.That(home.Selected).IsSameReferenceAs(row);
        await Assert.That(home.StartAction("approve-deployment")).IsFalse();
        await home.WhenLoadedAsync();
        await Assert.That(row.IsKept).IsTrue();
        await Assert.That(targets).IsNotEmpty();
        await Assert.That(row.Snapshot.Targets).IsEquivalentTo(targets);
        await Assert.That(home.StartAction("approve-deployment")).IsFalse();
        await Assert.That(home.StartAction("reject-deployment")).IsFalse();
    }

    [Test]
    public async Task A_run_that_leaves_the_block_stays_and_says_how_it_ended()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PipelineRuns!;
        var row = panel.Running.Single(r => r.Id == 9120);
        var listed = panel.Running.Listed;
        Select(panel.Detail.Selection, row);
        await home.WhenLoadedAsync();

        // It succeeded: home lists only what runs and what failed.
        Edit(fixtures, uri => uri.Contains("queryOrder=queueTimeDescending", StringComparison.Ordinal), list => Remove(list, r => (int)r!["id"]! == 9120));
        Edit(fixtures, uri => uri.Contains("buildIds=9120", StringComparison.Ordinal), list =>
        {
            var run = list.Single(r => (int)r!["id"]! == 9120)!;
            run["status"] = "completed";
            run["result"] = "succeeded";
            run["finishTime"] = "2026-12-14T21:59:00Z";
        });
        var before = ReadsOf(fixtures, "buildIds=9120");
        await RefreshAsync(panel.Lists.Source);
        await home.WhenLoadedAsync();

        await Assert.That(home.Selected).IsSameReferenceAs(row);
        await Assert.That(panel.Running).Contains(row);
        await Assert.That(panel.Running.Listed).IsEqualTo(listed - 1);
        await Assert.That(row.KeptReason).IsEqualTo("Succeeded");
        await Assert.That(ReadsOf(fixtures, "buildIds=9120")).IsEqualTo(before + 1);

        _ = home.MoveSelection(1);
        await Assert.That(panel.VisibleRows()).DoesNotContain(row);
    }

    [Test]
    public async Task A_work_item_given_to_someone_else_stays_under_its_story()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.WorkItems!;
        var group = panel.Groups.Single(g => g.Rows.Any(r => r.Id == 4112));
        var row = group.Rows.Single(r => r.Id == 4112);
        var place = group.Rows.IndexOf(row);
        var count = group.Count;
        Select(panel.Detail.Selection, row);
        await home.WhenLoadedAsync();

        // The query leaves it out, and the item read by id has another assignee.
        var previous = fixtures.Capture.MapBody;
        fixtures.Capture.MapBody = (uri, body) =>
        {
            body = previous?.Invoke(uri, body) ?? body;
            if (uri.Contains("/_apis/wit/wiql", StringComparison.Ordinal))
            {
                var answer = JsonNode.Parse(body)!.AsObject();
                Remove(answer["workItems"]!.AsArray(), i => (int)i!["id"]! == 4112);
                return answer.ToJsonString();
            }

            if (!uri.Contains("/_apis/wit/workitemsbatch", StringComparison.Ordinal))
            {
                return body;
            }

            var batch = JsonNode.Parse(body)!.AsObject();
            foreach (var item in batch["value"]!.AsArray().Where(i => (int)i!["id"]! == 4112 && i["fields"]!["System.AssignedTo"] is not null))
            {
                item!["fields"]!["System.AssignedTo"] = JsonNode.Parse("""{"displayName":"Robin Sample","id":"5a3c1e00-0000-4000-8000-000000000002","uniqueName":"robin@example.com"}""");
            }

            return batch.ToJsonString();
        };
        await RefreshAsync(panel.Lists.Source);
        await home.WhenLoadedAsync();

        await Assert.That(home.Selected).IsSameReferenceAs(row);
        await Assert.That(group.Rows.IndexOf(row)).IsEqualTo(place);
        await Assert.That(row.KeptReason).IsEqualTo("No longer assigned to you");
        await Assert.That((count, group.Count)).IsEqualTo(("4", "3"));

        _ = home.MoveSelection(-1);
        await Assert.That(group.Rows).DoesNotContain(row);
    }

    [Test]
    public async Task Selecting_another_kind_lets_it_go_so_there_are_never_two()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var panel = home.PullRequests!;
        var row = panel.NeedsMyReview[1];
        Select(panel.Detail.Selection, row);
        Drop(fixtures, IsReviewing, row.Id);
        await RefreshAsync(panel.Lists.ReviewingSource);
        await Assert.That(row.IsKept).IsTrue();

        Select(home.WorkItems!.Detail.Selection, home.WorkItems.VisibleRows()[0]);

        await Assert.That(panel.Detail.Selection.Kept).IsNull();
        await Assert.That(panel.VisibleRows()).DoesNotContain(row);
        await Assert.That(home.ShowsWorkItem).IsTrue();
    }

    private static void Select(IRowSelection selection, object row) => selection.SelectRow(row);

    private static async Task RunAsync(TestServices test, MyWorkViewModel home, string action)
    {
        await Assert.That(home.StartAction(action)).IsTrue();
        await test.Services.Actions.WhenConfirmingAsync();

        // Asked for when an approval puts an older version on production.
        test.Services.Actions.TypedName = test.Services.Actions.PendingRequiredName ?? string.Empty;
        await Assert.That(test.Services.Actions.CanConfirm).IsTrue();
        test.Services.Actions.Confirm();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
    }

    private static int ReadsOf(DefaultFixtures fixtures, string text) =>
        fixtures.Requests.Count(r => r.StartsWith("GET", StringComparison.Ordinal) && r.EndsWith(text, StringComparison.Ordinal) | r.Contains(text + "?", StringComparison.Ordinal) | r.Contains(text + "&", StringComparison.Ordinal));

    private static bool IsReviewing(string uri) => uri.Contains("reviewerId", StringComparison.Ordinal);

    private static void Vote(JsonNode pr, int vote) =>
        pr["reviewers"]!.AsArray().Single(r => (string)r!["id"]! == DefaultFixtures.Me.ToString())!["vote"] = vote;

    private static void Change(DefaultFixtures fixtures, Func<string, bool> list, int id, Action<JsonNode> change) =>
        Edit(fixtures, list, items => change(items.Single(p => (int)p!["pullRequestId"]! == id)!));

    private static void Drop(DefaultFixtures fixtures, Func<string, bool> list, int id) =>
        Edit(fixtures, list, items => Remove(items, p => (int)p!["pullRequestId"]! == id));

    private static void Remove(JsonArray items, Func<JsonNode?, bool> gone)
    {
        foreach (var item in items.Where(gone).ToList())
        {
            _ = items.Remove(item);
        }
    }

    private static void Complete(DefaultFixtures fixtures, int id) => EditOne(fixtures, id, pr =>
    {
        pr["status"] = "completed";
        pr["closedDate"] = "2026-12-14T21:58:00Z";
    });

    // Changes the pull request as read by its id.
    private static void EditOne(DefaultFixtures fixtures, int id, Action<JsonNode> change)
    {
        var previous = fixtures.Capture.MapBody;
        fixtures.Capture.MapBody = (uri, body) =>
        {
            body = previous?.Invoke(uri, body) ?? body;
            if (!uri.Contains($"/pullrequests/{id}?", StringComparison.Ordinal))
            {
                return body;
            }

            var pr = JsonNode.Parse(body)!;
            change(pr);
            return pr.ToJsonString();
        };
    }

    // Changes the "value" of the lists whose address matches, after the changes made before.
    private static void Edit(DefaultFixtures fixtures, Func<string, bool> matches, Action<JsonArray> change)
    {
        var previous = fixtures.Capture.MapBody;
        fixtures.Capture.MapBody = (uri, body) =>
        {
            body = previous?.Invoke(uri, body) ?? body;
            if (!matches(uri))
            {
                return body;
            }

            var list = JsonNode.Parse(body)!.AsObject();
            var items = list["value"]!.AsArray();
            change(items);
            list["count"] = items.Count;
            return list.ToJsonString();
        };
    }

    private static async Task<MyWorkViewModel> OpenHomeAsync(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        _ = test.Services.Connection.VerifyAsync();
        var home = new MyWorkViewModel(test.Services);
        home.OnShown();
        await home.WhenLoadedAsync();
        return home;
    }

    // Refreshes one source and waits until its value is applied (the loop parks again).
    private static async Task RefreshAsync<T>(SyncSource<T> source)
        where T : class
    {
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);
        source.RefreshNow();
        await refreshed;
    }
}
