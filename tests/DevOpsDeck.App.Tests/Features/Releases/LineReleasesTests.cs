using DevOpsDeck.App.Features.Releases;

using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Tests.Features.Releases;

public class LineReleasesTests
{
    private static readonly VersionNumber _v270 = new(2, 7, 0);
    private static readonly VersionNumber _v271 = new(2, 7, 1);
    private static readonly VersionNumber _v280 = new(2, 8, 0);

    private static EnvironmentAttempt At(string environment, VersionNumber version, DeployAttemptState state, int day) =>
        new(environment, version, state, new DateTimeOffset(2026, 12, day, 9, 0, 0, TimeSpan.Zero));

    [Test]
    public async Task Nothing_deployed_is_not_run()
    {
        await Assert.That(LineReleases.Cell(_v271, "Prod", [At("Test", _v271, DeployAttemptState.Succeeded, 9)])).IsEqualTo(ReleaseCellState.NotRun);
    }

    [Test]
    public async Task The_latest_attempt_decides()
    {
        await Assert.That(LineReleases.Cell(_v271, "Demo", [At("Demo", _v271, DeployAttemptState.Failed, 10)])).IsEqualTo(ReleaseCellState.Failed);
        await Assert.That(LineReleases.Cell(_v271, "Demo", [At("Demo", _v271, DeployAttemptState.Failed, 9), At("Demo", _v271, DeployAttemptState.Running, 10)]))
            .IsEqualTo(ReleaseCellState.Running);
        await Assert.That(LineReleases.Cell(_v271, "demo", [At("Demo", _v271, DeployAttemptState.Canceled, 10)])).IsEqualTo(ReleaseCellState.Canceled);
    }

    [Test]
    public async Task A_failure_after_an_earlier_success_still_shows_succeeded()
    {
        await Assert.That(LineReleases.Cell(_v271, "Prod", [At("Prod", _v271, DeployAttemptState.Succeeded, 9), At("Prod", _v271, DeployAttemptState.Failed, 11)]))
            .IsEqualTo(ReleaseCellState.Succeeded);
        await Assert.That(LineReleases.Cell(_v271, "Prod", [At("Prod", _v271, DeployAttemptState.Succeeded, 9), At("Prod", _v271, DeployAttemptState.Canceled, 11)]))
            .IsEqualTo(ReleaseCellState.Succeeded);
    }

    [Test]
    [Arguments(DeployAttemptState.Succeeded, ReleaseCellState.Succeeded)]
    [Arguments(DeployAttemptState.Failed, ReleaseCellState.Failed)]
    [Arguments(DeployAttemptState.Canceled, ReleaseCellState.Canceled)]
    [Arguments(DeployAttemptState.Running, ReleaseCellState.Running)]
    [Arguments(DeployAttemptState.Queued, ReleaseCellState.Queued)]
    [Arguments(DeployAttemptState.Waiting, ReleaseCellState.Waiting)]
    public async Task A_run_that_only_may_go_there_never_hides_another_attempt(DeployAttemptState other, ReleaseCellState expected)
    {
        var may = At("Prod", _v271, DeployAttemptState.MayCome, 12);
        await Assert.That(LineReleases.Cell(_v271, "Prod", [At("Prod", _v271, other, 9), may])).IsEqualTo(expected);
        await Assert.That(LineReleases.Cell(_v271, "Prod", [may])).IsEqualTo(ReleaseCellState.MayCome);
        await Assert.That(LineReleases.Cell(_v271, "Prod", [may, At("Prod", _v280, DeployAttemptState.Succeeded, 9)])).IsEqualTo(ReleaseCellState.Superseded);
    }

    [Test]
    public async Task Waiting_or_queued_behind_a_higher_success_is_superseded()
    {
        var attempts = new[]
        {
            At("Prod", _v271, DeployAttemptState.Waiting, 9),
            At("Prod", _v280, DeployAttemptState.Succeeded, 12),
            At("Test", _v270, DeployAttemptState.Queued, 9),
            At("Test", _v271, DeployAttemptState.Failed, 12),
        };

        await Assert.That(LineReleases.Cell(_v271, "Prod", attempts)).IsEqualTo(ReleaseCellState.Superseded);
        // A higher version that only failed supersedes nothing.
        await Assert.That(LineReleases.Cell(_v270, "Test", attempts)).IsEqualTo(ReleaseCellState.Queued);
        await Assert.That(LineReleases.Cell(_v280, "Prod", attempts)).IsEqualTo(ReleaseCellState.Succeeded);
    }

