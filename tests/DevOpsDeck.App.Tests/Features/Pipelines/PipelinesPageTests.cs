using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// The Pipelines page with the default fixture: the project's runs in Running and Completed, the scope (remembered),
/// the filters, the selection kept through filters and refreshes, the list leased only while the page is shown, and the
/// run actions on someone else's run.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PipelinesPageTests
{
    [Test]
    public async Task Everyone_shows_every_run_running_first_and_hides_no_replaced_failure()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.Panel.Scope).IsEqualTo(PipelineRunScope.Everyone);
        await Assert.That(page.Panel.Running.Select(r => r.Id)).IsEquivalentTo([9121, 9141, 9120, 9132, 9130, 9131], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(page.Panel.Completed.Count).IsEqualTo(18);
        await Assert.That(page.Panel.Completed[0].Id).IsEqualTo(9140); // finished 09:08, the newest
        await Assert.That(page.Panel.Completed[^1].Id).IsEqualTo(9149);

        // Home hides 9110 (a later run on the same branch succeeded); this page does not.
        await Assert.That(page.Panel.Completed.Any(r => r.Id == 9110)).IsTrue();
        await Assert.That(page.Panel.CutText).IsNull();
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(9121);

        // The rows read with the list carry their stages: 9142's failed stage, 9141's stage in progress; a succeeded one none.
        var failed = page.Panel.Completed.Single(r => r.Id == 9142);
        await Assert.That(failed.StageBadge).IsEqualTo("Unit tests");
        await Assert.That(failed.RequestedFor).IsEqualTo("Robin Sample");
        await Assert.That(failed.Duration).IsEqualTo("took 33m 45s");
        await Assert.That(page.Panel.Running.Single(r => r.Id == 9141).Duration).IsEmpty();
        await Assert.That(page.Panel.Running.Single(r => r.Id == 9141).StageBadge).IsEqualTo("Validate");
        await Assert.That(page.Panel.Completed.Single(r => r.Id == 9140).NeedsTimeline).IsTrue();
    }

    [Test]
    public async Task Mine_keeps_my_runs_and_is_remembered()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using (var page = await OpenAsync(test))
        {
            await Assert.That(page.StartAction("scope:mine")).IsTrue();

            await Assert.That(page.SelectedScope.Scope).IsEqualTo(PipelineRunScope.Mine);
            await Assert.That(page.Panel.Running.Select(r => r.Id)).IsEquivalentTo([9121, 9120], TUnit.Assertions.Enums.CollectionOrdering.Matching);
            await Assert.That(page.Panel.Completed.Count).IsEqualTo(9);
            await Assert.That(page.Panel.Completed.All(r => r.RequestedFor == "Alex Example")).IsTrue();
            await Assert.That(test.Services.Settings.Current.PipelineRunOptions.Scope).IsEqualTo(PipelineRunScope.Mine);
            await Assert.That(page.Filters.RequestedByChoices.All).IsEquivalentTo(["Alex Example"]);
        }

        using var again = await OpenAsync(test);
        await Assert.That(again.Panel.Scope).IsEqualTo(PipelineRunScope.Mine);
        await Assert.That(again.Panel.Running.Count + again.Panel.Completed.Count).IsEqualTo(11);
    }

    [Test]
    public async Task Filters_combine_count_and_say_so_when_nothing_matches()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var requests = fixtures.Requests.Count;

        await Assert.That(page.StartAction("filter:result=failed")).IsTrue();
        await Assert.That(page.Panel.Running.Count).IsEqualTo(0);
        await Assert.That(page.Panel.Completed.Select(r => r.Id)).IsEquivalentTo([9117, 9125, 9142, 9124, 9144, 9113, 9146, 9110, 9100], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        await Assert.That(page.StartAction("filter:requested-by=noor sample")).IsTrue();
        await Assert.That(page.Panel.Completed.Select(r => r.Id)).IsEquivalentTo([9144]);
        await Assert.That(page.Filters.Chips.Select(c => c.Text)).IsEquivalentTo(["Requested by: noor sample", "Result: failed"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(page.Filters.FiltersButtonText).IsEqualTo("Filters · 2");

        await Assert.That(page.StartAction("filter:reason=schedule")).IsTrue();
        await Assert.That(page.Panel.NoMatchText).IsEqualTo("No run matches the filters.");
        await Assert.That(page.Panel.Detail.Selected).IsNull();

        page.Filters.Clear();
        await Assert.That(page.Panel.Running.Count + page.Panel.Completed.Count).IsEqualTo(24);
        await Assert.That(page.StartAction("filter:reason=schedule")).IsTrue();
        await Assert.That(page.Panel.Completed.Select(r => r.Id)).IsEquivalentTo([9143, 9147], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(page.StartAction("clear-filters")).IsTrue();

        // Branch (as the row shows it, a pull request run as !4840), pipeline, and the text box (name, number or id).
        await Assert.That(page.StartAction("filter:branch=!4840")).IsTrue();
        await Assert.That(page.Panel.Running.Select(r => r.Id)).IsEquivalentTo([9141]);
        await Assert.That(page.StartAction("clear-filters")).IsTrue();
        await Assert.That(page.StartAction("filter:pipeline=web Nightly")).IsTrue();
        await Assert.That(page.Panel.Completed.Count).IsEqualTo(2);
        page.Filters.Clear();
        page.Filters.Text = "search 20261214";
        await Assert.That(page.Panel.Completed.Select(r => r.Id)).IsEquivalentTo([9117, 9142], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        page.Filters.Text = "#9146";
        await Assert.That(page.Panel.Completed.Select(r => r.Id)).IsEquivalentTo([9146]);

        // Filters never ask Azure DevOps anything; only the rows they selected read their timelines, YAML, tests, coverage and pull request.
        await Assert.That(fixtures.Requests.Skip(requests).All(r => r.Contains("/timeline?", StringComparison.Ordinal) || r.Contains("/_apis/git/pullrequests/", StringComparison.Ordinal) || DefaultFixtures.IsTestsRead(r) || DefaultFixtures.IsYamlRead(r))).IsTrue();
    }

    [Test]
    public async Task Waiting_for_approval_and_running_are_told_apart_from_the_stages()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.StartAction("filter:result=waiting")).IsTrue();
        await Assert.That(page.Panel.Running.Select(r => r.Id)).IsEquivalentTo([9132, 9130, 9131], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(page.StartAction("filter:result=running")).IsTrue();
        await Assert.That(page.Panel.Running.Select(r => r.Id)).IsEquivalentTo([9121, 9141, 9120], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_selection_stays_through_filters_and_refreshes_while_its_run_is_shown()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.StartAction("select-run:9142")).IsTrue();
        await page.WhenLoadedAsync();
        var row = page.Panel.Detail.Selected!;
        await Assert.That(row.Id).IsEqualTo(9142);

        await Assert.That(page.StartAction("filter:pipeline=search-indexer CI")).IsTrue();
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(row);

        var source = page.Panel.Lists!.Source;
        var parked = await source.ParkedAsync(0);
        var again = source.ParkedAsync(parked.Number);
        page.Refresh();
        await again;
        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(row);

        // Hidden by a filter: the first row shown is selected instead.
        await Assert.That(page.StartAction("filter:branch=feature/synonyms")).IsTrue();
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(9117);
    }

    [Test]
    public async Task The_list_is_leased_only_while_the_page_is_shown()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.Panel.Lists).IsNotNull();

        page.OnHidden();
        await Assert.That(page.Panel.Lists).IsNull();
        await Assert.That(page.Panel.Completed.Count).IsEqualTo(18); // what was shown stays until the next show

        var requests = fixtures.Requests.Count;
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.Lists).IsNotNull();
        await Assert.That(fixtures.Requests.Count).IsGreaterThan(requests);
    }

    [Test]
    public async Task Someone_elses_run_offers_the_same_actions_and_Azure_DevOps_decides()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.StartAction("select-run:9144")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.SubjectName).IsEqualTo("billing-web CI 20261213.6");
        await Assert.That(page.Panel.Detail.RerunFailedJobsAction.CanRun).IsTrue();
        await Assert.That(PipelineKeyboard.MapFor(page).Kind).IsEqualTo(PipelineKeyboard.Kind);

        // The app does not guess whether I may rerun someone else's run: it sends, and Azure DevOps answers by permission.
        await Assert.That(page.StartAction(PipelineActions.RerunFailedJobs.Name)).IsTrue();
        await test.Services.Actions.WhenConfirmingAsync();
        test.Services.Actions.Confirm();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies.Single(b => b.Method == "PATCH").Uri).EndsWith("/_apis/build/builds/9144/stages/build?api-version=7.1");

        await Assert.That(page.StartAction(CopyActions.IdName)).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Clipboard.Copied[^1]).IsEqualTo("9144");
    }

    [Test]
    public async Task Filter_actions_read_every_field_and_refuse_what_they_do_not_know()
    {
        await Assert.That(PipelineRunFilterRules.TryApply("result=partially succeeded", PipelineRunFilter.None, out var one)).IsTrue();
        await Assert.That(one.Result).IsEqualTo(RunOutcome.PartiallySucceeded);
        await Assert.That(PipelineRunFilterRules.TryApply("reason=pr", one, out var two)).IsTrue();
        await Assert.That(two.Reason).IsEqualTo(RunReasonKind.PullRequest);
        await Assert.That(PipelineRunFilterRules.TryApply("result=", two, out var three)).IsTrue();
        await Assert.That(three.Result).IsNull();
        await Assert.That(PipelineRunFilterRules.TryApply("result=green", two, out _)).IsFalse();
        await Assert.That(PipelineRunFilterRules.TryApply("colour=blue", two, out _)).IsFalse();
        await Assert.That(PipelineRunFilterRules.TryApply("nothing", two, out _)).IsFalse();
        await Assert.That(PipelineRunFilter.None.IsEmpty).IsTrue();
        await Assert.That(new PipelineRunFilter(Text: "  ").IsEmpty).IsTrue();
    }

    [Test]
    public async Task Timelines_go_to_the_running_runs_and_the_newest_failures_only()
    {
        var at = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
        PipelineRunSnapshot Run(int id, RunState state, RunResult result, int minutesAgo) => new(
            id, 1, "p", id.ToString(System.Globalization.CultureInfo.InvariantCulture), state, result, "refs/heads/main", null, null, null, "Someone", "Push",
            at.AddMinutes(-minutesAgo - 10), at.AddMinutes(-minutesAgo - 9), state == RunState.Completed ? at.AddMinutes(-minutesAgo) : null, null, null);
        var runs = Enumerable.Range(1, 12).Select(i => Run(i, RunState.Running, RunResult.None, i))
            .Concat(Enumerable.Range(100, 12).Select(i => Run(i, RunState.Completed, i % 2 == 0 ? RunResult.Failed : RunResult.Succeeded, i)))
            .ToList();

        var read = ProjectPipelineRunRules.TimelinesToRead(runs).Select(r => r.Id).ToList();

        await Assert.That(read.Count(id => id < 100)).IsEqualTo(ProjectPipelineRunRules.MaxActiveTimelines);
        await Assert.That(read.Where(id => id >= 100)).IsEquivalentTo([100, 102, 104, 106, 108, 110], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(ProjectPipelineRunRules.CutText(ProjectPipelineRunRules.MaxRuns, 7)).IsEqualTo("Showing the newest 200 runs of the last 7 days. Filters apply to these.");
        await Assert.That(ProjectPipelineRunRules.CutText(ProjectPipelineRunRules.MaxRuns, 30, hiding: true)).IsEqualTo("Showing the newest 200 runs of the last 30 days of the pipelines shown. Filters apply to these.");
        await Assert.That(ProjectPipelineRunRules.CutText(199, 7)).IsNull();
    }

    [Test]
    public async Task A_picked_run_that_the_list_no_longer_has_stays_until_a_filter_replaces_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-run:9117")).IsTrue();
        await page.WhenLoadedAsync();
        var row = page.Panel.Detail.Selected!;
        var total = page.Panel.CompletedTotal;
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (!uri.Contains("/_apis/build/builds?", StringComparison.Ordinal) || uri.Contains("buildIds=", StringComparison.Ordinal))
            {
                return body;
            }

            var list = System.Text.Json.Nodes.JsonNode.Parse(body)!.AsObject();
            var runs = list["value"]!.AsArray();
            foreach (var run in runs.Where(r => (int)r!["id"]! == row.Id).ToList())
            {
                _ = runs.Remove(run);
            }

            return list.ToJsonString();
        };
        var source = page.Panel.Lists!.Source;
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);
        page.Panel.Refresh();
        await refreshed;
        await page.WhenLoadedAsync();

        await Assert.That(page.Panel.Detail.Selected).IsSameReferenceAs(row);
        await Assert.That(page.Panel.Completed).Contains(row);
        await Assert.That(page.Panel.CompletedTotal).IsEqualTo(total - 1);
        await Assert.That(row.KeptReason).IsEqualTo("Failed");

        page.Panel.Scope = page.Panel.Scope == PipelineRunScope.Mine ? PipelineRunScope.Everyone : PipelineRunScope.Mine;
        await Assert.That(page.Panel.VisibleRows()).DoesNotContain(row);
    }

    internal static async Task<PipelinesViewModel> OpenAsync(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var page = new PipelinesViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }
}
