using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Tests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.Phone.Tests.Team;

/// <summary>The phone's calendar over the releases: what goes where on a row, the dates and the tables of a tap.</summary>
public sealed class CalendarTests
{
    private const double Gap = 8;

    // Widths of the calendar on phones of 320, 360, 412 and 800 (on its side), and texts of the normal and the largest size.
    private static readonly double[] _widths = [288, 328, 380, 600, 768];

    [Test]
    public async Task A_line_with_room_has_everything_on_it()
    {
        var line = CalendarFit.Line(380, Gap, 28, 40, 60, 70, 90);

        await Assert.That(line.Lines).IsEqualTo(1);
        await Assert.That((line.Name.X, line.Version!.X, line.Parts!.X, line.Since!.X, line.Note!.X)).IsEqualTo((0d, 36d, 84d, 152d, 290d));
    }

    [Test]
    public async Task Since_is_left_out_first_then_the_parts_go_below_and_then_what_waits()
    {
        var withoutSince = CalendarFit.Line(250, Gap, 28, 40, 60, 70, 90);
        await Assert.That((withoutSince.Since, withoutSince.Parts!.Line, withoutSince.Note!.Line, withoutSince.Lines)).IsEqualTo(((CalendarPlace?)null, 0, 0, 1));

        var partsBelow = CalendarFit.Line(180, Gap, 28, 40, 60, 70, 90);
        await Assert.That((partsBelow.Parts!.Line, partsBelow.Note!.Line, partsBelow.Lines)).IsEqualTo((1, 0, 2));

        var noteBelow = CalendarFit.Line(150, Gap, 28, 40, 60, 70, 90);
        await Assert.That((noteBelow.Parts!.Line, noteBelow.Note!.Line, noteBelow.Lines)).IsEqualTo((0, 1, 2));

        var both = CalendarFit.Line(100, Gap, 28, 40, 60, 70, 90);
        await Assert.That((both.Parts!.Line, both.Note!.Line, both.Lines)).IsEqualTo((1, 2, 3));
    }

    [Test]
    public async Task Names_are_only_cut_short_and_what_waits_is_never_left_out()
    {
        var line = CalendarFit.Line(200, Gap, 190, 180, 0, 70, 400);

        await Assert.That((line.Name.Width, line.Version!.Width)).IsEqualTo((96d, 96d));
        await Assert.That((line.Note!.X, line.Note.Width, line.Note.Line)).IsEqualTo((0d, 200d, 1));

        // The shorter of the two keeps its width.
        var one = CalendarFit.Line(200, Gap, 30, 400, 0, 0, 0);
        await Assert.That((one.Name.Width, one.Version!.Width)).IsEqualTo((30d, 162d));
    }

    [Test]
    public async Task Nothing_overlaps_or_leaves_the_width_on_any_phone_at_any_text_size()
    {
        var failed = new List<string>();
        foreach (var width in _widths)
        {
            foreach (var scale in new[] { 1d, 1.3, 2 })
            {
                foreach (var (name, version, parts, since, note) in new[]
                {
                    (28d, 40d, 90d, 75d, 0d), (28d, 40d, 0d, 75d, 90d), (60d, 140d, 110d, 90d, 130d), (150d, 220d, 90d, 75d, 200d), (30d, 0d, 70d, 0d, 0d),
                })
                {
                    var line = CalendarFit.Line(width, Gap, name * scale, version * scale, parts * scale, since * scale, note * scale);
                    var placed = new[] { line.Name, line.Version, line.Parts, line.Since, line.Note }.OfType<CalendarPlace>().ToList();
                    var told = $"{width} x{scale} {name},{version},{parts},{since},{note}";
                    if (version > 0 != line.Version is not null || parts > 0 != line.Parts is not null || note > 0 != line.Note is not null)
                    {
                        failed.Add($"left out: {told}");
                    }

                    if (placed.Any(p => p.X < 0 || p.Width <= 0 || p.X + p.Width > width + 0.001 || p.Line >= line.Lines))
                    {
                        failed.Add($"outside: {told}");
                    }

                    if (placed.GroupBy(p => p.Line).Any(g => g.OrderBy(p => p.X).Zip(g.OrderBy(p => p.X).Skip(1)).Any(x => x.First.X + x.First.Width > x.Second.X)))
                    {
                        failed.Add($"overlap: {told}");
                    }
                }
            }
        }

        await Assert.That(failed).IsEmpty();
    }

