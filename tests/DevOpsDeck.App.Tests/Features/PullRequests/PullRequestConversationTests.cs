using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// The selected pull request's linked work items, commits and comment threads: which threads show (the same rule as the
/// row's comment count), how commits are ordered and capped, what a selection loads, and the thread selection.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PullRequestConversationTests
{
    [Test]
    public async Task Threads_leave_out_system_threads_deleted_threads_and_deleted_comments()
    {
        using var fixtures = new DefaultFixtures();
        var pr = await FindAsync(fixtures, 4821);

        var threads = await LoadPullRequestConversation.ThreadsAsync(fixtures.Connection, pr, CancellationToken.None);

        await Assert.That(threads.Select(t => t.Id)).IsEquivalentTo([1, 2, 3, 5, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17]);
        var first = threads[0];
        await Assert.That(first.Comments.Select(c => c.Id)).IsEquivalentTo([1, 2, 4]);
        await Assert.That(first.Comments[0].Author).IsEqualTo("Ivo Sample");
        await Assert.That(first.Comments[0].Content).Contains("```");
        await Assert.That(first.Location).IsEqualTo("src/Export/RetryBudget.cs, line 42");
        await Assert.That(first.Name).IsEqualTo("Ivo Sample's thread on src/Export/RetryBudget.cs, line 42");
        await Assert.That(threads[1].Location).IsNull();
        await Assert.That(threads[1].Name).IsEqualTo("Noor Sample's thread");
    }

    [Test]
    public async Task The_row_count_is_the_unresolved_threads_the_pane_shows()
    {
        using var fixtures = new DefaultFixtures();
        foreach (var id in new[] { 4821, 4809, 4826, 4833 })
        {
            var pr = await FindAsync(fixtures, id);
            var threads = await LoadPullRequestConversation.ThreadsAsync(fixtures.Connection, pr, CancellationToken.None);

            await Assert.That(threads.Count(t => t.IsUnresolved)).IsEqualTo(pr.UnresolvedComments);
        }
    }

    [Test]
    [Arguments(ThreadStatus.Active, "Active", StatusKind.Running, true)]
    [Arguments(ThreadStatus.Pending, "Pending", StatusKind.Waiting, true)]
    [Arguments(ThreadStatus.Fixed, "Resolved", StatusKind.Succeeded, false)]
    [Arguments(ThreadStatus.WontFix, "Won't fix", StatusKind.Neutral, false)]
    [Arguments(ThreadStatus.Closed, "Closed", StatusKind.Neutral, false)]
    [Arguments(ThreadStatus.ByDesign, "By design", StatusKind.Neutral, false)]
    [Arguments(ThreadStatus.Unknown, "No status", StatusKind.Neutral, false)]
    public async Task Each_status_has_a_name_a_tone_and_a_side(ThreadStatus status, string text, StatusKind kind, bool unresolved)
    {
        await Assert.That(PullRequestRules.DescribeStatus(status)).IsEqualTo(text);
        await Assert.That(PullRequestRules.ThreadStatusKind(status)).IsEqualTo(kind);
        await Assert.That(new PullRequestThread(1, status, null, null, []).IsUnresolved).IsEqualTo(unresolved);
    }

    [Test]
    public async Task Commits_are_newest_first_with_their_first_line_and_capped()
    {
        var at = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var commits = Enumerable.Range(1, 25)
            .Select(i => new GitCommitRef($"{i:D2}aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", new GitUserDate("Alex Example", null, at.AddHours(i)), null, $"Commit {i}\r\n\r\nBody", false))
            .ToList();

        var list = LoadPullRequestConversation.Commits(commits);

        await Assert.That(list.Shown.Count).IsEqualTo(LoadPullRequestConversation.MaxCommits);
        await Assert.That(list.Shown[0].Message).IsEqualTo("Commit 25");
        await Assert.That(list.Shown[0].ShortId).IsEqualTo("25aaaaaa");
        await Assert.That(list.More).IsEqualTo(5);
        await Assert.That(list.MoreText).IsEqualTo("and 5 more: open them in the browser");
    }

    [Test]
    public async Task A_full_page_of_commits_says_there_may_be_more()
    {
        var commits = Enumerable.Range(1, LoadPullRequestConversation.CommitsRead)
            .Select(i => new GitCommitRef($"{i:D40}", null, new GitUserDate("Alex Example", null, DateTimeOffset.UnixEpoch.AddDays(i)), "x", false))
            .ToList();

        var list = LoadPullRequestConversation.Commits(commits);

        await Assert.That(list.MoreText).IsEqualTo("and 80 or more: open them in the browser");
        await Assert.That(LoadPullRequestConversation.Commits([]).MoreText).IsNull();
    }

    [Test]
    public async Task Selecting_a_pull_request_reuses_list_threads_and_loads_work_items_and_commits()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        // Without an automatic selection (as on home): with one, !4821 is the first row while only Created by me has
        // arrived, and its threads and work items may load and stay on the row before Needs my review moves the
        // selection on, so selecting it below would rightly read nothing.
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        await Assert.That(panel.Detail.Selected).IsNull();
        var before = fixtures.Requests.Count;

        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;

        // The pane uses the same threads the list read for the comment count.
        var asked = fixtures.Requests.Skip(before).ToList();
        await Assert.That(asked.Count(r => r.Contains("/pullRequests/4821/threads", StringComparison.Ordinal))).IsEqualTo(0);
        await Assert.That(asked.Count(r => r.Contains("/pullRequests/4821/commits", StringComparison.Ordinal))).IsEqualTo(0);
        await Assert.That(asked.Count(r => r.Contains("/iterations", StringComparison.Ordinal))).IsEqualTo(0);
        await Assert.That(asked.Count(r => r.Contains("/pullRequests/4821/workitems", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(asked.Count(r => r.Contains("workitemsbatch", StringComparison.Ordinal))).IsEqualTo(1);

        var detail = panel.Detail;
        await Assert.That(detail.Comments.UnresolvedThreads.Select(t => t.Id)).IsEquivalentTo([1, 2, 7, 8, 9, 11, 12, 13, 14, 15, 17]);
        await Assert.That(detail.Comments.ResolvedThreads.Select(t => t.Id)).IsEquivalentTo([3, 5, 10, 16]);
        await Assert.That(detail.Comments.ResolvedToggleText).IsEqualTo("Resolved · 4");
        await Assert.That(detail.Comments.IsResolvedExpanded).IsFalse();
        // Newest first: 9 got the latest comment.
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(9);
        await Assert.That(detail.Comments.SelectedThread.IsSelected).IsTrue();
        await Assert.That(detail.LinkedWorkItems.Select(w => w.Id)).IsEquivalentTo([4101, 4102, 4103]);
        await Assert.That(detail.CommentsTab).IsEqualTo(new TabCount("15", "11", "11 unresolved of 15 threads"));
        await Assert.That(detail.CommitRows.Count).IsEqualTo(0);
        await Assert.That(detail.CommitsCount).IsEqualTo(string.Empty);

        // The Commits tab reads them once.
        await Assert.That(detail.StartAction("tab:commits")).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Commits);
        await Assert.That(detail.CommitRows.Count).IsEqualTo(3);
        await Assert.That(detail.CommitRows[0].Message).IsEqualTo("Keep one retry budget per tenant");
        await Assert.That(detail.CommitsCount).IsEqualTo("3");
        detail.ShowTab(PullRequestTab.Overview);
        detail.ShowTab(PullRequestTab.Commits);
        await detail.AllLoaded;
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/pullRequests/4821/commits", StringComparison.Ordinal))).IsEqualTo(1);

        // Another row opens on Overview; coming back shows Commits again and reads nothing more until the list's next
        // refresh.
        detail.Selected = panel.CreatedByMe.First(r => r.Id != 4821);
        await detail.AllLoaded;
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Overview);
        var again = fixtures.Requests.Count;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Commits);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(again);
        await Assert.That(detail.Comments.UnresolvedThreads.Count).IsEqualTo(11);
    }

    [Test]
    public async Task A_pull_request_without_commits_or_links_says_so()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();

        panel.Detail.Selected = panel.NeedsMyReview.Single(r => r.Id == 4830);
        await panel.Detail.AllLoaded;

        await Assert.That(panel.Detail.NoWorkItemsText).IsEqualTo("No linked work items.");
        await Assert.That(fixtures.Requests.Count(r => r.Contains("workitemsbatch", StringComparison.Ordinal) && r.Contains("4830", StringComparison.Ordinal))).IsEqualTo(0);
    }

    [Test]
    public async Task Shift_j_and_k_move_across_the_threads_and_open_the_resolved_group()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        var detail = panel.Detail;

        // From Overview the first press only shows the Comments tab; the selected thread does not move unseen.
        await Assert.That(detail.StartAction(PullRequestActions.NextThread)).IsTrue();
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Comments);
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(9);
        await Assert.That(detail.StartAction(PullRequestActions.NextThread)).IsTrue();
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(14);
        await Assert.That(detail.StartAction(PullRequestActions.NextThread)).IsTrue();
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(11);
        for (var i = 0; i < detail.Comments.UnresolvedThreads.Count - 3; i++)
        {
            await Assert.That(detail.StartAction(PullRequestActions.NextThread)).IsTrue();
        }

        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(detail.Comments.UnresolvedThreads[^1].Id);
        await Assert.That(detail.StartAction(PullRequestActions.NextThread)).IsTrue();
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(16);
        await Assert.That(detail.Comments.IsResolvedExpanded).IsTrue();
        await Assert.That(detail.Comments.ResolveThreadAction.CanRun).IsFalse();
        await Assert.That(detail.Comments.ReactivateThreadAction.CanRun).IsTrue();
        await Assert.That(detail.StartAction(PullRequestActions.PreviousThread)).IsTrue();
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(detail.Comments.UnresolvedThreads[^1].Id);
        detail.Comments.SelectThread(detail.Comments.UnresolvedThreads.Single(t => t.Id == 2));
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(2);
        await Assert.That(detail.Comments.ResolveThreadAction.CanRun).IsTrue();
        await Assert.That(detail.Comments.ReactivateThreadAction.UnavailableReason).IsEqualTo("It is pending, not resolved.");
    }

    [Test]
    public async Task The_keys_do_not_take_j_and_k()
    {
        await Assert.That(PullRequestKeyboard.ActionFor(Avalonia.Input.Key.R, Avalonia.Input.KeyModifiers.None)).IsEqualTo("reply");
        await Assert.That(PullRequestKeyboard.ActionFor(Avalonia.Input.Key.N, Avalonia.Input.KeyModifiers.None)).IsEqualTo("new-comment");
        await Assert.That(PullRequestKeyboard.ActionFor(Avalonia.Input.Key.E, Avalonia.Input.KeyModifiers.None)).IsEqualTo("resolve-thread");
        await Assert.That(PullRequestKeyboard.ActionFor(Avalonia.Input.Key.E, Avalonia.Input.KeyModifiers.Shift)).IsEqualTo("reactivate-thread");
        await Assert.That(PullRequestKeyboard.ActionFor(Avalonia.Input.Key.J, Avalonia.Input.KeyModifiers.Shift)).IsEqualTo(PullRequestActions.NextThread);
        await Assert.That(PullRequestKeyboard.ActionFor(Avalonia.Input.Key.K, Avalonia.Input.KeyModifiers.Shift)).IsEqualTo(PullRequestActions.PreviousThread);
        await Assert.That(PullRequestKeyboard.ActionFor(Avalonia.Input.Key.J, Avalonia.Input.KeyModifiers.None)).IsNull();
    }

    [Test]
    public async Task Reply_asks_for_text_sends_it_and_reads_the_threads_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        var pipeline = test.Services.Actions;
        var parked = await panel.Lists.CreatedSource.ParkedAsync();
        int ThreadReads() => fixtures.Requests.Count(r => r.StartsWith("GET ", StringComparison.Ordinal)
            && r.Contains("/pullRequests/4821/threads?", StringComparison.Ordinal));
        var threadsBefore = ThreadReads();
        panel.Detail.Comments.SelectThread(panel.Detail.Comments.UnresolvedThreads.Single(t => t.Id == 1));

        await Assert.That(panel.Detail.StartAction("reply")).IsTrue();
        var dialog = await pipeline.WhenConfirmingAsync();
        await Assert.That(dialog.Title).IsEqualTo("Reply to Ivo Sample's thread on src/Export/RetryBudget.cs, line 42 (!4821)?");
        await Assert.That(pipeline.CanConfirm).IsFalse();
        pipeline.Comment = "Added the test.\n\nIt runs two tenants.";
        await Assert.That(pipeline.CanConfirm).IsTrue();
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(fixtures.Bodies.Single(b => b.Uri.Contains("/comments", StringComparison.Ordinal)).Body)
            .IsEqualTo("""{"parentCommentId":1,"content":"Added the test.\n\nIt runs two tenants.","commentType":1}""");

        // The list refresh supplies fresh threads for both the comment count and the pane.
        await panel.Lists.CreatedSource.ParkedAsync(parked.Number);
        await panel.Detail.AllLoaded;
        await Assert.That(ThreadReads()).IsEqualTo(threadsBefore + 1);
        await Assert.That(panel.Detail.Comments.SelectedThread!.Id).IsEqualTo(1);
    }

    private static async Task<PullRequestSnapshot> FindAsync(DefaultFixtures fixtures, int id)
    {
        var created = await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);
        var reviewing = await LoadPullRequests.ReviewingAsync(fixtures.Connection, CancellationToken.None);
        return created.Items.Concat(reviewing.Items).Single(p => p.Id == id);
    }
}
