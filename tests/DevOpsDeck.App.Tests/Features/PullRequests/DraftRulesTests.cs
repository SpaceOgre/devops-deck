using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Drafts;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>A draft's lines without a newer version read, and what is sent of a mention.</summary>
public class DraftRulesTests
{
    private static readonly DraftLines _lines = new("/src/A.cs", IsLeft: false, 40, 1, 42, 5, 7, 1, 2, "one\ntwo\nthree");

    [Test]
    public async Task The_version_it_was_written_on_is_known()
    {
        var place = DraftRules.Place(_lines, 2, null, null);
        await Assert.That(place.State).IsEqualTo(DraftLineState.Known);
        await Assert.That(place.Lines).IsEqualTo("lines 40–42");
    }

    [Test]
    [Arguments(0)]
    [Arguments(3)]
    public async Task A_version_not_read_is_never_guessed(int latest)
    {
        var place = DraftRules.Place(_lines, latest, null, null);
        await Assert.That(place.State).IsEqualTo(DraftLineState.AsWritten);
        await Assert.That(place.Lines).IsEqualTo("lines 40–42 as of iteration 2");
        await Assert.That(place.Anchor.SecondIteration).IsEqualTo(2);
    }

    [Test]
    public async Task The_original_side_is_said()
    {
        var place = DraftRules.Place(_lines with { IsLeft = true, EndLine = 40 }, 2, null, null);
        await Assert.That(place.Anchor.Side).IsEqualTo(DiffSide.Left);
        await Assert.That(place.Lines).IsEqualTo("line 40 of the original");
    }

    [Test]
    public async Task A_chosen_person_is_sent_as_a_mention()
    {
        var id = Guid.Parse("5a3c1e00-0000-4000-8000-000000000002");
        var draft = new CommentDraft
        {
            Id = Guid.NewGuid(),
            Project = "Sample Project",
            RepositoryId = Guid.NewGuid(),
            PullRequestId = 1,
            Kind = CommentDraftKind.New,
            Text = "Hi @Noor Sample, look",
            Mentions = [new DraftMention(3, id, "Noor Sample")],
            SavedAt = DateTimeOffset.UnixEpoch,
        };
        var sent = DraftRules.SentText(draft);
        await Assert.That(sent).StartsWith("Hi @<");
        await Assert.That(sent).Contains(id.ToString(), StringComparison.OrdinalIgnoreCase);
        await Assert.That(sent).EndsWith(">, look");
    }
}
