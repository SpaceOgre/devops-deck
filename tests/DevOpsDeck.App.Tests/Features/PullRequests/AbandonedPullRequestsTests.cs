using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// The Pull requests page's "Abandoned" tick: the group it adds (last, its scope by the view, the other filters applied),
/// when its list is read (only while the tick is on and the page is shown), its rows (greyed, one neutral badge), what
/// happens to the selection, and that an abandoned pull request's pane sends nothing.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class AbandonedPullRequestsTests
{
    internal static bool IsAbandonedRead(string request) => request.Contains("searchCriteria.status=abandoned", StringComparison.Ordinal);

    [Test]
    public async Task The_tick_is_a_filter_that_adds_rows_and_hides_none()
    {
        await Assert.That(PullRequestFilterRules.TryApply("abandoned=yes", PullRequestFilter.None, out var on)).IsTrue();
        await Assert.That(on).IsEqualTo(new PullRequestFilter(Abandoned: true));
        await Assert.That(on.IsEmpty).IsFalse();
        await Assert.That(on.Narrows).IsFalse();
        await Assert.That(PullRequestFilterRules.Chips(on).Select(c => c.Label)).IsEquivalentTo(["Abandoned (last 30 days)"]);
        await Assert.That(PullRequestFilterRules.Describe(PullRequestScope.Mine, on)).IsEqualTo("Mine · Abandoned (last 30 days)");
        await Assert.That(PullRequestFilterRules.Matches(on, Snapshot.Sample())).IsTrue();
        await Assert.That(PullRequestFilterRules.TryApply("abandoned=no", on, out var off)).IsTrue();
        await Assert.That(off).IsEqualTo(PullRequestFilter.None);
        await Assert.That(PullRequestFilterRules.TryApply("abandoned=maybe", on, out _)).IsFalse();
        await Assert.That((on with { Repository = "orders-api" }).Narrows).IsTrue();
    }

    [Test]
    public async Task Off_nothing_is_read_and_no_group_shows()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.Refresh();
        await page.WhenLoadedAsync();
        page.StartAction("view:All active");
        await page.WhenLoadedAsync();

        await Assert.That(fixtures.Requests.Where(IsAbandonedRead)).IsEmpty();
        await Assert.That(page.Panel.ShowsAbandoned).IsFalse();
        await Assert.That(page.Panel.Abandoned).IsEmpty();
        await Assert.That(page.Panel.AbandonedLists).IsNull();
    }

    [Test]
    public async Task Mine_lists_mine_and_those_I_review_abandoned_in_the_last_30_days_last_newest_closed_first()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var before = fixtures.Requests.Count;

        await Assert.That(page.StartAction("filter:abandoned=yes")).IsTrue();
        await page.WhenLoadedAsync();

        // Two list calls (created by me, with me as a reviewer), each with the closed-date criteria; nothing per row.
        var reads = fixtures.Requests.Skip(before).Where(IsAbandonedRead).ToList();
        await Assert.That(reads.Count).IsEqualTo(2);
        foreach (var read in reads)
        {
            await Assert.That(read).Contains("searchCriteria.queryTimeRangeType=closed");
            await Assert.That(read).Contains("searchCriteria.minTime=" + Uri.EscapeDataString(
                (test.Services.Time.GetUtcNow() - TimeSpan.FromDays(30)).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture)));
            await Assert.That(read).Contains("$top=100");
        }
        await Assert.That(reads.Count(r => r.Contains("creatorId=", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(reads.Count(r => r.Contains("reviewerId=", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/4779", StringComparison.Ordinal))).IsFalse();

        // !4712 was abandoned more than 30 days ago: the answer carries it, the page drops it.
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).IsEquivalentTo([4783, 4779], CollectionOrdering.Matching);
        await Assert.That(page.Panel.AbandonedTitle).IsEqualTo("Abandoned");
        await Assert.That(page.Panel.AbandonedNote).IsNull();
        page.Panel.IsOtherExpanded = true;
        var rows = page.Panel.VisibleRows();
        await Assert.That(rows.TakeLast(2).Select(r => r.Id)).IsEquivalentTo([4783, 4779], CollectionOrdering.Matching);
        await Assert.That(rows.Take(rows.Count - 2).Any(r => r.Group == PullRequestGroup.Abandoned)).IsFalse();

        // The other filters apply to the group as to any other; the filter's choices know its rows.
        page.StartAction("filter:text=invoice");
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).IsEquivalentTo([4783]);
        page.StartAction("filter:text=");
        page.StartAction("filter:author=Noor Sample");
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).IsEquivalentTo([4783]);
        page.StartAction("filter:author=");
        page.StartAction("filter:text=nothing like this");
        await Assert.That(page.Panel.Abandoned).IsEmpty();
        await Assert.That(page.Panel.AbandonedNote).IsEqualTo("No abandoned pull request matches the filters.");
    }

    [Test]
    public async Task The_chip_says_the_group_is_at_the_end_and_how_many_it_shows()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var texts = new List<string>();
        page.Filters.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PullRequestFilterBar.Chips))
            {
                texts.AddRange(page.Filters.Chips.Select(c => c.Text));
            }
        };

        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();

        // Before the list is held the chip has its bare label; then it says it is loading, then what the group holds.
        await Assert.That(texts.TakeLast(2)).IsEquivalentTo(
            ["Abandoned (last 30 days): loading…", "Abandoned (last 30 days): 2 at the end"], CollectionOrdering.Matching);
        page.StartAction("filter:text=invoice");
        await Assert.That(page.Filters.Chips.Select(c => c.Text)).Contains("Abandoned (last 30 days): 1 at the end");
        page.StartAction("filter:text=nothing like this");
        await Assert.That(page.Filters.Chips.Select(c => c.Text)).Contains("Abandoned (last 30 days): none");
    }

    [Test]
    public async Task All_active_lists_the_whole_projects_with_one_call_under_its_own_title()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("view:All active");
        await page.WhenLoadedAsync();
        var before = fixtures.Requests.Count;

        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();

        var reads = fixtures.Requests.Skip(before).Where(IsAbandonedRead).ToList();
        await Assert.That(reads.Count).IsEqualTo(1);
        await Assert.That(reads[0]).DoesNotContain("creatorId");
        await Assert.That(reads[0]).DoesNotContain("reviewerId");
        await Assert.That(page.Panel.AbandonedLists!.WholeProject).IsTrue();
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).IsEquivalentTo([4783, 4779, 4781], CollectionOrdering.Matching);
        await Assert.That(page.Panel.AbandonedTitle).IsEqualTo("Abandoned in the project");
        await Assert.That(page.Panel.VisibleRows().TakeLast(3).Select(r => r.Id)).IsEquivalentTo([4783, 4779, 4781], CollectionOrdering.Matching);

        // Back to Mine (a built-in view has no filters: the tick with them), then the tick again: the project's list is
        // given back, mine read.
        page.StartAction("view:Mine");
        await Assert.That(page.Panel.ShowsAbandoned).IsFalse();
        await Assert.That(AbandonedPullRequestLists.Peek(fixtures.Connection, wholeProject: true)).IsNull();
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.AbandonedLists!.WholeProject).IsFalse();
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).IsEquivalentTo([4783, 4779], CollectionOrdering.Matching);
        await Assert.That(AbandonedPullRequestLists.Peek(fixtures.Connection, wholeProject: true)).IsNull();
    }

    [Test]
    public async Task It_is_read_only_while_the_page_is_shown_and_keeps_its_rows_while_hidden()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();

        page.OnHidden();
        await Assert.That(page.Panel.AbandonedLists).IsNull();
        await Assert.That(AbandonedPullRequestLists.Peek(fixtures.Connection, wholeProject: false)).IsNull();
        await Assert.That(page.Panel.Abandoned.Count).IsEqualTo(2);
        var hidden = fixtures.Requests.Count;
        test.Time.Advance(TimeSpan.FromMinutes(30));
        await Assert.That(fixtures.Requests.Skip(hidden).Where(IsAbandonedRead)).IsEmpty();

        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.AbandonedLists).IsNotNull();
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).IsEquivalentTo([4783, 4779], CollectionOrdering.Matching);

        // F5 reads it again with the rest.
        var shown = fixtures.Requests.Count;
        await NextValue(page.Panel.AbandonedLists!.Source, page.Refresh);
        await Assert.That(fixtures.Requests.Skip(shown).Count(IsAbandonedRead)).IsEqualTo(2);

        // Off: the lease goes and the group empties.
        page.StartAction("filter:abandoned=no");
        await Assert.That(page.Panel.AbandonedLists).IsNull();
        await Assert.That(page.Panel.Abandoned).IsEmpty();
        await Assert.That(page.Panel.ShowsAbandoned).IsFalse();
    }

    [Test]
    public async Task Home_never_shows_the_group()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false, IsPageVisible = true };
        panel.Filter = new PullRequestFilter(Abandoned: true);
        await panel.WhenLoadedAsync();

        await Assert.That(panel.ShowsAbandoned).IsFalse();
        await Assert.That(panel.AbandonedLists).IsNull();
        await Assert.That(fixtures.Requests.Where(IsAbandonedRead)).IsEmpty();
    }

    [Test]
    public async Task The_group_says_when_it_is_loading_empty_failed_or_cut()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        // Loading: the first answer has not come.
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => IsAbandonedRead(uri) ? release.Task : Task.CompletedTask;
        page.StartAction("filter:abandoned=yes");
        await Assert.That(page.Panel.AbandonedNote).IsEqualTo("Loading the pull requests abandoned in the last 30 days…");
        release.SetResult();
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.AbandonedNote).IsNull();
        fixtures.Capture.Hold = null;

        // Empty.
        fixtures.Capture.EmptyList = IsAbandonedRead;
        await NextValue(page.Panel.AbandonedLists!.Source, page.Refresh);
        await Assert.That(page.Panel.Abandoned).IsEmpty();
        await Assert.That(page.Panel.AbandonedNote).IsEqualTo("None of yours or those you review was abandoned in the last 30 days.");
        fixtures.Capture.EmptyList = null;

        // Failed: the group's own error line; the rows before stay.
        await NextValue(page.Panel.AbandonedLists!.Source, page.Refresh);
        fixtures.Capture.Status = (_, uri) => IsAbandonedRead(uri) ? System.Net.HttpStatusCode.InternalServerError : null;
        var failed = new TaskCompletionSource();
        page.Panel.AbandonedLists!.PropertyChanged += (_, e) =>
        {
            if (page.Panel.AbandonedLists?.Error is not null)
            {
                failed.TrySetResult();
            }
        };
        page.Panel.AbandonedLists.RefreshNow();
        await failed.Task;
        await Assert.That(page.Panel.AbandonedError).IsNotNull();
        await Assert.That(page.Panel.Abandoned.Count).IsEqualTo(2);
        await Assert.That(page.Panel.Error).IsNull();
        fixtures.Capture.Status = null;

        // Cut: a call that came back full says the newest are shown.
        fixtures.Capture.MapBody = (uri, body) => IsAbandonedRead(uri) && uri.Contains("creatorId", StringComparison.Ordinal) ? Full(body) : body;
        await NextValue(page.Panel.AbandonedLists!.Source, page.Refresh);
        await Assert.That(page.Panel.AbandonedLists.MayHaveMore).IsTrue();
        await Assert.That(page.Panel.AbandonedNote).IsEqualTo(
            $"Showing the newest {page.Panel.AbandonedLists.Rows.Count} abandoned in the last 30 days; older ones may be left out.");
    }

    [Test]
    public async Task An_abandoned_row_is_greyed_with_one_neutral_badge()
    {
        var pr = Snapshot.Sample() with
        {
            Group = PullRequestGroup.Abandoned,
            State = PullRequestState.Abandoned,
            HasConflicts = true,
            ReviewState = ReviewState.Approved,
            ChecksSummary = CheckState.Failed,
            UnresolvedComments = 3,
            AutoCompleteSetBy = "Noor Sample",
            ClosedAt = new DateTimeOffset(2026, 12, 12, 16, 20, 0, TimeSpan.Zero),
        };
        var row = new PullRequestRowViewModel(pr.Id);
        row.Update(pr, new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero));

        await Assert.That(row.IsAbandoned).IsTrue();
        await Assert.That(row.Status).IsEqualTo(StatusKind.Neutral);
        await Assert.That(row.Badges.Select(b => (b.Text, b.Tone))).IsEquivalentTo([("Abandoned", BadgeTone.Neutral)]);
        await Assert.That(row.Badges[0].ToolTip).StartsWith("Abandoned on 12 Dec 2026");
        await Assert.That(PullRequestPresenter.StateBadge(pr)!.Text).IsEqualTo("Abandoned");
    }

    [Test]
    public async Task An_abandoned_pull_requests_pane_sends_nothing_and_says_why()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction("select-pull-request:4779")).IsTrue();
        await page.WhenLoadedAsync();
        var detail = page.Panel.Detail;
        var reason = PullRequestRules.AbandonedReason;

        await Assert.That(detail.Selected!.Id).IsEqualTo(4779);
        await Assert.That(detail.IsReadOnly).IsTrue();
        BoundActionCheck[] writes =
        [
            new("approve", detail.ApproveAction), new("approve with suggestions", detail.ApproveWithSuggestionsAction),
            new("wait for author", detail.WaitForAuthorAction), new("reject", detail.RejectAction), new("reset vote", detail.ResetVoteAction),
            new("flag", detail.FlagAction), new("remove flag", detail.RemoveFlagAction), new("set auto-complete", detail.SetAutoCompleteAction),
            new("cancel auto-complete", detail.CancelAutoCompleteAction), new("mark as draft", detail.MarkAsDraftAction),
            new("publish", detail.PublishAction), new("comment", detail.NewCommentAction),
        ];
        foreach (var write in writes)
        {
            await Assert.That($"{write.Name}: {write.Action.CanRun} {write.Action.UnavailableReason}").IsEqualTo($"{write.Name}: False {reason}");
        }

        await Assert.That(detail.OpenAction.CanRun).IsTrue();
        await Assert.That(detail.CopyLinkAction.CanRun).IsTrue();

        // Keys, the palette and --action start the same actions: nothing starts and nothing is sent.
        var sent = fixtures.Bodies.Count;
        foreach (var name in new[] { "approve", "reject", "reset", "autocomplete", "flag", "remove-flag", "new-comment", "mark-draft", "publish" })
        {
            await Assert.That(page.StartAction(name)).IsFalse();
        }

        await Assert.That(test.Services.Actions.IsBusy).IsFalse();
        await Assert.That(fixtures.Bodies.Count).IsEqualTo(sent);

        // Tabs read as usual; Open in browser works.
        await Assert.That(page.StartAction("tab:commits")).IsTrue();
        await Assert.That(page.StartAction("open")).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Launcher.Opened[^1].AbsoluteUri).EndsWith("/pullrequest/4779");
    }

    [Test]
    public async Task Thread_writes_likes_and_checks_are_off_on_an_abandoned_pull_request()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var thread = tab.Detail.Selected!.Threads!.First(t => t.IsUnresolved);
        var abandoned = tab.Detail.Selected.Snapshot! with { State = PullRequestState.Abandoned };
        var comment = new CommentSubject(abandoned, thread, thread.Comments[0]);
        var reason = PullRequestRules.AbandonedReason;

        await Assert.That(ReplyToThread.Check(new ThreadSubject(abandoned, thread)).Reason).IsEqualTo(reason);
        await Assert.That(ResolveThread.Check(new ThreadSubject(abandoned, thread)).Reason).IsEqualTo(reason);
        await Assert.That(ReactivateThread.Check(new ThreadSubject(abandoned, thread)).Reason).IsEqualTo(reason);
        await Assert.That(LikeComment.Check(comment, DefaultFixtures.Me).Reason).IsEqualTo(reason);
        await Assert.That(RemoveCommentLike.Check(comment, DefaultFixtures.Me).Reason).IsEqualTo(reason);
        await Assert.That(AddPullRequestComment.Check(abandoned).Reason).IsEqualTo(reason);
        await Assert.That(VotePullRequest.Check(abandoned, PullRequestVote.Approve).Reason).IsEqualTo(reason);
        await Assert.That(FlagPullRequest.CheckFlag(abandoned).Reason).IsEqualTo(reason);
        await Assert.That(FlagPullRequest.CheckRemove(abandoned).Reason).IsEqualTo(reason);
        await Assert.That(SetAutoComplete.Check(abandoned).Reason).IsEqualTo(reason);
        await Assert.That(PublishPullRequest.Check(abandoned).Reason).IsEqualTo(reason);
        await Assert.That(MarkPullRequestAsDraft.Check(abandoned).Reason).IsEqualTo(reason);
    }

    [Test]
    public async Task One_opened_beside_from_a_link_gets_the_same_treatment()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4783, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var detail = tab.Detail;

        await Assert.That(detail.Selected!.Snapshot!.State).IsEqualTo(PullRequestState.Abandoned);
        await Assert.That(detail.ApproveAction.UnavailableReason).IsEqualTo(PullRequestRules.AbandonedReason);
        await Assert.That(detail.NewCommentAction.UnavailableReason).IsEqualTo(PullRequestRules.AbandonedReason);
        await Assert.That(detail.IsReadOnly).IsTrue();
        await Assert.That(detail.OpenAction.CanRun).IsTrue();
    }

    [Test]
    public async Task Abandoned_while_selected_with_the_tick_off_it_stays_in_its_place()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var picked = page.Panel.CreatedByMe.Single(r => r.Id == 4802);
        ((IRowSelection)page.Panel.Detail.Selection).SelectRow(picked);

        fixtures.Capture.MapBody = (uri, body) => Mine(uri) ? Without(body, 4802) : body;
        await page.Panel.RefreshAndWaitAsync();

        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(picked);
        await Assert.That(page.Panel.CreatedByMe).Contains(picked);
        await Assert.That(picked.IsKept).IsTrue();
        await Assert.That(page.Panel.CreatedByMe.Listed).IsEqualTo(page.Panel.CreatedByMe.Count - 1);
    }

    [Test]
    public async Task Abandoned_while_selected_with_the_tick_on_it_stays_selected_in_the_group()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        var picked = page.Panel.CreatedByMe.Single(r => r.Id == 4802);
        ((IRowSelection)page.Panel.Detail.Selection).SelectRow(picked);

        // !4802 leaves my active list and comes back in the abandoned one; the active list answers first.
        var abandonedHeld = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => IsAbandonedRead(uri) ? abandonedHeld.Task : Task.CompletedTask;
        fixtures.Capture.MapBody = (uri, body) => Mine(uri) ? Without(body, 4802)
            : IsAbandonedRead(uri) && uri.Contains("creatorId", StringComparison.Ordinal) ? WithAbandoned(body, 4802)
            : uri.Contains("/_apis/git/pullrequests/4802?", StringComparison.Ordinal) ? Abandon(body) : body;
        var abandonedApplied = NextValue(page.Panel.AbandonedLists!.Source, () => { });
        await NextValue(page.Panel.Lists.CreatedSource, page.Panel.Lists.RefreshNow);

        // The selection waits for the abandoned list (read again at once) instead of jumping to the first row.
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4802);
        abandonedHeld.SetResult();
        await abandonedApplied;
        await page.Panel.Detail.AllLoaded;

        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).Contains(4802);
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4802);
        await Assert.That(page.Panel.Detail.Selected.Group).IsEqualTo(PullRequestGroup.Abandoned);
        await Assert.That(page.Panel.Detail.ApproveAction.UnavailableReason).IsEqualTo(PullRequestRules.AbandonedReason);
    }

    // Runs start, then completes once source applies its next value (after the lists' own handlers).
    internal static Task NextValue(SyncSource<PullRequestList> source, Action start)
    {
        var done = new TaskCompletionSource();
        void OnValue(object? sender, PullRequestList value)
        {
            source.ValueChanged -= OnValue;
            done.TrySetResult();
        }

        source.ValueChanged += OnValue;
        start();
        return done.Task;
    }

    internal static string Abandon(string body)
    {
        var pr = JsonNode.Parse(body)!;
        pr["status"] = "abandoned";
        pr["closedDate"] = "2026-12-14T21:00:00Z";
        return pr.ToJsonString();
    }

    internal static bool Mine(string uri) =>
        uri.Contains("searchCriteria.status=active", StringComparison.Ordinal) && uri.Contains("creatorId", StringComparison.Ordinal);

    internal static string Without(string body, int id)
    {
        var list = JsonNode.Parse(body)!;
        var value = list["value"]!.AsArray();
        foreach (var pr in value.Where(p => (int)p!["pullRequestId"]! == id).ToList())
        {
            value.Remove(pr);
        }

        list["count"] = value.Count;
        return list.ToJsonString();
    }

    // Adds !id as abandoned yesterday, from one of the fixtures' own active lists.
    internal static string WithAbandoned(string body, int id, string file = "created-by-me.json")
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "fixtures", "default", "pullrequests");
        var active = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, file)))!["value"]!.AsArray()
            .Single(p => (int)p!["pullRequestId"]! == id)!.DeepClone();
        active["status"] = "abandoned";
        active["closedDate"] = "2026-12-14T21:00:00Z";
        var list = JsonNode.Parse(body)!;
        list["value"]!.AsArray().Insert(0, active);
        list["count"] = list["value"]!.AsArray().Count;
        return list.ToJsonString();
    }

    // A full page (MaxAbandoned) of abandoned pull requests closed yesterday.
    private static string Full(string body)
    {
        var list = JsonNode.Parse(body)!;
        var first = list["value"]!.AsArray()[0]!;
        var value = new JsonArray();
        for (var i = 0; i < LoadPullRequests.MaxAbandoned; i++)
        {
            var pr = first.DeepClone();
            pr["pullRequestId"] = 9000 + i;
            pr["closedDate"] = "2026-12-13T10:00:00Z";
            value.Add(pr);
        }

        list["value"] = value;
        list["count"] = value.Count;
        return list.ToJsonString();
    }

    internal static async Task<PullRequestsViewModel> OpenAsync(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var page = new PullRequestsViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }

    private sealed record BoundActionCheck(string Name, DevOpsDeck.App.Shared.Actions.BoundAction Action);
}
