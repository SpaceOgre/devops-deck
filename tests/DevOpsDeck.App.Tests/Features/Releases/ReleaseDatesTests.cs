using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Tests.Features.Releases;

public class ReleaseDatesTests
{
    private static readonly ReleaseRhythm _rhythm = new(null, null, 4, null, "monday-of-last-week", "monday");

    // The fixtures' sprints: three weeks each, a new one every week or two.
    private static readonly IReadOnlyList<DevOpsDeck.App.Features.Sprints.Sprint> _fixtureSprints =
    [
        Sample.Sprint("Sprint 21", "2026-11-09", "2026-11-27"),
        Sample.Sprint("Sprint 22", "2026-11-23", "2026-12-11"),
        Sample.Sprint("Sprint 23", "2026-11-30", "2026-12-18"),
        Sample.Sprint("Sprint 24", "2026-12-14", "2027-01-01"),
        Sample.Sprint("Sprint 25", "2026-12-28", "2027-01-15"),
        Sample.Sprint("Future ideas", null, null),
    ];

    [Test]
    public async Task The_freeze_is_the_next_sprints_start_and_prod_the_monday_after()
    {
        var dates = ReleaseDates.Of(_fixtureSprints, _rhythm);

        await Assert.That(dates.Select(d => d.Sprint.Name)).IsEquivalentTo(
            ["Sprint 21", "Sprint 22", "Sprint 23", "Sprint 24", "Sprint 25"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(dates[1].Freeze).IsEqualTo(Sample.Day("2026-11-30"));
        await Assert.That(dates[1].ExpectedProd).IsEqualTo(Sample.Day("2026-12-14"));
        await Assert.That(dates[2].Freeze).IsEqualTo(Sample.Day("2026-12-14"));
        await Assert.That(dates[2].ExpectedProd).IsEqualTo(Sample.Day("2026-12-21"));
        await Assert.That(dates[3].Freeze).IsEqualTo(Sample.Day("2026-12-28"));
    }

    [Test]
    public async Task Without_a_next_sprint_inside_it_the_freeze_falls_back_to_a_weekday_of_the_last_week()
    {
        var dates = ReleaseDates.Of(_fixtureSprints, _rhythm);

        // Sprint 25 ends on Friday 15 January and nothing starts inside it: Monday 11 January.
        await Assert.That(dates[4].Freeze).IsEqualTo(Sample.Day("2027-01-11"));
    }

    [Test]
    public async Task Back_to_back_sprints_freeze_on_the_fallback()
    {
        var dates = ReleaseDates.Of(
            [Sample.Sprint("A", "2026-11-30", "2026-12-11"), Sample.Sprint("B", "2026-12-14", "2026-12-25")],
            new ReleaseRhythm(null, null, null, null, "wednesday-of-last-week", "tuesday"));

        await Assert.That(dates[0].Freeze).IsEqualTo(Sample.Day("2026-12-09"));
        await Assert.That(dates[0].ExpectedProd).IsEqualTo(Sample.Day("2026-12-15"));
    }

    [Test]
    public async Task A_sprint_shorter_than_a_week_never_freezes_before_it_starts()
    {
        // Wed 9 to Fri 11 Dec: Monday of its last week is Mon 7 Dec, before it starts. Before: 7 Dec.
        var dates = ReleaseDates.Of([Sample.Sprint("Short", "2026-12-09", "2026-12-11")], null);

        await Assert.That(dates[0].Freeze).IsEqualTo(Sample.Day("2026-12-09"));
        await Assert.That(ReleaseDates.Freeze(Sample.Day("2026-12-09"), Sample.Day("2026-12-11"), null, DayOfWeek.Thursday))
            .IsEqualTo(Sample.Day("2026-12-10"));
    }

    [Test]
    public async Task A_long_sprint_freezes_when_the_first_later_one_starts()
    {
        var dates = ReleaseDates.Of(
            [Sample.Sprint("Long", "2026-11-02", "2026-12-31"), Sample.Sprint("B", "2026-11-20", "2026-12-10"), Sample.Sprint("C", "2026-12-05", "2026-12-24")],
            _rhythm);

        await Assert.That(dates.Single(d => d.Sprint.Name == "Long").Freeze).IsEqualTo(Sample.Day("2026-11-20"));
        await Assert.That(dates.Single(d => d.Sprint.Name == "B").Freeze).IsEqualTo(Sample.Day("2026-12-05"));
    }

    [Test]
    public async Task Sprints_without_both_dates_or_ending_before_they_start_are_left_out()
    {
        var dates = ReleaseDates.Of(
            [Sample.Sprint("No end", "2026-12-01", null), Sample.Sprint("No start", null, "2026-12-01"), Sample.Sprint("Backwards", "2026-12-10", "2026-12-01")],
            _rhythm);

        await Assert.That(dates).IsEmpty();
    }

    [Test]
    public async Task Weekdays_count_from_the_last_day_itself()
    {
        // 14 December 2026 is a Monday.
        await Assert.That(ReleaseDates.WeekdayOfLastWeek(Sample.Day("2026-12-14"), DayOfWeek.Monday)).IsEqualTo(Sample.Day("2026-12-14"));
        await Assert.That(ReleaseDates.WeekdayOfLastWeek(Sample.Day("2026-12-14"), DayOfWeek.Tuesday)).IsEqualTo(Sample.Day("2026-12-08"));
        await Assert.That(ReleaseDates.ExpectedProd(Sample.Day("2026-12-14"), DayOfWeek.Monday)).IsEqualTo(Sample.Day("2026-12-21"));
        await Assert.That(ReleaseDates.ExpectedProd(Sample.Day("2026-12-13"), DayOfWeek.Monday)).IsEqualTo(Sample.Day("2026-12-14"));
    }

    [Test]
    public async Task Missing_or_unreadable_profile_values_fall_back_to_monday()
    {
        await Assert.That(ReleaseDates.FreezeWeekday(null)).IsEqualTo(DayOfWeek.Monday);
        await Assert.That(ReleaseDates.ProdWeekday(null)).IsEqualTo(DayOfWeek.Monday);
        await Assert.That(ReleaseDates.FreezeWeekday(new ReleaseRhythm(null, null, null, null, "Friday-of-last-week", null))).IsEqualTo(DayOfWeek.Friday);
        await Assert.That(ReleaseDates.FreezeWeekday(new ReleaseRhythm(null, null, null, null, "friday", null))).IsEqualTo(DayOfWeek.Monday);
        await Assert.That(ReleaseDates.ProdWeekday(new ReleaseRhythm(null, null, null, null, null, "3"))).IsEqualTo(DayOfWeek.Monday);
        await Assert.That(ReleaseDates.ProdWeekday(new ReleaseRhythm(null, null, null, null, null, "Thursday"))).IsEqualTo(DayOfWeek.Thursday);
    }
}