    [Test]
    public async Task A_line_has_one_row_per_tag_newest_first_and_one_cell_per_environment()
    {
        var tags = new[] { Sample.Tag("v2.7.0"), Sample.Tag("v2.8.0"), Sample.Tag("v2.7.1") };
        var rows = LineReleases.Rows(
            new VersionLine(2, 7),
            tags,
            ["Test", "Prod", "Demo"],
            [At("Test", _v271, DeployAttemptState.Succeeded, 9), At("Prod", _v271, DeployAttemptState.Waiting, 10)]);

        await Assert.That(rows.Select(r => r.Tag.Name)).IsEquivalentTo(["v2.7.1", "v2.7.0"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(rows[0].Cells.Select(c => c.State)).IsEquivalentTo(
            [ReleaseCellState.Succeeded, ReleaseCellState.Waiting, ReleaseCellState.NotRun], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(rows[1].Cells.All(c => c.State == ReleaseCellState.NotRun)).IsTrue();
    }

    [Test]
    public async Task A_patch_the_environment_went_past_to_a_higher_one_of_its_line_is_skipped()
    {
        var v262 = new VersionNumber(2, 6, 2);
        var v263 = new VersionNumber(2, 6, 3);
        var v264 = new VersionNumber(2, 6, 4);
        var attempts = new[]
        {
            At("Prod", v262, DeployAttemptState.Succeeded, 1),
            At("Prod", v264, DeployAttemptState.Succeeded, 3),
            At("Test", v264, DeployAttemptState.Succeeded, 3),
            At("Demo", v264, DeployAttemptState.Succeeded, 2),
            At("Demo", v262, DeployAttemptState.Succeeded, 4),
        };

        // Prod went from v2.6.2 straight to v2.6.4: v2.6.3 was skipped there.
        await Assert.That(LineReleases.Cell(v263, "Prod", attempts)).IsEqualTo(ReleaseCellState.Skipped);
        // Test had nothing lower of the line, and Demo went down (the higher one first): not skipped.
        await Assert.That(LineReleases.Cell(v263, "Test", attempts)).IsEqualTo(ReleaseCellState.NotRun);
        await Assert.That(LineReleases.Cell(v263, "Demo", attempts)).IsEqualTo(ReleaseCellState.NotRun);
        // Another line's success passes nothing of this one; a failed higher patch is no skip.
        await Assert.That(LineReleases.Cell(_v271, "Prod", [At("Prod", _v270, DeployAttemptState.Succeeded, 1), At("Prod", _v280, DeployAttemptState.Succeeded, 3)]))
            .IsEqualTo(ReleaseCellState.NotRun);
        await Assert.That(LineReleases.Cell(v263, "Prod", [At("Prod", v262, DeployAttemptState.Succeeded, 1), At("Prod", v264, DeployAttemptState.Failed, 3)]))
            .IsEqualTo(ReleaseCellState.NotRun);
    }

    [Test]
    public async Task A_tag_no_run_went_out_from_is_told_apart()
    {
        var attempts = new[] { At("Prod", _v271, DeployAttemptState.Failed, 9) };

        await Assert.That(LineReleases.NoRunWentOut(_v270, attempts)).IsTrue();
        // Any attempt, a failed one too, is a run that went out from it.
        await Assert.That(LineReleases.NoRunWentOut(_v271, attempts)).IsFalse();
    }

    // Runs read from 5 Dec on Test and Prod, from 8 Dec on Demo.
    private static readonly RunsCoverage _coverage = new(new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase)
    {
        ["Test"] = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero),
        ["Prod"] = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero),
        ["Demo"] = new(2026, 12, 8, 0, 0, 0, TimeSpan.Zero),
    });

    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset Tagged(int day, int hour = 9) => new(2026, 12, day, hour, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task No_deploy_run_is_said_only_when_the_runs_read_on_every_environment_reach_back_to_the_tag()
    {
        string[] environments = ["Test", "Prod", "Demo"];

        // Tagged 9 Dec: every environment's runs read reach back to it, and none deployed it.
        await Assert.That(LineReleases.NewsOf(_v271, Tagged(9), environments, [], _coverage, _now)).IsEqualTo(RunNews.Never);
        // Tagged 6 Dec: Demo's runs read start on the 8th, so a run of it may be older than them. Before: "no deploy run".
        await Assert.That(LineReleases.NewsOf(_v271, Tagged(6), environments, [], _coverage, _now)).IsEqualTo(RunNews.OutsideRunsRead);
        await Assert.That(ReleaseRowViewModel.RunNewsText(RunNews.OutsideRunsRead)).IsEmpty();
        // No date read, or an environment with nothing read: not known either.
        await Assert.That(LineReleases.NewsOf(_v271, null, environments, [], _coverage, _now)).IsEqualTo(RunNews.OutsideRunsRead);
        await Assert.That(LineReleases.NewsOf(_v271, Tagged(9), ["Test", "Load"], [], _coverage, _now)).IsEqualTo(RunNews.OutsideRunsRead);
        // A run of it was read: nothing to say.
        await Assert.That(LineReleases.NewsOf(_v271, Tagged(9), environments, [At("Test", _v271, DeployAttemptState.Queued, 10)], _coverage, _now))
            .IsEqualTo(RunNews.Ran);
    }

    [Test]
    public async Task A_tag_younger_than_a_day_with_no_run_is_not_yet_rather_than_never()
    {
        string[] environments = ["Test", "Prod", "Demo"];
        // Tagged at 07:00 today, now 09:00: nothing queued yet. Before: "no deploy run".
        await Assert.That(LineReleases.NewsOf(_v280, Tagged(14, 7), environments, [], _coverage, _now)).IsEqualTo(RunNews.NotYet);
        await Assert.That(ReleaseRowViewModel.RunNewsText(RunNews.NotYet)).IsEqualTo(" · no deploy run yet");
        // A day later it is never.
        await Assert.That(LineReleases.NewsOf(_v280, Tagged(13, 8), environments, [], _coverage, _now)).IsEqualTo(RunNews.Never);
        await Assert.That(ReleaseRowViewModel.RunNewsText(RunNews.Never)).IsEqualTo(" · no deploy run");
    }

    [Test]
    public async Task A_cell_with_no_attempt_claims_not_deployed_or_skipped_only_as_far_back_as_the_runs_read_go()
    {
        var v272 = new VersionNumber(2, 7, 2);
        EnvironmentAttempt[] attempts = [At("Demo", _v270, DeployAttemptState.Succeeded, 9), At("Demo", v272, DeployAttemptState.Succeeded, 11)];

        // v2.7.1 tagged 9 Dec: Demo's runs read reach back to it, so v2.7.0 then v2.7.2 there means it was skipped.
        await Assert.That(LineReleases.Cell(_v271, "Demo", attempts, _coverage, Tagged(9))).IsEqualTo(ReleaseCellState.Skipped);
        // Tagged 6 Dec, before Demo's runs read: a run of it may have fallen out of them. Before: "skipped".
        await Assert.That(LineReleases.Cell(_v271, "Demo", attempts, _coverage, Tagged(6))).IsEqualTo(ReleaseCellState.NotInRunsRead);
        await Assert.That(LineReleases.Cell(_v271, "Prod", [], _coverage, Tagged(6))).IsEqualTo(ReleaseCellState.NotRun);
        await Assert.That(LineReleases.Cell(_v271, "Load", [], _coverage, Tagged(9))).IsEqualTo(ReleaseCellState.NotInRunsRead);
        await Assert.That(ReleaseCellViewModel.TextOf(ReleaseCellState.NotInRunsRead)).IsEqualTo("not in the runs read (they do not reach back to its tag)");
        // An attempt read always counts, whatever the coverage.
        await Assert.That(LineReleases.Cell(_v270, "Demo", attempts, _coverage, Tagged(1))).IsEqualTo(ReleaseCellState.Succeeded);
    }
}
