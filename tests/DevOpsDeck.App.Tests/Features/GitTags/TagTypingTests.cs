using DevOpsDeck.App.Features.GitTags;

namespace DevOpsDeck.App.Tests.Features.GitTags;

public sealed class TagTypingTests
{
    private static readonly DateTimeOffset _now = new(2026, 7, 20, 12, 0, 0, TimeSpan.Zero);

    private static readonly EarlierRuns _nothing = new EarlierRuns.Quiet();

    private static IReadOnlyList<DateTimeOffset?> Ago(params double?[] days) => [.. days.Select(d => d is { } ago ? _now.AddDays(-ago) : (DateTimeOffset?)null)];

    private static string? Why(EarlierRuns? runs, bool areAllTagsRead = true, IReadOnlyList<DateTimeOffset?>? made = null, int alike = 0) =>
        TagTyping.WhyNotShown(runs, areAllTagsRead, made ?? Ago(2, 40, 90), alike, _now);

    [Test]
    public async Task Three_tags_that_started_nothing_the_newest_lately_show_it()
    {
        await Assert.That(Why(_nothing)).IsNull();
        // Only the newest has to be new, wherever it stands among the three.
        await Assert.That(Why(_nothing, made: Ago(90, 13.9, 40))).IsNull();
        // A server's clock a few minutes ahead.
        await Assert.That(Why(_nothing, made: Ago(-0.01, 40, 90))).IsNull();
    }

    [Test]
    public async Task Fewer_than_three_tags_do_not()
    {
        foreach (var made in new[] { Ago(), Ago(2), Ago(2, 40) })
        {
            await Assert.That(Why(_nothing, made: made)).IsEqualTo("there are not three earlier tags to go by");
        }
    }

    [Test]
    public async Task A_read_that_failed_or_is_not_finished_does_not()
    {
        await Assert.That(Why(null)).IsEqualTo("what earlier tags started is not read yet");
        await Assert.That(Why(new EarlierRuns.Unread("v1"))).IsEqualTo("what earlier tags started could not be read");
        await Assert.That(Why(_nothing, areAllTagsRead: false)).IsEqualTo("there are more tags than were read");
    }

    [Test]
    public async Task A_newest_tag_of_two_weeks_or_more_does_not()
    {
        foreach (var made in new[] { Ago(14, 40, 90), Ago(30, 40, 90), Ago(90, 40, 14) })
        {
            await Assert.That(Why(_nothing, made: made)).IsEqualTo("the newest earlier tag is two weeks old or more, so its runs may be gone");
        }
    }

    [Test]
    public async Task Where_tags_are_named_like_it_the_newest_of_those_has_to_be_new()
    {
        await Assert.That(Why(_nothing, made: Ago(365, 1, 2), alike: 1)).IsEqualTo("the newest tag like it is two weeks old or more, so its runs may be gone");
        await Assert.That(Why(_nothing, made: Ago(40, 2, 90), alike: 2)).IsNull();
        await Assert.That(Why(_nothing, made: Ago(40, 90, 2), alike: 2)).IsNotNull();
    }

    [Test]
    public async Task A_tag_without_a_known_date_does_not()
    {
        foreach (var made in new[] { Ago(null, 2, 3), Ago(2, 3, null), Ago(null, null, null), Ago(-2, 3, 4) })
        {
            await Assert.That(Why(_nothing, made: made)).IsEqualTo("when the earlier tags were made is not known");
        }
    }

    [Test]
    public async Task A_run_that_was_not_started_by_hand_does_not_and_the_tag_is_named()
    {
        await Assert.That(Why(new EarlierRuns.Started("v2.7.2"))).IsEqualTo("v2.7.2 has a run that was not started by hand");
    }

    [Test]
    public async Task Four_tags_that_started_nothing_show_it_too()
    {
        await Assert.That(Why(_nothing, made: Ago(40, 90, 120, 2))).IsNull();
    }
}
