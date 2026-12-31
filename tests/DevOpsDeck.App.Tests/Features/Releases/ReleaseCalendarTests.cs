using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Releases;

/// <summary>What the Releases page's calendar draws (<see cref="ReleaseCalendar"/>), in UTC.</summary>
public class ReleaseCalendarTests
{
    private static readonly VersioningSettings _versioning = new("orders-api", Sample.Pattern);
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task A_sprint_has_its_phases_freeze_and_tags_and_says_all_of_it()
    {
        var calendar = Of([Section("Sprint 23", "2026-11-30", "2026-12-18", "2026-12-14", "2026-12-21", ReleasePhase.Test, "v2.8.0")]);

        var sprint = calendar.Sprints.Single();
        await Assert.That((calendar.First, calendar.Days, calendar.Today, calendar.TodayText)).IsEqualTo((Sample.Day("2026-11-30"), 22d, 14.5d, "today, 14 Dec"));
        await Assert.That(sprint.Parts.Select(p => (p.Phase, p.From, p.To, p.IsNow))).IsEquivalentTo(
            [(CalendarPhase.Development, 0d, 14d, false), (CalendarPhase.Test, 14d, 19d, true), (CalendarPhase.Release, 19d, 22d, false)], CollectionOrdering.Matching);
        await Assert.That((sprint.Line, sprint.Sprint, sprint.Freeze)).IsEqualTo(("v2.8", "Sprint 23", 14d));
        await Assert.That(sprint.Said).IsEqualTo(
            "v2.8 Sprint 23: development Mon 30 Nov · w49 to Sun 13 Dec · w50, test (now) Mon 14 Dec · w51 to Fri 18 Dec · w51, "
            + "release Sat 19 Dec · w51 to Mon 21 Dec · w52, freeze Mon 14 Dec · w51, Prod expected Mon 21 Dec · w52, v2.8.0 tagged Mon 14 Dec.");
    }

