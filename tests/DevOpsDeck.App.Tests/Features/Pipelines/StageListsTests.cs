using System.Net;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>The read of a run's YAML and what the pane makes of it, on the fixtures.</summary>
public class StageListsTests
{
    private static int YamlReads(DefaultFixtures fixtures) => fixtures.Capture.Sent.Count(s => s.Uri.Contains("/logs/1?", StringComparison.Ordinal));

    [Test]
    public async Task A_runs_YAML_is_read_once_and_kept()
    {
        using var fixtures = new DefaultFixtures();
        var lists = StageLists.For(fixtures.Connection);

        var first = await lists.ReadAsync(9200, isFinished: false, CancellationToken.None);
        var again = await lists.ReadAsync(9200, isFinished: false, CancellationToken.None);

        await Assert.That(first!.Stages.Count).IsEqualTo(7);
        await Assert.That(again).IsSameReferenceAs(first);
        await Assert.That(YamlReads(fixtures)).IsEqualTo(1);
        await Assert.That(StageLists.For(fixtures.Connection)).IsSameReferenceAs(lists);
    }

    [Test]
    public async Task A_finished_run_without_the_log_is_not_asked_twice_and_a_running_one_is()
    {
        using var fixtures = new DefaultFixtures();
        var lists = StageLists.For(fixtures.Connection);

        await Assert.That(await lists.ReadAsync(9113, isFinished: true, CancellationToken.None)).IsNull();
        await Assert.That(await lists.ReadAsync(9113, isFinished: true, CancellationToken.None)).IsNull();
        await Assert.That(YamlReads(fixtures)).IsEqualTo(1);

        await lists.ReadAsync(9111, isFinished: false, CancellationToken.None);
        await lists.ReadAsync(9111, isFinished: false, CancellationToken.None);
        await Assert.That(YamlReads(fixtures)).IsEqualTo(3);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task The_pane_shows_the_picture_keeps_the_choice_through_a_refresh_and_reads_the_YAML_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9200, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;
        var picture = tab.Detail.Picture;
        picture.Width = 900;

        await Assert.That(picture.Mode).IsEqualTo(StagePictureMode.Boxes);
        await Assert.That(tab.Detail.StartAction("choose-stage:deploy to prod")).IsTrue();
        await Assert.That(tab.Detail.StartAction("choose-stage:nothing")).IsFalse();
        var chosen = picture.Chosen;

        tab.Refresh();
        await tab.WhenIdleAsync();
        await tab.Detail.AllLoaded;

        await Assert.That(picture.Chosen).IsEqualTo(chosen);
        await Assert.That(picture.Items.Single(i => i.IsChosen).Spoken)
            .IsEqualTo("Deploy to Prod, not started, after Smoke tests and Deploy to Demo");
        await Assert.That(YamlReads(fixtures)).IsEqualTo(1);
    }

    [Test]
    public async Task In_a_narrow_pane_the_rows_stand_in_the_lanes_order_with_their_words()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9200, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;
        var picture = tab.Detail.Picture;
        picture.Width = 420;

