using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// "Since my last review" on the Files tab, on !4821: my latest comment (09:05) is after iteration 2 and before
/// iteration 3, which the comparison therefore shows.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public sealed class SinceMyReviewTests
{
    private const string Retry = "/src/Export/RetryBudget.cs";

    private sealed record Pane(DefaultFixtures Fixtures, TestServices Test, PullRequestPanel Panel) : IDisposable
    {
        public PullRequestDetailViewModel Detail => Panel.Detail;

        public void Dispose()
        {
            Panel.Dispose();
            Test.Dispose();
            Fixtures.Dispose();
        }
    }

    private static async Task<Pane> OpenAsync(int id = 4821, Action<DefaultFixtures>? arrange = null)
    {
        var fixtures = new DefaultFixtures();
        arrange?.Invoke(fixtures);
        var test = fixtures.Services();
        test.Time.Advance(TimeSpan.FromHours(13)); // 22:00, after everything the fixtures say happened.
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        await SelectAsync(panel, id);
        return new Pane(fixtures, test, panel);
    }

    private static async Task SelectAsync(PullRequestPanel panel, int id)
    {
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == id);
        await panel.Detail.AllLoaded;
        panel.Detail.ShowTab(PullRequestTab.Files);
        await panel.Detail.AllLoaded;
    }

    private static async Task SinceAsync(Pane pane)
    {
        await Assert.That(pane.Detail.ChooseChanges(sinceReview: true)).IsTrue();
        await pane.Detail.AllLoaded;
    }

    private static FileRow File(PullRequestDetailViewModel detail, string path) =>
        detail.FileTree.FileRows.Single(f => f.Path == path);

    private static IReadOnlyList<string> Paths(PullRequestDetailViewModel detail) =>
        [.. detail.FileTree.FileRows.Select(f => f.Path).Order(StringComparer.Ordinal)];

    [Test]
    public async Task All_changes_is_the_default_and_the_choice_says_how_old_my_review_is_without_reading_anything()
    {
        using var pane = await OpenAsync();
        var detail = pane.Detail;

        await Assert.That(detail.HasChangeSets).IsTrue();
        await Assert.That(detail.SelectedChangeSet.Label).IsEqualTo("All changes");
        var since = detail.ChangeSets[1];
        await Assert.That(since.IsEnabled).IsTrue();
        await Assert.That(since.Detail).IsEqualTo("12h ago");
        await Assert.That(detail.MergedSinceText).IsNull();
        await Assert.That(Paths(detail).Count).IsEqualTo(9);
        await Assert.That(pane.Fixtures.Requests.Any(r => r.Contains("compareTo", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task Choosing_it_reads_the_changes_once_and_the_tree_summary_and_count_follow()
    {
        using var pane = await OpenAsync();
        var detail = pane.Detail;
        var allSummary = detail.FilesSummaryText;
        var before = pane.Fixtures.Requests.Count;

        await SinceAsync(pane);

        var asked = pane.Fixtures.Requests.Skip(before).Single();
        await Assert.That(asked).Contains("/iterations/3/changes?");
        await Assert.That(Uri.UnescapeDataString(asked)).Contains("$compareTo=2");
        await Assert.That(detail.IsShowingSinceReview).IsTrue();
        await Assert.That(Paths(detail)).IsEquivalentTo([Retry, "/src/Export/TenantBudget.cs"]);
        await Assert.That(detail.FilesSummaryText).IsNotEqualTo(allSummary);
        await Assert.That(detail.FilesTabCount).IsEqualTo("2");
        await Assert.That(detail.MergedSinceText).IsEqualTo("Includes changes merged from main since then");
        // TenantBudget.cs is added in All changes and edited since: the tree's row says what is shown.
        await Assert.That(detail.FileTree.Rows.OfType<FileRow>().Select(r => r.File.Kind).Distinct().Count()).IsEqualTo(1);

        await Assert.That(detail.ChooseChanges(sinceReview: false)).IsTrue();
        await detail.AllLoaded;
        await SinceAsync(pane);
        await Assert.That(pane.Fixtures.Requests.Count).IsEqualTo(before + 1);
    }

    [Test]
    public async Task An_opened_file_compares_the_two_iterations_and_says_so()
    {
        using var pane = await OpenAsync();
        var detail = pane.Detail;
        await SinceAsync(pane);
        var before = pane.Fixtures.Requests.Count;

        await detail.OpenDiff(File(detail, Retry));
        await detail.AllLoaded;

        var asked = pane.Fixtures.Requests.Skip(before).ToList();
        await Assert.That(asked.Count).IsEqualTo(2);
        await Assert.That(asked.Any(r => r.Contains("/blobs/0000000000000000000000000000000000000202", StringComparison.Ordinal))).IsTrue();
        await Assert.That(detail.FileDiff.ComparedText).IsEqualTo(
            "Since your last review: iteration 2 → 3. Comment on the right side. Includes changes merged from main since then");
        await Assert.That(detail.FileDiff.Loaded!.Diff!.Removed).IsEqualTo(0);
        await Assert.That(detail.FileDiff.Loaded.Diff.Added).IsGreaterThan(0);
    }

    [Test]
    public async Task Threads_on_the_right_stay_on_their_lines_and_left_side_ones_are_listed_with_the_file()
    {
        using var pane = await OpenAsync();
        var detail = pane.Detail;
        await detail.OpenDiff(File(detail, Retry));
        await detail.AllLoaded;
        var right = detail.FileDiff.ThreadOrder
            .Where(i => i.Place == DiffThreadPlace.Line && i.Thread.Thread.Anchor!.Side == DiffSide.Right)
            .Select(i => i.Thread.Thread.Id).Order().ToList();
        await Assert.That(right).IsNotEmpty();

        await SinceAsync(pane);

        var onLines = detail.FileDiff.ThreadOrder.Where(i => i.Place == DiffThreadPlace.Line).Select(i => i.Thread.Thread.Id).Order().ToList();
        await Assert.That(onLines).IsEquivalentTo(right);
        var left = detail.FileDiff.ThreadOrder.Single(i => i.Thread.Thread.Id == 9);
        await Assert.That(left.Place).IsEqualTo(DiffThreadPlace.Earlier);
        await Assert.That(left.PlaceText).EndsWith("of the original, as All changes shows it");
    }

    [Test]
    public async Task A_right_side_comment_is_sent_as_from_All_changes_and_the_left_side_is_refused()
    {
        async Task<string> Details(Pane pane)
        {
            var detail = pane.Detail;
            await Assert.That(detail.StartAction("line:42")).IsTrue();
            await Assert.That(detail.StartAction(PullRequestActions.CommentOnLine.Name)).IsTrue();
            await pane.Test.Services.Actions.WhenConfirmingAsync();
            pane.Test.Services.Actions.Comment = "Why?";
            var details = pane.Test.Services.Actions.PendingDetails!;
            pane.Test.Services.Actions.Cancel();
            return details;
        }

        using var pane = await OpenAsync();
        var detail = pane.Detail;
        await detail.OpenDiff(File(detail, Retry));
        await detail.AllLoaded;
        var fromAll = await Details(pane);

        await SinceAsync(pane);

        await Assert.That(await Details(pane)).IsEqualTo(fromAll);

        await detail.OpenDiff(File(detail, "/src/Export/TenantBudget.cs"));
        await detail.AllLoaded;
        await Assert.That(detail.StartAction("line:left:17")).IsTrue();
        await Assert.That(detail.FileDiff.CommentAnchor!.Side).IsEqualTo(DiffSide.Left);
        await Assert.That(detail.CommentOnLineAction.CanRun).IsFalse();
        await Assert.That(detail.CommentOnLineAction.UnavailableReason).Contains("Comments on the left side are off in Since my last review");
    }

    [Test]
    public async Task The_full_page_diff_keeps_the_comparison()
    {
        using var pane = await OpenAsync();
        var detail = pane.Detail;
        await SinceAsync(pane);
        await detail.OpenDiff(File(detail, Retry));
        await detail.AllLoaded;

        await Assert.That(detail.StartAction(PullRequestActions.FullPageDiff.Name)).IsTrue();

        await Assert.That(detail.IsFullPageDiff).IsTrue();
        await Assert.That(detail.FileDiff.ComparedText).IsNotNull();
        await Assert.That(detail.FileDiff.PositionText).IsEqualTo("1 of 2");
    }

    [Test]
    public async Task Switching_with_a_file_open_that_has_no_change_since_closes_to_the_tree()
    {
        using var pane = await OpenAsync();
        var detail = pane.Detail;
        await detail.OpenDiff(File(detail, "/src/Export/ExportWorker.cs"));
        await detail.AllLoaded;

        await SinceAsync(pane);

        await Assert.That(detail.IsDiffOpen).IsFalse();
        await Assert.That(Paths(detail).Count).IsEqualTo(2);
    }

    [Test]
    public async Task Another_pull_request_starts_on_All_changes()
    {
        using var pane = await OpenAsync();
        await SinceAsync(pane);

        await SelectAsync(pane.Panel, 4809);
        await Assert.That(pane.Detail.SelectedChangeSet.SinceReview).IsFalse();
        await SelectAsync(pane.Panel, 4821);

        await Assert.That(pane.Detail.SelectedChangeSet.SinceReview).IsFalse();
        await Assert.That(Paths(pane.Detail).Count).IsEqualTo(9);
    }

    [Test]
    public async Task Nothing_pushed_since_can_be_chosen_and_says_so_without_a_request()
    {
        using var pane = await OpenAsync(4809);
        var detail = pane.Detail;
        await Assert.That(detail.ChangeSets[1].IsEnabled).IsTrue();
        var before = pane.Fixtures.Requests.Count;

        await SinceAsync(pane);

        await Assert.That(pane.Fixtures.Requests.Count).IsEqualTo(before);
        await Assert.That(Paths(detail)).IsEmpty();
        await Assert.That(detail.NoFilesText).IsEqualTo($"Nothing has changed since your review {detail.ChangeSets[1].Detail}");
    }

    [Test]
    public async Task Without_a_review_of_mine_the_choice_is_off_and_says_why()
    {
        using var pane = await OpenAsync(arrange: f => f.Capture.EmptyList = uri => uri.Contains("/4821/threads", StringComparison.Ordinal));
        var detail = pane.Detail;

        await Assert.That(detail.ChangeSets[1].IsEnabled).IsFalse();
        await Assert.That(detail.ChangeSets[1].Detail).IsEqualTo(PullRequestDetailViewModel.NotReviewedText);
        await Assert.That(detail.ChooseChanges(sinceReview: true)).IsFalse();
        await Assert.That(detail.SelectedChangeSet.SinceReview).IsFalse();
    }

    [Test]
    public async Task A_refresh_with_a_new_iteration_keeps_the_starting_point_even_after_my_own_newer_comment()
    {
        using var pane = await OpenAsync();
        var detail = pane.Detail;
        await SinceAsync(pane);

        // A fourth push, and a comment of mine after it: the comparison moves to iteration 4 and still counts from 2.
        pane.Fixtures.Capture.MapBody = (uri, body) =>
            uri.Contains("/4821/iterations?", StringComparison.Ordinal)
                ? body.Replace("\"value\": [", "\"value\": [ { \"id\": 4, \"createdDate\": \"2026-12-14T21:00:00Z\", \"sourceRefCommit\": { \"commitId\": \"5000000000000000000000000000000000004821\" }, \"commonRefCommit\": { \"commitId\": \"c000000000000000000000000000000000004821\" } },", StringComparison.Ordinal)
                : uri.Contains("/4821/threads?", StringComparison.Ordinal)
                    ? body.Replace("2026-12-14T09:05:00Z", "2026-12-14T21:30:00Z", StringComparison.Ordinal)
                    : body;
        pane.Fixtures.Capture.MapUri = uri => uri.Replace("/iterations/4/changes", "/iterations/3/changes", StringComparison.Ordinal);
        var before = pane.Fixtures.Capture.Sent.Count;

        await PaneF5.RunAsync(pane.Fixtures.Sync, pane.Panel.Refresh, detail, () => detail.AllLoaded);

        var changes = pane.Fixtures.Capture.Sent.Skip(before).Select(s => Uri.UnescapeDataString(s.Uri))
            .Where(u => u.Contains("$compareTo", StringComparison.Ordinal)).ToList();
        await Assert.That(changes.Count).IsEqualTo(1);
        await Assert.That(changes[0]).Contains("/iterations/4/changes");
        await Assert.That(changes[0]).Contains("$compareTo=2");
        await Assert.That(detail.IsShowingSinceReview).IsTrue();
        await Assert.That(Paths(detail).Count).IsEqualTo(2);

        // At the next selection the starting point moves to my newer comment: nothing has changed since it.
        pane.Panel.Detail.Selected = pane.Panel.CreatedByMe.Single(r => r.Id == 4809);
        await detail.AllLoaded;
        await SelectAsync(pane.Panel, 4821);
        await SinceAsync(pane);
        await Assert.That(Paths(detail)).IsEmpty();
    }

    [Test]
    public async Task Threads_tracked_to_a_newer_iteration_have_no_line_until_its_comparison_is_in()
    {
        using var pane = await OpenAsync();
        var detail = pane.Detail;
        await SinceAsync(pane);
        await detail.OpenDiff(File(detail, Retry));
        await detail.AllLoaded;
        int OnLines() => detail.FileDiff.ThreadOrder.Count(i => i.Place == DiffThreadPlace.Line);
        var before = OnLines();
        await Assert.That(before).IsGreaterThan(0);

        NewIteration(pane.Fixtures);
        var held = new TaskCompletionSource();
        pane.Fixtures.Capture.Hold = uri => uri.Contains("compareTo", StringComparison.Ordinal) ? held.Task : Task.CompletedTask;

        await PaneF5.RunAsync(pane.Fixtures.Sync, pane.Panel.Refresh, detail, () => Wait.UntilAsync(() => detail.Selected!.ThreadsIteration == 4));

        await Assert.That(detail.FileDiff.ComparedText).Contains("2 → 3");
        await Assert.That(OnLines()).IsEqualTo(0);

        held.SetResult();
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.ComparedText).Contains("2 → 4");
        await Assert.That(OnLines()).IsEqualTo(before);
    }

    [Test]
    public async Task Show_in_diff_while_the_comparison_is_read_opens_the_file_in_All_changes()
    {
        using var pane = await OpenAsync();
        var detail = pane.Detail;
        var held = new TaskCompletionSource();
        pane.Fixtures.Capture.Hold = uri => uri.Contains("compareTo", StringComparison.Ordinal) ? held.Task : Task.CompletedTask;
        await Assert.That(detail.ChooseChanges(sinceReview: true)).IsTrue();
        var thread = detail.Comments.UnresolvedThreads.First(t => t.Thread.FilePath == Retry);

        await Assert.That(detail.ShowInDiff(thread)).IsTrue();

        await Assert.That(detail.SelectedChangeSet.SinceReview).IsFalse();
        held.SetResult();
        await detail.AllLoaded;
        await Assert.That(detail.IsDiffOpen).IsTrue();
        await Assert.That(detail.FileDiff.File!.Path).IsEqualTo(Retry);
    }

    [Test]
    public async Task The_review_comes_from_the_threads_read_for_the_selection_not_the_older_listed_ones()
    {
        // A newer comment of mine than the list's threads have: only the read tracked to iteration 3 brings it.
        using var pane = await OpenAsync(arrange: fixtures => fixtures.Capture.MapBody = (uri, body) =>
            uri.Contains("/4821/threads?", StringComparison.Ordinal) && uri.Contains("iteration=3", StringComparison.Ordinal)
                ? body.Replace("2026-12-14T09:05:00Z", "2026-12-14T21:30:00Z", StringComparison.Ordinal)
                : body);
        var detail = pane.Detail;
        await Assert.That(detail.ChangeSets[1].Detail).IsEqualTo("30m ago");

        // Selected again, the threads are kept: no read, the same answer.
        await SelectAsync(pane.Panel, 4809);
        var before = pane.Fixtures.Requests.Count;
        await SelectAsync(pane.Panel, 4821);

        await Assert.That(detail.ChangeSets[1].Detail).IsEqualTo("30m ago");
        await Assert.That(pane.Fixtures.Requests.Skip(before).Any(r => r.Contains("/4821/threads", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task Without_my_id_it_is_asked_for_and_a_refusal_is_the_reason()
    {
        foreach (var refused in new[] { false, true })
        {
            using var fixtures = new DefaultFixtures(knowsUserId: false);
            if (refused)
            {
                fixtures.Capture.Status = (_, uri) => uri.Contains("connectionData", StringComparison.OrdinalIgnoreCase)
                    ? System.Net.HttpStatusCode.Forbidden
                    : null;
            }

            using var test = fixtures.Services();
            test.Time.Advance(TimeSpan.FromHours(13));

            // Every read of a pull request asks who I am first, so a row without my id comes from elsewhere (a cached
            // list): here, one read on a connection that knows it.
            using var other = await OpenAsync();
            using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
            tab.Detail.Selected = other.Detail.Selected;
            await tab.Detail.AllLoaded;
            tab.Detail.ShowTab(PullRequestTab.Files);
            await tab.Detail.AllLoaded;
            await tab.Detail.WhoAmI;

            var choice = tab.Detail.ChangeSets[1];
            await Assert.That(choice.IsEnabled).IsEqualTo(!refused);
            await Assert.That(choice.Detail).IsEqualTo(refused ? PullRequestDetailViewModel.UnknownUserText : "12h ago");
        }
    }

    // A fourth push: iteration 4 has iteration 3's changes and tracked threads, under its own number.
    private static void NewIteration(DefaultFixtures fixtures)
    {
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/4821/iterations?", StringComparison.Ordinal)
            ? body.Replace("\"value\": [", "\"value\": [ { \"id\": 4, \"createdDate\": \"2026-12-14T21:00:00Z\", \"sourceRefCommit\": { \"commitId\": \"5000000000000000000000000000000000004821\" }, \"commonRefCommit\": { \"commitId\": \"c000000000000000000000000000000000004821\" } },", StringComparison.Ordinal)
            : body;
        fixtures.Capture.MapUri = uri => uri.Replace("/iterations/4/changes", "/iterations/3/changes", StringComparison.Ordinal)
            .Replace("iteration=4", "iteration=3", StringComparison.Ordinal);
    }

    [Test]
    public async Task An_abandoned_pull_request_offers_the_choice_and_still_does_once_reactivated()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Time.Advance(TimeSpan.FromHours(13));

        // !4779 has no threads and undated iterations in the fixtures: give it a comment of mine and a date.
        fixtures.Capture.MapBody = (uri, body) =>
            uri.Contains("/4779/threads", StringComparison.Ordinal)
                ? """{"value":[{"id":1,"publishedDate":"2026-12-14T09:00:00Z","comments":[{"id":1,"commentType":"text","content":"Ok","publishedDate":"2026-12-14T09:00:00Z","author":{"id":"5a3c1e00-0000-4000-8000-000000000001","displayName":"Alex Example"}}]}],"count":1}"""
                : uri.Contains("/4779/iterations?", StringComparison.Ordinal)
                    ? body.Replace("\"id\": 1,", "\"id\": 1, \"createdDate\": \"2026-12-14T08:00:00Z\",", StringComparison.Ordinal)
                    : body;
        using var page = await ReactivatePullRequestTests.SelectAbandonedAsync(test, 4779);
        var detail = page.Panel.Detail;
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;
        await Assert.That(detail.IsAbandoned).IsTrue();

        await Assert.That(detail.ChooseChanges(sinceReview: true)).IsTrue();
        var commands = PullRequestsFeature.SubjectCommands(new FeatureContext(test.Services, new RecordingNavigator()), detail)
            .Where(c => c.Title.Contains("changes", StringComparison.Ordinal)).ToList();
        await Assert.That(commands.Select(c => c.IconKey!)).IsEquivalentTo(["Icon.File", "Icon.Eye"]);

        detail.Selected!.MarkReactivated(test.Time.GetUtcNow());

        await Assert.That(detail.IsAbandoned).IsFalse();
        await Assert.That(detail.HasChangeSets).IsTrue();
        await Assert.That(detail.ChangeSets[1].IsEnabled).IsTrue();
        await Assert.That(detail.SelectedChangeSet.SinceReview).IsTrue();
    }

    [Test]
    public async Task A_failed_read_goes_back_to_All_changes_and_says_why()
    {
        using var pane = await OpenAsync();
        pane.Fixtures.Capture.Status = (_, uri) => uri.Contains("compareTo", StringComparison.OrdinalIgnoreCase) ? System.Net.HttpStatusCode.Forbidden : null;
        var detail = pane.Detail;

        await SinceAsync(pane);

        await Assert.That(detail.SelectedChangeSet.SinceReview).IsFalse();
        await Assert.That(detail.SinceError).StartsWith("Could not load the changes since your review");
        await Assert.That(Paths(detail).Count).IsEqualTo(9);
    }
}