    [Test]
    public async Task A_freeze_on_the_first_day_or_after_the_last_leaves_out_the_part_without_days()
    {
        // A freeze on a Saturday after the last day, and one on the first day.
        var late = Of([Section("Sprint 1", "2026-12-07", "2026-12-11", "2026-12-12", "2026-12-14", ReleasePhase.Development)]).Sprints.Single();
        var early = Of([Section("Sprint 2", "2026-12-12", "2026-12-18", "2026-12-12", "2026-12-21", ReleasePhase.Test)]).Sprints.Single();

        await Assert.That(late.Parts.Select(p => p.Phase)).IsEquivalentTo([CalendarPhase.Development, CalendarPhase.Release], CollectionOrdering.Matching);
        await Assert.That(early.Parts.Select(p => p.Phase)).IsEquivalentTo([CalendarPhase.Test, CalendarPhase.Release], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Without_a_rhythm_a_sprint_is_one_part_with_its_days_left_and_no_freeze()
    {
        var section = Section("Sprint 23", "2026-12-07", "2026-12-18", "2026-12-14", "2026-12-21", ReleasePhase.Running, rhythm: false, daysLeft: 5);

        var sprint = Of([section]).Sprints.Single();

        await Assert.That(sprint.Freeze).IsNull();
        await Assert.That(sprint.Parts.Single().Words).IsEquivalentTo(["5 days left"]);
        await Assert.That(sprint.Said).DoesNotContain("freeze");
        await Assert.That(sprint.Said).DoesNotContain("Prod");
    }

    [Test]
    public async Task The_days_cross_a_new_year_and_reach_a_today_outside_the_sprints()
    {
        var section = Section("Sprint 25", "2026-12-28", "2027-01-08", "2027-01-04", "2027-01-11", ReleasePhase.Planned);

        var calendar = Of([section]);
        var weeks = calendar.Weeks(calendar.Days).Select(w => w.Full).ToList();

        // Today is two weeks before the sprint: the days start there.
        await Assert.That((calendar.First, calendar.Days, calendar.Today)).IsEqualTo((Sample.Day("2026-12-14"), 29d, 0.5d));
        await Assert.That(weeks).IsEquivalentTo(["w51 · 14 Dec", "w52 · 21 Dec", "w53 · 28 Dec", "w1 · 4 Jan", "w2 · 11 Jan"], CollectionOrdering.Matching);

        // And after it: the days go on to today.
        var later = ReleaseCalendar.Of([section], [], [], _versioning, new DateTimeOffset(2027, 2, 1, 0, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc)!;
        await Assert.That((later.Days, later.Today)).IsEqualTo((36d, 35d));
    }

    [Test]
    public async Task There_is_no_calendar_without_a_sprint()
    {
        await Assert.That(ReleaseCalendar.Of([], ["Test"], [], _versioning, _now, TimeZoneInfo.Utc)).IsNull();
    }

    [Test]
    public async Task An_environment_shows_what_ran_when_and_a_failed_later_attempt()
    {
        var environment = Environment(
            [
                Sample.Ran("Test", "v2.7.0", 1, DeployStageState.Succeeded, 2),
                Sample.Ran("Test", "v2.7.1", 2, DeployStageState.Succeeded, 9),
                Sample.Ran("Test", "v2.8.0", 3, DeployStageState.Failed, 12),
            ]);

        await Assert.That(environment.Spans.Select(s => (CalendarTables.Words(s.Running).Version!, s.IsNow, s.IsVersion))).IsEquivalentTo(
            [("v2.7.0", false, true), ("v2.7.1", true, true)], CollectionOrdering.Matching);
        await Assert.That((Version(environment), environment.Since)).IsEqualTo(("v2.7.1", "since 9 Dec"));
        await Assert.That(environment.Failures.Single().Tip).StartsWith("v2.8.0 failed, ");
        await Assert.That(environment.Note).IsEqualTo(new CalendarNote("v2.8.0 failed", StatusKind.Failed));
        await Assert.That(environment.Said).Contains("runs v2.7.1 since 9 Dec. v2.8.0 failed.");
    }

    [Test]
    public async Task A_rerun_of_the_same_version_is_one_bar_since_the_first_time()
    {
        var environment = Environment(
            [Sample.Ran("Test", "v2.7.0", 1, DeployStageState.Succeeded, 2), Sample.Ran("Test", "v2.7.0", 2, DeployStageState.Succeeded, 9)]);

        await Assert.That(environment.Spans.Count).IsEqualTo(1);
        await Assert.That(environment.Since).IsEqualTo("since 2 Dec");
    }

    [Test]
    public async Task A_waiting_version_is_named_and_one_older_than_the_window_starts_the_row()
    {
        // Deployed in October, before the first day: the bar starts at the edge and still says since when.
        var environment = Environment(
            [Sample.Ran("Test", "v2.6.0", 1, DeployStageState.Succeeded, -40), Sample.Ran("Test", "v2.8.0", 2, DeployStageState.Waiting, 13)]);

        await Assert.That((environment.Spans.Single().From, environment.Spans.Single().IsNow)).IsEqualTo((0d, true));
        await Assert.That(environment.Note).IsNull();
        await Assert.That(environment.Since).StartsWith("since ");
    }

    [Test]
    public async Task Nothing_is_drawn_where_nothing_is_known()
    {
        var given = new[] { Sample.Ran("Test", "v2.7.0", 1, DeployStageState.Succeeded, 2) };

        var unread = Of([Section("Sprint 23", "2026-11-30", "2026-12-18", "2026-12-14", "2026-12-21", ReleasePhase.Test)],
            ["Test"], Sample.Targets(given, unread: "api/Test")).Environments.Single();
        var none = Of([Section("Sprint 23", "2026-11-30", "2026-12-18", "2026-12-14", "2026-12-21", ReleasePhase.Test)], ["Prod"], []).Environments.Single();

        await Assert.That((unread.Spans.Count, Version(unread), unread.Since)).IsEqualTo((0, (string?)null, (string?)null));
        await Assert.That((none.Spans.Count, none.Note)).IsEqualTo((0, (CalendarNote?)null));
        await Assert.That(none.Said).IsEqualTo("Prod: what runs there is not known.");
    }

    [Test]
    public async Task Targets_on_different_versions_give_a_bar_without_a_word()
    {
        var environment = Environment(
            [
                Sample.Ran("Test", "v2.7.0", 1, DeployStageState.Succeeded, 2, app: "api"),
                Sample.Ran("Test", "v2.7.1", 2, DeployStageState.Succeeded, 3, app: "web"),
            ]);

        var span = environment.Spans.Single();
        await Assert.That((CalendarTables.Words(span.Running).Version, Version(environment))).IsEqualTo(((string?)null, (string?)null));
        await Assert.That(span.Tip).StartsWith("api: v2.7.0, web: v2.7.1 on Test, ");
    }

    [Test]
    public async Task A_rerun_leaves_the_time_its_earlier_attempts_could_have_run_empty()
    {
        // v2.7.0 queued and deployed on 3 Dec, v2.7.1 on 8 Dec, v2.7.0's stage run again on 10 Dec: when it was there before is gone,
        // and that may have been after v2.7.1 too, had it been approved late.
        var environment = Environment(
            [
                Sample.Ran("Test", "v2.6.0", 1, DeployStageState.Succeeded, 1),
                Rerun(Sample.Ran("Test", "v2.7.0", 2, DeployStageState.Succeeded, 10), queued: 3),
                Sample.Ran("Test", "v2.7.1", 3, DeployStageState.Succeeded, 8),
            ]);

        await Assert.That(environment.Spans.Select(s => (CalendarTables.Words(s.Running).Version!, s.From, s.To))).IsEquivalentTo(
            [("v2.6.0", 1.375, 3 + (8d / 24)), ("v2.7.0", 10.375, 14.5)], CollectionOrdering.Matching);
        await Assert.That(environment.Since).IsNull();
    }

    [Test]
    public async Task A_rerun_of_what_may_already_have_run_says_no_since()
    {
        var environment = Environment(
            [
                Sample.Ran("Test", "v2.6.0", 1, DeployStageState.Succeeded, 1),
                Rerun(Sample.Ran("Test", "v2.7.0", 2, DeployStageState.Succeeded, 10), queued: 3),
            ]);

        await Assert.That((Version(environment), environment.Since)).IsEqualTo(("v2.7.0", (string?)null));
        await Assert.That(environment.Said).StartsWith("Test: runs v2.7.0.");
    }

    [Test]
    [Arguments(DeployStageState.Running)]
    [Arguments(DeployStageState.Failed)]
    public async Task A_rerun_that_has_not_succeeded_leaves_what_runs_not_known(DeployStageState state)
    {
        var environment = Environment(
            [
                Sample.Ran("Test", "v2.6.0", 1, DeployStageState.Succeeded, 1),
                Rerun(Sample.Ran("Test", "v2.7.0", 2, state, 10), queued: 3),
            ]);

        await Assert.That((Version(environment), environment.Since)).IsEqualTo(((string?)null, (string?)null));
        await Assert.That(environment.Spans.Single().To).IsLessThan(3.5);
        await Assert.That(environment.Said).Contains("what runs there is not known");
    }

    [Test]
    public async Task Two_builds_of_a_branch_are_two_things_and_both_say_their_commit()
    {
        var environment = Environment(
            [Branch("main @ aaaaaaa", 1, 2), Branch("main @ bbbbbbb", 2, 9)]);

        await Assert.That(environment.Spans.Select(s => CalendarTables.Words(s.Running).Version!)).IsEquivalentTo(["main", "main"], CollectionOrdering.Matching);
        await Assert.That(environment.Since).IsEqualTo("since 9 Dec");
        await Assert.That(environment.Spans[0].Tip).StartsWith("main @ aaaaaaa on Test, ");
        await Assert.That(environment.Said).StartsWith("Test: runs main @ bbbbbbb since 9 Dec.");
    }

    [Test]
    public async Task Targets_on_different_versions_are_named_as_what_runs()
    {
        var environment = Environment(
            [
                Sample.Ran("Test", "v2.7.0", 1, DeployStageState.Succeeded, 2, app: "api"),
                Sample.Ran("Test", "v2.7.1", 2, DeployStageState.Succeeded, 3, app: "web"),
            ]);

        await Assert.That(environment.Said).StartsWith("Test: runs api: v2.7.0, web: v2.7.1 since 3 Dec.");
    }

    [Test]
    public async Task Since_is_the_first_deploy_also_when_it_is_before_the_calendar()
    {
        var environment = Environment(
            [Sample.Ran("Test", "v2.6.0", 1, DeployStageState.Succeeded, -40), Sample.Ran("Test", "v2.6.0", 2, DeployStageState.Succeeded, 9)]);

        await Assert.That(environment.Since).IsEqualTo("since 21 Oct");
    }

    [Test]
    public async Task The_bars_begin_where_all_the_lists_of_a_target_reach()
    {
        var targets = Targets([Sample.Ran("Test", "v2.6.0", 1, DeployStageState.Succeeded, 1), Sample.Ran("Test", "v2.7.0", 2, DeployStageState.Succeeded, 9)]);
        var reached = targets.Select(t => t with { ReachedSince = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero) }).ToList();

        var environment = Of([Section("Sprint 23", "2026-11-30", "2026-12-18", "2026-12-14", "2026-12-21", ReleasePhase.Test)], ["Test"], reached).Environments.Single();

        await Assert.That(environment.Spans.Select(s => (CalendarTables.Words(s.Running).Version!, s.From))).IsEquivalentTo([("v2.6.0", 7d), ("v2.7.0", 9.375)], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_part_is_now_only_when_today_is_in_it()
    {
        // Releasing by the sprint's end (Friday), today Monday of that week: the part after the last day is still to come.
        var sprint = Of([Section("Sprint 23", "2026-12-07", "2026-12-18", "2026-12-10", "2026-12-21", ReleasePhase.Releasing)]).Sprints.Single();

        await Assert.That(sprint.Parts.Where(p => p.IsNow).Select(p => p.Phase)).IsEquivalentTo([CalendarPhase.Test]);
        await Assert.That(sprint.Said).DoesNotContain("release (now)");
    }

    [Test]
    public async Task A_branch_build_of_two_parts_gives_the_branch_and_the_parts_apart()
    {
        var environment = Environment(
            [Some(Branch("main @ 4c1d9e2", 1, 9), "API", "Web")]);

        var run = ((RunningAlike)environment.Running).Run;
        await Assert.That((run.Name, run.Label, run.OnlyText)).IsEqualTo(("main", "main @ 4c1d9e2", "Only API and Web"));
        await Assert.That(run.OnlyParts).IsEquivalentTo(["API", "Web"], CollectionOrdering.Matching);

        // Beside the bar the branch alone; a screen reader hears the parts.
        await Assert.That(Version(environment)).IsEqualTo("main");
        await Assert.That(environment.Said).StartsWith("Test: runs main @ 4c1d9e2 (API, Web only) since 9 Dec.");
    }

    [Test]
    public async Task A_version_of_one_part_says_which_and_its_days()
    {
        var environment = Environment(
            [Sample.Ran("Test", "v2.7.2", 1, DeployStageState.Succeeded, 2), Sample.Ran("Test", "v2.7.3", 2, DeployStageState.Succeeded, 9, parts: "API")]);

        await Assert.That(((RunningAlike)environment.Running).Run.OnlyParts).IsEquivalentTo(["API"]);
        await Assert.That(environment.Spans.Select(s => (((RunningAlike)s.Running).Run.Name, s.Since, s.Until, s.IsSinceKnown))).IsEquivalentTo(
            [("v2.7.2", Sample.Day("2026-12-02"), Sample.Day("2026-12-09"), true), ("v2.7.3", Sample.Day("2026-12-09"), Sample.Day("2026-12-14"), true)],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task Targets_on_different_things_are_each_named()
    {
        var apart = Environment(
            [
                Sample.Ran("Test", "v2.7.0", 1, DeployStageState.Succeeded, 2, app: "api"),
                Sample.Ran("Test", "v2.7.1", 2, DeployStageState.Succeeded, 3, app: "web"),
            ]).Running;
        var parts = Environment(
            [
                Sample.Ran("Test", "v2.7.0", 1, DeployStageState.Succeeded, 2, app: "api"),
                Sample.Ran("Test", "v2.7.0", 2, DeployStageState.Succeeded, 3, app: "web", parts: "API"),
            ]).Running;

        var different = (RunningApart)apart;
        await Assert.That((different.Name, different.IsOfParts)).IsEqualTo(((string?)null, false));
        await Assert.That(different.Apps.Select(a => (a.App, a.Label))).IsEquivalentTo([("api", "v2.7.0"), ("web", "v2.7.1")], CollectionOrdering.Matching);
        await Assert.That((((RunningApart)parts).Name, ((RunningApart)parts).IsOfParts)).IsEqualTo(("v2.7.0", true));
    }

    [Test]
    public async Task What_is_not_known_is_its_own_case()
    {
        var environment = Environment([Sample.Ran("Test", "v2.7.0", 1, DeployStageState.Running, 9)]);

        await Assert.That(environment.Running).IsTypeOf<RunningUnknown>();
        await Assert.That(Version(environment)).IsNull();
    }

    [Test]
    public async Task A_sprint_has_its_days_apart_for_a_table()
    {
        var sprint = Of([Section("Sprint 23", "2026-11-30", "2026-12-18", "2026-12-14", "2026-12-21", ReleasePhase.Test, "v2.8.0")]).Sprints.Single();

        await Assert.That(sprint.Parts.Select(p => (p.First, p.Last))).IsEquivalentTo(
            [
                (Sample.Day("2026-11-30"), Sample.Day("2026-12-13")),
                (Sample.Day("2026-12-14"), Sample.Day("2026-12-18")),
                (Sample.Day("2026-12-19"), Sample.Day("2026-12-21")),
            ],
            CollectionOrdering.Matching);
        await Assert.That((sprint.FreezeDay, sprint.ProdDay, sprint.DaysLeft, sprint.Note)).IsEqualTo(
            (Sample.Day("2026-12-14"), Sample.Day("2026-12-21"), (string?)null, (string?)null));
        await Assert.That((sprint.Tags.Single().Name, sprint.Tags.Single().Day)).IsEqualTo(("v2.8.0", Sample.Day("2026-12-14")));
    }

    // The version or branch beside the row, or null where the apps have none in common or it is not known.
    private static string? Version(CalendarEnvironment environment) => CalendarTables.Words(environment.Running).Version;

    private static VersionDeployment Some(VersionDeployment given, params string[] parts) => given with { Deployment = given.Deployment with { OnlyParts = parts } };

    // A stage run again: attempt 2 of a run queued on an earlier day of December.
    private static VersionDeployment Rerun(VersionDeployment given, int queued) =>
        given with { Deployment = given.Deployment with { Attempt = 2, BeganBy = given.Deployment.Time, QueuedAt = new DateTimeOffset(2026, 12, queued, 8, 0, 0, TimeSpan.Zero) } };

    private static VersionDeployment Branch(string label, int run, int day)
    {
        var given = Sample.Ran("Test", "v2.7.0", run, DeployStageState.Succeeded, day);
        return given with { Deployment = given.Deployment with { Label = label, Version = null } };
    }

    private static CalendarEnvironment Environment(IReadOnlyList<VersionDeployment> given) =>
        Of([Section("Sprint 23", "2026-11-30", "2026-12-18", "2026-12-14", "2026-12-21", ReleasePhase.Test)], ["Test"], Targets(given)).Environments.Single();

    // As Sample.Targets, with the newest failure each target has.
    private static IReadOnlyList<TargetDeployments> Targets(IReadOnlyList<VersionDeployment> given) =>
        [.. Sample.Targets(given).Select(t => t with { Failed = t.Deployments.FirstOrDefault(d => d.State == DeployStageState.Failed) })];

    private static ReleaseCalendar Of(IReadOnlyList<ReleaseSection> sections, IReadOnlyList<string>? environments = null, IReadOnlyList<TargetDeployments>? targets = null) =>
        ReleaseCalendar.Of(sections, environments ?? [], targets ?? [], _versioning, _now, TimeZoneInfo.Utc)!;

    private static ReleaseSection Section(
        string name, string start, string finish, string freeze, string prod, ReleasePhase phase, string? tag = null, bool rhythm = true, int? daysLeft = null)
    {
        var dates = new SprintDates(Sample.Sprint(name, start, finish), Sample.Day(start), Sample.Day(finish), Sample.Day(freeze), Sample.Day(prod), rhythm);
        var line = tag is null ? (VersionLine?)null : Sample.Tag(tag).Version.Line;
        IReadOnlyList<ReleaseEntry> entries = tag is null ? [] : [new ReleaseEntry(Sample.Tag(tag, "2026-12-14"), [], null)];
        return new ReleaseSection(new ReleaseSprint(dates, phase, daysLeft, false), new SprintVersion(dates, line ?? new VersionLine(2, 8), null, false), entries, []);
    }
}
