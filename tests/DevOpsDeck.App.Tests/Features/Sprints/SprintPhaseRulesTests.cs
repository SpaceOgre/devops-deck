using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Profiles;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Sprints;

public class SprintPhaseRulesTests
{
    private static Sprint S(string name, string? start, string? finish) => new(
        Guid.NewGuid(),
        name,
        $@"Sample Project\{name}",
        start is null ? null : DateTimeOffset.Parse(start + "T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
        finish is null ? null : DateTimeOffset.Parse(finish + "T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));

    private static DateOnly Day(string day) => DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture);

    private static string Describe(IReadOnlyList<SprintInPhase> sprints) =>
        string.Join(", ", sprints.Select(s => $"{s.Sprint.Name} {s.PhaseName} {s.DaysLeft}"));

    // Three-week sprints starting every two weeks: two overlap for one week in every two.
    private static readonly Sprint[] _overlapping =
    [
        S("Sprint 1", "2026-11-02", "2026-11-20"),
        S("Sprint 2", "2026-11-16", "2026-12-04"),
        S("Sprint 3", "2026-11-30", "2026-12-18"),
        S("Sprint 4", "2026-12-14", "2027-01-01"),
        S("Sprint 5", "2026-12-28", "2027-01-15"),
    ];

    [Test]
    public async Task In_the_first_week_of_a_sprint_the_one_before_is_in_test()
    {
        var sprints = SprintPhaseRules.Relevant(_overlapping, Day("2026-12-15"), SprintRhythm.WithPhases(3));

        await Assert.That(Describe(sprints)).IsEqualTo("Sprint 3 test 4, Sprint 4 development 13");
        await Assert.That(sprints[0].PhaseEnds).IsEqualTo(Day("2026-12-18"));
        await Assert.That(sprints[1].PhaseEnds).IsEqualTo(Day("2026-12-27"));
    }

    [Test]
    public async Task Without_a_later_sprint_started_the_active_one_is_in_development()
    {
        var sprints = SprintPhaseRules.Relevant(_overlapping, Day("2026-12-09"), SprintRhythm.WithPhases(3));

        await Assert.That(Describe(sprints)).IsEqualTo("Sprint 3 development 5");
    }

    [Test]
    public async Task A_sprint_that_ended_is_releasing_for_the_given_days_then_gone()
    {
        await Assert.That(Describe(SprintPhaseRules.Relevant(_overlapping, Day("2026-12-05"), SprintRhythm.WithPhases(3))))
            .IsEqualTo("Sprint 2 releasing 3, Sprint 3 development 9");
        await Assert.That(Describe(SprintPhaseRules.Relevant(_overlapping, Day("2026-12-07"), SprintRhythm.WithPhases(3))))
            .IsEqualTo("Sprint 2 releasing 1, Sprint 3 development 7");
        await Assert.That(Describe(SprintPhaseRules.Relevant(_overlapping, Day("2026-12-08"), SprintRhythm.WithPhases(3))))
            .IsEqualTo("Sprint 3 development 6");
        await Assert.That(Describe(SprintPhaseRules.Relevant(_overlapping, Day("2026-12-05"), SprintRhythm.WithPhases(0))))
            .IsEqualTo("Sprint 3 development 9");
    }

    [Test]
    public async Task The_last_day_of_a_sprint_still_counts_as_active()
    {
        var sprints = SprintPhaseRules.Relevant(_overlapping, Day("2026-12-18"), SprintRhythm.WithPhases(3));

        await Assert.That(Describe(sprints)).IsEqualTo("Sprint 3 test 1, Sprint 4 development 10");
        await Assert.That(sprints[0].DaysLeftText).IsEqualTo("last day");
        await Assert.That(sprints[0].Title).IsEqualTo("Sprint 3 · test · last day");
        await Assert.That(sprints[1].Title).IsEqualTo("Sprint 4 · development · 10 days left");
    }

    [Test]
    public async Task Sprints_that_do_not_overlap_are_in_development_until_they_end()
    {
        Sprint[] backToBack = [S("Sprint 1", "2026-11-02", "2026-11-13"), S("Sprint 2", "2026-11-16", "2026-11-27")];

        await Assert.That(Describe(SprintPhaseRules.Relevant(backToBack, Day("2026-11-10"), SprintRhythm.WithPhases(3)))).IsEqualTo("Sprint 1 development 4");
        await Assert.That(Describe(SprintPhaseRules.Relevant(backToBack, Day("2026-11-16"), SprintRhythm.WithPhases(3)))).IsEqualTo("Sprint 1 releasing 1, Sprint 2 development 12");
    }

    [Test]
    public async Task A_long_sprint_overlapping_two_later_ones_is_in_test_from_the_first_of_them()
    {
        Sprint[] sprints =
        [
            S("Holiday", "2026-12-07", "2027-01-08"),
            S("Sprint 24", "2026-12-14", "2026-12-24"),
            S("Sprint 25", "2026-12-28", "2027-01-15"),
        ];

        await Assert.That(Describe(SprintPhaseRules.Relevant(sprints, Day("2026-12-10"), SprintRhythm.WithPhases(3)))).IsEqualTo("Holiday development 4");
        await Assert.That(Describe(SprintPhaseRules.Relevant(sprints, Day("2026-12-15"), SprintRhythm.WithPhases(3)))).IsEqualTo("Holiday test 25, Sprint 24 development 10");
        await Assert.That(Describe(SprintPhaseRules.Relevant(sprints, Day("2026-12-29"), SprintRhythm.WithPhases(3))))
            .IsEqualTo("Holiday test 11, Sprint 25 development 18");
    }

    [Test]
    public async Task Iterations_without_dates_are_ignored()
    {
        Sprint[] sprints = [S("Backlog", null, null), S("Half dated", "2026-12-01", null), S("Sprint 3", "2026-11-30", "2026-12-18")];

        await Assert.That(Describe(SprintPhaseRules.Relevant(sprints, Day("2026-12-10"), SprintRhythm.WithPhases(3)))).IsEqualTo("Sprint 3 development 9");
    }

    [Test]
    public async Task In_a_gap_between_sprints_nothing_is_active()
    {
        Sprint[] sprints = [S("Sprint 1", "2026-11-02", "2026-11-13"), S("Sprint 2", "2026-12-07", "2026-12-18")];

        await Assert.That(SprintPhaseRules.Relevant(sprints, Day("2026-11-25"), SprintRhythm.WithPhases(3))).IsEmpty();
        await Assert.That(Describe(SprintPhaseRules.Relevant(sprints, Day("2026-11-15"), SprintRhythm.WithPhases(3)))).IsEqualTo("Sprint 1 releasing 2");
    }

    [Test]
    public async Task Releasing_comes_first_then_test_then_development()
    {
        Sprint[] sprints =
        [
            S("Dev", "2026-12-14", "2027-01-01"),
            S("Test", "2026-11-30", "2026-12-18"),
            S("Released", "2026-11-23", "2026-12-11"),
        ];

        var phases = SprintPhaseRules.Relevant(sprints, Day("2026-12-14"), SprintRhythm.WithPhases(4)).Select(s => s.Phase!.Value);

        await Assert.That(phases).IsEquivalentTo([SprintPhase.Releasing, SprintPhase.Test, SprintPhase.Development], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Without_a_release_rhythm_a_running_sprint_has_its_own_days_left_and_no_phase()
    {
        // Two overlap: both by start date, each to its own last day. The one that ended on the 11th is over, not releasing.
        Sprint[] sprints = [S("Dev", "2026-12-14", "2027-01-01"), S("Over", "2026-11-23", "2026-12-11"), S("First", "2026-11-30", "2026-12-18")];

        var shown = SprintPhaseRules.Relevant(sprints, Day("2026-12-14"), SprintRhythm.None);

        await Assert.That(shown.Select(s => s.Title)).IsEquivalentTo(["First, 5 days left", "Dev, 19 days left"], CollectionOrdering.Matching);
        await Assert.That(shown.Select(s => s.Beside)).IsEquivalentTo(["5 days left", "19 days left"], CollectionOrdering.Matching);
        await Assert.That(shown.All(s => s.Phase is null && s.PhaseName is null && s.PhaseEnds == s.Finish)).IsTrue();
        foreach (var sprint in shown)
        {
            await Assert.That(sprint.Title).IsEqualTo(SprintPhaseRules.WithDaysLeft(sprint.Sprint, Day("2026-12-14")));
        }

        // An overlap where a later sprint starts sooner than this one ends still counts to its own last day.
        await Assert.That(SprintPhaseRules.Relevant(_overlapping, Day("2026-12-09"), SprintRhythm.None).Single().DaysLeft).IsEqualTo(10);
        await Assert.That(SprintPhaseRules.Relevant(_overlapping, Day("2026-12-18"), SprintRhythm.None)[0].Title).IsEqualTo("Sprint 3, last day");
    }

    [Test]
    public async Task Only_the_release_section_gives_a_sprint_a_phase()
    {
        await Assert.That(SprintRhythm.Of(ConnectionProfile.None)).IsEqualTo(SprintRhythm.None);
        await Assert.That(SprintRhythm.None.HasPhases).IsFalse();
        await Assert.That(SprintRhythm.None.WithoutReleasing).IsEqualTo(SprintRhythm.None);
        await Assert.That(SprintRhythm.None.NoSprintText).IsEqualTo("No sprint of the team is running today.");

        // The section without releasingDays, or with one that cannot be, is 3 days as before.
        await Assert.That(SprintRhythm.Of(new(Release: new(null, null, null, null))).ReleasingDays).IsEqualTo(3);
        await Assert.That(SprintRhythm.Of(new(Release: new(null, null, -1, null))).ReleasingDays).IsEqualTo(3);
        await Assert.That(SprintRhythm.Of(new(Release: new(null, null, 0, null))).ReleasingDays).IsEqualTo(0);
        var four = SprintRhythm.Of(new(Release: new(null, null, 4, null)));
        await Assert.That(four.ReleasingDays).IsEqualTo(4);
        await Assert.That(four.WithoutReleasing).IsEqualTo(SprintRhythm.WithPhases(0));
        await Assert.That(four.NoSprintText).IsEqualTo("No sprint of the team is running or releasing today.");
    }

    [Test]
    public async Task Future_and_old_sprints_are_left_out()
    {
        var names = SprintPhaseRules.Relevant(_overlapping, Day("2026-11-17"), SprintRhythm.WithPhases(3)).Select(s => s.Sprint.Name);

        await Assert.That(names).IsEquivalentTo(["Sprint 1", "Sprint 2"], CollectionOrdering.Matching);
    }
}
