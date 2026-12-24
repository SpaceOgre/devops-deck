using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.MyWork;

/// <summary>
/// The selection through refreshes that change the lists, on home and on the Pull requests page: the selected row is
/// still selected (and its details shown) or nothing is, never a row the lists no longer show. The user's case: a row
/// drawn as selected with an empty detail pane after a new pull request arrived at the top of "Created by me".
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class SelectionThroughRefreshTests
{
    private const int NewId = 4999;

    [Test]
    public async Task A_new_pull_request_at_the_top_of_created_by_me_keeps_the_row_the_user_picked()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var picked = home.PullRequests!.CreatedByMe.Single(r => r.Id == 4817);
        home.PullRequests.Detail.Selected = picked;

        AddNewPullRequest(fixtures);
        await RefreshAsync(home.PullRequests.Lists.CreatedSource);

        await Assert.That(home.PullRequests.CreatedByMe[0].Id).IsEqualTo(NewId);
        await Assert.That(home.PullRequests.Detail.Selected).IsSameReferenceAs(picked);
        await Assert.That(home.Selected).IsSameReferenceAs(picked);
        await Assert.That(home.ShowsPullRequest).IsTrue();

        // The other list arrives afterwards, with changes of its own: still the same row.
        DropFromReviewing(fixtures, 4830);
        await RefreshAsync(home.PullRequests.Lists.ReviewingSource);

        await Assert.That(home.PullRequests.NeedsMyReview.Any(r => r.Id == 4830)).IsFalse();
        await Assert.That(home.Selected).IsSameReferenceAs(picked);
        await Assert.That(home.ShowsPullRequest).IsTrue();
        await Assert.That(home.WorkItems!.Detail.Selected).IsNull();
    }

    [Test]
    public async Task With_nothing_to_review_the_first_row_follows_a_new_pull_request_at_the_top_and_shows_it()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("reviewerId", StringComparison.Ordinal) ? """{"count":0,"value":[]}""" : body;
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        await Assert.That(home.Selected).IsSameReferenceAs(home.PullRequests!.CreatedByMe[0]);

        AddNewPullRequest(fixtures, emptyReviewing: true);
        await RefreshAsync(home.PullRequests.Lists.CreatedSource);

        // Nobody picked a row: the first row of the page is chosen, and it is the one shown.
        await Assert.That(home.PullRequests.CreatedByMe[0].Id).IsEqualTo(NewId);
        await Assert.That(home.Selected).IsSameReferenceAs(home.PullRequests.CreatedByMe[0]);
        await Assert.That(home.PullRequests.Detail.Selected).IsSameReferenceAs(home.PullRequests.CreatedByMe[0]);
        await Assert.That(home.ShowsPullRequest).IsTrue();
        await Assert.That(home.ShowsNothing).IsFalse();

        // Once the user clicks the first row it is theirs: the next new pull request does not take its place.
        var clicked = home.PullRequests.CreatedByMe[0];
        ((DevOpsDeck.App.Shared.Lists.IRowSelection)home.PullRequests.Detail.Selection).SelectRow(clicked);
        AddNewPullRequest(fixtures, emptyReviewing: true, id: NewId + 1);
        await RefreshAsync(home.PullRequests.Lists.CreatedSource);

        await Assert.That(home.PullRequests.CreatedByMe[0].Id).IsEqualTo(NewId + 1);
        await Assert.That(home.Selected).IsSameReferenceAs(clicked);
    }

    [Test]
    public async Task A_selected_pull_request_that_moves_to_another_group_stays_selected_on_the_pull_requests_page()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new PullRequestsViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        page.Panel.IsOtherExpanded = true;
        page.Panel.Detail.Selected = page.Panel.NeedsMyReview.Single(r => r.Id == 4826);

        // I approved it elsewhere: it leaves "Needs my review" for "Other", as a new row.
        VoteInReviewing(fixtures, 4826, 10);
        await RefreshAsync(page.Panel.Lists.ReviewingSource);

        var moved = page.Panel.Other.Single(r => r.Id == 4826);
        await Assert.That(page.Panel.NeedsMyReview.Any(r => r.Id == 4826)).IsFalse();
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(moved);
        await Assert.That(page.Panel.Detail.HasSelection).IsTrue();
    }

    [Test]
    public async Task A_work_item_then_a_pull_request_and_back_shows_the_work_item_through_a_refresh()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var home = await OpenHomeAsync(test);
        var workItem = home.WorkItems!.Groups[1].Rows.Single(r => r.Id == 4112);

        home.WorkItems.Detail.Selected = workItem;
        home.PullRequests!.Detail.Selected = home.PullRequests.CreatedByMe[0];
        await Assert.That(home.WorkItems.Detail.Selected).IsNull();
        home.WorkItems.Detail.Selected = workItem;
        await Assert.That(home.PullRequests.Detail.Selected).IsNull();

        await RefreshAsync(home.WorkItems.Lists.Source);
        AddNewPullRequest(fixtures);
        await RefreshAsync(home.PullRequests.Lists.CreatedSource);

        await Assert.That(home.Selected).IsSameReferenceAs(workItem);
        await Assert.That(home.ShowsWorkItem).IsTrue();
        await Assert.That(home.ShowsPullRequest).IsFalse();
        await Assert.That(home.PullRequests.Detail.Selected).IsNull();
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

    // "Created by me" gets a new pull request at the top; its details are answered by !4821's fixtures.
    private static void AddNewPullRequest(DefaultFixtures fixtures, bool emptyReviewing = false, int id = NewId)
    {
        var previous = fixtures.Capture.MapBody;
        fixtures.Capture.MapUri = uri => uri
            .Replace(NewId.ToString(System.Globalization.CultureInfo.InvariantCulture), "4821", StringComparison.Ordinal)
            .Replace((NewId + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), "4821", StringComparison.Ordinal);
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (emptyReviewing && uri.Contains("reviewerId", StringComparison.Ordinal))
            {
                return """{"count":0,"value":[]}""";
            }

            body = previous?.Invoke(uri, body) ?? body;
            if (!uri.Contains("creatorId", StringComparison.Ordinal))
            {
                return body;
            }

            var list = JsonNode.Parse(body)!.AsObject();
            var items = list["value"]!.AsArray();
            var added = items[0]!.DeepClone();
            added["pullRequestId"] = id;
            added["creationDate"] = id == NewId ? "2026-12-14T21:58:00Z" : "2026-12-14T21:59:00Z";
            added["title"] = "A pull request created a minute ago";
            items.Insert(0, added);
            list["count"] = items.Count;
            return list.ToJsonString();
        };
    }

    private static void DropFromReviewing(DefaultFixtures fixtures, int id) =>
        ChangeReviewing(fixtures, items =>
        {
            var gone = items.Single(p => (int)p!["pullRequestId"]! == id);
            _ = items.Remove(gone);
        });

    private static void VoteInReviewing(DefaultFixtures fixtures, int id, int vote) =>
        ChangeReviewing(fixtures, items =>
        {
            var pr = items.Single(p => (int)p!["pullRequestId"]! == id)!;
            var me = pr["reviewers"]!.AsArray().Single(r => (string)r!["id"]! == DefaultFixtures.Me.ToString())!;
            me["vote"] = vote;
        });

    private static void ChangeReviewing(DefaultFixtures fixtures, Action<JsonArray> change)
    {
        var previous = fixtures.Capture.MapBody;
        fixtures.Capture.MapBody = (uri, body) =>
        {
            body = previous?.Invoke(uri, body) ?? body;
            if (!uri.Contains("reviewerId", StringComparison.Ordinal))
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
}
