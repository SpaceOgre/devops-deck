using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.MergeQueue;

/// <summary>
/// What the Merge queue page says it covers, the queues it keeps when they empty, the queue choice (saved per project,
/// with every queue's count) and the filter, on the default fixture.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class MergeQueueScopeTests
{
    [Test]
    public async Task The_page_says_what_it_looked_at()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);

        await Assert.That(page.Panel.ScopeText).IsEqualTo("All repositories in Sample Project · 8 queued of 21 active pull requests in 4 repositories");
        await Assert.That(page.Panel.Queues.Select(q => q.Text)).IsEquivalentTo(
            ["All queues · 8", "billing-web → main · 3", "orders-api → main · 4", "orders-api → release/2026.12 · 1"], CollectionOrdering.Matching);
        await Assert.That(page.Panel.SelectedQueue.Name).IsNull();
        await Assert.That(page.Panel.HiddenText).IsNull();
    }

    [Test]
    public async Task An_empty_page_says_nothing_is_queued_in_any_repository()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => IsActiveList(uri) ? WithoutAutoComplete(body) : body;
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);

        await Assert.That(page.Panel.Groups).IsEmpty();
        await Assert.That(page.Panel.ScopeText).IsEqualTo("All repositories in Sample Project · 0 queued of 21 active pull requests in 4 repositories");
        await Assert.That(page.Panel.EmptyText).IsEqualTo(
            "Nothing is queued in any repository of Sample Project: none of its 21 active pull requests is in a queue. "
            + "A published pull request joins the queue of its repository and target branch when auto-complete is set on it.");
        await Assert.That(page.Panel.Queues.Select(q => q.Text)).IsEquivalentTo(["All queues · 0"]);
    }

    [Test]
    public async Task A_queue_that_empties_stays_as_an_empty_group_also_on_a_later_visit()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);

        // !4848, the release branch's only one, leaves the queue.
        fixtures.Capture.MapBody = (uri, body) => IsActiveList(uri) ? Change(body, 4848, pr => pr.AsObject().Remove("autoCompleteSetBy")) : body;
        await RefreshAsync(page.Panel.Lists!.Source);

        var release = page.Panel.Groups.Single(g => g.Title == "orders-api → release/2026.12");
        await Assert.That(release.IsEmpty).IsTrue();
        await Assert.That(release.Count).IsEqualTo("0");
        await Assert.That(page.Panel.Groups.Where(g => g != release).All(g => !g.IsEmpty)).IsTrue();
        await Assert.That(page.Panel.Queues.Select(q => q.Text)).Contains("orders-api → release/2026.12 · 0");
        await Assert.That(page.Panel.EmptyText).IsNull();

        // Left and opened again (a new page and lease on the same connection): the connection still knows it.
        page.OnHidden();
        using var again = new MergeQueueViewModel(test.Services.Connection.Current!, test.Services);
        again.OnShown();
        await again.WhenLoadedAsync();
        await Assert.That(again.Panel.Groups.Select(g => g.Title)).IsEquivalentTo(
            ["billing-web → main", "orders-api → main", "orders-api → release/2026.12"], CollectionOrdering.Matching);
        await Assert.That(again.Panel.Groups[2].IsEmpty).IsTrue();

        // Nothing queued anywhere: the known queues stay, and the page still says nothing is queued.
        fixtures.Capture.MapBody = (uri, body) => IsActiveList(uri) ? WithoutAutoComplete(body) : body;
        await RefreshAsync(again.Panel.Lists!.Source);
        await Assert.That(again.Panel.Groups.All(g => g.IsEmpty)).IsTrue();
        await Assert.That(again.Panel.Groups.Count).IsEqualTo(3);
        await Assert.That(again.Panel.EmptyText).StartsWith("Nothing is queued in any repository of Sample Project");
    }

    [Test]
    public async Task One_queue_chosen_shows_it_alone_says_what_the_others_hold_and_is_remembered()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);

        await Assert.That(page.StartAction("queue:orders-api -> main")).IsTrue();

        await Assert.That(page.Panel.Groups.Select(g => g.Title)).IsEquivalentTo(["orders-api → main"]);
        await Assert.That(page.Panel.QueuedCount).IsEqualTo(4);
        await Assert.That(page.Panel.AllQueuedCount).IsEqualTo(8);
        await Assert.That(page.Panel.HiddenText).IsEqualTo("4 more pull requests queued in 2 other queues: choose All queues to see them.");
        await Assert.That(page.Panel.Queues[0].Text).IsEqualTo("All queues · 8");

        // The selection is in the queue shown, and the priority actions work on it as before.
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4840);
        await Assert.That(page.StartAction("select-pull-request:4821")).IsTrue();
        await Assert.That(page.StartAction("select-pull-request:4842")).IsFalse();
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.Detail.MakePriorityAction.CanRun).IsTrue();

        // Saved for this project: the next page starts on it, before and after its read.
        var connection = test.Services.Connection.Current!;
        var project = HiddenPipelines.KeyOf(connection.CacheKey, connection.ProjectId);
        await Assert.That(test.Services.Settings.Current.MergeQueueOptions.ChosenIn(project))
            .IsEqualTo(new ChosenMergeQueueSetting(project, "orders-api", "main"));
        page.OnHidden();
        using var again = await MergeQueuePageTests.OpenAsync(test);
        await Assert.That(again.Panel.SelectedQueue.Key).IsEqualTo("orders-api → main");
        await Assert.That(again.Panel.Groups.Select(g => g.Title)).IsEquivalentTo(["orders-api → main"]);

        // All queues again: the saved choice goes.
        await Assert.That(again.StartAction("queue:all")).IsTrue();
        await Assert.That(again.Panel.Groups.Count).IsEqualTo(3);
        await Assert.That(again.Panel.HiddenText).IsNull();
        await Assert.That(test.Services.Settings.Current.MergeQueueOptions.Chosen).IsNull();
        await Assert.That(again.StartAction("queue:nowhere → main")).IsFalse();
    }

    [Test]
    public async Task A_remembered_queue_that_holds_nothing_shows_empty_with_the_others_counted()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Current!;
        var project = HiddenPipelines.KeyOf(connection.CacheKey, connection.ProjectId);
        test.Services.Settings.Update(s => s with { MergeQueue = s.MergeQueueOptions.WithChosen(project, "billing-web", "hotfix/2026.12") });

        using var page = await MergeQueuePageTests.OpenAsync(test);

        var group = page.Panel.Groups.Single();
        await Assert.That(group.Title).IsEqualTo("billing-web → hotfix/2026.12");
        await Assert.That(group.IsEmpty).IsTrue();
        await Assert.That(page.Panel.HiddenText).IsEqualTo("8 more pull requests queued in 3 other queues: choose All queues to see them.");
        await Assert.That(page.Panel.EmptyText).IsNull();
        await Assert.That(page.Panel.Queues.Select(q => q.Text)).IsEquivalentTo(
            ["All queues · 8", "billing-web → hotfix/2026.12 · 0", "billing-web → main · 3", "orders-api → main · 4", "orders-api → release/2026.12 · 1"],
            CollectionOrdering.Matching);
        await Assert.That(page.Panel.Detail.Selected).IsNull();
    }

    [Test]
    [Arguments("ledger", new[] { 4833 })]
    [Arguments("billing", new[] { 4842, 4851, 4817 })]
    [Arguments("release/2026", new[] { 4848 })]
    [Arguments("!4848", new[] { 4848 })]
    [Arguments("4851", new[] { 4851 })]
    [Arguments("ORDERS main", new[] { 4840, 4821, 4833, 4826 })]
    [Arguments("Noor", new[] { 4840 })]
    public async Task The_filter_matches_repository_branch_title_id_and_author(string text, int[] ids)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);

        await Assert.That(page.StartAction("filter:" + text)).IsTrue();

        await Assert.That(page.Panel.VisibleRows().Select(r => r.Id)).IsEquivalentTo(ids, CollectionOrdering.Matching);
        await Assert.That(page.Panel.NoMatchText).IsNull();

        // The choice's counts are what each queue holds, whatever the filter shows.
        await Assert.That(page.Panel.Queues[0].Text).IsEqualTo("All queues · 8");
        await Assert.That(page.Panel.Groups.All(g => !g.IsEmpty)).IsTrue();
    }

    [Test]
    public async Task A_filter_that_matches_nothing_says_so_and_clearing_it_brings_the_rows_back()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);

        await Assert.That(page.StartAction("filter:text=nothing like this")).IsTrue();
        await Assert.That(page.Panel.Groups).IsEmpty();
        await Assert.That(page.Panel.NoMatchText).IsEqualTo("No pull request in the queue matches the filter.");
        await Assert.That(page.Panel.EmptyText).IsNull();
        await Assert.That(page.FilterText).IsEqualTo("nothing like this");

        await Assert.That(page.StartAction("clear-filters")).IsTrue();
        await Assert.That(page.Panel.QueuedCount).IsEqualTo(8);
        await Assert.That(page.Panel.NoMatchText).IsNull();
        await Assert.That(page.FilterText).IsEmpty();
    }

    [Test]
    public async Task The_palette_offers_each_other_queue_with_its_count_and_the_filter()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);
        var context = new FeatureContext(test.Services, new RecordingNavigator { CurrentPage = page });

        var commands = MergeQueueFeature.Commands(context).ToList();
        await Assert.That(commands.Take(4).Select(c => $"{c.Title} ({c.Detail})")).IsEquivalentTo(
            [
                "Merge queue: show only billing-web → main (3 queued)",
                "Merge queue: show only orders-api → main (4 queued)",
                "Merge queue: show only orders-api → release/2026.12 (1 queued)",
                "Merge queue: filter by repository, branch, title, id or author (filter)",
            ],
            CollectionOrdering.Matching);
        await Assert.That(commands.Any(c => c.Title == "Merge queue: clear the filter")).IsFalse();

        commands[2].Run();
        await Assert.That(page.Panel.Groups.Select(g => g.Title)).IsEquivalentTo(["orders-api → release/2026.12"]);
        page.FilterText = "hotfix";
        var after = MergeQueueFeature.Commands(context).Select(c => c.Title).ToList();
        await Assert.That(after[0]).IsEqualTo("Merge queue: show all queues");
        await Assert.That(after).DoesNotContain("Merge queue: show only orders-api → release/2026.12");
        await Assert.That(after).Contains("Merge queue: clear the filter");
    }

    [Test]
    public async Task The_users_pick_hidden_by_the_filter_leaves_the_selection_empty_and_comes_back()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);
        var picked = page.Panel.VisibleRows().Single(r => r.Id == 4851);
        page.Panel.Detail.Selection.SelectRow(picked);

        // Hidden: nothing is selected (no other row is chosen for it), and the detail pane says where it went.
        page.FilterText = "ledger";
        await Assert.That(page.Panel.Detail.Selected).IsNull();
        await Assert.That(page.Panel.HiddenPickText).IsEqualTo(
            "!4851 is not in the list as filtered or as the queue chosen shows it; it is selected again once it shows.");

        // Shown again by the filter, or by the queue choice: it is selected again, the same row.
        page.FilterText = "billing";
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(picked);
        await Assert.That(page.StartAction("queue:orders-api → main")).IsTrue();
        await Assert.That(page.Panel.Detail.Selected).IsNull();
        await Assert.That(page.StartAction("queue:all")).IsTrue();
        page.FilterText = string.Empty;
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(picked);

        // j while it is hidden picks a shown row, which is then the pick.
        page.FilterText = "ledger";
        page.MoveSelection(1);
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4833);
        page.FilterText = string.Empty;
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4833);
        await Assert.That(page.Panel.HiddenPickText).IsNull();
    }

    [Test]
    public async Task Before_the_user_picks_the_first_row_shown_is_chosen_and_a_pick_that_leaves_the_queue_stays_until_another_is_chosen()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);

        page.FilterText = "ledger";
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4833);
        page.FilterText = string.Empty;
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4842);

        // The pick leaves the queue on a read: it stays in its place, uncounted, with no priority to give.
        var pick = page.Panel.VisibleRows().Single(r => r.Id == 4851);
        page.Panel.Detail.Selection.SelectRow(pick);
        var queued = page.Panel.QueuedCount;
        var reads = fixtures.Requests.Count(IsById);
        fixtures.Capture.MapBody = (uri, body) => IsActiveList(uri) ? Change(body, 4851, pr => pr.AsObject().Remove("autoCompleteSetBy")) : body;
        await RefreshAsync(page.Panel.Lists!.Source);
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(pick);
        await Assert.That(page.Panel.VisibleRows()).Contains(pick);
        await Assert.That(pick.KeptReason).IsEqualTo("No longer in the merge queue");
        await Assert.That(page.Panel.Detail.QueueLine).IsEqualTo("No longer in the merge queue");
        await Assert.That(page.Panel.QueuedCount).IsEqualTo(queued - 1);
        await Assert.That(page.StartAction("make-priority")).IsFalse();
        await Assert.That(fixtures.Requests.Count(IsById)).IsEqualTo(reads + 1);

        // Once the queue says that it removed it, the strip has the queue's words.
        fixtures.Capture.MapBody = (uri, body) => IsActiveList(uri) ? Change(body, 4851, pr => pr.AsObject().Remove("autoCompleteSetBy"))
            : uri.Contains("/pullRequests/4851/statuses", StringComparison.OrdinalIgnoreCase)
                ? body.Replace("pending", "failed", StringComparison.Ordinal).Replace("Car 2: next departure, once main is clear", "Put off: the brakes failed", StringComparison.Ordinal)
                : body;
        await RefreshAsync(page.Panel.Lists!.Source);
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.Detail.QueueLine).IsEqualTo("No longer in the merge queue. Its last word: Put off: the brakes failed");

        // A filter the user types may replace it, and it is forgotten.
        page.FilterText = "ledger";
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4833);
        page.FilterText = string.Empty;
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4842);
        await Assert.That(page.Panel.VisibleRows()).DoesNotContain(pick);
        await Assert.That(page.Panel.HiddenPickText).IsNull();

        static bool IsById(string request) => request.Contains("/pullrequests/4851?", StringComparison.Ordinal);
    }

    [Test]
    public async Task A_filter_or_a_choice_does_not_update_the_rows_and_a_row_shown_again_has_its_age_as_of_now()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);
        var row = page.Panel.VisibleRows().Single(r => r.Id == 4842);
        var changed = new List<string?>();
        foreach (var each in page.Panel.VisibleRows())
        {
            each.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        }

        page.FilterText = "ledger";
        test.Time.Advance(TimeSpan.FromMinutes(20));
        page.FilterText = string.Empty;
        await Assert.That(page.StartAction("queue:billing-web → main")).IsTrue();

        // Only the ages move (no Entry, no pull request): the pane's data stays as loaded.
        await Assert.That(changed.Distinct().Select(n => n ?? "(all)").ToList()).IsEquivalentTo(["Age", "AgeToolTip"], CollectionOrdering.Any);
        await Assert.That(row.Age).IsEqualTo("1h");
    }

    [Test]
    [Arguments("orders-api → main", new[] { 4840, 4821, 4833, 4826 })]
    [Arguments("orders-api -> main", new[] { 4840, 4821, 4833, 4826 })]
    [Arguments("ORDERS-API→MAIN", new[] { 4840, 4821, 4833, 4826 })]
    [Arguments("orders-api → release/2026.12", new[] { 4848 })]
    [Arguments("orders-api → main ledger", new[] { 4833 })]
    [Arguments("billing-web → release", new int[0])]
    [Arguments("!", new[] { 4842, 4851, 4817, 4840, 4821, 4833, 4826, 4848 })]
    [Arguments("#4848", new[] { 4848 })]
    [Arguments("!ledger", new int[0])]
    [Arguments("ledger\tnightly", new[] { 4833 })]
    [Arguments("  nightly    ledger  ", new[] { 4833 })]
    public async Task The_filter_matches_a_queue_name_ids_and_any_white_space(string text, int[] ids)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);

        page.FilterText = text.Replace("\\t", "\t", StringComparison.Ordinal);

        await Assert.That(page.Panel.VisibleRows().Select(r => r.Id)).IsEquivalentTo(ids, CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_filter_ignores_accents_and_case()
    {
        var pr = MergeQueueRulesTests.Pr(1, "orders-api", "main", MergeQueueRulesTests.Placed(1)) with { Author = "Nora Björk" };
        var entry = MergeQueueRules.Entries([pr], null)[0];

        await Assert.That(MergeQueueRules.Matches(entry, "bjork")).IsTrue();
        await Assert.That(MergeQueueRules.Matches(entry, "BJÖRK")).IsTrue();
        await Assert.That(MergeQueueRules.Matches(entry, "Bjorkman")).IsFalse();
    }

    [Test]
    public async Task At_the_cap_and_after_a_failed_refresh_the_scope_says_so()
    {
        var read = new PullRequestsLookedAt(300, 12);

        await Assert.That(MergeQueueRules.ScopeText("Sample Project", 8, read, capped: true)).IsEqualTo(
            "All repositories in Sample Project · 8 queued among the newest 300 active pull requests, in 12 repositories");
        await Assert.That(MergeQueueRules.EmptyText("Sample Project", isJoinedByAutoComplete: true, read, capped: true)).StartsWith(
            "Nothing is queued in any repository of Sample Project: none of its newest 300 active pull requests is in a queue (older ones are not looked at).");
        await Assert.That(MergeQueueRules.EmptyText("Sample Project", isJoinedByAutoComplete: false, read)).EndsWith("The page lists published pull requests with auto-complete set, by repository and target branch.");
        await Assert.That(MergeQueueRules.ScopeText("Sample Project", 1, new PullRequestsLookedAt(1, 1))).IsEqualTo(
            "All repositories in Sample Project · 1 queued of 1 active pull request in 1 repository");

        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);
        fixtures.Capture.MapUri = uri => IsActiveList(uri) ? uri.Replace("/_apis/git/pullrequests?", "/_apis/git/pullrequests-missing?", StringComparison.OrdinalIgnoreCase) : uri;
        await RefreshAsync(page.Panel.Lists!.Source);

        await Assert.That(page.Panel.Error).IsNotNull();
        await Assert.That(page.Panel.ScopeText).Matches("^As read at \\d\\d:\\d\\d \\(the last refresh failed\\): All repositories in Sample Project · 8 queued of 21 ");
        fixtures.Capture.MapUri = null;
        await RefreshAsync(page.Panel.Lists!.Source);
        await Assert.That(page.Panel.ScopeText).StartsWith("All repositories in Sample Project");
    }

    [Test]
    public async Task A_chosen_queue_never_seen_says_it_may_be_gone_and_can_be_forgotten()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Current!;
        var project = HiddenPipelines.KeyOf(connection.CacheKey, connection.ProjectId);
        test.Services.Settings.Update(s => s with { MergeQueue = s.MergeQueueOptions.WithChosen(project, "billing-web", "hotfix/2026.12") });
        using var page = await MergeQueuePageTests.OpenAsync(test);

        var group = page.Panel.Groups.Single();
        await Assert.That(group.EmptyText).IsEqualTo(MergeQueueRules.QueueNotSeenText);
        var context = new FeatureContext(test.Services, new RecordingNavigator { CurrentPage = page });
        await Assert.That(MergeQueueFeature.Commands(context).Select(c => c.Title)).Contains("Merge queue: forget the empty queue billing-web → hotfix/2026.12");

        // Forgotten (its button): all queues show, the choice and the saved setting go.
        group.ForgetCommand.Execute(null);
        await Assert.That(page.Panel.SelectedQueue.Name).IsNull();
        await Assert.That(page.Panel.Groups.Select(g => g.Title)).IsEquivalentTo(
            ["billing-web → main", "orders-api → main", "orders-api → release/2026.12"], CollectionOrdering.Matching);
        await Assert.That(page.Panel.Queues.Select(q => q.Key)).DoesNotContain("billing-web → hotfix/2026.12");
        await Assert.That(test.Services.Settings.Current.MergeQueueOptions.Chosen).IsNull();
    }

    [Test]
    public async Task A_queue_seen_then_emptied_says_so_and_once_forgotten_comes_back_only_when_a_pull_request_joins_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueuePageTests.OpenAsync(test);
        await Assert.That(page.StartAction("forget-queue:orders-api -> main")).IsFalse();

        fixtures.Capture.MapBody = (uri, body) => IsActiveList(uri) ? Change(body, 4848, pr => pr.AsObject().Remove("autoCompleteSetBy")) : body;
        await RefreshAsync(page.Panel.Lists!.Source);
        var release = page.Panel.Groups.Single(g => g.Title == "orders-api → release/2026.12");
        await Assert.That(release.EmptyText).IsEqualTo(MergeQueueRules.QueueEmptyText);

        await Assert.That(page.StartAction("forget-queue:orders-api -> release/2026.12")).IsTrue();
        await Assert.That(page.Panel.Groups.Select(g => g.Title)).DoesNotContain("orders-api → release/2026.12");
        await Assert.That(page.Panel.Queues.Count).IsEqualTo(3);
        await RefreshAsync(page.Panel.Lists!.Source);
        await Assert.That(page.Panel.Groups.Count).IsEqualTo(2);

        fixtures.Capture.MapBody = null;
        await RefreshAsync(page.Panel.Lists!.Source);
        await Assert.That(page.Panel.Groups.Count).IsEqualTo(3);
    }

    [Test]
    public async Task Malformed_saved_choices_are_ignored_and_the_page_opens()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Current!;
        var project = HiddenPipelines.KeyOf(connection.CacheKey, connection.ProjectId);
        test.Services.Settings.Update(s => s with
        {
            MergeQueue = s.MergeQueueOptions with { Chosen = [null!, new ChosenMergeQueueSetting(project, " ", "main"), new ChosenMergeQueueSetting(project, "orders-api", null!)] },
        });

        using var page = await MergeQueuePageTests.OpenAsync(test);

        await Assert.That(page.Panel.SelectedQueue.Name).IsNull();
        await Assert.That(page.Panel.Queues.Select(q => q.Text)).DoesNotContain(q => q.StartsWith(" →", StringComparison.Ordinal) || q.Contains("→  ·", StringComparison.Ordinal));
        await Assert.That(page.Panel.Groups.Count).IsEqualTo(3);
    }

    private static bool IsActiveList(string uri) =>
        uri.Contains("/_apis/git/pullrequests?", StringComparison.OrdinalIgnoreCase) && uri.Contains("searchCriteria.status=active", StringComparison.OrdinalIgnoreCase);

    private static string WithoutAutoComplete(string body)
    {
        var list = Parse(body);
        foreach (var pr in list["value"]!.AsArray())
        {
            pr!.AsObject().Remove("autoCompleteSetBy");
        }

        return list.ToJsonString();
    }

    private static string Change(string body, int id, Action<JsonNode> change)
    {
        var list = Parse(body);
        change(list["value"]!.AsArray().Single(p => p!["pullRequestId"]!.GetValue<int>() == id)!);
        return list.ToJsonString();
    }

    private static JsonNode Parse(string body) =>
        JsonNode.Parse(body, documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!;

    private static async Task RefreshAsync<T>(SyncSource<T> source)
        where T : class
    {
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);
        source.RefreshNow();
        await refreshed;
    }
}
