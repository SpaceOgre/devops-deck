using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// The Pipelines page's hidden pipelines (sent to Azure DevOps as <c>definitions</c>, remembered per project), its window
/// (7, 30 or 90 days, remembered), a list read for another query never shown as current, and the first screenful with
/// "Show more" (a stop for j/k, reset by a filter, kept by a refresh, extended for the selected run). With the default
/// fixture: "orders-api Merge queue" (46) fills the 30-day answer's 200.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PipelinesHiddenAndWindowTests
{
    private const int MergeQueue = 46;

    [Test]
    public async Task Hiding_the_merge_queue_names_the_other_pipelines_so_the_cap_applies_to_them()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await SetAndLoadAsync(page, "window:30");
        await Assert.That(page.Panel.CompletedTotal).IsEqualTo(194);
        await Assert.That(page.Panel.Completed.Count(r => r.Snapshot!.PipelineId == MergeQueue)).IsGreaterThan(0);
        await Assert.That(page.Panel.CutText).IsEqualTo("Showing the newest 200 runs of the last 30 days. Filters apply to these.");

        var before = fixtures.Requests.Count;
        await SetAndLoadAsync(page, "hide-pipeline:orders-api Merge queue");

        // One read of the project's pipelines, then the runs call naming the other nine.
        var sent = fixtures.Requests.Skip(before).ToList();
        await Assert.That(sent.Count(r => r.StartsWith("GET Sample Project/_apis/build/definitions?", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(sent.Single(r => r.StartsWith("GET Sample Project/_apis/build/builds?", StringComparison.Ordinal)))
            .Contains("definitions=41%2C42%2C43%2C44%2C45%2C50%2C51%2C52%2C53%2C54&minTime=2026-11-14T00%3A00%3A00Z");
        await Assert.That(page.Panel.Hidden).IsEquivalentTo([MergeQueue]);
        await Assert.That(page.Panel.HiddenText).IsEqualTo("1 pipeline hidden");
        await Assert.That(page.Panel.CompletedTotal).IsEqualTo(126);
        await Assert.That(page.Panel.CutText).IsNull();
        await Assert.That(page.Panel.HidingText).IsNull();
        await Assert.That(page.Panel.ScopeRuns().Any(r => r.PipelineId == MergeQueue)).IsFalse();
        await Assert.That(page.Panel.PickerText).IsEqualTo("10 of 11 pipelines");
        await Assert.That(page.Panel.Picker.All.Single(i => (int)i.Key == MergeQueue).IsChecked).IsFalse();

        // Remembered for this project, with the window.
        var options = test.Services.Settings.Current.PipelineRunOptions;
        await Assert.That(options.Window).IsEqualTo(30);
        await Assert.That(options.HiddenIn(HiddenPipelines.KeyOf(page.Panel.Connection.CacheKey, page.Panel.Connection.ProjectId))).IsEquivalentTo([MergeQueue]);

        // A refresh reads the runs only: the pipelines are kept for a day.
        before = fixtures.Requests.Count;
        await RefreshAsync(page);
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/_apis/build/definitions", StringComparison.Ordinal))).IsFalse();

        // Show all: the call names no pipeline again.
        await SetAndLoadAsync(page, "show-all-pipelines");
        await Assert.That(page.Panel.HasHidden).IsFalse();
        await Assert.That(page.Panel.CompletedTotal).IsEqualTo(194);
        await Assert.That(fixtures.Requests[^1]).DoesNotContain("definitions=");
    }

    [Test]
    public async Task The_picker_lists_the_project_pipelines_and_unticking_hides()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        // Nothing hidden: the runs call names no pipeline and the pipelines are not read until the picker opens.
        await Assert.That(fixtures.Requests.Any(r => r.Contains("/_apis/build/definitions", StringComparison.Ordinal))).IsFalse();
        await Assert.That(page.Panel.PickerText).IsEqualTo("All pipelines");
        await Assert.That(page.Panel.Picker.Count).IsEqualTo(8); // the pipelines the 7-day runs name

        await Assert.That(page.StartAction(ProjectPipelineRunPanel.PickPipelinesAction)).IsTrue();
        await page.Panel.PickerRead;
        await Assert.That(page.Panel.Picker.Count).IsEqualTo(11);
        await Assert.That(page.Panel.Picker.All.Select(i => i.Text).First()).IsEqualTo("billing-web CI");

        // Typing narrows the list; "Untick shown" hides what it shows.
        page.Panel.Picker.Query = "orders-api";
        await Assert.That(page.Panel.Picker.Matches.Count).IsEqualTo(5);
        page.Panel.Picker.Query = "merge";
        page.Panel.Picker.UntickShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.Hidden).IsEquivalentTo([MergeQueue]);

        // One tick by hand.
        page.Panel.Picker.Query = string.Empty;
        page.Panel.Picker.All.Single(i => i.Text == "web Nightly").IsChecked = false;
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.Hidden).IsEquivalentTo([MergeQueue, 52], CollectionOrdering.Matching);
        await Assert.That(page.Panel.HiddenText).IsEqualTo("2 pipelines hidden");
        await Assert.That(page.Panel.ScopeRuns().Any(r => r.PipelineId == 52)).IsFalse();

        // "Show all" in the picker ticks every one: nothing hidden.
        page.Panel.Picker.TickAll();
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.Hidden).IsEmpty();
    }

    [Test]
    public async Task A_list_read_for_another_window_or_hide_list_is_not_shown_as_current()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.Panel.CompletedTotal).IsEqualTo(18);

        await Assert.That(page.StartAction("window:90")).IsTrue();

        // Until the 90-day answer comes, the 7-day rows are not shown as if they were the 90 days.
        await Assert.That(page.Panel.Running.Count + page.Panel.Completed.Count).IsEqualTo(0);
        await Assert.That(page.Panel.ReadingText).IsEqualTo("Reading the last 90 days…");
        await Assert.That(page.Panel.CutText).IsNull();
        await Assert.That(page.Panel.EmptyText).IsNull();

        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.ReadingText).IsNull();
        await Assert.That(page.Panel.Lists!.Value!.IsFor(page.Panel.Query)).IsTrue();
        await Assert.That(page.Panel.CompletedTotal).IsEqualTo(194);
        await Assert.That(fixtures.Requests.Last(r => r.Contains("/_apis/build/builds?", StringComparison.Ordinal))).Contains("minTime=2026-09-15T00%3A00%3A00Z");
        await Assert.That(test.Services.Settings.Current.PipelineRunOptions.Window).IsEqualTo(90);
        await Assert.That(page.SelectedWindow.Days).IsEqualTo(90);
        await Assert.That(page.StartAction("window:14")).IsFalse();

        // A list cached for another query (the app restarted after the window changed) reads as not current.
        var cached = page.Panel.Lists!.Value! with { Query = "7d" };
        await Assert.That(cached.IsFor(page.Panel.Query)).IsFalse();
        await Assert.That((cached with { Query = null }).IsFor(PipelineRunQuery.Default)).IsTrue();
    }

    [Test]
    public async Task Each_group_shows_its_first_50_and_show_more_is_a_stop_for_j_and_k()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await SetAndLoadAsync(page, "window:30");

        await Assert.That(page.Panel.Running.Count).IsEqualTo(6);
        await Assert.That(page.Panel.RunningMore.IsShown).IsFalse();
        await Assert.That(page.Panel.Completed.Count).IsEqualTo(ProjectPipelineRunRules.FirstShown);
        await Assert.That(page.Panel.CompletedTotal).IsEqualTo(194);
        await Assert.That(page.Panel.CompletedMore.Text).IsEqualTo("Show 50 more (144 left)");

        // j from the last row shown stops on "Show more": nothing selected there, and j stays.
        await Assert.That(page.StartAction("select-run:" + page.Panel.Completed[^1].Id)).IsTrue();
        await Assert.That(page.MoveSelection(1)).IsSameReferenceAs(page.Panel.CompletedMore);
        await Assert.That(page.Panel.MoreStop).IsSameReferenceAs(page.Panel.CompletedMore);
        await Assert.That(page.Panel.Detail.Selected).IsNull();
        await Assert.That(page.SubjectName).IsNull();
        await Assert.That(page.MoveSelection(1)).IsSameReferenceAs(page.Panel.CompletedMore);

        // k goes back to the row above it.
        var last = page.Panel.Completed[^1];
        await Assert.That(page.MoveSelection(-1)).IsSameReferenceAs(last);
        await Assert.That(page.Panel.MoreStop).IsNull();
        await Assert.That(page.MoveSelection(1)).IsSameReferenceAs(page.Panel.CompletedMore);

        // Enter (the row's command) shows 50 more and the keyboard goes on to the first of them.
        page.Panel.CompletedMore.ShowCommand.Execute(null);
        await Assert.That(page.Panel.Completed.Count).IsEqualTo(100);
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(page.Panel.Completed[50]);
        await Assert.That(page.Panel.MoreStop).IsNull();
        await Assert.That(page.Panel.CompletedMore.Text).IsEqualTo("Show 50 more (94 left)");

        // A refresh keeps how many are shown.
        await RefreshAsync(page);
        await Assert.That(page.Panel.Completed.Count).IsEqualTo(100);

        // A filter goes back to the first screenful (the selected run is the first row now).
        await Assert.That(page.StartAction("select-run:" + page.Panel.Completed[0].Id)).IsTrue();
        await Assert.That(page.StartAction("filter:result=succeeded")).IsTrue();
        await Assert.That(page.Panel.Completed.Count).IsEqualTo(ProjectPipelineRunRules.FirstShown);
        await Assert.That(page.Panel.CompletedTotal).IsEqualTo(page.Panel.ScopeRuns().Count(r => r.Result == RunResult.Succeeded));
        await Assert.That(page.StartAction("clear-filters")).IsTrue();

        // A run further down is shown when it is selected (the group grows to hold it), and stays through a reset.
        var far = page.Panel.ScopeRuns().Where(r => !r.IsActive).OrderByDescending(r => r.FinishedAt).ElementAt(160).Id;
        await Assert.That(page.StartAction("select-run:" + far)).IsTrue();
        await Assert.That(page.Panel.Completed.Count).IsEqualTo(194); // 50, then steps of 50 until row 161 is in: all 194
        page.Filters.Text = "2026";
        await Assert.That(page.Panel.IsFiltered).IsTrue();
        await Assert.That(page.Panel.Completed.Any(r => r.Id == far)).IsTrue();
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(far);
    }

    [Test]
    public async Task The_definitions_rule_sends_the_kept_pipelines_or_says_why_not()
    {
        await Assert.That(ProjectPipelineRunRules.DefinitionsToRead([41, 46], [], out var none)).IsNull();
        await Assert.That(none).IsEqualTo(PipelineHiding.None);

        await Assert.That(ProjectPipelineRunRules.DefinitionsToRead([50, 46, 41, 41], [46], out var sent)).IsEquivalentTo([41, 50], CollectionOrdering.Matching);
        await Assert.That(sent).IsEqualTo(PipelineHiding.Sent);

        // The pipelines could not be read: the call reads every one and the page drops the hidden after.
        await Assert.That(ProjectPipelineRunRules.DefinitionsToRead([], [46], out var unknown)).IsNull();
        await Assert.That(unknown).IsEqualTo(PipelineHiding.InMemory);

        // Every one hidden: nothing is read.
        await Assert.That(ProjectPipelineRunRules.DefinitionsToRead([46], [46], out var all)).IsEmpty();
        await Assert.That(all).IsEqualTo(PipelineHiding.AllHidden);

        // Too many to name in one address (220 five-digit ids fit, 230 do not).
        var fits = Enumerable.Range(10000, 221).ToList();
        await Assert.That(ProjectPipelineRunRules.DefinitionsToRead(fits, [10000], out var fitting)).IsNotNull();
        await Assert.That(fitting).IsEqualTo(PipelineHiding.Sent);
        await Assert.That(ProjectPipelineRunRules.DefinitionsToRead(Enumerable.Range(10000, 231), [10000], out var tooMany)).IsNull();
        await Assert.That(tooMany).IsEqualTo(PipelineHiding.TooMany);
        await Assert.That(ProjectPipelineRunRules.HidingText(PipelineHiding.TooMany)).StartsWith("Too many pipelines");

        // The window starts at midnight UTC, the same all day.
        var since = ProjectPipelineRunRules.Since(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.FromHours(1)), 30);
        await Assert.That(since).IsEqualTo(new DateTimeOffset(2026, 11, 14, 0, 0, 0, TimeSpan.Zero));
        await Assert.That(new PipelineRunQuery(30, [46, 52]).Key).IsEqualTo("30d;hide=46,52");
        await Assert.That(PipelineRunQuery.Default.Key).IsEqualTo("7d");
    }

    [Test]
    public async Task Hiding_in_memory_when_the_pipelines_cannot_be_read_says_so()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        var connection = fixtures.Connection;

        // No definitions object: the hidden pipeline is dropped after reading, and the page says so.
        var list = await LoadProjectPipelineRuns.RunAsync(connection, null, fixtures.Time, new PipelineRunQuery(7, [42]), null, CancellationToken.None);

        await Assert.That(list.Hiding).IsEqualTo(PipelineHiding.InMemory);
        await Assert.That(list.Runs.Any(r => r.PipelineId == 42)).IsFalse();
        await Assert.That(list.Runs.Count).IsEqualTo(24 - 6);
        await Assert.That(list.Query).IsEqualTo("7d;hide=42");
        await Assert.That(fixtures.Requests.Single(r => r.Contains("/_apis/build/builds?", StringComparison.Ordinal))).DoesNotContain("definitions=");
    }

    private static async Task<PipelinesViewModel> OpenAsync(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var page = new PipelinesViewModel(test.Services.Connection.Current!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }

    private static async Task SetAndLoadAsync(PipelinesViewModel page, string action)
    {
        await Assert.That(page.StartAction(action)).IsTrue();
        await page.WhenLoadedAsync();
    }

    private static async Task RefreshAsync(PipelinesViewModel page)
    {
        var source = page.Panel.Lists!.Source;
        var parked = await source.ParkedAsync(0);
        var again = source.ParkedAsync(parked.Number);
        page.Refresh();
        await again;
    }
}
