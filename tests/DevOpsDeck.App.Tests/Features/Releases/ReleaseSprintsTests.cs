using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Profiles;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Releases;

/// <summary>
/// Which sprints the Releases page shows (<see cref="ReleaseSprints"/>): the relevant ones with the freeze deciding test,
/// a release whose production deploy slipped, and sprints opened earlier or later on demand.
/// </summary>
public class ReleaseSprintsTests
{
    private const int ReleasingDays = 4;

    // Three-week sprints overlapping by a week, as the fixtures' (Sprint 25 has no next sprint).
    private static readonly Sprint[] _sprints =
    [
        Sample.Sprint("Sprint 21", "2026-11-09", "2026-11-27"),
        Sample.Sprint("Sprint 22", "2026-11-23", "2026-12-11"),
        Sample.Sprint("Sprint 23", "2026-11-30", "2026-12-18"),
        Sample.Sprint("Sprint 24", "2026-12-14", "2027-01-01"),
        Sample.Sprint("Sprint 25", "2026-12-28", "2027-01-15"),
    ];

    private static readonly VersionTag[] _tags =
    [
        Sample.Tag("v2.6.0", "2026-11-16"), Sample.Tag("v2.7.0", "2026-11-30"), Sample.Tag("v2.7.1", "2026-12-09"), Sample.Tag("v2.8.0", "2026-12-14"),
    ];

    [Test]
    public async Task Without_an_overlapping_next_sprint_the_freeze_day_starts_test()
    {
        // One sprint alone: the Sprints contract keeps it in development to its last day; its freeze is Monday 14 Dec
        // (monday-of-last-week of Friday 18 Dec).
        Sprint[] alone = [Sample.Sprint("Sprint 40", "2026-11-30", "2026-12-18")];
        var dates = ReleaseDates.Of(alone, null);
        await Assert.That(dates.Single().Freeze).IsEqualTo(Sample.Day("2026-12-14"));

        var before = Shown(alone, "2026-12-11");
        await Assert.That(before.Single().Phase).IsEqualTo(ReleasePhase.Development);
        // Development's days run to the day before the freeze: 11, 12 and 13 Dec.
        await Assert.That(before.Single().DaysLeft).IsEqualTo(3);

        var after = Shown(alone, "2026-12-15");
        await Assert.That(SprintPhaseRules.Relevant(alone, Sample.Day("2026-12-15"), SprintRhythm.WithPhases(3)).Single().Phase).IsEqualTo(SprintPhase.Development);
        await Assert.That(after.Single().Phase).IsEqualTo(ReleasePhase.Test);
        await Assert.That(after.Single().DaysLeft).IsEqualTo(4);
        await Assert.That(after.Single().PhaseName).IsEqualTo("test");

        // On the freeze day itself it is test.
        await Assert.That(Shown(alone, "2026-12-14").Single().Phase).IsEqualTo(ReleasePhase.Test);
    }

    [Test]
    public async Task The_relevant_sprints_keep_the_contracts_order_and_phases_with_an_overlapping_next_sprint()
    {
        var shown = Shown(_sprints, "2026-12-14");

        await Assert.That(shown.Select(s => $"{s.Sprint.Name} {s.PhaseName} {s.DaysLeftText}")).IsEquivalentTo(
            ["Sprint 22 releasing 2 days left", "Sprint 23 test 5 days left", "Sprint 24 development 14 days left"], CollectionOrdering.Matching);
        await Assert.That(shown.Any(s => s.IsOpened)).IsFalse();
    }

