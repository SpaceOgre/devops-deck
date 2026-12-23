using DevOpsDeck.App.Shared.Design.LogText;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>
/// <see cref="LogParser"/>, <see cref="LogOutline"/> and <see cref="LogSearch"/>: how a job log's lines are read (times,
/// prefixes, ANSI codes, groups), folded and searched.
/// </summary>
public class LogParserTests
{
    private static LogDocument Parse(params string[] lines) => LogParser.Parse("test", lines, zone: TimeZoneInfo.Utc);

    [Test]
    public async Task A_time_becomes_a_compact_time_and_leaves_the_text()
    {
        var log = Parse("2026-12-14T08:10:17.9000000Z Starting the tests", "no time on this line");

        await Assert.That(log.Lines[0].Time).IsEqualTo("08:10:17");
        await Assert.That(log.Lines[0].Text).IsEqualTo("Starting the tests");
        await Assert.That(log.Lines[1].Time).IsNull();
        await Assert.That(log.Lines[1].Text).IsEqualTo("no time on this line");
        await Assert.That(log.HasTimes).IsTrue();
    }

    [Test]
    public async Task A_time_is_shown_in_the_zone_given()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Plus2", TimeSpan.FromHours(2), "Plus2", "Plus2");

        var log = LogParser.Parse("test", ["2026-12-14T08:10:17.9000000Z x"], zone: zone);

