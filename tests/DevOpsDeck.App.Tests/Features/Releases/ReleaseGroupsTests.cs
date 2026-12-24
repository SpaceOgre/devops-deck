using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Releases;

/// <summary>
/// The Releases page's rules over the data: which targets count for a version's cells (<see cref="ReleaseAttempts"/>)
/// and how a sprint's rows are built (<see cref="ReleaseGroups"/>): the line's tags, the next version, a profile without
/// <c>perSprint</c>, and the texts.
/// </summary>
public class ReleaseGroupsTests
{
    private static readonly VersioningSettings _versioning = new("orders-api", "v{major}.{minor}.{patch}", ReleaseBranch: "release/{major}.{minor}", PerSprint: true);

    [Test]
    public async Task Only_the_versioned_repositorys_tagged_targets_count_and_their_environments_give_the_cells()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;

        // orders-api on Test, Prod and Demo; not the docs target sharing its stage, not web (from a branch).
        await Assert.That(ReleaseAttempts.Counted(profile).Select(t => t.Key)).IsEquivalentTo(
            ["orders-api/Test", "orders-api/Prod", "orders-api/Demo"], CollectionOrdering.Any);
        await Assert.That(ReleaseAttempts.Environments(profile)).IsEquivalentTo(["Test", "Prod", "Demo"], CollectionOrdering.Matching);

        // No target of the repository: every target deployed from tags counts.
        var other = profile with { Versioning = profile.Versioning! with { Repository = "billing-web" } };
        await Assert.That(ReleaseAttempts.Counted(other).Select(t => t.App).Distinct()).IsEquivalentTo(["orders-api", "orders-api docs"], CollectionOrdering.Any);