    [Test]
    public async Task A_release_whose_production_deploy_slipped_stays_until_its_line_or_a_later_one_reaches_production()
    {
        // 24 Dec: Sprint 23 ended 18 Dec, past its 4 releasing days; v2.8 never reached Prod (v2.7.1 runs there).
        var production = new ProductionAttempts(["Prod"], [Attempt("Prod", "v2.7.1", DeployAttemptState.Succeeded), Attempt("Prod", "v2.8.0", DeployAttemptState.Queued)], []);
        var shown = Shown(_sprints, "2026-12-24", production);

        await Assert.That(shown.Select(s => $"{s.Sprint.Name} {s.PhaseName}")).IsEquivalentTo(
            ["Sprint 23 not on production yet", "Sprint 24 development"], CollectionOrdering.Matching);
        await Assert.That(shown[0].DaysLeft).IsNull();

        // A later patch of its line, or a later line, ends it.
        await Assert.That(Shown(_sprints, "2026-12-24", production with { Attempts = [Attempt("Prod", "v2.8.1", DeployAttemptState.Succeeded)] })
            .Any(s => s.Phase == ReleasePhase.NotOnProduction)).IsFalse();
        await Assert.That(Shown(_sprints, "2026-12-24", production with { Attempts = [Attempt("Prod", "v2.9.0", DeployAttemptState.Succeeded)] })
            .Any(s => s.Phase == ReleasePhase.NotOnProduction)).IsFalse();
        // A failed or waiting deploy to Prod is not a release there.
        await Assert.That(Shown(_sprints, "2026-12-24", production with { Attempts = [Attempt("Prod", "v2.8.0", DeployAttemptState.Failed)] })
            .Count(s => s.Phase == ReleasePhase.NotOnProduction)).IsEqualTo(3);

        // Nothing known of production: nothing kept (the page then says why, ProductionAttempts.Why).
        await Assert.That(Shown(_sprints, "2026-12-24").Any(s => s.Phase == ReleasePhase.NotOnProduction)).IsFalse();
        await Assert.That(Shown(_sprints, "2026-12-24", new ProductionAttempts([], [], ["Prod"])).Any(s => s.Phase == ReleasePhase.NotOnProduction)).IsFalse();
    }

    [Test]
    public async Task With_two_production_environments_a_release_is_on_production_only_once_it_reached_both()
    {
        var profile = new ConnectionProfile(Environments:
            [new EnvironmentSettings("Test"), new EnvironmentSettings("Prod-EU", Production: true), new EnvironmentSettings("Prod-US", Production: true)]);
        EnvironmentAttempt[] attempts =
        [
            Attempt("Prod-EU", "v2.7.1", DeployAttemptState.Succeeded), Attempt("Prod-US", "v2.7.1", DeployAttemptState.Succeeded),
            Attempt("Prod-EU", "v2.8.0", DeployAttemptState.Succeeded),
        ];
        var production = ProductionAttempts.Of(profile, ["Test", "Prod-EU", "Prod-US"], attempts);

        // v2.8 reached Prod-EU only: not on production, and the note names the one missing. Before, one of them was enough.
        await Assert.That(production.Missing(new VersionLine(2, 8))).IsEquivalentTo(["Prod-US"], CollectionOrdering.Matching);
        await Assert.That(production.Missing(new VersionLine(2, 7))).IsEmpty();
        var shown = Shown(_sprints, "2026-12-24", production);
        await Assert.That(shown[0].Phase).IsEqualTo(ReleasePhase.NotOnProduction);
        var versioning = new VersioningSettings("orders-api", Sample.Pattern, PerSprint: true);
        var version = SprintVersions.Assign(ReleaseDates.Of(_sprints, null), _tags, versioning).Single(v => v.Dates.Sprint.Name == "Sprint 23");
        await Assert.That(ReleaseGroups.NoteOf(shown[0], version, versioning, production)).StartsWith("v2.8 has not reached Prod-US: ");
        await Assert.That(production.Why).IsNull();
    }

