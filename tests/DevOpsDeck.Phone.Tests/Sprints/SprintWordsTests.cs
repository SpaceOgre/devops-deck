using System.Globalization;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.Phone.Sprints;

namespace DevOpsDeck.Phone.Tests.Sprints;

public sealed class SprintWordsTests
{
    private static readonly DateOnly _today = new(2026, 12, 14);

    [Test]
    [Arguments("2026-12-14", "2027-01-01", "Current sprint, 19 days left, to 1 Jan", "current, 19 days left")]
    [Arguments("2026-12-01", "2026-12-14", "Current sprint, last day", "current, last day")]
    [Arguments("2026-11-23", "2026-12-11", "Ended 11 Dec", "ended 11 Dec")]
    [Arguments("2027-01-04", "2027-01-22", "Starts 4 Jan, to 22 Jan", "starts 4 Jan")]
    [Arguments(null, null, "No dates", "no dates")]
    public async Task It_says_no_more_than_the_dates_do(string? start, string? finish, string line, string beside)
    {
        var sprint = Of("Sprint", start, finish);
        await Assert.That(SprintWords.Line(sprint, _today)).IsEqualTo(line);
        await Assert.That(SprintWords.Beside(sprint, _today)).IsEqualTo(beside);
    }

    [Test]
    public async Task First_is_the_current_one_that_began_last_then_the_next_then_the_last()
    {
        var old = Of("Old", "2026-11-02", "2026-11-20");
        var last = Of("Last", "2026-11-23", "2026-12-11");
        var one = Of("One", "2026-11-30", "2026-12-18");
        var two = Of("Two", "2026-12-14", "2027-01-01");
        var next = Of("Next", "2027-01-04", "2027-01-22");
        var later = Of("Later", "2027-01-25", "2027-02-12");
        var undated = Of("Undated", null, null);
        await Assert.That(SprintWords.First([undated, later, next, two, one, last, old], _today)).IsEqualTo(two);
        await Assert.That(SprintWords.First([undated, later, next, last, old], _today)).IsEqualTo(next);
        await Assert.That(SprintWords.First([undated, old, last], _today)).IsEqualTo(last);
        await Assert.That(SprintWords.First([undated], _today)).IsNull();
        await Assert.That(SprintWords.Coming([undated, later, next, two, old], _today).SequenceEqual([next, later, undated])).IsTrue();
        await Assert.That(SprintWords.Earlier([old, two, last, undated], _today).SequenceEqual([last, old])).IsTrue();
    }

    private static Sprint Of(string name, string? start, string? finish) =>
        new(Guid.NewGuid(), name, $"Sample Project\\{name}", Date(start), Date(finish));

    private static DateTimeOffset? Date(string? day) =>
        day is null ? null : new DateTimeOffset(DateOnly.Parse(day, CultureInfo.InvariantCulture), default, TimeSpan.Zero);
}
