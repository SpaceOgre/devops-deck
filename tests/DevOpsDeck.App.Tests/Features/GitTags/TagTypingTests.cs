using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.GitTags;

public sealed class TagTypingTests
{
    private static readonly DateTimeOffset _now = new(2026, 7, 20, 12, 0, 0, TimeSpan.Zero);

    private static readonly TagStarts _nothing = new TagStarts.Looked(null, [], false);

    private static IReadOnlyList<DateTimeOffset?> Ago(params double?[] days) => [.. days.Select(d => d is { } ago ? _now.AddDays(-ago) : (DateTimeOffset?)null)];

    private static string? Why(TagStarts? starts, bool areAllTagsRead = true, IReadOnlyList<DateTimeOffset?>? made = null) =>
        TagTyping.WhyNotShown(starts, areAllTagsRead, made ?? Ago(2, 40, 90), _now);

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
        await Assert.That(Why(new TagStarts.Unread("v1", "No answer."))).IsEqualTo("what earlier tags started could not be read");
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
    public async Task A_tag_without_a_known_date_does_not()
    {
        foreach (var made in new[] { Ago(null, 2, 3), Ago(2, 3, null), Ago(null, null, null), Ago(-2, 3, 4) })
        {
            await Assert.That(Why(_nothing, made: made)).IsEqualTo("when the earlier tags were made is not known");
        }
    }

    [Test]
    public async Task Any_run_that_was_started_does_not()
    {
        var run = new Build(1, "1", default, default, null, null, null, null, null, default, null, null, null, null);
        foreach (var starts in new TagStarts[]
        {
            // One that deploys, one that does not, and one that somebody started by hand, which leaves no runs to show.
            new TagStarts.Looked("v1", [run], true) { SawRun = true },
            new TagStarts.Looked("v1", [run], false) { SawRun = true },
            new TagStarts.Looked(null, [], false) { SawRun = true },
        })
        {
            await Assert.That(Why(starts)).IsEqualTo("an earlier tag like it has a run");
        }
    }
}
