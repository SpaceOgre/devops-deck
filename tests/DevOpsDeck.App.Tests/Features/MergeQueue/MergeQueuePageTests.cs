using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.MergeQueue;

/// <summary>
/// The Merge queue page on the default fixture: the queues in order, mine marked, the failed one last, the pull request
/// slice's pane on the selection, the priority toggle's checks and requests, the selection through a refresh, the lease
/// only while shown, the requests it takes, and when the page exists.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class MergeQueuePageTests
{
    [Test]
    public async Task A_row_has_the_number_of_my_drafts_as_on_the_other_pages()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var row = page.Panel.VisibleRows().Single(r => r.Id == 4821).PullRequest;
        var drafts = test.Services.CommentDrafts.For(test.Services.Connection.Primary!.CacheKey);
        var draft = new DevOpsDeck.App.Shared.Drafts.CommentDraft
        {
            Id = Guid.NewGuid(),
            AuthorId = test.Services.Connection.Primary.UserId,
            Project = "Sample Project",
            RepositoryId = row.Snapshot!.RepositoryId,
            PullRequestId = 4821,
            Kind = DevOpsDeck.App.Shared.Drafts.CommentDraftKind.New,
            Text = "Invented",
            SavedAt = test.Time.GetUtcNow(),
        };
        await Assert.That(row.DraftCount).IsEqualTo(0);
        drafts.Save(draft with { Id = Guid.NewGuid(), AuthorId = Guid.NewGuid() });
        await Assert.That(row.DraftCount).IsEqualTo(0);
        drafts.Save(draft);
        await Assert.That(row.DraftCount).IsEqualTo(1);
        page.OnHidden();
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.VisibleRows().Sum(r => r.PullRequest.DraftCount)).IsEqualTo(1);
        drafts.Discard(draft.Id);
        await Assert.That(row.DraftCount).IsEqualTo(0);
    }

    [Test]
    public async Task The_queues_come_in_order_with_mine_marked()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        var groups = page.Panel.Groups;
        await Assert.That(groups.Select(g => g.Title)).IsEquivalentTo(
            ["billing-web → main", "orders-api → main", "orders-api → release/2026.12"], CollectionOrdering.Matching);
        await Assert.That(groups[0].Rows.Select(r => r.Id)).IsEquivalentTo([4842, 4851, 4817], CollectionOrdering.Matching);

        // Placed by place, then the priority one (!4833, the label), then by when they joined (!4826).
        await Assert.That(groups[1].Rows.Select(r => r.Id)).IsEquivalentTo([4840, 4821, 4833, 4826], CollectionOrdering.Matching);
        await Assert.That(groups[2].Rows.Select(r => r.Id)).IsEquivalentTo([4848], CollectionOrdering.Matching);
        await Assert.That(groups.Skip(1).All(g => g.HasGapAbove)).IsTrue();

        var first = groups[1].Rows[0];
        await Assert.That(first.Place).IsEqualTo("1st");
        await Assert.That(first.Activity).IsEqualTo("Cleared on main 3f9c2ab, departing");
        await Assert.That(first.Status).IsEqualTo(StatusKind.Succeeded);
        await Assert.That(first.IsPriority).IsTrue();
        await Assert.That(first.Entry!.HasPriorityLabel).IsTrue();

        var mine = groups[1].Rows[1];
        await Assert.That(mine.IsMine).IsTrue();
        await Assert.That(mine.Author).IsEqualTo("You");
        await Assert.That(mine.Activity).IsEqualTo("Cleared on main 3f9c2ab, follows !4840");
        await Assert.That(groups[1].Rows[2].IsPriority).IsTrue();
        await Assert.That(groups[1].Rows[2].Place).IsEqualTo("–");
        await Assert.That(groups[1].Rows[3].Activity).IsEqualTo("Not yet picked up by the queue");
        await Assert.That(groups[0].Rows[1].Status).IsEqualTo(StatusKind.Waiting);
        await Assert.That(groups[0].Rows[2].Activity).IsEqualTo("Missing: Minimum number of reviewers, Comment requirements");
        await Assert.That(groups[0].Rows[0].Age).IsEqualTo("50m");
        await Assert.That(page.Panel.QueuedCount).IsEqualTo(8);
        await Assert.That(page.Panel.EmptyText).IsNull();
    }

    [Test]
    public async Task The_last_queue_run_opens_the_statuses_target_address()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.StartAction("select-pull-request:4842")).IsTrue();
        await Assert.That(page.Panel.Detail.QueueRunAction.CanRun).IsTrue();
        await Assert.That(page.StartAction("open-queue-run")).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9212");

        await Assert.That(page.StartAction("select-pull-request:4826")).IsTrue();
        await Assert.That(page.Panel.Detail.QueueRunAction.UnavailableReason).IsEqualTo("The queue's status carries no link to its run.");
    }

    [Test]
    public async Task The_selection_shows_in_the_pull_request_slices_own_pane()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4842);
        await Assert.That(page.StartAction("select-pull-request:4821")).IsTrue();
        await page.WhenLoadedAsync();

        var pane = page.Panel.Detail.PullRequest;
        await Assert.That(pane.Selected).IsSameReferenceAs(page.Panel.Detail.Selected!.PullRequest);
        await Assert.That(pane.Selected!.Snapshot!.DetailsLoaded).IsTrue();
        await Assert.That(page.SubjectName).IsEqualTo("!4821");
        await Assert.That(page.SubjectContent).IsSameReferenceAs(pane);
        await Assert.That(page.Panel.Detail.QueueLine).IsEqualTo("Car 2: cleared on main 3f9c2ab, follows !4840");

        // j/k across the groups, in the page's order.
        await Assert.That(page.MoveSelection(2)).IsSameReferenceAs(page.Panel.Groups[1].Rows[3]);
        await Assert.That(page.MoveSelection(1)).IsSameReferenceAs(page.Panel.Groups[2].Rows[0]);
        await Assert.That(pane.Selected!.Id).IsEqualTo(4848);
    }

    [Test]
    public async Task Make_priority_adds_the_profiles_label_at_once_and_undo_removes_it_by_its_id()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-pull-request:4842")).IsTrue();

        var detail = page.Panel.Detail;
        await Assert.That(detail.MakePriorityAction.CanRun).IsTrue();
        await Assert.That(detail.RemovePriorityAction.UnavailableReason).IsEqualTo("It is not priority.");
        await Assert.That(page.StartAction("make-priority")).IsTrue();

        // Direct: sent at once, no dialog.
        var actions = test.Services.Actions;
        await Assert.That(await actions.LastRun!).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(actions.IsConfirming).IsFalse();
        await Assert.That(actions.LastResult!.Message).IsEqualTo(
            "Made !4842 priority (label express). The train reads the label when it next leaves.");
        var sent = fixtures.Bodies.Single(b => b.Uri.Contains("/labels", StringComparison.Ordinal));
        await Assert.That(sent.Method).IsEqualTo("POST");
        await Assert.That(sent.Uri).IsEqualTo("https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000502/pullRequests/4842/labels?api-version=7.1");
        await Assert.That(sent.Body).IsEqualTo("{\"name\":\"express\"}");

        // Undo removes the label by the id the answer gave it; its own Undo adds it again.
        actions.PendingUndo!.Run();
        await Assert.That(await actions.LastRun!).IsEqualTo(ActionOutcome.Sent);
        actions.PendingUndo!.Run();
        await Assert.That(await actions.LastRun!).IsEqualTo(ActionOutcome.Sent);
        // Each add reads the labels first (one GET): none there, so it adds.
        await Assert.That(fixtures.Requests.Count(r => r.StartsWith("GET ", StringComparison.Ordinal) && r.Contains("/4842/labels", StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(fixtures.Requests.Where(r => !r.StartsWith("GET ", StringComparison.Ordinal) && r.Contains("/4842/labels", StringComparison.Ordinal))
            .Select(r => $"{r.Split(' ')[0]} {r[(r.IndexOf("/4842/", StringComparison.Ordinal) + 6)..]}")).IsEquivalentTo(
        [
            "POST labels?api-version=7.1",
            "DELETE labels/5a3c1e00-0000-4000-8000-000000000920?api-version=7.1",
            "POST labels?api-version=7.1",
        ], CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_pane_follows_the_selected_ones_priority()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-pull-request:4842")).IsTrue();
        await page.WhenLoadedAsync();
        var row = page.Panel.Detail.Selected!;
        var entry = row.Entry!;
        List<string> seen = [Shown()];

        // What a read gives after Make priority, and after Remove priority or Undo.
        foreach (var hasLabel in new[] { true, false })
        {
            row.Update(entry with { HasPriorityLabel = hasLabel }, page.Panel.Now);
            seen.Add(Shown());
        }

        await Assert.That(seen).IsEquivalentTo(
            ["no badge, Make priority", "Priority, Remove priority", "no badge, Make priority"],
            CollectionOrdering.Matching);

        string Shown()
        {
            var top = page.Panel.Detail.PullRequest.Top;
            var lines = top.More.Select(e => e.Text).Where(t => t is "Make priority" or "Remove priority");
            return $"{top.Priority?.Text ?? "no badge"}, {string.Join(" and ", lines)}";
        }
    }

    [Test]
    public async Task Make_priority_leaves_a_label_someone_added_since_alone_and_offers_no_undo()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-pull-request:4842")).IsTrue();

        // Someone added the label after the list was read: the read just before the add shows it.
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/4842/labels", StringComparison.Ordinal) && body.Contains("\"count\": 0", StringComparison.Ordinal)
            ? """{"count":1,"value":[{"id":"5a3c1e00-0000-4000-8000-000000000920","name":"Express","active":true}]}"""
            : body;
        await Assert.That(page.StartAction("make-priority")).IsTrue();

        await Assert.That(await test.Services.Actions.LastRun!).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo(
            "!4842 already carries the label express (added since the list was read); nothing was added, so there is nothing to undo.");
        await Assert.That(test.Services.Actions.PendingUndo).IsNull();
        await Assert.That(fixtures.Requests.Where(r => r.Contains("/4842/labels", StringComparison.Ordinal)).Select(r => r.Split(' ')[0])).IsEquivalentTo(["GET"]);
    }

    [Test]
    public async Task Remove_priority_deletes_the_label_by_its_id()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-pull-request:4840")).IsTrue();

        var detail = page.Panel.Detail;
        await Assert.That(detail.MakePriorityAction.UnavailableReason).IsEqualTo("It already carries the priority label express.");
        await Assert.That(page.StartAction("remove-priority")).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun!).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.IsConfirming).IsFalse();
        await Assert.That(fixtures.Requests).Contains(r => r.StartsWith("DELETE ", StringComparison.Ordinal)
            && r.Contains("/4840/labels/5a3c1e00-0000-4000-8000-000000000920", StringComparison.Ordinal));

        // Undo adds the label again, by name.
        test.Services.Actions.PendingUndo!.Run();
        await Assert.That(await test.Services.Actions.LastRun!).IsEqualTo(ActionOutcome.Sent);
        var added = fixtures.Bodies[^1];
        await Assert.That((added.Method, added.Body)).IsEqualTo(("POST", "{\"name\":\"express\"}"));
        await Assert.That(added.Uri).Contains("/4840/labels?api-version=7.1");
    }

    [Test]
    public async Task Without_the_labels_id_remove_priority_deletes_it_by_its_escaped_name()
    {
        using var fixtures = new DefaultFixtures();
        var pr = MergeQueueRulesTests.Pr(1, "r", "main", MergeQueueRulesTests.Placed(1) with { HasPriorityLabel = true }) with { Tags = ["team/priority"] };
        var entry = MergeQueueRules.Entries([pr], "team/priority")[0];

        var byName = RemovePriority.Create(fixtures.Connection, entry, "team/priority", null);
        var byId = RemovePriority.Create(fixtures.Connection, entry with { Queue = MergeQueueState.Of(pr with { MergeQueue = pr.MergeQueue! with { PriorityLabelId = "5a3c1e00-0000-4000-8000-000000000921" } })! }, "team/priority", null);

        await Assert.That(byName.Details).Contains("/pullRequests/1/labels/team%2Fpriority?api-version=7.1");
        await Assert.That(byId.Details).Contains("/pullRequests/1/labels/5a3c1e00-0000-4000-8000-000000000921?api-version=7.1");
    }

    [Test]
    public async Task The_toggle_is_off_with_its_reason_without_a_label_on_a_removed_or_closed_pull_request()
    {
        var entry = MergeQueueRules.Entries([MergeQueueRulesTests.Pr(1, "r", "main", MergeQueueRulesTests.Placed(1))], "p")[0];

        await Assert.That(MakePriority.Check(entry, null).Reason).IsEqualTo("The profile's merge queue has no priority label (mergeQueue.priorityLabel).");
        await Assert.That(RemovePriority.Check(entry, " ").CanRun).IsFalse();
        await Assert.That(MakePriority.Check(entry, "p").CanRun).IsTrue();

        var removedPr = MergeQueueRulesTests.Pr(1, "r", "main", MergeQueueRulesTests.Removed()) with { AutoCompleteSetBy = null };
        var removed = entry with { PullRequest = removedPr, Queue = MergeQueueState.Of(removedPr)! };
        await Assert.That(MakePriority.Check(removed, "p").Reason).StartsWith("The queue removed it");

        var closed = entry with { PullRequest = entry.PullRequest with { State = PullRequestState.Completed } };
        await Assert.That(MakePriority.Check(closed, "p").Reason).IsEqualTo("!1 is completed; nothing more can be sent to it.");

        var saysPr = MergeQueueRulesTests.Pr(1, "r", "main", MergeQueueRulesTests.Placed(1) with { IsPriority = true });
        var queueSaysSo = entry with { PullRequest = saysPr, Queue = MergeQueueState.Of(saysPr)! };
        await Assert.That(RemovePriority.Check(queueSaysSo, "p").Reason).StartsWith("The queue says it is priority, but it does not carry the label p");
    }

    [Test]
    public async Task The_toast_says_when_the_label_counts_only_as_far_as_the_profile_does()
    {
        using var fixtures = new DefaultFixtures();
        var entry = MergeQueueRules.Entries([MergeQueueRulesTests.Pr(1, "r", "main", MergeQueueRulesTests.Placed(1))], "p")[0];

        await Assert.That(MakePriority.Create(fixtures.Connection, entry, "p", null).SuccessMessage)
            .IsEqualTo("Made !1 priority (label p). The train reads the label when it next leaves.");
        var outside = entry with { PullRequest = entry.PullRequest with { AutoCompleteSetBy = null } };
        await Assert.That(RemovePriority.Create(fixtures.Connection, outside, "p", null).SuccessMessage)
            .EndsWith("It is not in the queue yet: it joins the queue once auto-complete is set.");

        using var unsaid = new DefaultFixtures(profile: p => p with { MergeQueue = new MergeQueueSettings(SampleMergeQueue.Context, "p") });
        await Assert.That(MakePriority.Create(unsaid.Connection, entry, "p", null).SuccessMessage).IsEqualTo("Made !1 priority (label p).");
        await Assert.That(RemovePriority.Create(unsaid.Connection, outside, "p", null).SuccessMessage).EndsWith("(label p).");
    }

    [Test]
    public async Task A_queue_the_profile_does_not_describe_shows_its_texts_as_posted_and_a_line_with_the_help()
    {
        using var fixtures = new DefaultFixtures(profile: p => p with { MergeQueue = new MergeQueueSettings(SampleMergeQueue.Context, SampleMergeQueue.PriorityLabel) });
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using (var panel = new MergeQueuePanel(fixtures.Connection, test.Services, opener) { IsPageVisible = true })
        {
            await panel.WhenLoadedAsync();

            var row = panel.VisibleRows().Single(r => r.Id == 4842);
            await Assert.That(row.Place).IsEqualTo("–");
            await Assert.That(row.Activity).IsEqualTo("Car 1: inspection under way");
            await Assert.That(panel.IsNotDescribedShown).IsTrue();

            // The page names the topic itself (the Help slice is not one it may use): the same names.
            panel.OpenQueueHelp();
            await Assert.That(opener.Opened).IsEqualTo(new ItemRef(HelpFeature.ItemKind, HelpTopics.MergeQueueId));

            panel.HideNotDescribed();
            await Assert.That(panel.IsNotDescribedShown).IsFalse();
        }

        // Hidden for the connection, not only for this page; and never shown for a described queue.
        using var again = new MergeQueuePanel(fixtures.Connection, test.Services);
        await Assert.That(again.IsNotDescribedShown).IsFalse();
        using var described = new DefaultFixtures();
        using var describedPanel = new MergeQueuePanel(described.Connection, test.Services);
        await Assert.That(describedPanel.IsNotDescribedShown).IsFalse();
    }

    [Test]
    public async Task The_lists_with_queue_statuses_do_not_show_what_was_cached_when_a_status_meant_something_else()
    {
        using var fixtures = new DefaultFixtures();
        var connection = fixtures.Connection;
        var before = connection.ProjectId.ToString("N", System.Globalization.CultureInfo.InvariantCulture);

        await Assert.That(LoadPullRequests.CreatedByMeKey(connection)).IsNotEqualTo($"git/pullrequests/created-by-me/{before}");
        await Assert.That(LoadPullRequests.ReviewingKey(connection)).IsNotEqualTo($"git/pullrequests/reviewing/{before}");
        await Assert.That(LoadPullRequests.MergeQueueKey(connection)).IsNotEqualTo($"git/pullrequests/merge-queue/{before}");
    }

    private sealed class RecordingOpener : IItemOpener
    {
        public ItemRef? Opened { get; private set; }

        public IItemTab? OpenBeside(ItemRef item)
        {
            Opened = item;
            return null;
        }
    }

    [Test]
    public async Task A_refresh_that_moves_the_selected_pull_request_keeps_it_selected()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-pull-request:4821")).IsTrue();
        var picked = page.Panel.Detail.Selected!;

        // !4840 leaves the queue (merged: no longer in the active list), so !4821 moves up to 1st.
        fixtures.Capture.MapBody = (uri, body) =>
            uri.Contains("/pullrequests", StringComparison.OrdinalIgnoreCase) && uri.Contains("searchCriteria", StringComparison.Ordinal) ? Without(body, 4840)
            : uri.Contains("/pullRequests/4821/statuses", StringComparison.Ordinal) ? body.Replace("Car 2", "Car 1", StringComparison.Ordinal)
            : body;
        await RefreshAsync(page.Panel.Lists!.Source);

        await Assert.That(page.Panel.Groups[1].Rows.Select(r => r.Id)).IsEquivalentTo([4821, 4833, 4826], CollectionOrdering.Matching);
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(picked);
        await Assert.That(picked.Place).IsEqualTo("1st");
        await Assert.That(page.Panel.Detail.PullRequest.Selected).IsSameReferenceAs(picked.PullRequest);

        // It loses its place (waiting for a policy again): it moves behind the priority one and stays selected.
        fixtures.Capture.MapBody = (uri, body) =>
            uri.Contains("/pullrequests", StringComparison.OrdinalIgnoreCase) && uri.Contains("searchCriteria", StringComparison.Ordinal) ? Without(body, 4840)
            : uri.Contains("/pullRequests/4821/statuses", StringComparison.Ordinal) ? WaitingStatus()
            : body;
        await RefreshAsync(page.Panel.Lists!.Source);

        await Assert.That(page.Panel.Groups[1].Rows.Select(r => r.Id)).IsEquivalentTo([4833, 4821, 4826], CollectionOrdering.Matching);
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(picked);
        await Assert.That(picked.Place).IsEqualTo("–");
    }

    [Test]
    public async Task The_queue_is_leased_only_while_the_page_is_shown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var connection = test.Services.Connection.Primary!;

        await Assert.That(MergeQueueLists.Peek(connection)).IsNotNull();
        page.OnHidden();
        await Assert.That(page.Panel.Lists).IsNull();
        await Assert.That(MergeQueueLists.Peek(connection)).IsNull();
        await Assert.That(page.Panel.Groups.Count).IsEqualTo(3);

        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.Groups.Count).IsEqualTo(3);
    }

    [Test]
    public async Task Reading_the_queue_takes_its_statuses_and_once_its_threads_per_pull_request_with_auto_complete()
    {
        using var fixtures = new DefaultFixtures();
        var joined = new MergeQueueJoinTimes();

        var list = await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, joined, CancellationToken.None);

        // fixtures/default: 21 active pull requests, 8 of them published with auto-complete set. The first read: 1 list
        // call (100 per page), 8 statuses calls and 8 threads calls (when each joined).
        await Assert.That(fixtures.Requests.Count).IsEqualTo(17);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/statuses", StringComparison.Ordinal))).IsEqualTo(8);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/threads", StringComparison.Ordinal))).IsEqualTo(8);
        await Assert.That(list.Items.Select(p => p.Id)).IsEquivalentTo([4817, 4821, 4826, 4833, 4840, 4842, 4848, 4851], CollectionOrdering.Any);
        await Assert.That(joined.Count).IsEqualTo(8);
        await Assert.That(list.Items.Single(p => p.Id == 4842).MergeQueue!.Joined).IsEqualTo(new DateTimeOffset(2026, 12, 14, 8, 10, 0, TimeSpan.Zero));

        // !4826: set, cancelled, set again: the last set counts.
        await Assert.That(list.Items.Single(p => p.Id == 4826).MergeQueue!.Joined).IsEqualTo(new DateTimeOffset(2026, 12, 14, 9, 20, 0, TimeSpan.Zero));

        // Every later read: the list and the statuses only.
        var before = fixtures.Requests.Count;
        _ = await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, joined, CancellationToken.None);
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(9);
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/threads", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task A_pull_request_that_leaves_the_queue_has_its_join_time_read_again_when_it_comes_back()
    {
        using var fixtures = new DefaultFixtures();
        var joined = new MergeQueueJoinTimes();
        _ = await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, joined, CancellationToken.None);

        // !4842 leaves the queue (not in the active list), then comes back: its threads are read again, and only its.
        fixtures.Capture.MapBody = (uri, body) => IsActiveList(uri) ? Without(body, 4842) : body;
        _ = await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, joined, CancellationToken.None);
        await Assert.That(joined.Count).IsEqualTo(7);
        fixtures.Capture.MapBody = null;
        var before = fixtures.Requests.Count;
        _ = await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, joined, CancellationToken.None);

        await Assert.That(ThreadReads(fixtures, before)).IsEquivalentTo([4842]);
    }

    [Test]
    public async Task Auto_complete_set_again_by_someone_else_or_a_new_queue_status_reads_the_join_time_again()
    {
        using var fixtures = new DefaultFixtures();
        var joined = new MergeQueueJoinTimes();
        _ = await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, joined, CancellationToken.None);

        // Between two refreshes: !4842's auto-complete cancelled and set again by someone else (the list says who), and
        // the queue posts a new status on !4851. Both keys change; the others' do not.
        fixtures.Capture.MapBody = (uri, body) =>
            IsActiveList(uri) ? SetBy(body, 4842, "5a3c1e00-0000-4000-8000-000000000099")
            : uri.Contains("/pullRequests/4851/statuses", StringComparison.Ordinal) ? WaitingStatus()
            : body;
        var before = fixtures.Requests.Count;
        _ = await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, joined, CancellationToken.None);

        await Assert.That(ThreadReads(fixtures, before)).IsEquivalentTo([4842, 4851], CollectionOrdering.Any);
    }

    [Test]
    public async Task A_second_visit_to_the_page_reads_no_threads_again()
    {
        using var fixtures = new DefaultFixtures();
        var connection = fixtures.Connection;
        var first = MergeQueueLists.Acquire(connection, fixtures.Sync);
        first.IsPageVisible = true;
        await first.Value.WhenLoadedAsync();
        await Assert.That(ThreadReads(fixtures, 0).Count).IsEqualTo(8);

        // The page is left: the last lease goes, and the lists with it.
        first.Dispose();
        await Assert.That(MergeQueueLists.Peek(connection)).IsNull();

        // Back on the page: the join times are the connection's, so its reads are the list and the 8 statuses.
        var before = fixtures.Requests.Count;
        using var second = MergeQueueLists.Acquire(connection, fixtures.Sync);
        second.IsPageVisible = true;
        await RefreshAsync(second.Value.Source);

        await Assert.That(ThreadReads(fixtures, before)).IsEmpty();
        await Assert.That(fixtures.Requests.Skip(before).Count(r => r.Contains("/statuses", StringComparison.Ordinal)) % 8).IsEqualTo(0);
    }

    [Test]
    public async Task A_status_from_before_it_rejoined_is_not_its_place()
    {
        using var fixtures = new DefaultFixtures();

        // !4840's status (1st, departing) was posted at 09:15; auto-complete was set again at 09:20. It is no
        // longer first: placed !4821, then the priority ones by join time (!4833 08:00, !4840 09:20), then !4826.
        fixtures.Capture.MapBody = (uri, body) =>
            uri.Contains("/pullRequests/4840/threads", StringComparison.Ordinal) ? AutoCompleteSet("2026-12-14T09:20:00Z") : body;
        var list = await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, new MergeQueueJoinTimes(), CancellationToken.None);

        var state = MergeQueueState.Of(list.Items.Single(p => p.Id == 4840))!;
        await Assert.That(state.Standing).IsEqualTo(MergeQueueStanding.NotPickedUp);
        await Assert.That(state.Tone).IsEqualTo(BadgeTone.Neutral);
        var order = MergeQueueRules.Order(MergeQueueRules.Entries(list.Items, "express")
            .Where(e => MergeQueueRules.QueueKey(e.PullRequest) == "orders-api → main").ToList());
        await Assert.That(order.Select(e => e.PullRequest.Id)).IsEquivalentTo([4821, 4833, 4840, 4826], CollectionOrdering.Matching);
    }

    [Test]
    public async Task One_removed_after_auto_complete_was_set_is_not_listed_and_one_put_back_with_the_same_options_is()
    {
        using var fixtures = new DefaultFixtures();
        var set = "2026-12-14T08:10:00Z";
        fixtures.Capture.MapBody = (uri, body) =>
            uri.Contains("/pullRequests/4842/threads", StringComparison.Ordinal) ? AutoCompleteSet(set)
            : uri.Contains("/pullRequests/4842/statuses", StringComparison.Ordinal) ? body.Replace("\"pending\"", "\"failed\"", StringComparison.Ordinal)
            : body;
        var joined = new MergeQueueJoinTimes();

        var list = await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, joined, CancellationToken.None);
        await Assert.That(list.Items.Any(p => p.Id == 4842)).IsFalse();

        // Nothing in the list or the statuses says that it was set again: its threads are read again all the same.
        set = "2026-12-14T09:10:00Z";
        list = await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, joined, CancellationToken.None);
        await Assert.That(MergeQueueState.Of(list.Items.Single(p => p.Id == 4842))!.Standing).IsEqualTo(MergeQueueStanding.NotPickedUp);
    }

    [Test]
    public async Task Without_an_auto_complete_thread_when_it_joined_is_not_known_and_the_age_says_so()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, new MergeQueueJoinTimes(), CancellationToken.None);
        var entries = MergeQueueRules.Entries(list.Items, "express");
        var now = new DateTimeOffset(2026, 12, 14, 10, 30, 0, TimeSpan.Zero);

        // !4840 has no auto-complete thread: not known, the age counts from its creation date and says so.
        var unknown = entries.Single(e => e.PullRequest.Id == 4840);
        await Assert.That(unknown.Queue.Status.Joined).IsNull();
        await Assert.That(MergeQueueRules.Joined(unknown)).IsEqualTo(unknown.PullRequest.CreatedAt);
        await Assert.That(MergeQueueRules.AgeToolTip(unknown, now)).StartsWith("Opened ").And.Contains("(when auto-complete was set is not known)");

        // !4842 has one: joined then.
        var known = entries.Single(e => e.PullRequest.Id == 4842);
        await Assert.That(known.Queue.Status.Joined).IsEqualTo(new DateTimeOffset(2026, 12, 14, 8, 10, 0, TimeSpan.Zero));
        await Assert.That(MergeQueueRules.AgeToolTip(known, now)).StartsWith("Auto-complete was last set 2h ago");
    }

    [Test]
    public async Task A_pull_request_whose_reads_fail_keeps_its_row_as_not_known_and_the_page_says_how_many()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();

        // !4851's statuses and !4842's threads answer 404.
        fixtures.Capture.MapUri = uri =>
            uri.Contains("/pullRequests/4851/statuses", StringComparison.Ordinal) || uri.Contains("/pullRequests/4842/threads", StringComparison.Ordinal)
                ? uri.Replace("/pullRequests/", "/pullRequests-missing/", StringComparison.Ordinal)
                : uri;
        using var page = await OpenAsync(test);

        var rows = page.Panel.Groups.SelectMany(g => g.Rows).ToDictionary(r => r.Id);
        await Assert.That(rows.Count).IsEqualTo(8);
        await Assert.That(rows[4851].Activity).IsEqualTo("Where it stands is not known: its statuses could not be read");
        await Assert.That(rows[4851].Place).IsEqualTo("–");
        await Assert.That(rows[4842].Place).IsEqualTo("1st");
        await Assert.That(rows[4842].AgeToolTip).Contains("(when auto-complete was set is not known)");
        await Assert.That(page.Panel.Error).IsNull();
        await Assert.That(page.Panel.NotReadText).IsEqualTo("2 pull requests in the queue could not be read in full: what is missing shows as not known.");

        // !4842's threads were not kept: read again on the next refresh.
        fixtures.Capture.MapUri = null;
        var before = fixtures.Requests.Count;
        await RefreshAsync(page.Panel.Lists!.Source);
        await Assert.That(ThreadReads(fixtures, before).Distinct()).IsEquivalentTo([4842, 4851], CollectionOrdering.Any);
        await Assert.That(page.Panel.NotReadText).IsNull();
    }

    [Test]
    public async Task When_every_statuses_read_fails_the_refresh_fails()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapUri = uri => uri.Contains("/statuses", StringComparison.Ordinal)
            ? uri.Replace("/pullRequests/", "/pullRequests-missing/", StringComparison.Ordinal)
            : uri;

        await Assert.That(async () => await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, null, CancellationToken.None))
            .Throws<DevOpsDeck.AzureDevOps.AdoApiException>();
    }

    [Test]
    public async Task A_pull_request_whose_target_branch_changes_moves_between_groups_and_stays_selected()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-pull-request:4851")).IsTrue();
        var picked = page.Panel.Detail.Selected!;

        // Never in two lists at once, at any step of the refresh.
        var most = 0;
        void Count(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
            most = Math.Max(most, page.Panel.Groups.Count(g => g.Rows.Contains(picked)));
        void Watch(MergeQueueGroupViewModel group) => group.Rows.CollectionChanged += Count;
        foreach (var group in page.Panel.Groups)
        {
            Watch(group);
        }

        page.Panel.Groups.CollectionChanged += (_, e) =>
        {
            Count(null, e);
            foreach (var group in e.NewItems?.OfType<MergeQueueGroupViewModel>() ?? [])
            {
                Watch(group);
            }
        };

        // !4851 is retargeted from billing-web main to an "aaa" branch, whose group comes before it.
        fixtures.Capture.MapBody = (uri, body) => IsActiveList(uri) ? Retarget(body, 4851, "refs/heads/aaa/2026.12") : body;
        await RefreshAsync(page.Panel.Lists!.Source);

        await Assert.That(page.Panel.Groups.Select(g => g.Title)).Contains("billing-web → aaa/2026.12");
        await Assert.That(page.Panel.Groups.Count(g => g.Rows.Contains(picked))).IsEqualTo(1);
        await Assert.That(page.Panel.Groups.Single(g => g.Rows.Contains(picked)).Title).IsEqualTo("billing-web → aaa/2026.12");
        await Assert.That(most).IsLessThanOrEqualTo(1);
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(picked);
    }

    [Test]
    public async Task Without_a_merge_queue_in_the_profile_nothing_is_read()
    {
        using var fixtures = new DefaultFixtures(withMergeQueue: false);

        var list = await LoadPullRequests.MergeQueueAsync(fixtures.Connection, null, null, CancellationToken.None);

        await Assert.That(list.Items).IsEmpty();
        await Assert.That(fixtures.Requests).IsEmpty();
    }

    [Test]
    public async Task The_page_exists_with_a_merge_queue_in_the_profile_and_the_switch_on()
    {
        using var fixtures = new DefaultFixtures();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var registry = builder.Registry;
        var page = registry.FindPage(MergeQueueFeature.PageKey)!;
        var keys = registry.Pages.Select(p => p.Key).ToList();
        var settings = AppSettings.Default;
        registry.Settings = () => settings;

        await Assert.That(keys.IndexOf(MergeQueueFeature.PageKey)).IsEqualTo(keys.IndexOf(PullRequestsFeature.PageKey) + 1);
        await Assert.That(registry.IsAvailable(page, fixtures.Connection)).IsTrue();
        await Assert.That(registry.IsAvailable(page, WithProfile(fixtures.Connection, ConnectionProfile.None))).IsFalse();
        await Assert.That(registry.IsAvailable(page, WithProfile(fixtures.Connection, fixtures.Connection.Profile with { MergeQueue = new MergeQueueSettings(" ", "p") }))).IsFalse();
        await Assert.That(registry.IsAvailable(page, null)).IsFalse();
        await Assert.That(registry.ViewProblem(MergeQueueFeature.PageKey, WithProfile(fixtures.Connection, ConnectionProfile.None)))
            .Contains("mergequeue needs a profile with a merge queue (mergeQueue.statusContext)");

        settings = settings with { MergeQueue = new MergeQueuePageSettings(ShowPage: false) };
        await Assert.That(registry.IsAvailable(page, fixtures.Connection)).IsFalse();
        await Assert.That(registry.AvailablePages(fixtures.Connection).Select(p => p.Key)).DoesNotContain(MergeQueueFeature.PageKey);
        await Assert.That(registry.ViewProblem(MergeQueueFeature.PageKey, fixtures.Connection))
            .Contains("mergequeue is turned off in Settings › Pages");
    }

    [Test]
    public async Task Turning_the_switch_off_takes_the_page_off_the_rail_and_drops_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start(MergeQueueFeature.PageKey);
        var page = (MergeQueueViewModel)shell.CurrentPage!;
        await page.WhenLoadedAsync();
        await Assert.That(shell.RailTop.Select(r => r.Key)).Contains(MergeQueueFeature.PageKey);

        _ = test.Services.Settings.Update(s => s with { MergeQueue = new MergeQueuePageSettings(ShowPage: false) });

        await Assert.That(shell.RailTop.Select(r => r.Key)).DoesNotContain(MergeQueueFeature.PageKey);
        await Assert.That(shell.CurrentPageKey).IsEqualTo(MainWindowViewModel.HomePage);
        await Assert.That(shell.IsPageCreated(MergeQueueFeature.PageKey)).IsFalse();
        await Assert.That(MergeQueueLists.Peek(test.Services.Connection.Primary!)).IsNull();

        _ = test.Services.Settings.Update(s => s with { MergeQueue = new MergeQueuePageSettings(ShowPage: true) });
        await Assert.That(shell.RailTop.Select(r => r.Key).ToList().IndexOf(MergeQueueFeature.PageKey)).IsEqualTo(2);
    }

    [Test]
    public async Task The_selection_takes_the_pull_request_keys_and_refuses_another_kinds()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-pull-request:4851")).IsTrue();

        var map = MergeQueueKeyboard.MapFor(page);

        await Assert.That(map.Subject).IsEqualTo("!4851");
        await Assert.That(PaneKeys.Route(Pane.List, Avalonia.Input.Key.A, Avalonia.Input.KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.Action);
        await Assert.That(PaneKeys.Route(Pane.Detail, Avalonia.Input.Key.A, Avalonia.Input.KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.Action);

        await Assert.That(PaneKeys.Route(Pane.Detail, Avalonia.Input.Key.T, Avalonia.Input.KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.None);
        await Assert.That(PaneKeys.Route(Pane.List, Avalonia.Input.Key.J, Avalonia.Input.KeyModifiers.None, map).Kind).IsEqualTo(KeyRouteKind.MoveSelection);

        // Make and Remove priority have no key: no free key fits beside the pull request kind's own.
        await Assert.That(MergeQueueActions.All.All(a => a.Shortcut.Length == 0)).IsTrue();
    }

    private static string WaitingStatus() =>
        new JsonObject
        {
            ["count"] = 1,
            ["value"] = new JsonArray(new JsonObject
            {
                ["id"] = 9,
                ["state"] = "pending",
                ["description"] = "On the platform, missing: Comment requirements",
                ["context"] = new JsonObject { ["genre"] = "release-train", ["name"] = "position" },
                ["creationDate"] = "2026-12-14T09:25:00Z",
            }),
        }.ToJsonString();

    // One system thread that set auto-complete, published at the given time.
    private static string AutoCompleteSet(string at) =>
        new JsonObject
        {
            ["count"] = 1,
            ["value"] = new JsonArray(new JsonObject
            {
                ["id"] = 800,
                ["publishedDate"] = at,
                ["isDeleted"] = false,
                ["comments"] = new JsonArray(),
                ["properties"] = new JsonObject
                {
                    ["CodeReviewThreadType"] = new JsonObject { ["$type"] = "System.String", ["$value"] = "AutoCompleteUpdate" },
                    ["CodeReviewAutoCompleteNowSet"] = new JsonObject { ["$type"] = "System.Int32", ["$value"] = 1 },
                },
            }),
        }.ToJsonString();

    private static bool IsActiveList(string uri) =>
        uri.Contains("/_apis/git/pullrequests?", StringComparison.OrdinalIgnoreCase) && uri.Contains("searchCriteria.status=active", StringComparison.OrdinalIgnoreCase);

    // The pull request ids whose threads were read since request number <paramref name="from"/>.
    private static List<int> ThreadReads(DefaultFixtures fixtures, int from) =>
        [.. fixtures.Requests.Skip(from)
            .Select(r => System.Text.RegularExpressions.Regex.Match(r, "/pullRequests/(\\d+)/threads"))
            .Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))];

    // The active list's answer with one pull request's field changed.
    private static string Change(string body, int id, Action<JsonNode> change)
    {
        var list = JsonNode.Parse(body, documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!;
        change(list["value"]!.AsArray().Single(p => p!["pullRequestId"]!.GetValue<int>() == id)!);
        return list.ToJsonString();
    }

    private static string SetBy(string body, int id, string personId) =>
        Change(body, id, pr => pr["autoCompleteSetBy"] = new JsonObject { ["id"] = personId, ["displayName"] = "Mika Sample" });

    private static string Retarget(string body, int id, string target) => Change(body, id, pr => pr["targetRefName"] = target);

    // The active list's answer without one pull request.
    private static string Without(string body, int id)
    {
        var list = JsonNode.Parse(body, documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!;
        var value = list["value"]!.AsArray();
        foreach (var pr in value.Where(p => p!["pullRequestId"]!.GetValue<int>() == id).ToList())
        {
            value.Remove(pr);
        }

        return list.ToJsonString();
    }

    private static async Task RefreshAsync<T>(SyncSource<T> source)
        where T : class
    {
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);
        source.RefreshNow();
        await refreshed;
    }

    private static ActiveConnection WithProfile(ActiveConnection connection, ConnectionProfile profile) =>
        new(connection.Http, connection.Project, connection.ProjectId, connection.Team, connection.TeamId, profile: profile);

    [Test]
    public async Task A_write_from_a_pull_request_opened_beside_reads_the_queue_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        using var tab = new PullRequestItemTab(4821, test.Services.Connection.Primary!, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var source = MergeQueueLists.Peek(test.Services.Connection.Primary!)!.Source;
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);

        tab.RefreshFor(tab.Detail.Selected!);

        await refreshed.WaitAsync(TimeSpan.FromSeconds(30));
        await tab.WhenIdleAsync();
    }

    internal static async Task<MergeQueueViewModel> OpenAsync(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var page = new MergeQueueViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }
}