    [Test]
    public async Task When_production_cannot_be_told_the_page_says_so_instead_of_dropping_the_rule_silently()
    {
        var unmarked = new ConnectionProfile(Environments: [new EnvironmentSettings("Test"), new EnvironmentSettings("Prod")]);
        var none = ProductionAttempts.Of(unmarked, ["Test", "Prod"], [Attempt("Prod", "v2.7.1", DeployAttemptState.Succeeded)]);
        await Assert.That(none.IsKnown).IsFalse();
        await Assert.That(none.Why).IsEqualTo("No environment the cells show is marked production in the profile, so a release that has not reached production is not kept on the page.");

        var marked = new ConnectionProfile(Environments:
            [new EnvironmentSettings("Test"), new EnvironmentSettings("Prod-EU", Production: true), new EnvironmentSettings("Prod-US", Production: true)]);
        var nothing = ProductionAttempts.Of(marked, ["Test", "Prod-EU", "Prod-US"], [Attempt("Test", "v2.8.0", DeployAttemptState.Succeeded)]);
        await Assert.That(nothing.IsKnown).IsFalse();
        await Assert.That(nothing.Why).IsEqualTo("Nothing was deployed to Prod-EU or Prod-US in the runs read, so a release that has not reached production is not kept on the page.");

        var half = ProductionAttempts.Of(marked, ["Test", "Prod-EU", "Prod-US"], [Attempt("Prod-EU", "v2.7.1", DeployAttemptState.Succeeded)]);
        await Assert.That(half.Environments).IsEquivalentTo(["Prod-EU"], CollectionOrdering.Matching);
        await Assert.That(half.Why).IsEqualTo("Prod-US has no deployment in the runs read, so it is not checked for releases that have not reached production.");
    }

    [Test]
    public async Task Production_is_known_only_with_a_production_environment_and_an_attempt_there()
    {
        var profile = new ConnectionProfile(Environments: [new EnvironmentSettings("Test"), new EnvironmentSettings("Prod", Production: true)]);
        EnvironmentAttempt[] attempts = [Attempt("Test", "v2.8.0", DeployAttemptState.Succeeded), Attempt("prod", "v2.7.1", DeployAttemptState.Succeeded)];

        var known = ProductionAttempts.Of(profile, ["Test", "Prod"], attempts);
        await Assert.That(known.Environments).IsEquivalentTo(["Prod"], CollectionOrdering.Matching);
        await Assert.That(known.Missing(new VersionLine(2, 7))).IsEmpty();
        await Assert.That(known.Missing(new VersionLine(2, 8))).IsEquivalentTo(["Prod"], CollectionOrdering.Matching);
        await Assert.That(ProductionAttempts.Of(profile, ["Test", "Prod"], [attempts[0]]).IsKnown).IsFalse();
        await Assert.That(ProductionAttempts.Of(new ConnectionProfile(Environments: [new EnvironmentSettings("Prod")]), ["Prod"], attempts).IsKnown).IsFalse();
    }

    [Test]
    public async Task Earlier_and_later_sprints_open_one_at_a_time_around_the_shown_ones_kept_by_id()
    {
        var dates = ReleaseDates.Of(_sprints, null);
        var today = Sample.Day("2026-12-14");
        var relevant = SprintPhaseRules.Relevant(_sprints, today, SprintRhythm.WithPhases(ReleasingDays));
        var versions = SprintVersions.Assign(dates, _tags, new VersioningSettings("orders-api", Sample.Pattern, PerSprint: true));

        var none = ReleaseSprints.Shown(dates, relevant, versions, _tags, null, today, ReleasingDays);
        await Assert.That(none.MoreEarlier).IsEqualTo(1);
        await Assert.That(none.MoreLater).IsEqualTo(1);
        await Assert.That(none.NextEarlier).IsEqualTo(_sprints[0].Id);
        await Assert.That(none.NextLater).IsEqualTo(_sprints[4].Id);

        var opened = ReleaseSprints.Shown(dates, relevant, versions, _tags, null, today, ReleasingDays, [_sprints[0].Id, _sprints[4].Id]);
        await Assert.That(opened.Sprints.Select(s => $"{s.Sprint.Name} {s.PhaseName}")).IsEquivalentTo(
            ["Sprint 21 ended", "Sprint 22 releasing", "Sprint 23 test", "Sprint 24 development", "Sprint 25 planned"], CollectionOrdering.Matching);
        await Assert.That(opened.Sprints[0].IsOpened).IsTrue();
        await Assert.That(opened.Sprints[4].IsOpened).IsTrue();
        await Assert.That(opened.MoreEarlier).IsEqualTo(0);
        await Assert.That(opened.MoreLater).IsEqualTo(0);

        // With nothing relevant, they open around today: the earlier side ends before the first sprint starting after it.
        var quiet = ReleaseSprints.Shown(dates, [], versions, _tags, null, Sample.Day("2027-03-01"), ReleasingDays);
        await Assert.That(quiet.NextEarlier).IsEqualTo(_sprints[4].Id);
        await Assert.That(quiet.MoreLater).IsEqualTo(0);
    }

