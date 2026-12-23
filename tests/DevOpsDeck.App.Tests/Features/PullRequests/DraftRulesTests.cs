using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Drafts;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>Where a draft's lines are after a push, whether what was sent arrived, and what is sent of a mention.</summary>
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

    private static readonly ChangedFile _file = new("/src/A.cs", FileChangeKind.Edited, null, ChangeTrackingId: 9);

    private static FileDiff Diff(string old, string now) =>
        FileDiff.Compute(DiffText.FromString(old.Replace(' ', '\n') + "\n"), DiffText.FromString(now.Replace(' ', '\n') + "\n"));

    // Written on the lines given of iteration 2, then iteration 3 is read; each letter is a line.
    private static DraftPlace Pushed(string was, int start, int end, string now, bool left = false)
    {
        var anchor = new DiffThreadAnchor("/src/A.cs", left ? DiffSide.Left : DiffSide.Right, start, 1, end, 2, 7, 1, 2);
        return DraftRules.Place(DraftRules.Lines(anchor, left ? Diff(was, "z") : Diff("z", was)), 3, _file, left ? Diff(now, "z") : Diff("z", now));
    }

    [Test]
    [Arguments("a x b", 2, 2, "n a x b", 3, 3)]
    [Arguments("a x y b", 2, 3, "n n a x y b", 4, 5)]
    // One of the two lines is elsewhere too: the two together are still there once.
    [Arguments("a x y b x", 2, 3, "x a x y b", 3, 4)]
    public async Task Lines_that_were_there_once_and_are_there_once_are_followed(string was, int start, int end, string now, int newStart, int newEnd)
    {
        foreach (var left in new[] { false, true })
        {
            var place = Pushed(was, start, end, now, left);
            await Assert.That(place.State).IsEqualTo(DraftLineState.Known);
            await Assert.That((place.Anchor.StartLine, place.Anchor.EndLine, place.Anchor.SecondIteration, place.Anchor.ChangeTrackingId)).IsEqualTo((newStart, newEnd, 3, 9));
            await Assert.That(place.Anchor.Side).IsEqualTo(left ? DiffSide.Left : DiffSide.Right);
        }
    }

    [Test]
    // Of two alike the one written on was removed: the one left is the other.
    [Arguments("a x b c x", 2, 2, "a b c x")]
    [Arguments("x y b x y", 1, 2, "b x y")]
    [Arguments("a x b c x", 2, 2, "a x b c x")]
    [Arguments("a x b", 2, 2, "a x b x")]
    public async Task Lines_that_may_be_others_stay_as_of_the_iteration_they_were_written_on(string was, int start, int end, string now)
    {
        foreach (var left in new[] { false, true })
        {
            var place = Pushed(was, start, end, now, left);
            await Assert.That(place.State).IsEqualTo(DraftLineState.AsWritten);
            await Assert.That((place.Anchor.StartLine, place.Anchor.EndLine, place.Anchor.SecondIteration)).IsEqualTo((start, end, 2));
        }
    }

    [Test]
    [Arguments("a x b", 2, 2, "a b")]
    [Arguments("a x b x", 2, 2, "a b")]
    [Arguments("a x y b", 2, 3, "a x b y")]
    public async Task Lines_that_are_gone_are_changed(string was, int start, int end, string now)
    {
        await Assert.That(Pushed(was, start, end, now).State).IsEqualTo(DraftLineState.Changed);
        await Assert.That(Pushed(was, start, end, now, left: true).State).IsEqualTo(DraftLineState.Changed);
    }

    private static readonly Guid _me = Guid.Parse("5a3c1e00-0000-4000-8000-000000000001");
    private static readonly DateTimeOffset _at = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    private static CommentDraft Sent(CommentDraftKind kind, int? thread = null, DraftLines? lines = null) => new()
    {
        Id = Guid.NewGuid(),
        Project = "Sample Project",
        RepositoryId = Guid.Empty,
        PullRequestId = 1,
        Kind = kind,
        ThreadId = thread,
        Lines = lines,
        Text = "Done.",
        Sends = [new DraftSend("Done.", _at, kind, thread, Line: null, OnFile: false, NotThis: [], KnowsOthers: true)],
        SavedAt = _at,
        State = CommentDraftState.Unknown,
    };

    private static CommentDraft As(CommentDraft draft, Func<DraftSend, DraftSend> change) => draft with { Sends = [.. draft.Sends.Select(change)] };

    private static ThreadComment Comment(int id, string text = "Done.", int seconds = 5, Guid? by = null) =>
        new(id, "Alex Example", text, _at.AddSeconds(seconds), (by ?? _me).ToString());

    private static PullRequestThread Thread(int id, params ThreadComment[] comments) => new(id, ThreadStatus.Active, null, null, comments);

    private static PullRequestThread OnLine(int id, DiffSide side, int line, ThreadTracking? tracking = null) =>
        new(id, ThreadStatus.Active, "/src/A.cs", line, [Comment(1)]) { Anchor = new DiffThreadAnchor("/src/A.cs", side, line, 1, line, 2, 7, 1, 2), Tracking = tracking };

    private static DraftCheck Judge(CommentDraft draft, params PullRequestThread[] threads) => DraftRules.Judge(draft, threads, _me, [draft], _at).Check;

    [Test]
    public async Task It_arrived_only_when_one_comment_can_be_nothing_else()
    {
        var reply = Sent(CommentDraftKind.Reply, thread: 4);
        await Assert.That(Judge(reply, Thread(4, Comment(1, "Why?"), Comment(2)))).IsEqualTo(DraftCheck.Arrived);
        await Assert.That(Judge(Sent(CommentDraftKind.New), Thread(8, Comment(1)))).IsEqualTo(DraftCheck.Arrived);

        // Another's, another text (also in case), another thread, and one known to be another comment.
        await Assert.That(Judge(reply, Thread(4, Comment(1, by: Guid.NewGuid()), Comment(2, "Done"), Comment(3, "DONE.")), Thread(5, Comment(1)))).IsEqualTo(DraftCheck.NotThere);
        await Assert.That(Judge(As(reply, s => s with { NotThis = [new SentComment(4, 2)] }), Thread(4, Comment(1, "Why?"), Comment(2)))).IsEqualTo(DraftCheck.NotThere);
        await Assert.That(Judge(Sent(CommentDraftKind.New), OnLine(6, DiffSide.Right, 40))).IsEqualTo(DraftCheck.NotThere);
    }

    [Test]
    public async Task What_may_be_another_comment_is_only_alike()
    {
        var reply = Sent(CommentDraftKind.Reply, thread: 4);

        // The computers' clocks differ, or it was written at another time.
        foreach (var minutes in new[] { -60, -15, 15, 600 })
        {
            await Assert.That(Judge(reply, Thread(4, Comment(1, seconds: minutes * 60)))).IsEqualTo(DraftCheck.Alike);
        }

        // Two of them; the others not known; another draft that may have become it.
        await Assert.That(Judge(reply, Thread(4, Comment(1), Comment(2)))).IsEqualTo(DraftCheck.Alike);
        await Assert.That(Judge(As(reply, s => s with { KnowsOthers = false }), Thread(4, Comment(1)))).IsEqualTo(DraftCheck.Alike);
        var twin = reply with { Id = Guid.NewGuid() };
        await Assert.That(DraftRules.Judge(reply, [Thread(4, Comment(1))], _me, [reply, twin], _at).Check).IsEqualTo(DraftCheck.Alike);
        await Assert.That(DraftRules.Judge(reply, [Thread(4, Comment(1))], _me, [reply, As(twin, s => s with { NotThis = [new SentComment(4, 1)] })], _at).Check).IsEqualTo(DraftCheck.Arrived);
    }

    [Test]
    public async Task Every_sending_is_looked_for_with_the_text_it_had()
    {
        var once = Sent(CommentDraftKind.Reply, thread: 4);
        var twice = once with { Sends = [once.Sends[0], once.Sends[0] with { At = _at.AddHours(1) }] };
        await Assert.That(Judge(twice, Thread(4, Comment(1)))).IsEqualTo(DraftCheck.Arrived);
        await Assert.That(Judge(twice, Thread(4, Comment(1, seconds: 3605)))).IsEqualTo(DraftCheck.Arrived);
        await Assert.That(Judge(twice, Thread(4, Comment(1), Comment(2, seconds: 3605)))).IsEqualTo(DraftCheck.Alike);

        // The text was changed since: the earlier one is found, and the draft is not said to have arrived.
        var changed = DraftRules.Judge(once with { Text = "Done, and tested." }, [Thread(4, Comment(1))], _me, [], _at);
        await Assert.That((changed.Check, changed.IsEarlierText)).IsEqualTo((DraftCheck.Alike, true));

        // The thread is gone and it became a new comment: the reply sent is still looked for as a reply.
        var made = once with { Kind = CommentDraftKind.New, ThreadId = null };
        await Assert.That(Judge(made, Thread(9, Comment(1)))).IsEqualTo(DraftCheck.NotThere);
        await Assert.That(Judge(made, Thread(4, Comment(1)))).IsEqualTo(DraftCheck.Arrived);
    }

    [Test]
    public async Task A_comment_on_a_line_is_compared_by_side_and_line()
    {
        var draft = Sent(CommentDraftKind.Line, lines: _lines with { StartLine = 40, EndLine = 40 });
        await Assert.That(Judge(draft, OnLine(6, DiffSide.Right, 40))).IsEqualTo(DraftCheck.Arrived);
        await Assert.That(Judge(draft, OnLine(6, DiffSide.Left, 40))).IsEqualTo(DraftCheck.NotThere);
        await Assert.That(Judge(draft, OnLine(6, DiffSide.Right, 41))).IsEqualTo(DraftCheck.NotThere);
        await Assert.That(Judge(As(draft, s => s with { Line = 41 }), OnLine(6, DiffSide.Right, 41))).IsEqualTo(DraftCheck.Arrived);

        // Azure DevOps moved it since: from this line, or not known from where.
        await Assert.That(Judge(draft, OnLine(6, DiffSide.Right, 44, new ThreadTracking(1, 3, 40, null)))).IsEqualTo(DraftCheck.Arrived);
        await Assert.That(Judge(draft, OnLine(6, DiffSide.Right, 44, new ThreadTracking(1, 3, null, null)))).IsEqualTo(DraftCheck.Alike);

        // On the file as a whole.
        var onFile = new PullRequestThread(7, ThreadStatus.Active, "/src/A.cs", null, [Comment(1)]);
        await Assert.That(Judge(draft, onFile)).IsEqualTo(DraftCheck.NotThere);
        await Assert.That(Judge(As(draft, s => s with { OnFile = true }), onFile)).IsEqualTo(DraftCheck.Arrived);
        await Assert.That(Judge(As(draft, s => s with { OnFile = true }), OnLine(6, DiffSide.Right, 40))).IsEqualTo(DraftCheck.NotThere);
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
