using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>The Pipelines view's rules: the running and queued count, the folder titles, the filter and the cap.</summary>
public class PipelineListRulesTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    [Test]
    public async Task A_held_run_the_list_shows_completed_is_not_counted()
    {
        var running = Run(9120, RunState.Running);
        var queued = Run(9121, RunState.Queued);
        var finished = running with { State = RunState.Completed, Result = RunResult.Succeeded };

        // The list read later: 9120 is its latest run, completed; the held copy still says running.
        var pipeline = new PipelineSummary(41, "orders-api CI", "Services", PipelineQueueState.Enabled, finished, finished);
        await Assert.That(PipelineListRules.ActiveCounts(pipeline, [running, queued])).IsEqualTo((0, 1));

        // Its latest completed run, with a newer latest run queued.
        pipeline = pipeline with { Latest = queued };
        await Assert.That(PipelineListRules.ActiveCounts(pipeline, [running, queued])).IsEqualTo((0, 1));

        // An active latest run counts once, held or not.
        pipeline = pipeline with { Latest = running, LatestCompleted = null };
        await Assert.That(PipelineListRules.ActiveCounts(pipeline, [running])).IsEqualTo((1, 0));
        await Assert.That(PipelineListRules.ActiveCounts(pipeline, [])).IsEqualTo((1, 0));
    }

    [Test]
    public async Task The_count_says_at_least()
    {
        await Assert.That(PipelineListRules.ActiveToolTip(2, 1)).StartsWith("At least 2 running and 1 queued: counted from the runs the app has read");
        await Assert.That(PipelineListRules.ActiveToolTip(0, 0)).IsEmpty();
    }

    [Test]
    public async Task The_root_title_is_no_folders_and_folders_differing_in_case_are_one()
    {
        await Assert.That(PipelineListRules.FolderTitle(string.Empty)).IsNotEqualTo(PipelineListRules.FolderTitle("Root"));
        await Assert.That(PipelineListRules.FolderTitle(LoadPipelineSummaries.FolderOf(@"\Root"))).IsEqualTo("Root");
        await Assert.That(PipelineListRules.FolderTitle(string.Empty)).IsEqualTo(@"\ (root)");
        await Assert.That(PipelineListRules.FolderKey("Services")).IsEqualTo(PipelineListRules.FolderKey("services"));

        var list = LoadPipelineSummaries.Map(
        [
            Definition(1, "a", @"\services"),
            Definition(2, "b", @"\Docs"),
            Definition(3, "c", @"\Services"),
            Definition(4, "d", null),
        ]);
        await Assert.That(list.Pipelines.Select(p => p.Id)).IsEquivalentTo([4, 2, 1, 3], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_filter_ignores_case_whatever_the_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var pipeline = new PipelineSummary(7, "WINDOWS installer", "Desktop", PipelineQueueState.Enabled, null, null);
            await Assert.That(PipelineListRules.Matches(pipeline, "windows")).IsTrue();
            await Assert.That(PipelineListRules.Matches(pipeline, "desktop install")).IsTrue();
            await Assert.That(PipelineListRules.Matches(pipeline, "7")).IsTrue();
            await Assert.That(PipelineListRules.Matches(pipeline, "linux")).IsFalse();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Test]
    public async Task More_pipelines_than_the_cap_are_cut_and_marked()
    {
        var definitions = Enumerable.Range(1, 6).Select(i => Definition(i, $"p{i}", null)).ToList();
        var cut = LoadPipelineSummaries.Map(definitions, max: 5);
        await Assert.That((cut.Pipelines.Count, cut.Truncated)).IsEqualTo((5, true));
        await Assert.That(cut.Pipelines.Select(p => p.Id)).DoesNotContain(6);
        var whole = LoadPipelineSummaries.Map(definitions, max: 6);
        await Assert.That((whole.Pipelines.Count, whole.Truncated)).IsEqualTo((6, false));
    }

    private static BuildDefinitionSummary Definition(int id, string name, string? path) =>
        new(id, name, path, DefinitionQueueStatus.Enabled, null, null);

    private static PipelineRunSnapshot Run(int id, RunState state) => new(
        id, 41, "orders-api CI", "20261214.4", state, RunResult.None, "refs/heads/main", null, null, null, "Alex Example", "Manual",
        _now.AddMinutes(-10), state == RunState.Running ? _now.AddMinutes(-9) : null, null, null, null);
}