    [Test]
    public async Task Dates_are_left_out_by_an_even_step_and_the_last_ends_inside()
    {
        double[] mondays = [0, 50, 100, 150, 200, 250, 300];

        var all = CalendarFit.Dates(mondays, [.. mondays.Select(_ => 40d)], 360, Gap);
        await Assert.That(all.Select(d => d.Week)).IsEquivalentTo([0, 1, 2, 3, 4, 5, 6], CollectionOrdering.Matching);

        var second = CalendarFit.Dates(mondays, [.. mondays.Select(_ => 60d)], 360, Gap);
        await Assert.That(second.Select(d => d.Week)).IsEquivalentTo([0, 2, 4, 6], CollectionOrdering.Matching);

        var third = CalendarFit.Dates(mondays, [.. mondays.Select(_ => 100d)], 360, Gap);
        await Assert.That(third.Select(d => d.Week)).IsEquivalentTo([0, 3, 6], CollectionOrdering.Matching);
        await Assert.That(third[^1].X).IsEqualTo(260d);
        await Assert.That(CalendarFit.Dates([], [], 360, Gap)).IsEmpty();
    }

    [Test]
    public async Task A_row_says_the_version_and_in_short_words_what_is_more_to_know()
    {
        await Assert.That(CalendarTables.Words(Alike("v2.7.3"))).IsEqualTo(("v2.7.3", (string?)null));
        await Assert.That(CalendarTables.Words(Alike("v2.7.3", "API"))).IsEqualTo(("v2.7.3", "API only"));
        await Assert.That(CalendarTables.Words(Alike("main", "API", "Web"))).IsEqualTo(("main", "2 parts only"));
        await Assert.That(CalendarTables.Words(Apart(Run("api", "v2.7.0"), Run("web", "v2.7.1")))).IsEqualTo(((string?)null, "different versions"));
        await Assert.That(CalendarTables.Words(Apart(Run("api", "v2.7.0"), Run("web", "v2.7.0", "API")))).IsEqualTo(("v2.7.0", "parts differ"));
        await Assert.That(CalendarTables.Words(Apart(new CalendarRun("api", "main", "main @ aaa", []), new CalendarRun("web", "main", "main @ bbb", []))))
            .IsEqualTo(("main", "different builds"));
        await Assert.That(CalendarTables.Words(new RunningUnknown())).IsEqualTo(((string?)null, "not known"));
    }

    [Test]
    public async Task A_sprints_table_has_its_parts_with_dates_and_weeks_and_then_its_days()
    {
        var table = CalendarTables.Of(SevenWeeks());

        await Assert.That((table.Title, table.Subtitle, table.Lead)).IsEqualTo(("v2.8", "Sprint 24", (string?)null));
        await Assert.That(table.Rows.Select(r => (r.Name, r.Dates, r.Right, r.IsNow))).IsEquivalentTo(
            [("Development", "30 Nov to 3 Jan", "w49–53", true), ("Test", "4 to 15 Jan", "w1–2", false), ("Release", "16 to 18 Jan", "w2–3", false)],
            CollectionOrdering.Matching);
        await Assert.That(table.Facts.Select(f => (f.Name, f.Value, f.Right))).IsEquivalentTo(
            [("Code freeze", "Mon 4 Jan", "w1"), ("Prod expected", "Mon 18 Jan", "w3"), ("v2.8.0 tagged", "Thu 10 Dec", "w50")], CollectionOrdering.Matching);
        await Assert.That(table.Rows[0].Said).IsEqualTo("Development, 30 Nov to 3 Jan, weeks 49 to 53, now");
        await Assert.That(table.Facts[0].Said).IsEqualTo("Code freeze, Mon 4 Jan, week 1");
    }