        await Assert.That(log.Lines[0].Time).IsEqualTo("10:10:17");
    }

    [Test]
    [Arguments("##[error]Process exited with code 1.", LogLineKind.Error, "Process exited with code 1.")]
    [Arguments("##[warning]Slow test.", LogLineKind.Warning, "Slow test.")]
    [Arguments("##[section]Starting: Build", LogLineKind.Section, "Starting: Build")]
    [Arguments("##[command]/usr/bin/dotnet build", LogLineKind.Command, "/usr/bin/dotnet build")]
    [Arguments("##[debug]Evaluating condition", LogLineKind.Debug, "Evaluating condition")]
    [Arguments("plain output", LogLineKind.Plain, "plain output")]
    [Arguments("text ##[error]not at the start", LogLineKind.Plain, "text ##[error]not at the start")]
    public async Task A_prefix_sets_the_kind_and_is_taken_off(string line, LogLineKind kind, string text)
    {
        var log = Parse("2026-12-14T08:10:17.9000000Z " + line);

        await Assert.That(log.Lines[0].Kind).IsEqualTo(kind);
        await Assert.That(log.Lines[0].Text).IsEqualTo(text);
    }

    [Test]
    [Arguments("\u001b[32mPassed\u001b[0m Test.One", "Passed Test.One")]
    [Arguments("\u001b[1;31mFailed\u001b[m", "Failed")]
    [Arguments("\u001b[2K\u001b[1Gprogress 100%", "progress 100%")]
    [Arguments("\u001b]0;window title\u0007after", "after")]
    [Arguments("\u001b(Bplain", "plain")]
    [Arguments("tab\there", "tab    here")]
    public async Task Ansi_codes_are_stripped_and_tabs_expanded(string line, string text)
    {
        var log = Parse(line);

        await Assert.That(log.Lines[0].Text).IsEqualTo(text);
    }

    [Test]
    public async Task The_first_error_and_the_counts_are_found()
    {
        var log = Parse("a", "##[warning]w", "##[error]first", "b", "##[error]second");

        await Assert.That(log.FirstError).IsEqualTo(2);
        await Assert.That(log.ErrorCount).IsEqualTo(2);
        await Assert.That(log.WarningCount).IsEqualTo(1);
    }

    [Test]
    public async Task Numbers_start_after_the_lines_left_out()
    {
        var log = LogParser.Parse("test", ["x", "y"], firstNumber: 1001);

        await Assert.That(log.Lines.Select(l => l.Number)).IsEquivalentTo([1001L, 1002L], CollectionOrdering.Matching);
        await Assert.That(log.LeftOut).IsEqualTo(1000);
    }

    [Test]
    public async Task Groups_end_at_their_end_line_at_the_next_group_or_at_the_end()
    {
        var log = Parse("before", "##[group]One", "a", "##[endgroup]", "##[group]Two", "b", "##[group]Three", "##[warning]c");

        await Assert.That(log.Groups.Count).IsEqualTo(3);
        await Assert.That(log.Groups[0]).IsEqualTo(new LogGroup(1, 3, false));
        await Assert.That(log.Groups[1]).IsEqualTo(new LogGroup(4, 5, false));
        await Assert.That(log.Groups[2]).IsEqualTo(new LogGroup(6, 7, true, Closed: false));
        await Assert.That(log.Lines[0].Group).IsEqualTo(-1);
        await Assert.That(log.Lines[2].Group).IsEqualTo(0);
        await Assert.That(log.Lines[3].Kind).IsEqualTo(LogLineKind.EndGroup);
    }

    [Test]
    public async Task A_group_starts_folded_unless_it_holds_a_problem_or_is_still_open()
    {
        var log = Parse("##[group]Quiet", "a", "##[endgroup]", "##[group]Noisy", "##[error]e", "##[endgroup]", "##[group]Running", "b");
        var outline = new LogOutline(log);

        await Assert.That(outline.IsFolded(0)).IsTrue();
        await Assert.That(outline.IsFolded(1)).IsFalse();
        await Assert.That(outline.IsFolded(2)).IsFalse();

        // Shown: the folded group's title, the open group's title and error (its end line is hidden), the last group.
        await Assert.That(outline.Rows).IsEquivalentTo([0, 3, 4, 6, 7], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Toggle_and_reveal_open_a_folded_group()
    {
        var log = Parse("##[group]Quiet", "a", "b", "##[endgroup]", "after");
        var outline = new LogOutline(log);
        await Assert.That(outline.Rows).IsEquivalentTo([0, 4], CollectionOrdering.Matching);

        outline.Toggle(0);
        await Assert.That(outline.Rows).IsEquivalentTo([0, 1, 2, 4], CollectionOrdering.Matching);
        outline.Toggle(0);

        var row = outline.Reveal(2);
        await Assert.That(outline.IsFolded(0)).IsFalse();
        await Assert.That(row).IsEqualTo(2);
    }

    [Test]
    public async Task Folds_are_kept_by_line_number_when_the_same_log_is_read_again()
    {
        var before = new LogOutline(Parse("##[group]One", "a", "##[endgroup]"));
        before.Toggle(0);

        var after = new LogOutline(Parse("##[group]One", "a", "##[endgroup]", "##[group]Two", "b"));
        after.KeepFoldsOf(before);

        await Assert.That(after.IsFolded(0)).IsFalse();
        await Assert.That(after.IsFolded(1)).IsFalse(); // new and still open
    }

    [Test]
    public async Task Find_ignores_case_and_finds_every_match_in_order()
    {
        var log = Parse("Sofa and SOFA", "none here", "##[error]sofa");

        var matches = LogSearch.Find(log, "sofa");

        await Assert.That(matches).IsEquivalentTo([new LogMatch(0, 0, 4), new LogMatch(0, 9, 4), new LogMatch(2, 0, 4)], CollectionOrdering.Matching);
        await Assert.That(LogSearch.CountText(0, matches.Count, true)).IsEqualTo("1 of 3");
        await Assert.That(LogSearch.CountText(-1, 0, true)).IsEqualTo("No matches");
        await Assert.That(LogSearch.CountText(-1, 0, false)).IsEmpty();

        // Places and none current yet (a running job's lines arrived after a search that found none): as it always read.
        await Assert.That(LogSearch.CountText(-1, 12, true)).IsEqualTo("0 of 12");
        await Assert.That(LogSearch.CountText(-1, 10_000, true)).IsEqualTo("0 of 10000+");
        await Assert.That(LogSearch.Find(log, "")).IsEmpty();
    }

    [Test]
    public async Task Find_skips_end_lines_and_stops_at_its_cap()
    {
        var lines = Enumerable.Repeat("x x", LogSearch.MaxMatches).Append("##[endgroup]").ToArray();

        var matches = LogSearch.Find(Parse(lines), "x");

        await Assert.That(matches.Count).IsEqualTo(LogSearch.MaxMatches);
        await Assert.That(LogSearch.Find(Parse("##[group]g", "##[endgroup]"), "endgroup")).IsEmpty();
    }

    [Test]
    public async Task Copied_text_leaves_out_end_lines_and_times_unless_asked()
    {
        var log = Parse("2026-12-14T08:10:17.9000000Z ##[group]G", "2026-12-14T08:10:18.0000000Z a", "2026-12-14T08:10:18.1000000Z ##[endgroup]", "2026-12-14T08:10:18.2000000Z b");

        await Assert.That(log.AllText()).IsEqualTo("G\na\nb");
        await Assert.That(log.AllText(withTimes: true)).IsEqualTo("08:10:17 G\n08:10:18 a\n08:10:18 b");
    }

    [Test]
    public async Task Fifty_thousand_lines_parse_and_the_work_grows_linearly()
    {
        // Linear, not a wall-clock limit (which failed on a busy machine): a quarter of the lines and all of them are
        // parsed in the same run, and all of them may allocate at most Growth.AllocatedLimit times as much and take at
        // most Growth.TimeLimit times as long (linear is 4 times, quadratic 16). It catches a parser that rescans earlier
        // lines or copies the document per line.
        var all = Lines(50_000);
        var quarter = all[..12_500];

        await Assert.That(Parse(all).Lines.Count).IsEqualTo(50_000);

        var (allocated, time) = Growth.Ratios(size => Parse(size == quarter.Length ? quarter : all), quarter.Length);
        await Assert.That(allocated).IsLessThan(Growth.AllocatedLimit);
        await Assert.That(time).IsLessThan(Growth.TimeLimit);
    }

    private static string[] Lines(int count) =>
        Enumerable.Range(0, count).Select(i => $"2026-12-14T08:10:17.9000000Z \u001b[32mPassed\u001b[0m Test.Case_{i} [3 ms]").ToArray();
}