    [Test]
    public async Task Sprints_between_a_slipped_one_and_the_current_ones_can_be_opened_and_stay_open_when_the_slip_ends()
    {
        // Sprints 18 to 23, one week each from Mon 2 Nov; on Wed 9 Dec Sprint 23 is current and Sprint 18's v2.3 never
        // reached Prod. Sprints 19 to 22 lie between them, with no tag of their own.
        Sprint[] sprints =
        [
            Sample.Sprint("Sprint 18", "2026-11-02", "2026-11-06"), Sample.Sprint("Sprint 19", "2026-11-09", "2026-11-13"),
            Sample.Sprint("Sprint 20", "2026-11-16", "2026-11-20"), Sample.Sprint("Sprint 21", "2026-11-23", "2026-11-27"),
            Sample.Sprint("Sprint 22", "2026-11-30", "2026-12-04"), Sample.Sprint("Sprint 23", "2026-12-07", "2026-12-11"),
        ];
        VersionTag[] tags = [Sample.Tag("v2.3.0", "2026-11-02"), Sample.Tag("v2.8.0", "2026-12-07")];
        var dates = ReleaseDates.Of(sprints, null);
        var today = Sample.Day("2026-12-09");
        var versions = SprintVersions.Assign(dates, tags, new VersioningSettings("orders-api", Sample.Pattern, PerSprint: true));
        var relevant = SprintPhaseRules.Relevant(sprints, today, SprintRhythm.WithPhases(ReleasingDays));
        var slipped = new ProductionAttempts(["Prod"], [Attempt("Prod", "v2.2.0", DeployAttemptState.Succeeded)], []);

        var first = ReleaseSprints.Shown(dates, relevant, versions, tags, slipped, today, ReleasingDays);
        await Assert.That(first.Sprints.Select(s => s.Sprint.Name)).Contains("Sprint 18");
        // The earlier button opens the nearest sprint before the current ones, not one before the slipped Sprint 18.
        var nearest = first.NextEarlier!.Value;
        await Assert.That(sprints.Single(s => s.Id == nearest).Name).IsEqualTo("Sprint 22");
        await Assert.That(first.MoreEarlier).IsEqualTo(4);

        var opened = ReleaseSprints.Shown(dates, relevant, versions, tags, slipped, today, ReleasingDays, [nearest]);
        await Assert.That(sprints.Single(s => s.Id == opened.NextEarlier).Name).IsEqualTo("Sprint 21");

        // The slip ends (v2.3.0 reached Prod): Sprint 18 goes, Sprint 22 stays open.
        var reached = slipped with { Attempts = [Attempt("Prod", "v2.3.0", DeployAttemptState.Succeeded)] };
        var after = ReleaseSprints.Shown(dates, relevant, versions, tags, reached, today, ReleasingDays, [nearest]);
        await Assert.That(after.Sprints.Select(s => s.Sprint.Name)).DoesNotContain("Sprint 18");
        await Assert.That(after.Sprints.Single(s => s.Sprint.Id == nearest).IsOpened).IsTrue();
    }