    [Test]
    public async Task A_sprint_without_a_rhythm_has_its_days_and_the_days_left()
    {
        var sprint = new CalendarSprint(null, "Iteration 7", [Part(CalendarPhase.Running, "2026-12-07", "2026-12-18", true)], null, [], "said") { DaysLeft = "5 days left" };

        var table = CalendarTables.Of(sprint);

        await Assert.That((table.Title, table.Subtitle, table.Facts.Count)).IsEqualTo(("Iteration 7", (string?)null, 0));
        var row = table.Rows.Single();
        await Assert.That((row.Name, row.Dates, row.Right, row.Under)).IsEqualTo(("Sprint", "7 to 18 Dec", "w50–51", "5 days left"));
    }

    [Test]
    public async Task An_environments_table_has_the_newest_first_and_what_failed()
    {
        var table = CalendarTables.Of(Environment(), "Environment.Orange");

        await Assert.That((table.Title, table.Lead)).IsEqualTo(("Test", (string?)null));
        await Assert.That(table.Rows.Select(r => (r.Name, r.Dates, r.Right, r.Under, r.Colour))).IsEquivalentTo(
            new (string, string, string, string?, string)[]
            {
                ("main @ 4c1d9e2", "since 9 Dec", "now", "Only API and Web", "Status.Neutral.Foreground"),
                ("v2.7.2", "2 to 9 Dec", string.Empty, null, "Environment.Orange.Foreground"),
                ("v2.7.1", "until 2 Dec", string.Empty, null, "Environment.Orange.Foreground"),
            },
            CollectionOrdering.Matching);
        await Assert.That(table.Facts.Single().Name).IsEqualTo("v2.8.0 failed on web");
        await Assert.That(table.Rows[0].Said).IsEqualTo("main @ 4c1d9e2, Only API and Web, since 9 Dec, now");
    }

    [Test]
    public async Task A_table_of_what_is_not_known_says_so_and_one_that_differs_names_each()
    {
        var unknown = CalendarTables.Of(new CalendarEnvironment("Prod", new RunningUnknown(), [], [], null, null, "said"), "Environment.Green");
        await Assert.That((unknown.Lead, unknown.Rows.Count)).IsEqualTo(("What runs there now is not known.", 0));

        var apart = Span(Apart(Run("api", "v2.7.0"), Run("web", "v2.7.1", "API")), "2026-12-03", "2026-12-14", isNow: true, isSinceKnown: false);
        var row = CalendarTables.Of(new CalendarEnvironment("Prod", apart.Running, [apart], [], null, null, "said"), "Environment.Green").Rows.Single();
        await Assert.That((row.Name, row.Dates, row.Under)).IsEqualTo(("Different versions", "at least from 3 Dec", "api: v2.7.0\nweb: v2.7.1, only API"));
    }

    [Test]
    public async Task A_tap_opens_a_table_again_closes_it_and_another_row_takes_its_place()
    {
        var calendar = Calendar(SevenWeeks(), Environment());
        var choice = new CalendarChoice();
        string Colour(int _) => "Environment.Orange";

        await Assert.That(choice.TableOf(calendar, Colour)).IsNull();
        choice.Tap(SprintRowKey.Of(calendar.Sprints[0]));
        await Assert.That(choice.TableOf(calendar, Colour)!.Title).IsEqualTo("v2.8");
        choice.Tap(new EnvironmentRowKey("Test"));
        await Assert.That(choice.TableOf(calendar, Colour)!.Title).IsEqualTo("Test");

        // A read that says the same leaves it; the row gone closes it, and it stays closed when the row is back.
        await Assert.That(choice.TableOf(Calendar(SevenWeeks(), Environment()), Colour)!.Title).IsEqualTo("Test");
        await Assert.That(choice.TableOf(Calendar(SevenWeeks(), null), Colour)).IsNull();
        await Assert.That(choice.Open).IsNull();
        choice.Tap(new EnvironmentRowKey("Test"));
        choice.Tap(new EnvironmentRowKey("Test"));
        await Assert.That(choice.Open).IsNull();
        choice.Tap(new EnvironmentRowKey("Test"));
        choice.Close();
        await Assert.That(choice.TableOf(calendar, Colour)).IsNull();
    }

