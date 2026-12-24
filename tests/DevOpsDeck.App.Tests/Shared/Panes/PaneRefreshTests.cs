using System.Collections.Specialized;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Features.WorkItems;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shared.Panes;

/// <summary>
/// F5 on a pane (<see cref="IPaneRefresh"/>) reads again what the pane read for its item and shows the new answer, losing
/// nothing the user had there: the tab, the selected thread, the resolved group opened, the link cursor, the diff's line
/// cursor and find box, a notice with its Undo; and what was shown stays until the new answer replaces it (no empty
/// flash). The request counts are in <c>RequestCountTests.F5_*</c>; the real key in each place in <c>RefreshKeyTests</c>.
/// </summary>
public class PaneRefreshTests
{
    private const string Thread1 = "The budget is shared by every export job";
    private const string Edited = "The budget is now shared by every export job";

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_pull_requests_comments_show_the_new_answer_and_keep_the_tab_thread_resolved_group_and_undo()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        detail.ShowTab(PullRequestTab.Comments);
        detail.Comments.IsResolvedExpanded = true;
        detail.Comments.SelectThread(detail.Comments.UnresolvedThreads.Single(t => t.Id == 9));

        // A like sent at once leaves its notice with Undo.
        var pipeline = test.Services.Actions;
        await Assert.That(detail.Comments.StartLike(9, 1, like: true)).IsTrue();
        await pipeline.LastRun;
        var undo = pipeline.PendingUndo;
        await Assert.That(undo).IsNotNull();

        // Azure DevOps answers differently from now on; the thread list never empties meanwhile.
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/pullRequests/4821/threads", StringComparison.Ordinal)
            ? body.Replace(Thread1, Edited, StringComparison.Ordinal)
            : body;
        var emptied = false;
        void Watch(object? sender, NotifyCollectionChangedEventArgs e) => emptied |= detail.Comments.UnresolvedThreads.Count == 0;
        detail.Comments.UnresolvedThreads.CollectionChanged += Watch;
        await F5Async(test, detail, panel.Refresh, () => detail.AllLoaded);
        detail.Comments.UnresolvedThreads.CollectionChanged -= Watch;

        await Assert.That(emptied).IsFalse();
        await Assert.That(detail.Comments.UnresolvedThreads.Single(t => t.Id == 1).Thread.Comments[0].Content).StartsWith(Edited);
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Comments);
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(9);
        await Assert.That(detail.Comments.IsResolvedExpanded).IsTrue();
        await Assert.That(pipeline.PendingUndo).IsSameReferenceAs(undo);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task An_open_diff_keeps_its_line_cursor_and_find_box_and_the_overviews_link_cursor_stays()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;

        // The Overview's link cursor on its second link.
        var links = detail.PaneLinks!;
        await Assert.That(links.Move(1)).IsTrue();
        await Assert.That(links.Move(1)).IsTrue();
        var link = detail.OverviewCursor.Current?.Value;
        await Assert.That(link).IsNotNull();
        await F5Async(test, detail, panel.Refresh, () => detail.AllLoaded);
        await Assert.That(detail.OverviewCursor.Current?.Value).IsEqualTo(link);

        // A diff with its cursor moved and the find box open.
        await Assert.That(detail.StartAction("open-file:/src/Export/RetryBudget.cs")).IsTrue();
        await detail.AllLoaded;
        var diff = detail.FileDiff;
        await Assert.That(diff.GoToChange(1)).IsTrue();
        diff.Find.OpenFind();
        diff.Find.FindText = "budget";
        var (cursor, find, loaded) = (diff.CursorRow, diff.Find.CurrentFind, diff.Loaded);
        await F5Async(test, detail, panel.Refresh, () => detail.AllLoaded);

        await Assert.That(detail.IsDiffOpen).IsTrue();
        await Assert.That(diff.Loaded).IsSameReferenceAs(loaded);
        await Assert.That(diff.CursorRow).IsEqualTo(cursor);
        await Assert.That(diff.Find.IsFindOpen).IsTrue();
        await Assert.That(diff.Find.FindText).IsEqualTo("budget");
        await Assert.That(diff.Find.CurrentFind).IsEqualTo(find);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_work_items_texts_show_the_new_answer_without_emptying_and_its_link_cursor_stays()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);
        await WorkItemEnvironmentsPaneTests.SelectAsync(board, 4131);
        var detail = board.Detail;
        await Assert.That(detail.Links.Move(1)).IsTrue();
        var link = LinkRef(detail.Links.Current?.Value);
        await Assert.That(link).IsNotNull();
        var data = detail.Selected!.PaneData!;

        fixtures.Capture.MapBody = (uri, body) => uri.Contains("workitemsbatch?api-version=7.2-preview", StringComparison.Ordinal)
            ? body.Replace("Customers can download any invoice", "Customers can now download any invoice", StringComparison.Ordinal)
            : body;
        var cleared = false;
        detail.PropertyChanged += (_, _) => cleared |= data.Details is null || data.Discussion is null || detail.Environments.Answer is null;
        await F5Async(test, detail, board.Refresh, detail.WhenIdleAsync);

        await Assert.That(cleared).IsFalse();
        await Assert.That(data.Details!.Description.Markdown).Contains("Customers can now download any invoice");
        await Assert.That(LinkRef(detail.Links.Current?.Value)).IsEqualTo(link);
        await Assert.That(detail.Environments.Answer).IsNotNull();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_versions_contents_stay_shown_until_read_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new ReleasesViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction("select-version:v2.8.0")).IsTrue();
        await page.WhenLoadedAsync();
        var detail = page.Board.Detail;
        var before = detail.Contents;
        await Assert.That(before).IsNotNull();
        var emptied = false;
        detail.PropertyChanged += (_, e) => emptied |= e.PropertyName == nameof(ReleaseDetailViewModel.Contents) && detail.Contents is null;

        await F5Async(test, detail, () => { }, page.WhenLoadedAsync);

        await Assert.That(emptied).IsFalse();
        await Assert.That(detail.Contents).IsNotSameReferenceAs(before);
        await Assert.That(detail.Contents!.WorkItemCount).IsEqualTo(before!.WorkItemCount);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task Nothing_selected_or_read_has_nothing_to_refresh()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var before = fixtures.Requests.Count;

        await Assert.That(((IPaneRefresh)panel.Detail).RefreshInPane(SelectionLoad.Mark())).IsFalse();
        await panel.Detail.AllLoaded;
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    // What a link under the cursor opens: the same link after a read again, though rebuilt.
    private static string? LinkRef(object? link) => link switch
    {
        WorkItemChild child => child.Item.Snapshot.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        DevOpsDeck.App.Shared.Items.ItemLink item => item.Ref.ToString(),
        _ => link?.ToString(),
    };

    // F5 as the window does it (PaneF5); then everything settled.
    private static async Task F5Async(TestServices test, IPaneRefresh pane, Action pageRefresh, Func<Task> settled) =>
        await Assert.That(await PaneF5.RunAsync(test.Sync, pageRefresh, pane, settled)).IsTrue();
}
