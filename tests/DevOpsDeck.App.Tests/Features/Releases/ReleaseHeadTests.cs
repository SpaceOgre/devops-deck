using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Releases;

/// <summary>The words over the calendar (<see cref="ReleaseHead"/>) and the fold of the head.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ReleaseHeadTests
{
    private static readonly VersioningSettings _versioning = new("orders-api", Sample.Pattern);

    [Test]
    public async Task The_next_freeze_comes_first_with_the_version_in_test_under_it()
    {
        var head = ReleaseHead.Of(
            [
                Section("Sprint 23", ReleasePhase.Test, "2026-12-14", "2026-12-21", "v2.8.0", cells: [new("Test", ReleaseCellState.Succeeded)]),
                Section("Sprint 24", ReleasePhase.Development, "2026-12-28", "2027-01-04", line: 9),
            ],
            _versioning,
            Sample.Day("2026-12-14"), Production, marksProduction: true);

        await Assert.That(head).IsEqualTo(new ReleaseHead(
            "v2.9", "code freeze in 14 days", "Mon 28 Dec · w53", "v2.8.0 is in test. Prod expected in 7 days, Mon 21 Dec · w52"));
    }

    [Test]
    public async Task Without_a_freeze_ahead_the_expected_Prod_day_is_told()
    {
        var head = ReleaseHead.Of([Section("Sprint 23", ReleasePhase.Releasing, "2026-12-07", "2026-12-15", "v2.8.0")], _versioning, Sample.Day("2026-12-14"), Production, marksProduction: true);

        await Assert.That(head).IsEqualTo(new ReleaseHead("v2.8.0", "Prod expected tomorrow", "Tue 15 Dec · w51", null));
    }

    [Test]
    public async Task Without_a_rhythm_the_running_sprint_and_its_days_left_are_told()
    {
        var section = Section("Sprint 23", ReleasePhase.Running, "2026-12-14", "2026-12-21", "v2.8.0", rhythm: false, daysLeft: 5);

        var head = ReleaseHead.Of([section], _versioning, Sample.Day("2026-12-14"), Production, marksProduction: true);

        await Assert.That(head).IsEqualTo(new ReleaseHead("v2.8.0", "5 days left", "last day Fri 18 Dec · w51", null));
    }

    [Test]
    public async Task With_nothing_ahead_the_newest_sprint_is_named_and_without_sprints_there_is_no_head()
    {
        var head = ReleaseHead.Of([Section("Sprint 22", ReleasePhase.Ended, "2026-11-30", "2026-12-07", "v2.7.0")], _versioning, Sample.Day("2026-12-14"), Production, marksProduction: true);

        await Assert.That(head).IsEqualTo(new ReleaseHead("v2.7.0", "ended", null, null));
        await Assert.That(ReleaseHead.Of([], _versioning, Sample.Day("2026-12-14"), Production, marksProduction: true)).IsNull();
    }

    [Test]
    public async Task A_version_already_on_production_is_not_expected_there_nor_in_test()
    {
        var onProd = Section("Sprint 23", ReleasePhase.Test, "2026-12-14", "2026-12-21", "v2.8.0", cells: [new("Test", ReleaseCellState.Succeeded), new("Prod", ReleaseCellState.Succeeded)]);

        var under = ReleaseHead.Of([onProd, Section("Sprint 24", ReleasePhase.Development, "2026-12-28", "2027-01-04", line: 9)], _versioning, Sample.Day("2026-12-14"), Production, marksProduction: true);
        var alone = ReleaseHead.Of([onProd], _versioning, Sample.Day("2026-12-14"), Production, marksProduction: true);

        await Assert.That(under!.Then).IsEqualTo("Sprint 23 is in its test phase.");
        await Assert.That(alone!.Event).DoesNotContain("Prod expected");
    }

    [Test]
    public async Task A_version_not_tagged_yet_is_not_said_to_be_in_test()
    {
        var head = ReleaseHead.Of(
            [Section("Sprint 23", ReleasePhase.Test, "2026-12-14", "2026-12-21"), Section("Sprint 24", ReleasePhase.Development, "2026-12-28", "2027-01-04", line: 9)],
            _versioning,
            Sample.Day("2026-12-14"), Production, marksProduction: true);

        await Assert.That(head!.Then).IsEqualTo("Sprint 23 is in its test phase. Prod expected in 7 days, Mon 21 Dec · w52");
    }

    [Test]
    [Arguments(ReleaseCellState.Succeeded, ReleaseCellState.NotRun, "v2.8.0 is in test.")]
    [Arguments(ReleaseCellState.Skipped, ReleaseCellState.NotRun, "v2.8.0 is in test.")]
    [Arguments(ReleaseCellState.Waiting, ReleaseCellState.Queued, "v2.8.0 is on its way to test.")]
    [Arguments(ReleaseCellState.Queued, ReleaseCellState.NotRun, "v2.8.0 is on its way to test.")]
    [Arguments(ReleaseCellState.Running, ReleaseCellState.NotRun, "v2.8.0 is on its way to test.")]
    [Arguments(ReleaseCellState.NotRun, ReleaseCellState.NotRun, "Sprint 23 is in its test phase.")]
    [Arguments(ReleaseCellState.Failed, ReleaseCellState.Waiting, "Sprint 23 is in its test phase.")]
    public async Task A_version_is_in_test_only_where_a_test_environment_has_it(ReleaseCellState test, ReleaseCellState prod, string expected)
    {
        var then = Then(ReleasePhase.Test, marksProduction: true, ("Test", test), ("Prod", prod));

        await Assert.That(then).IsEqualTo($"{expected} Prod expected in 7 days, Mon 21 Dec · w52");
    }

    [Test]
    [Arguments(ReleasePhase.Test, "Sprint 23 is in its test phase.")]
    [Arguments(ReleasePhase.Releasing, "Sprint 23 is releasing.")]
    public async Task Without_a_production_environment_in_the_profile_only_the_sprint_is_told(ReleasePhase phase, string expected)
    {
        var then = Then(phase, marksProduction: false, ("Test", ReleaseCellState.Succeeded));

        await Assert.That(then).StartsWith(expected);
    }

    [Test]
    [Arguments(ReleaseCellState.Succeeded, "v2.8.0 is releasing.")]
    [Arguments(ReleaseCellState.Waiting, "v2.8.0 is releasing.")]
    [Arguments(ReleaseCellState.NotRun, "Sprint 23 is releasing.")]
    public async Task A_version_is_releasing_only_once_it_is_somewhere_or_on_its_way(ReleaseCellState test, string expected)
    {
        var then = Then(ReleasePhase.Releasing, marksProduction: true, ("Test", test), ("Prod", ReleaseCellState.NotRun));

        await Assert.That(then).StartsWith(expected);
    }

    [Test]
    public async Task The_fold_is_kept_and_opening_a_sprint_changes_neither_words_nor_calendar()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = new ReleasesViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        var head = page.Board.Head;
        var (words, calendar) = (head.Words, head.Calendar);

        await Assert.That((words!.Version, words.Event)).IsEqualTo(("v2.9.0", "code freeze in 14 days"));
        await Assert.That(calendar!.Sprints.Count).IsEqualTo(3);
        await Assert.That(head.IsFolded).IsFalse();

        page.Board.ShowEarlierCommand.Execute(null);
        await Assert.That((head.Words, head.Calendar!.Said)).IsEqualTo((words, calendar.Said));
        // The sprint opened is not drawn: its dates are on its group.
        await Assert.That(page.Board.Groups.Select(g => g.ShowsDates)).IsEquivalentTo([true, false, false, false]);

        head.ToggleFoldCommand.Execute(null);
        await Assert.That(test.Services.Settings.Current.Releases!.HeadFolded).IsTrue();
        await Assert.That(page.Board.Groups.All(g => g.ShowsDates)).IsTrue();
    }

    private static bool Production(string environment) => environment == "Prod";

    // The line under the words, of Sprint 23's v2.8.0 with these cells.
    private static string? Then(ReleasePhase phase, bool marksProduction, params (string Environment, ReleaseCellState State)[] cells) =>
        ReleaseHead.Of(
            [
                Section("Sprint 23", phase, "2026-12-14", "2026-12-21", "v2.8.0", cells: [.. cells.Select(c => new EnvironmentLine(c.Environment, c.State))]),
                Section("Sprint 24", ReleasePhase.Development, "2026-12-28", "2027-01-04", line: 9),
            ],
            _versioning,
            Sample.Day("2026-12-14"),
            Production,
            marksProduction)!.Then;

    private static ReleaseSection Section(
        string name, ReleasePhase phase, string freeze, string prod, string? tag = null, bool rhythm = true, int? daysLeft = null, int line = 8,
        IReadOnlyList<EnvironmentLine>? cells = null)
    {
        var dates = new SprintDates(
            Sample.Sprint(name, "2026-11-30", "2026-12-18"), Sample.Day("2026-11-30"), Sample.Day("2026-12-18"), Sample.Day(freeze), Sample.Day(prod), rhythm);
        IReadOnlyList<ReleaseEntry> entries = tag is null ? [] : [new ReleaseEntry(Sample.Tag(tag, "2026-12-14"), cells ?? [], null)];
        return new ReleaseSection(new ReleaseSprint(dates, phase, daysLeft, false), new SprintVersion(dates, new VersionLine(2, line), null, false), entries, []);
    }
}