    [Test]
    [Arguments("five-environments", "payments-gateway", 5)]
    [Arguments("other-team", "ledger-service", 0)]
    public async Task Another_teams_calendar_has_a_table_for_every_row(string set, string repository, int environments)
    {
        using var phone = new InventedPhone(fixtures: set, network: inner => new FailingNetwork(inner)
        {
            // Neither set has version tags of its own.
            Answer = request => request.RequestUri!.AbsolutePath.Split('/')[^1] switch
            {
                "refs" => Answered($$"""{"value":[{"name":"refs/tags/v1.0.0","objectId":"{{new string('a', 40)}}"}]}"""),
                "commitsbatch" => Answered($$"""{"value":[{"commitId":"{{new string('a', 40)}}","committer":{"date":"2026-12-10T08:00:00Z"} }]}"""),
                _ => null,
            },
        });
        // Read as deploying from tags: from branches, as the set does, Releases has no environments.
        var text = TeamPagesTests.TextOf(set).Replace("\"branch\"", "\"tag\"", StringComparison.Ordinal);
        await Assert.That(ProfileReader.TryRead(text, set, out var profile, out _)).IsTrue();
        phone.Session.Use(profile!.ConnectionProfile with { Versioning = new(repository, "v{major}.{minor}.{patch}") });
        var releases = phone.Session.Team!.Releases!;
        await releases.OpenAsync();

        var calendar = releases.Calendar!;
        await Assert.That(calendar.Environments.Count).IsEqualTo(environments);
        await Assert.That(calendar.Environments.Select(e => CalendarTables.Of(e, "Environment.Orange")).All(t => t.Rows.Count > 0 || t.Lead is not null)).IsTrue();
        await Assert.That(calendar.Sprints.Select(CalendarTables.Of).All(t => t.Rows.Count > 0 && t.Rows.All(r => r.Dates.Length > 0))).IsTrue();
    }

    private static HttpResponseMessage Answered(string json) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };

    private static DateOnly Day(string value) => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static CalendarRun Run(string app, string name, params string[] parts) => new(app, name, name, parts);

    private static RunningAlike Alike(string name, params string[] parts) => new(Run("api", name, parts));

    private static RunningApart Apart(params CalendarRun[] apps) => new(apps);

    private static CalendarPart Part(CalendarPhase phase, string first, string last, bool isNow) =>
        new(phase, 0, 1, isNow, [], "tip") { First = Day(first), Last = Day(last) };

    private static CalendarSprint SevenWeeks() => new(
        "v2.8", "Sprint 24",
        [
            Part(CalendarPhase.Development, "2026-11-30", "2027-01-03", true),
            Part(CalendarPhase.Test, "2027-01-04", "2027-01-15", false),
            Part(CalendarPhase.Release, "2027-01-16", "2027-01-18", false),
        ],
        35, [new CalendarTag(10, "tip") { Name = "v2.8.0", Day = Day("2026-12-10") }], "said")
    {
        FreezeDay = Day("2027-01-04"),
        ProdDay = Day("2027-01-18"),
    };

    private static CalendarSpan Span(CalendarRunning running, string from, string until, bool isNow = false, bool isVersion = true, bool isSinceKnown = true) =>
        new(0, 1, running, isNow, isVersion, "tip") { Since = Day(from), Until = Day(until), IsSinceKnown = isSinceKnown };

    private static CalendarEnvironment Environment()
    {
        var main = new RunningAlike(new CalendarRun("api", "main", "main @ 4c1d9e2", ["API", "Web"]));
        IReadOnlyList<CalendarSpan> spans =
        [
            Span(Alike("v2.7.1"), "2026-11-20", "2026-12-02", isSinceKnown: false),
            Span(Alike("v2.7.2"), "2026-12-02", "2026-12-09"),
            Span(main, "2026-12-09", "2026-12-14", isNow: true, isVersion: false),
        ];
        return new CalendarEnvironment("Test", main, spans, [new CalendarMark(5, StatusKind.Failed, "v2.8.0 failed on web", "5 Dec 10:00")], "since 9 Dec", null, "said");
    }

    private static ReleaseCalendar Calendar(CalendarSprint sprint, CalendarEnvironment? environment) =>
        new(Day("2026-11-30"), 50, 23, "today", [sprint], environment is null ? [] : [environment]);
}
