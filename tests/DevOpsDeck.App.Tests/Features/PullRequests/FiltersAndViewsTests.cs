using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// The Pull requests page's views (Mine, All active, saved ones) and filters: what they show, that the selection stays
/// on a row that is shown through filter changes and view switches, and that saved views keep and come back.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class FiltersAndViewsTests
{
    [Test]
    public async Task Filters_combine_and_match_ignoring_case()
    {
        var pr = Snapshot.Sample() with { Title = "Limit login attempts per tenant", Repository = "orders-api", IsDraft = false };
        string[] tags = ["Backend", "Security"];

        await Assert.That(PullRequestFilterRules.Matches(PullRequestFilter.None, pr, tags)).IsTrue();
        await Assert.That(PullRequestFilterRules.Matches(new PullRequestFilter(Repository: "ORDERS-API", Tag: "security"), pr, tags)).IsTrue();
        await Assert.That(PullRequestFilterRules.Matches(new PullRequestFilter(Repository: "orders-api", Tag: "Frontend"), pr, tags)).IsFalse();
        await Assert.That(PullRequestFilterRules.Matches(new PullRequestFilter(Text: "login tenant"), pr, tags)).IsTrue();
        await Assert.That(PullRequestFilterRules.Matches(new PullRequestFilter(Text: "login billing"), pr, tags)).IsFalse();
        await Assert.That(PullRequestFilterRules.Matches(new PullRequestFilter(Text: $"!{pr.Id}"), pr, tags)).IsTrue();
        await Assert.That(PullRequestFilterRules.Matches(new PullRequestFilter(Draft: DraftFilter.OnlyDrafts), pr, tags)).IsFalse();
        await Assert.That(PullRequestFilterRules.Matches(new PullRequestFilter(Draft: DraftFilter.NoDrafts), pr, tags)).IsTrue();
    }

    [Test]
    public async Task A_filter_action_sets_and_clears_one_field_and_chips_name_them()
    {
        await Assert.That(PullRequestFilterRules.TryApply("repository=billing-web", PullRequestFilter.None, out var one)).IsTrue();
        await Assert.That(PullRequestFilterRules.TryApply("draft=no", one, out var two)).IsTrue();
        await Assert.That(two).IsEqualTo(new PullRequestFilter(Repository: "billing-web", Draft: DraftFilter.NoDrafts));
        await Assert.That(PullRequestFilterRules.Chips(two).Select(c => c.Label)).IsEquivalentTo(
            ["Repository: billing-web", "Draft: no drafts"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(PullRequestFilterRules.TryApply("repository=", two, out var cleared)).IsTrue();
        await Assert.That(cleared.Repository).IsNull();
        await Assert.That(PullRequestFilterRules.TryApply("colour=blue", two, out _)).IsFalse();
        await Assert.That(PullRequestFilterRules.Describe(PullRequestScope.AllActive, two)).IsEqualTo("All active · Repository: billing-web · Draft: no drafts");
    }

    [Test]
    public async Task All_active_lists_every_active_pull_request_newest_first_without_detail_calls()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var before = fixtures.Requests.Count;

        await Assert.That(page.StartAction("view:All active")).IsTrue();
        await page.Panel.AllLists!.WhenLoadedAsync();

        await Assert.That(page.Panel.IsAllActive).IsTrue();
        await Assert.That(page.Panel.AllActive.Count).IsEqualTo(21);
        await Assert.That(page.Panel.AllActive[0].Id).IsEqualTo(4851);
        await Assert.That(page.Panel.AllActive.Select(r => r.Snapshot!.CreatedAt)).IsOrderedByDescending(d => d);
        await Assert.That(page.Panel.AllActive.Where(r => r != page.Panel.Detail.Selected).All(r => !r.Snapshot!.DetailsLoaded)).IsTrue();
        await Assert.That(page.Panel.AllActiveCutText).IsNull();

        // The list call, and the selected row's own details (the pull request, threads, statuses, evaluations) and
        // pane (threads and work item links): nothing for the rows not selected.
        var listCalls = fixtures.Requests.Skip(before).Count(r => r.Contains("searchCriteria.status=active", StringComparison.Ordinal) && !r.Contains("Id=", StringComparison.Ordinal));
        await Assert.That(listCalls).IsEqualTo(1);
        var otherRowCalls = fixtures.Requests.Skip(before).Count(r => r.Contains("/4850", StringComparison.Ordinal));
        await Assert.That(otherRowCalls).IsEqualTo(0);
    }

    [Test]
    public async Task A_filter_that_hides_the_selected_row_moves_the_selection_to_the_first_shown()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var picked = page.Panel.CreatedByMe.Single(r => r.Id == 4817);
        ((DevOpsDeck.App.Shared.Lists.IRowSelection)page.Panel.Detail.Selection).SelectRow(picked);

        // A filter the row still matches keeps it.
        await Assert.That(page.StartAction("filter:repository=billing-web")).IsTrue();
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(picked);
        await Assert.That(page.Panel.CreatedByMe.Select(r => r.Id)).IsEquivalentTo([4817]);

        // One that hides it: the first row shown is selected, never a hidden one.
        await Assert.That(page.StartAction("filter:repository=orders-api")).IsTrue();
        var shown = page.Panel.VisibleRows();
        await Assert.That(shown.All(r => r.Snapshot!.Repository == "orders-api")).IsTrue();
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(shown[0]);

        // Nothing matches: one line, and no selection.
        await Assert.That(page.StartAction("filter:text=no such words here")).IsTrue();
        await Assert.That(page.Panel.NoMatchText).IsEqualTo("No pull request matches the filters.");
        await Assert.That(page.Panel.Detail.Selected).IsNull();

        // Clear: every row is back, and the chips are gone.
        await Assert.That(page.StartAction(PullRequestsViewModel.ClearFiltersAction)).IsTrue();
        await Assert.That(page.Filters.HasChips).IsFalse();
        await Assert.That(page.Panel.NoMatchText).IsNull();
        await Assert.That(page.Panel.Detail.Selected).IsNotNull();
    }

    [Test]
    public async Task The_filter_bar_follows_the_filter_and_a_chip_removes_its_own()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        page.Filters.Repository = "orders-api";
        page.Filters.Text = "retry";
        await Assert.That(page.Panel.Filter).IsEqualTo(new PullRequestFilter(Repository: "orders-api", Text: "retry"));
        await Assert.That(page.Filters.Chips.Select(c => c.Text)).IsEquivalentTo(
            ["Text: “retry”", "Repository: orders-api"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(page.Filters.FiltersButtonText).IsEqualTo("Filters · 1");
        await Assert.That(page.Filters.RepositoryChoices.All).Contains("billing-web");

        page.Filters.Chips.Single(c => c.Field == PullRequestFilterField.Repository).Remove.Execute(null);
        await Assert.That(page.Panel.Filter).IsEqualTo(new PullRequestFilter(Text: "retry"));
        await Assert.That(page.Filters.Repository).IsNull();
    }

    [Test]
    [Arguments(4846, "No longer in this list")]
    [Arguments(4826, "No longer waits for you")]
    public async Task What_left_All_active_says_so_and_a_filter_with_nothing_else_left_says_that_nothing_matches(int id, string reason)
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("view:all")).IsTrue();
        var all = page.Panel.AllLists!;
        await all.WhenLoadedAsync();
        var row = page.Panel.AllActive.Single(r => r.Id == id);
        page.Filters.Text = row.IdText;
        ((DevOpsDeck.App.Shared.Lists.IRowSelection)page.Panel.Detail.Selection).SelectRow(page.Panel.AllActive.Single());
        await Assert.That(page.Panel.NoMatchText).IsNull();

        // Read by id it is still active, so why it left is not known.
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(body) is not System.Text.Json.Nodes.JsonObject answer
                || answer["value"] is not System.Text.Json.Nodes.JsonArray list || uri.Contains("reviewerId", StringComparison.Ordinal))
            {
                return body;
            }

            foreach (var gone in list.Where(p => p is System.Text.Json.Nodes.JsonObject o && (int?)o["pullRequestId"] == id).ToList())
            {
                _ = list.Remove(gone);
            }

            return answer.ToJsonString();
        };
        var parked = await all.Source.ParkedAsync();
        var refreshed = all.Source.ParkedAsync(parked.Number);
        all.RefreshNow();
        await refreshed;
        await page.Panel.Detail.Selection.KeptRead.Loaded;

        await Assert.That(page.Panel.Detail.Selection.Kept?.Id).IsEqualTo(id);
        await Assert.That(page.Panel.Detail.Selected!.KeptReason).IsEqualTo(reason);
        await Assert.That(page.Panel.NoMatchText).IsEqualTo("No pull request matches the filters.");
    }

    [Test]
    public async Task Switching_views_keeps_the_selected_pull_request_when_the_other_view_shows_it()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var picked = page.Panel.NeedsMyReview.Single(r => r.Id == 4826);
        ((DevOpsDeck.App.Shared.Lists.IRowSelection)page.Panel.Detail.Selection).SelectRow(picked);

        await Assert.That(page.StartAction("view:all")).IsTrue();
        await page.Panel.AllLists!.WhenLoadedAsync();
        await Assert.That(page.Panel.Detail.Selected?.Id).IsEqualTo(4826);
        await Assert.That(page.Panel.AllActive).Contains(page.Panel.Detail.Selected!);

        // A pull request only All active has: back in Mine, the first row of Mine instead.
        ((DevOpsDeck.App.Shared.Lists.IRowSelection)page.Panel.Detail.Selection).SelectRow(page.Panel.AllActive.Single(r => r.Id == 4846));
        await Assert.That(page.StartAction("view:Mine")).IsTrue();
        await Assert.That(page.Panel.IsMine).IsTrue();
        await Assert.That(page.Panel.AllLists).IsNull();
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(page.Panel.VisibleRows()[0]);
    }

    [Test]
    public async Task A_saved_view_keeps_its_scope_and_filters_and_comes_back_on_the_next_start()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using (var page = await OpenAsync(test))
        {
            page.StartAction("view:all");
            page.StartAction("filter:repository=billing-web");
            await Assert.That(page.StartAction("save-view:Billing")).IsTrue();
            await Assert.That(page.Views.Dialog).IsEqualTo(PullRequestViewDialog.Save);
            await Assert.That(page.Views.DialogDetails).IsEqualTo("All active · Repository: billing-web");
            await Assert.That(page.StartAction(PullRequestsViewModel.ConfirmViewDialogAction)).IsTrue();

            await Assert.That(page.Views.IsDialogOpen).IsFalse();
            await Assert.That(page.Views.Selected!.Name).IsEqualTo("Billing");
            await Assert.That(page.Views.Options.Select(o => o.Name)).IsEquivalentTo(["Mine", "All active", "Billing"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        }

        var stored = test.Services.Settings.Current.PullRequestViewOptions;
        await Assert.That(stored.LastView).IsEqualTo("Billing");
        await Assert.That(stored.Views.Single()).IsEqualTo(new SavedPullRequestView("Billing", PullRequestScope.AllActive, new PullRequestFilter(Repository: "billing-web")));

        // The next start shows it again.
        using var again = await OpenAsync(test);
        await Assert.That(again.Views.Selected!.Name).IsEqualTo("Billing");
        await Assert.That(again.Panel.IsAllActive).IsTrue();
        await Assert.That(again.Panel.Filter.Repository).IsEqualTo("billing-web");
    }

    [Test]
    public async Task Rename_and_delete_change_only_the_saved_view_and_names_must_be_free()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Settings.Update(s => s with
        {
            PullRequestViews = new PullRequestViewSettings(
                [
                    new SavedPullRequestView("Drafts", PullRequestScope.Mine, new PullRequestFilter(Draft: DraftFilter.OnlyDrafts)),
                    new SavedPullRequestView("Search", PullRequestScope.AllActive, new PullRequestFilter(Repository: "search-indexer")),
                ],
                "Drafts"),
        });
        using var page = await OpenAsync(test);
        await Assert.That(page.Views.Selected!.Name).IsEqualTo("Drafts");
        await Assert.That(page.Panel.Filter.Draft).IsEqualTo(DraftFilter.OnlyDrafts);

        // Built-in names and another view's name are refused, with the reason in the dialog.
        page.Views.Rename();
        page.Views.DialogName = "mine";
        await Assert.That(page.Views.CanConfirmDialog()).IsFalse();
        await Assert.That(page.Views.DialogDescription).Contains("built-in view");
        page.Views.DialogName = "search";
        await Assert.That(page.Views.CanConfirmDialog()).IsFalse();
        await Assert.That(page.Views.DialogDescription).Contains("exists already");
        page.Views.DialogName = "My drafts";
        page.Views.ConfirmDialog();
        await Assert.That(page.Views.Options.Select(o => o.Name)).IsEquivalentTo(["Mine", "All active", "My drafts", "Search"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(test.Services.Settings.Current.PullRequestViewOptions.LastView).IsEqualTo("My drafts");

        // Delete asks first (Cancel keeps it), then goes back to Mine.
        page.Views.Delete();
        await Assert.That(page.Views.IsDialogDestructive).IsTrue();
        page.Views.CancelDialog();
        await Assert.That(page.Views.Options.Count).IsEqualTo(4);
        page.Views.Delete();
        page.Views.ConfirmDialog();
        await Assert.That(page.Views.Options.Select(o => o.Name)).IsEquivalentTo(["Mine", "All active", "Search"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(page.Views.Selected!.Name).IsEqualTo("Mine");
        await Assert.That(page.Panel.Filter).IsEqualTo(PullRequestFilter.None);
        await Assert.That(page.Views.RenameCommand.CanExecute(null)).IsFalse();
    }

    [Test]
    public async Task Copy_id_and_copy_link_put_the_selected_pull_request_on_the_clipboard_and_say_so()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var selected = page.Panel.Detail.Selected!;

        await Assert.That(page.StartAction(CopyActions.IdName)).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Clipboard.Copied[^1]).IsEqualTo(selected.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo($"Copied {selected.Id}");

        await Assert.That(page.StartAction(CopyActions.LinkName)).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Clipboard.Copied[^1]).StartsWith("https://dev.azure.com/fabrikam-sample/");
        await Assert.That(test.Clipboard.Copied[^1]).EndsWith($"/pullrequest/{selected.Id}");
        await Assert.That(fixtures.Bodies.Count(b => b.Method != "GET")).IsEqualTo(0);
    }

    private static async Task<PullRequestsViewModel> OpenAsync(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var page = new PullRequestsViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }
}