    [Test]
    public async Task What_was_opened_at_one_end_is_hidden_together_and_nothing_else()
    {
        // Mon 14 Dec: Sprints 22 to 24 are the usual ones, 21 is before them and 25 after.
        var today = Sample.Day("2026-12-14");
        ShownSprints At(DateOnly day, params Guid[] opened) => ReleaseSprints.Shown(
            ReleaseDates.Of(_sprints, null), SprintPhaseRules.Relevant(_sprints, day, SprintRhythm.WithPhases(ReleasingDays)), [], _tags, null, day, ReleasingDays, opened);

        var usual = At(today);
        await Assert.That((usual.HideEarlierText, usual.HideLaterText)).IsEqualTo((null, null));

        var both = At(today, _sprints[4].Id, _sprints[0].Id);
        await Assert.That(both.OpenedEarlier.Ids).IsEquivalentTo([_sprints[0].Id]);
        await Assert.That(both.OpenedLater.Ids).IsEquivalentTo([_sprints[4].Id]);
        await Assert.That((both.HideEarlierText, both.HideLaterText)).IsEqualTo(("Hide the earlier sprint", "Hide the later sprint"));

        // One that was opened as a later one and is a usual one by now is not hidden; once it is over it is an earlier one.
        var usualNow = At(today, _sprints[2].Id);
        await Assert.That(usualNow.OpenedEarlier.Ids.Concat(usualNow.OpenedLater.Ids)).IsEmpty();
        var over = At(Sample.Day("2027-03-01"), _sprints[2].Id, _sprints[3].Id);
        await Assert.That((over.HideEarlierText, over.HideLaterText)).IsEqualTo(("Hide earlier sprints", null));
    }

    [Test]
    public async Task An_opened_sprint_that_a_slipped_release_keeps_does_not_come_back_after_hiding()
    {
        // Sprint 21 was opened, and its v2.6 has not reached Prod: hiding takes nothing from the page now, but forgets it.
        var today = Sample.Day("2026-12-14");
        var dates = ReleaseDates.Of(_sprints, null);
        var versions = SprintVersions.Assign(dates, _tags, new VersioningSettings("orders-api", Sample.Pattern, PerSprint: true));
        var slipped = new ProductionAttempts(["Prod"], [Attempt("Prod", "v2.2.0", DeployAttemptState.Succeeded)], []);
        var shown = ReleaseSprints.Shown(
            dates, SprintPhaseRules.Relevant(_sprints, today, SprintRhythm.WithPhases(ReleasingDays)), versions, _tags, slipped, today, ReleasingDays, [_sprints[0].Id]);
        await Assert.That(shown.Sprints[0].Phase).IsEqualTo(ReleasePhase.NotOnProduction);
        await Assert.That(shown.HideEarlierText).IsNull();
        await Assert.That(shown.OpenedEarlier.Ids).IsEquivalentTo([_sprints[0].Id]);
    }