        await Assert.That(picture.Mode).IsEqualTo(StagePictureMode.Lanes);
        await Assert.That(picture.Rows.Where(r => r.After is not null).Select(r => $"{r.Name}: {r.After}")).IsEquivalentTo(
            ["Deploy to Test: after Build API and Build web", "Deploy to Demo: after Deploy to Test", "Deploy to Prod: after Smoke tests and Deploy to Demo"],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_picture_that_arrives_after_the_user_touched_the_list_waits_for_the_tab_to_be_shown_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var release = new TaskCompletionSource();
        var asked = new TaskCompletionSource();
        fixtures.Capture.Hold = address =>
        {
            if (!address.Contains("/logs/1?", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            asked.TrySetResult();
            return release.Task;
        };
        using var tab = new PipelineRunItemTab(9200, fixtures.Connection, test.Services);
        tab.OnShown();
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var picture = tab.Detail.Picture;
        picture.Width = 900;

        picture.Touched();
        release.SetResult();
        await tab.Detail.AllLoaded;
        await Assert.That(picture.Mode).IsEqualTo(StagePictureMode.None);
        await Assert.That(picture.Rows.Count).IsEqualTo(7);

        tab.Detail.ShowTab(RunPaneTab.Stages);
        await Assert.That(picture.Mode).IsEqualTo(StagePictureMode.Boxes);
    }

    [Test]
    public async Task A_run_that_may_not_be_read_is_not_asked_again_though_it_still_runs()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Status = (_, address) => address.Contains("/logs/1?", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        var lists = StageLists.For(fixtures.Connection);

        await lists.ReadAsync(9200, isFinished: false, CancellationToken.None);
        await lists.ReadAsync(9200, isFinished: false, CancellationToken.None);

        await Assert.That(YamlReads(fixtures)).IsEqualTo(1);
    }

    [Test]
    public async Task A_read_that_failed_is_asked_once_more_with_each_read_of_the_run()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var fails = true;
        fixtures.Capture.Status = (_, address) => fails && address.Contains("/logs/1?", StringComparison.Ordinal) ? HttpStatusCode.BadRequest : null;
        using var tab = new PipelineRunItemTab(9125, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;
        var picture = tab.Detail.Picture;
        picture.Width = 900;
        await Assert.That(picture.Mode).IsEqualTo(StagePictureMode.None);
        var asked = YamlReads(fixtures);

        fails = false;
        picture.Refreshed(tab.Detail.Selected);
        await tab.Detail.AllLoaded;

        await Assert.That(YamlReads(fixtures)).IsEqualTo(asked + 1);
        await Assert.That(picture.Mode).IsEqualTo(StagePictureMode.Boxes);
        picture.Refreshed(tab.Detail.Selected);
        await Assert.That(YamlReads(fixtures)).IsEqualTo(asked + 1);
    }

    [Test]
    public async Task What_is_already_known_waits_too_once_the_list_was_touched_until_the_tab_is_shown_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        await StageLists.For(fixtures.Connection).ReadAsync(9200, isFinished: false, CancellationToken.None);
        using var tab = new PipelineRunItemTab(9200, fixtures.Connection, test.Services);
        tab.Detail.Picture.Width = 900;
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;
        var picture = tab.Detail.Picture;
        picture.Width = 900;
        picture.Show(null);
        picture.Show(tab.Detail.Selected);
        await Assert.That(picture.Mode).IsEqualTo(StagePictureMode.Boxes);

        // Held: the run shown anew with the list touched before its stages come.
        picture.Show(null);
        var row = tab.Detail.Selected!;
        var stages = row.Snapshot!.Stages!;
        row.ApplyStages([], test.Services.Time.GetUtcNow());
        picture.Show(row);
        picture.Touched();
        row.ApplyStages(stages, test.Services.Time.GetUtcNow());
        picture.Show(row);
        await Assert.That(picture.Mode).IsEqualTo(StagePictureMode.None);

        tab.OnHidden();
        tab.OnShown();
        await Assert.That(picture.Mode).IsEqualTo(StagePictureMode.Boxes);
    }

    [Test]
    public async Task A_choice_ends_when_the_boxes_are_no_longer_shown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9200, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;
        var picture = tab.Detail.Picture;
        picture.Width = 900;
        picture.Choose("deploy_prod");

        picture.Width = 420;

        await Assert.That(picture.Chosen).IsNull();
        await Assert.That(picture.UnchooseCommand.CanExecute(null)).IsFalse();
    }

    [Test]
    public async Task A_run_whose_YAML_does_not_fit_its_stages_looks_as_without_one()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9121, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.Loaded;
        await tab.Detail.AllLoaded;
        tab.Detail.Picture.Width = 900;

        await Assert.That(tab.Detail.Picture.Mode).IsEqualTo(StagePictureMode.None);
        await Assert.That(tab.Detail.Picture.Rows.All(r => r.After is null && !r.HasLane)).IsTrue();
        await Assert.That(YamlReads(fixtures)).IsEqualTo(1);
    }
}
