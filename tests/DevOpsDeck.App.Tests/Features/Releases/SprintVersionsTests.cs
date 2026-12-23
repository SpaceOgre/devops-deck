using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Tests.Features.Releases;

public class SprintVersionsTests
{
    private static readonly VersioningSettings _versioning = new("orders-api", Sample.Pattern, PerSprint: true, FreezeWindowDays: [-3, 7]);
    private static readonly ReleaseRhythm _rhythm = new(null, null, 4, null, "monday-of-last-week", "monday");

    // Freezes: 23 Nov, 30 Nov, 14 Dec, 28 Dec, 11 Jan.
    private static readonly IReadOnlyList<SprintDates> _sprints = ReleaseDates.Of(
        [
            Sample.Sprint("Sprint 21", "2026-11-09", "2026-11-27"),
            Sample.Sprint("Sprint 22", "2026-11-23", "2026-12-11"),
            Sample.Sprint("Sprint 23", "2026-11-30", "2026-12-18"),
            Sample.Sprint("Sprint 24", "2026-12-14", "2027-01-01"),
            Sample.Sprint("Sprint 25", "2026-12-28", "2027-01-15"),
        ],
        _rhythm);

    [Test]
    public async Task Each_sprint_takes_the_line_start_tagged_near_its_freeze_and_later_ones_are_expected()
    {
        var versions = SprintVersions.Assign(
            _sprints,
            [Sample.Tag("v2.6.0", "2026-11-24"), Sample.Tag("v2.6.1", "2026-11-26"), Sample.Tag("v2.7.0", "2026-11-30"), Sample.Tag("v2.7.1", "2026-12-09"), Sample.Tag("v2.8.0", "2026-12-14")],
            _versioning);

        await Assert.That(versions.Select(v => v.Line?.ToString() ?? "none")).IsEquivalentTo(
            ["2.6", "2.7", "2.8", "2.9", "2.10"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(versions.Select(v => v.IsExpected)).IsEquivalentTo(
            [false, false, false, true, true], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(versions[2].Tag!.Name).IsEqualTo("v2.8.0");
    }

    [Test]
    public async Task Of_two_tags_in_one_window_the_nearest_wins_and_a_tag_goes_to_one_sprint_only()
    {
        // v2.7.0 on 30 Nov is 7 days after Sprint 21's freeze and on Sprint 22's: Sprint 22 takes it; Sprint 21 keeps v2.6.0.
        // v2.6.5 is no line start and never counts.
        var versions = SprintVersions.Assign(
            _sprints,
            [Sample.Tag("v2.7.0", "2026-11-30"), Sample.Tag("v2.6.0", "2026-11-21"), Sample.Tag("v2.6.5", "2026-11-23")],
            _versioning);

        await Assert.That(versions[0].Tag!.Name).IsEqualTo("v2.6.0");
        await Assert.That(versions[1].Tag!.Name).IsEqualTo("v2.7.0");
    }

    [Test]
    public async Task A_tag_outside_every_window_or_without_a_date_anchors_nothing()
    {
        // 19 Nov is 4 days before Sprint 21's freeze: outside [-3, 7].
        var versions = SprintVersions.Assign(_sprints, [Sample.Tag("v2.6.0", "2026-11-19"), Sample.Tag("v2.7.0")], _versioning);

        await Assert.That(versions.All(v => v.Line is null && v.IsExpected)).IsTrue();
    }

    [Test]
    public async Task Without_an_earlier_tag_the_line_counts_down_from_a_later_one()
    {
        var versions = SprintVersions.Assign(_sprints, [Sample.Tag("v3.2.0", "2026-12-28")], _versioning);

        await Assert.That(versions.Select(v => v.Line?.ToString() ?? "none")).IsEquivalentTo(
            ["none", "3.0", "3.1", "3.2", "3.3"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_derived_minor_below_zero_gives_no_line()
    {
        var versions = SprintVersions.Assign(_sprints, [Sample.Tag("v1.0.0", "2026-11-30")], _versioning);

        await Assert.That(versions[0].Line).IsNull();
        await Assert.That(versions[1].Line).IsEqualTo(new VersionLine(1, 0));
        await Assert.That(versions[2].Line).IsEqualTo(new VersionLine(1, 1));
    }

    [Test]
    public async Task The_window_comes_from_the_profile()
    {
        // 17 Dec is 3 days after Sprint 23's freeze: inside [-3, 7], outside [0, 2].
        var tags = new[] { Sample.Tag("v2.8.0", "2026-12-17") };

        await Assert.That(SprintVersions.Assign(_sprints, tags, _versioning)[2].Tag).IsNotNull();
        await Assert.That(SprintVersions.Assign(_sprints, tags, _versioning with { FreezeWindowDays = [0, 2] })[2].Tag).IsNull();
    }

    [Test]
    public async Task Without_one_version_per_sprint_there_is_no_mapping()
    {
        var tags = new[] { Sample.Tag("v2.8.0", "2026-12-14") };

        await Assert.That(SprintVersions.Assign(_sprints, tags, _versioning with { PerSprint = null })).IsEmpty();
        await Assert.That(SprintVersions.Assign(_sprints, tags, _versioning with { PerSprint = false })).IsEmpty();
        await Assert.That(SprintVersions.Assign(_sprints, tags, null)).IsEmpty();
    }

    [Test]
    public async Task The_next_freeze_after_a_day_is_the_first_sprint_still_expected_whose_freeze_is_later()
    {
        var versions = SprintVersions.Assign(
            _sprints,
            [Sample.Tag("v2.6.0", "2026-11-24"), Sample.Tag("v2.7.0", "2026-11-30"), Sample.Tag("v2.8.0", "2026-12-14")],
            _versioning);

        // Merged on 14 Dec (Sprint 23's freeze, already tagged v2.8.0): Sprint 24, frozen 28 Dec, expected v2.9.
        var next = SprintVersions.NextFreezeAfter(versions, Sample.Day("2026-12-14"));
        await Assert.That(next!.Line).IsEqualTo(new VersionLine(2, 9));
        await Assert.That(next.Dates.Freeze).IsEqualTo(Sample.Day("2026-12-28"));

        // Merged on the freeze day itself: the next sprint's.
        await Assert.That(SprintVersions.NextFreezeAfter(versions, Sample.Day("2026-12-28"))!.Line).IsEqualTo(new VersionLine(2, 10));
        await Assert.That(SprintVersions.NextFreezeAfter(versions, Sample.Day("2027-02-01"))).IsNull();
    }
}