    [Test]
    public async Task Without_a_release_rhythm_a_sprint_has_no_phase_freeze_or_production_day()
    {
        var dates = ReleaseDates.Of(_sprints, null);
        var today = Sample.Day("2026-12-14");
        var versioning = new VersioningSettings("orders-api", Sample.Pattern, PerSprint: true);
        var versions = SprintVersions.Assign(dates, _tags, versioning);
        var reached = new ProductionAttempts(["Prod"], [Attempt("Prod", "v2.9.0", DeployAttemptState.Succeeded)], []);
        ShownSprints At(ProductionAttempts production, params Guid[] opened) =>
            ReleaseSprints.Shown(dates, SprintPhaseRules.Relevant(_sprints, today, SprintRhythm.None), versions, _tags, production, today, 0, opened);
        List<ReleaseSection> Sections(ShownSprints shown) => [.. ReleaseGroups.Build(shown.Sprints, versions, _tags, [], VersionDeployments.None, versioning)];

        var sections = Sections(At(reached, _sprints[1].Id, _sprints[4].Id));
        await Assert.That(sections.Select(s => ReleaseGroups.Title(s, versioning))).IsEquivalentTo(
            ["Sprint 22 · ended · v2.7", "Sprint 23, 5 days left · v2.8", "Sprint 24, 19 days left · v2.9 expected", "Sprint 25 · planned · v2.10 expected"], CollectionOrdering.Matching);
        await Assert.That(sections.Select(ReleaseGroups.DatesLine)).IsEquivalentTo(
            ["ended Fri 11 Dec · w50", "last day Fri 18 Dec · w51", "last day Fri 1 Jan · w53", "starts Mon 28 Dec · w53"], CollectionOrdering.Matching);
        await Assert.That(sections.SelectMany(s => s.Entries).Any(e => e.Next?.ExpectedOn is not null)).IsFalse();

        var days = ReleaseGroups.Timeline(sections[1].Dates, today);
        await Assert.That(days[^1].Day).IsEqualTo(Sample.Day("2026-12-18"));
        await Assert.That(days.All(d => d.Part == TimelinePart.None)).IsTrue();
        await Assert.That(days.Count(d => d.IsMark)).IsEqualTo(2);

        // A change merged now waits for no freeze: only the versions say what comes next.
        await Assert.That(SprintVersions.NextFreezeAfter(versions, today)).IsNull();

        // The words of a row and of an empty group: nothing twice, and no freeze.
        var next = new ReleaseRowViewModel("next:2.10.0");
        next.Update(new ReleaseEntry(null, [], new NextVersion(new VersionNumber(2, 10, 0), null, null, "v2.9.0")), "Sprint 25", versioning);
        await Assert.That(next.ToolTip).IsEqualTo("v2.10.0: not tagged yet, next after v2.9.0.");
        next.Update(new ReleaseEntry(null, [], new NextVersion(new VersionNumber(2, 10, 0), null, Sample.Day("2027-01-11"), "v2.9.0")), "Sprint 25", versioning);
        await Assert.That(next.ToolTip).IsEqualTo("v2.10.0: not tagged yet, next · expected Mon 11 Jan · w2, after v2.9.0.");
        var unknown = sections[1] with { Entries = [], Hotfixes = [], Version = sections[1].Version! with { Line = null } };
        await Assert.That(ReleaseGroups.EmptyText(unknown, versioning)).IsEqualTo("No version could be worked out for this sprint: no x.y.0 tag could be matched to a sprint.");
        await Assert.That(ReleaseGroups.EmptyText(unknown with { Sprint = unknown.Sprint with { Dates = unknown.Dates with { HasRhythm = true } } }, versioning)!).EndsWith("falls near any sprint's freeze.");

        // Still on its way to production is a fact of the runs, not a phase; when it was expected is not known.
        var missing = new ProductionAttempts(["Prod"], [Attempt("Prod", "v2.6.0", DeployAttemptState.Succeeded)], []);
        var slipped = At(missing).Sprints[0];
        await Assert.That(slipped.Phase).IsEqualTo(ReleasePhase.NotOnProduction);
        await Assert.That(ReleaseGroups.NoteOf(slipped, versions.Single(v => v.Dates.Sprint.Id == slipped.Sprint.Id), versioning, missing)!)
            .EndsWith("succeeded there in the runs read. It stays here until one does.");
    }

    private static IReadOnlyList<ReleaseSprint> Shown(Sprint[] sprints, string day, ProductionAttempts? production = null)
    {
        var dates = ReleaseDates.Of(sprints, null);
        var today = Sample.Day(day);
        var versions = SprintVersions.Assign(dates, _tags, new VersioningSettings("orders-api", Sample.Pattern, PerSprint: true));
        return ReleaseSprints.Shown(dates, SprintPhaseRules.Relevant(sprints, today, SprintRhythm.WithPhases(ReleasingDays)), versions, _tags, production, today, ReleasingDays).Sprints;
    }

    private static EnvironmentAttempt Attempt(string environment, string tag, DeployAttemptState state) =>
        new(environment, VersionNames.TryParseTag(Sample.Pattern, tag)!.Value, state, new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
}