        // No deploy targets: no cells.
        await Assert.That(ReleaseAttempts.Environments(profile with { Deployments = null })).IsEmpty();
    }

    [Test]
    public async Task A_version_counts_where_a_counted_target_deployed_it_and_not_where_its_stage_did_not_run()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var list = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);

        var deployments = ReleaseAttempts.Of(DeploymentRules.StateOfAll(list, profile), profile);

        await Assert.That(deployments.All(d => d.Deployment.Version is not null)).IsTrue();
        await Assert.That(ReleaseAttempts.Latest(deployments, new VersionNumber(2, 7, 1), "Demo")!.State).IsEqualTo(DeployAttemptState.Failed);
        await Assert.That(ReleaseAttempts.Latest(deployments, new VersionNumber(2, 8, 0), "Test")!.State).IsEqualTo(DeployAttemptState.Waiting);
        // 9131 waits at Test: it counts at Prod as queued (its Prod stage not reached yet, the run tag is no condition),
        // and not at Demo, where its timeline has no stage at all (not run).
        await Assert.That(ReleaseAttempts.Latest(deployments, new VersionNumber(2, 8, 0), "Prod")!.State).IsEqualTo(DeployAttemptState.Queued);
        await Assert.That(ReleaseAttempts.Latest(deployments, new VersionNumber(2, 8, 0), "Demo")).IsNull();
        await Assert.That(ReleaseAttempts.StateOf(DeployStageState.NotRun)).IsNull();
        await Assert.That(ReleaseAttempts.Attempts(deployments).Count).IsEqualTo(deployments.Count);
    }

    [Test]
    public async Task The_runs_read_cover_each_environment_from_its_oldest_listed_deployment_leaving_out_redeploy_sources()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var list = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);

        var coverage = ReleaseAttempts.Coverage(DeploymentRules.StateOfAll(list, profile), profile);

        await Assert.That(string.Join(" ", coverage.Since.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value:yyyy-MM-ddTHH:mm}"))).IsEqualTo(
            "Demo=2026-11-18T08:00 Prod=2026-11-18T08:00 Test=2026-11-18T08:00");
        // Run 9071 (queued earlier, read only as the source 9112 redeployed) does not stretch it back.
        await Assert.That(coverage.Covers("Prod", new DateTimeOffset(2026, 11, 17, 0, 0, 0, TimeSpan.Zero))).IsFalse();
    }

    [Test]
    public async Task A_lines_rows_are_its_tags_newest_first_then_its_next_patch_on_the_release_branch()
    {
        var (sprint, dates) = Sprint("Sprint 22", new DateOnly(2026, 11, 23), new DateOnly(2026, 12, 11), ReleasePhase.Releasing);
        var tags = new[] { Tag("v2.6.0", 11, 2), Tag("v2.7.0", 11, 30), Tag("v2.7.1", 12, 9) };
        var version = new SprintVersion(dates, new VersionLine(2, 7), tags[1], IsExpected: false);

        var section = ReleaseGroups.Build([sprint], [version], tags, ["Test"], VersionDeployments.None, _versioning).Single();

        await Assert.That(section.Entries.Select(e => e.Key)).IsEquivalentTo(["v2.7.1", "v2.7.0", "next:2.7.2"], CollectionOrdering.Matching);
        await Assert.That(section.Entries[2].Next!.Branch).IsEqualTo("release/2.7");
        await Assert.That(section.Entries[2].Next!.ExpectedOn).IsNull();
        await Assert.That(section.Entries[0].Cells.Single().Environment).IsEqualTo("Test");
        await Assert.That(ReleaseGroups.Title(section, _versioning)).IsEqualTo("Sprint 22 · releasing · 3 days left · v2.7");
        // Dates with their ISO weeks: the freeze Mon 7 Dec (w50), Prod expected Mon 14 Dec (w51).
        await Assert.That(ReleaseGroups.DatesLine(section)).IsEqualTo("freeze Mon 7 Dec · w50 · Prod expected Mon 14 Dec · w51");
        await Assert.That(ReleaseGroups.EmptyText(section, _versioning)).IsNull();
    }

    [Test]
    public async Task The_line_after_the_newest_x_y_0_gets_main_since_that_tag_and_a_line_without_a_way_has_an_empty_line()
    {
        var tags = new[] { Tag("v2.7.0", 11, 30), Tag("v2.8.0", 12, 14) };
        var newest = tags[1];

        var coming = ReleaseGroups.NextOf(new VersionLine(2, 9), tags, _versioning, newest)!;
        await Assert.That(coming.Version).IsEqualTo(new VersionNumber(2, 9, 0));
        await Assert.That(coming.Branch).IsEqualTo("main");
        await Assert.That(ReleaseGroups.NextOf(new VersionLine(2, 10), tags, _versioning, newest)).IsNull();

        // Without a release branch in the profile, a tagged line has no next row.
        await Assert.That(ReleaseGroups.NextOf(new VersionLine(2, 8), tags, _versioning with { ReleaseBranch = null }, newest)).IsNull();

        // A line not derived (tagged elsewhere, or none could be worked out) and not right after the newest has no next row.
        var (sprint, dates) = Sprint("Sprint 26", new DateOnly(2027, 1, 11), new DateOnly(2027, 1, 29), ReleasePhase.Development);
        var section = ReleaseGroups.Build([sprint], [new SprintVersion(dates, new VersionLine(2, 6), null, IsExpected: false)], tags, [], VersionDeployments.None, _versioning).Single();
        await Assert.That(section.Entries).IsEmpty();
        await Assert.That(ReleaseGroups.EmptyText(section, _versioning)).IsEqualTo("No tag of v2.6 was found.");
    }

    [Test]
    public async Task Without_versions_per_sprint_a_sprint_lists_the_tags_dated_within_it()
    {
        var (sprint, _) = Sprint("Sprint 23", new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 18), ReleasePhase.Test);
        var tags = new[] { Tag("v2.6.2", 11, 20), Tag("v2.7.1", 12, 9), Tag("v2.8.0", 12, 14) };
        var versioning = _versioning with { PerSprint = false };

        var section = ReleaseGroups.Build([sprint], [], tags, [], VersionDeployments.None, versioning).Single();

        await Assert.That(section.Entries.Select(e => e.Key)).IsEquivalentTo(["v2.8.0", "v2.7.1"], CollectionOrdering.Matching);
        await Assert.That(ReleaseGroups.Title(section, versioning)).IsEqualTo("Sprint 23 · test · 3 days left");
        await Assert.That(section.Hotfixes).IsEmpty();

        var quiet = ReleaseGroups.Build([sprint], [], [tags[0]], [], VersionDeployments.None, versioning).Single();
        await Assert.That(ReleaseGroups.EmptyText(quiet, versioning)).IsEqualTo("No version tag was set during this sprint.");
    }

    [Test]
    public async Task An_environments_badge_goes_by_the_profiles_colour_whatever_it_is_called()
    {
        var profile = new ConnectionProfile(Environments: [new EnvironmentSettings("Test", "#123456"), new EnvironmentSettings("Staging", "#e07b39"), new EnvironmentSettings("Prod")]);

        // A colour without a badge of its own is a dot, also on a name everybody uses.
        await Assert.That(EnvironmentTone.Of(profile, "Test")).IsEqualTo(DevOpsDeck.App.Shared.Design.BadgeTone.Neutral);
        await Assert.That(EnvironmentTone.ColourOf(profile, "Test")).IsEqualTo(DevOpsDeck.App.Shared.Design.HexColour.Parse("#123456"));

        // One of the four is the badge's own, on any name and however it is written.
        await Assert.That(EnvironmentTone.Of(profile, "Staging")).IsEqualTo(DevOpsDeck.App.Shared.Design.BadgeTone.Orange);
        await Assert.That(EnvironmentTone.ColourOf(profile, "Staging")).IsNull();

        // No colour, or an environment the profile does not list: neutral, no dot.
        foreach (var name in new[] { "Prod", "Load" })
        {
            await Assert.That(EnvironmentTone.Of(profile, name)).IsEqualTo(DevOpsDeck.App.Shared.Design.BadgeTone.Neutral);
            await Assert.That(EnvironmentTone.ColourOf(profile, name)).IsNull();
        }
    }

    [Test]
    public async Task An_expected_line_shows_its_next_version_with_its_expected_day_even_with_nothing_to_read_yet()
    {
        var tags = new[] { Tag("v2.7.0", 11, 30), Tag("v2.8.0", 12, 14) };
        var (s24, d24) = Sprint("Sprint 24", new DateOnly(2026, 12, 14), new DateOnly(2027, 1, 1), ReleasePhase.Development);
        var (s25, d25) = Sprint("Sprint 25", new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 15), ReleasePhase.Planned);
        var sections = ReleaseGroups.Build(
            [s24, s25],
            [new SprintVersion(d24, new VersionLine(2, 9), null, IsExpected: true), new SprintVersion(d25, new VersionLine(2, 10), null, IsExpected: true)],
            tags,
            [],
            VersionDeployments.None,
            _versioning);

        // The line right after the newest x.y.0: main since it, expected at the freeze.
        var coming = sections[0].Entries.Single().Next!;
        await Assert.That(coming.Branch).IsEqualTo("main");
        await Assert.That(coming.ExpectedOn).IsEqualTo(d24.Freeze);
        await Assert.That(ReleaseRowViewModel.NextText(coming)).IsEqualTo("next · main since v2.8.0 · expected Mon 28 Dec · w53");

        // A line further ahead: its x.y.0 with its expected day and no range, after the one before it.
        var later = sections[1].Entries.Single();
        await Assert.That(later.Key).IsEqualTo("next:2.10.0");
        await Assert.That(later.Next!.Range).IsNull();
        await Assert.That(later.Next.After).IsEqualTo("v2.9.0");
        await Assert.That(ReleaseRowViewModel.NextText(later.Next)).IsEqualTo("next · expected Mon 11 Jan · w2, after v2.9.0");
        await Assert.That(ReleaseGroups.Title(sections[1], _versioning)).IsEqualTo("Sprint 25 · planned · v2.10 expected");
        await Assert.That(ReleaseGroups.DatesLine(sections[1])).IsEqualTo("starts Mon 28 Dec · w53 · freeze Mon 11 Jan · w2 · Prod expected Mon 18 Jan · w3");
        await Assert.That(ReleaseGroups.EmptyText(sections[1], _versioning)).IsNull();
    }

    [Test]
    public async Task A_hotfix_on_an_older_line_shows_under_the_shown_sprint_whose_line_window_holds_it()
    {
        var (s22, d22) = Sprint("Sprint 22", new DateOnly(2026, 11, 23), new DateOnly(2026, 12, 11), ReleasePhase.Releasing);
        var (s23, d23) = Sprint("Sprint 23", new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 18), ReleasePhase.Test);
        var tags = new[]
        {
            Tag("v2.6.0", 11, 9), Tag("v2.6.3", 11, 24), Tag("v2.6.5", 12, 2), Tag("v2.6.6", 12, 4), Tag("v2.7.0", 11, 30), Tag("v2.7.1", 12, 9), Tag("v2.8.0", 12, 14),
            Tag("v2.5.4", 12, 20),
        };
        var versions = new[] { new SprintVersion(d22, new VersionLine(2, 7), tags[4], false), new SprintVersion(d23, new VersionLine(2, 8), tags[6], false) };

        var sections = ReleaseGroups.Build([s22, s23], versions, tags, ["Prod"], VersionDeployments.None, _versioning, deploymentsRead: true);

        // v2.6.3 is in v2.7's window (after v2.6.0, up to v2.7.0); v2.6.5 and v2.6.6 in v2.8's (after v2.7.0, up to v2.8.0),
        // newest first. v2.7.1 stays on its own line (Sprint 22 is shown), and v2.5.4, after v2.8.0, is in v2.9's (not shown).
        await Assert.That(sections[0].Hotfixes.Select(e => e.Key)).IsEquivalentTo(["v2.6.3"], CollectionOrdering.Matching);
        await Assert.That(sections[1].Hotfixes.Select(e => e.Key)).IsEquivalentTo(["v2.6.6", "v2.6.5"], CollectionOrdering.Matching);
        await Assert.That(sections[1].Hotfixes[0].OlderLine).IsEqualTo(new VersionLine(2, 6));
        // With the deployments read (and no coverage given: the rules alone) and nothing attempted, no run went out from them.
        await Assert.That(sections[1].Hotfixes.All(e => e.RunNews == RunNews.Never)).IsTrue();
        await Assert.That(ReleaseGroups.Build([s22, s23], versions, tags, ["Prod"], VersionDeployments.None, _versioning).SelectMany(s => s.Hotfixes).Any(e => e.RunNews != RunNews.Ran)).IsFalse();

        // Once Sprint 21 (line 2.6) is shown too, its patches are on its own line again.
        var (s21, d21) = Sprint("Sprint 21", new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 27), ReleasePhase.Ended);
        var withLine = ReleaseGroups.Build([s21, s22, s23], [new SprintVersion(d21, new VersionLine(2, 6), tags[0], false), .. versions], tags, [], VersionDeployments.None, _versioning);
        await Assert.That(withLine.SelectMany(s => s.Hotfixes)).IsEmpty();
        await Assert.That(withLine[0].Entries.Select(e => e.Key)).IsEquivalentTo(["v2.6.6", "v2.6.5", "v2.6.3", "v2.6.0", "next:2.6.7"], CollectionOrdering.Matching);
        await Assert.That(ReleaseGroups.DatesLine(withLine[0])).StartsWith("ended Fri 27 Nov · w48 · ");
    }

    [Test]
    public async Task A_slipped_release_says_it_has_not_reached_production()
    {
        var (sprint, dates) = Sprint("Sprint 23", new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 18), ReleasePhase.NotOnProduction);
        var tags = new[] { Tag("v2.8.0", 12, 14) };
        var production = new ProductionAttempts(["Prod"], [], []);

        var section = ReleaseGroups.Build([sprint], [new SprintVersion(dates, new VersionLine(2, 8), tags[0], false)], tags, [], VersionDeployments.None, _versioning, production: production).Single();

        await Assert.That(ReleaseGroups.Title(section, _versioning)).IsEqualTo("Sprint 23 · not on production yet · v2.8");
        await Assert.That(section.Note).IsEqualTo(
            "v2.8 has not reached Prod: no deployment of v2.8.0 or a later version succeeded there in the runs read, though it was expected Mon 21 Dec · w52. It stays here until one does.");
        await Assert.That(ReleaseGroups.NoteOf(sprint with { Phase = ReleasePhase.Releasing }, section.Version, _versioning, production)).IsNull();
    }

    [Test]
    public async Task The_timeline_runs_from_the_start_to_the_expected_Prod_day_with_its_parts_marks_and_today()
    {
        var sprint = new Sprint(Guid.NewGuid(), "Sprint 23", @"Sample\Sprint 23", null, null);
        var dates = new SprintDates(sprint, new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 18), new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 21));

        var days = ReleaseGroups.Timeline(dates, new DateOnly(2026, 12, 16));

        await Assert.That(days.Count).IsEqualTo(22);
        await Assert.That(days.Count(d => d.Part == TimelinePart.Development)).IsEqualTo(14);
        await Assert.That(days.Count(d => d.Part == TimelinePart.Test)).IsEqualTo(5);
        await Assert.That(days.Count(d => d.Part == TimelinePart.Release)).IsEqualTo(3);
        await Assert.That(days.Where(d => d.IsMark).Select(d => d.Day.Day)).IsEquivalentTo([30, 14, 18, 21], CollectionOrdering.Matching);
        await Assert.That(days.Single(d => d.IsToday).ToolTip).IsEqualTo("Wed 16 Dec · w51: today");
        await Assert.That(days.Single(d => d.Day.Day == 14).ToolTip).IsEqualTo("Mon 14 Dec · w51: freeze");
        // A today outside the sprint's days marks none.
        await Assert.That(ReleaseGroups.Timeline(dates, new DateOnly(2027, 1, 5)).Any(d => d.IsToday)).IsFalse();
    }

    [Test]
    public async Task Days_carry_their_ISO_week()
    {
        await Assert.That(ReleaseGroups.DayWithWeek(new DateOnly(2026, 12, 28))).IsEqualTo("Mon 28 Dec · w53");
        await Assert.That(ReleaseGroups.DayWithWeek(new DateOnly(2027, 1, 4))).IsEqualTo("Mon 4 Jan · w1");
        await Assert.That(ReleaseGroups.DayWithWeek(new DateOnly(2026, 1, 1))).IsEqualTo("Thu 1 Jan · w1");
    }

    private static (ReleaseSprint Sprint, SprintDates Dates) Sprint(string name, DateOnly start, DateOnly finish, ReleasePhase phase)
    {
        var sprint = new Sprint(Guid.NewGuid(), name, $@"Sample\{name}", new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), new DateTimeOffset(finish.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
        var dates = new SprintDates(sprint, start, finish, finish.AddDays(-4), finish.AddDays(3));
        var days = phase is ReleasePhase.Ended or ReleasePhase.Planned or ReleasePhase.NotOnProduction ? (int?)null : 3;
        return (new ReleaseSprint(dates, phase, days, IsOpened: false), dates);
    }

    [Test]
    public async Task A_hotfix_tagged_on_a_freeze_day_goes_where_that_versions_ports_are_checked()
    {
        // Sprint 23 (v2.8, tagged Mon 14 Dec 08:00) and Sprint 24 (v2.9 expected, from Mon 14 Dec) both hold the 14th.
        var (s23, d23) = Sprint("Sprint 23", new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 18), ReleasePhase.Test);
        var (s24, d24) = Sprint("Sprint 24", new DateOnly(2026, 12, 14), new DateOnly(2027, 1, 1), ReleasePhase.Development);
        var early = TagAt("v2.6.7", new DateTimeOffset(2026, 12, 14, 7, 30, 0, TimeSpan.Zero));
        var late = TagAt("v2.6.8", new DateTimeOffset(2026, 12, 14, 23, 30, 0, TimeSpan.Zero));
        var tags = new[] { Tag("v2.6.0", 11, 9), Tag("v2.7.0", 11, 30), Tag("v2.8.0", 12, 14), early, late };
        var versions = new[] { new SprintVersion(d23, new VersionLine(2, 8), tags[2], false), new SprintVersion(d24, new VersionLine(2, 9), null, true) };
        var now = new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);

        var sections = ReleaseGroups.Build([s23, s24], versions, tags, [], VersionDeployments.None, _versioning, now: now);

        // 07:30, before v2.8.0 was tagged: in v2.8.0's window (its ports check reads it), so under Sprint 23. 23:30, after:
        // in main's window, under Sprint 24. Before, both went under the later-starting Sprint 24.
        await Assert.That(sections[0].Hotfixes.Select(e => e.Key)).IsEquivalentTo(["v2.6.7"], CollectionOrdering.Matching);
        await Assert.That(sections[1].Hotfixes.Select(e => e.Key)).IsEquivalentTo(["v2.6.8"], CollectionOrdering.Matching);
        await Assert.That(VersionRanges.EarlierWindow(VersionRanges.Of(new VersionNumber(2, 8, 0), tags)!, tags, now).Patches.Select(t => t.Name))
            .IsEquivalentTo(["v2.6.7"], CollectionOrdering.Matching);
    }

    private static VersionTag TagAt(string name, DateTimeOffset at) => Tag(name, 1, 1) with { Date = at };

    private static VersionTag Tag(string name, int month, int day)
    {
        var version = VersionNames.TryParseTag(_versioning.Tag, name)!.Value;
        var id = name.Replace(".", string.Empty, StringComparison.Ordinal).PadRight(40, '0')[..40];
        return new VersionTag(name, version, id, id, IsAnnotated: false, new DateTimeOffset(2026, month, day, 8, 0, 0, TimeSpan.Zero));
    }
}
