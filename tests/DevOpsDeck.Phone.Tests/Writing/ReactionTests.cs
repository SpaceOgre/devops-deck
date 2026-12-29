using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.WorkItems;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Reacting to a comment on a work item, over the whole app without its screens.</summary>
public sealed class ReactionTests
{
    private const int Story = 4101;
    private const string Path = "/fabrikam-sample/Sample%20Project/_apis/wit/workItems/4101/comments/";
    private const string Query = "?api-version=7.1-preview.1 ";

    // 205: a thumb up of three, one the person's, and a party. 201: nothing yet.
    private const int Liked = 205;
    private const int Bare = 201;

    [Test]
    public async Task A_tap_gives_a_reaction_without_a_question_and_the_next_takes_it_back()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        await Assert.That(Shown(phone, Bare)).IsEmpty();
        wire.Clear();

        // Without the comments read after it, what is shown is what the answer alone said.
        wire.OnRead = ("/comments?", () => Task.FromResult(Wire.Answered(500)));
        await TapAsync(phone, Bare, ReactionKind.Heart);
        await Assert.That(wire.Written).IsEquivalentTo([$"PUT {Path}{Bare}/reactions/heart{Query}"]);
        await Assert.That(Shown(phone, Bare)).IsEquivalentTo(["Heart 1 mine"]);
        await Assert.That(wire.Read.Count(r => r.Contains("/comments?", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(phone.App.TakeWords()).IsNull();

        wire.OnRead = null;
        await Page(phone).ReadCommentsAsync();
        await Assert.That(Shown(phone, Bare)).IsEquivalentTo(["Heart 1 mine"]);
    }

    [Test]
    public async Task The_invented_comments_keep_what_was_given_and_taken_back()
    {
        using var phone = await OpenAsync(new Wire());
        await TapAsync(phone, Bare, ReactionKind.Heart);
        await TapAsync(phone, Liked, ReactionKind.Like);
        await Page(phone).ReadCommentsAsync();
        await Assert.That(Comment(phone, Bare).Reactions.Select(r => (r.Kind, r.Count, r.IsMine))).IsEquivalentTo([(ReactionKind.Heart, 1, true)]);
        await Assert.That(Shown(phone, Liked)).Contains("Like 2");

        await TapAsync(phone, Bare, ReactionKind.Heart);
        await Page(phone).ReadCommentsAsync();
        await Assert.That(Comment(phone, Bare).Reactions).IsEmpty();
    }

    [Test]
    public async Task A_reaction_of_the_persons_own_is_taken_back()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        wire.OnRead = ("/comments?", () => Task.FromResult(Wire.Answered(500)));
        await Assert.That(Shown(phone, Liked)).Contains("Like 3 mine");

        await TapAsync(phone, Liked, ReactionKind.Like);
        await Assert.That(wire.Written).IsEquivalentTo([$"DELETE {Path}{Liked}/reactions/like{Query}"]);
        await Assert.That(Shown(phone, Liked)).Contains("Like 2");

        // Another kind of the same comment: both stay.
        await TapAsync(phone, Liked, ReactionKind.Smile);
        await Assert.That(Shown(phone, Liked)).Contains("Like 2");
        await Assert.That(Shown(phone, Liked)).Contains("Smile 1 mine");
    }

    [Test]
    public async Task One_that_is_so_already_is_shown_so_and_is_no_error()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(409) };
        using var phone = await OpenAsync(wire);
        wire.OnRead = ("/comments?", () => Task.FromResult(Wire.Answered(500)));
        await TapAsync(phone, Bare, ReactionKind.Like);
        await Assert.That(Shown(phone, Bare)).IsEquivalentTo(["Like 1 mine"]);
        await Assert.That(phone.App.TakeWords()).IsNull();
    }

    [Test]
    public async Task Without_an_answer_nothing_is_sent_again_until_the_comments_were_read()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        wire.OnRead = ("/comments?", () => Task.FromResult(Wire.Answered(500)));
        await TapAsync(phone, Bare, ReactionKind.Like);
        await Assert.That(phone.App.TakeWords()).StartsWith("Azure DevOps had a problem with the reaction");

        // A tap reads first, and sends nothing: when that read fails it is said that it is still not known.
        await TapAsync(phone, Bare, ReactionKind.Like);
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(phone.App.TakeWords()).IsEqualTo("It is still not known whether your thumb up on work item 4101 was sent: the comments could not be read.");

        wire.OnRead = null;
        await TapAsync(phone, Bare, ReactionKind.Like);
        await Assert.That(wire.Written).HasSingleItem();

        wire.Answer = null;
        await TapAsync(phone, Bare, ReactionKind.Like);
        await Assert.That(wire.Written.Count).IsEqualTo(2);
    }

    [Test]
    public async Task After_no_answer_one_read_at_a_time()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        wire.OnRead = ("/comments?", () => Task.FromResult(Wire.Answered(500)));
        await TapAsync(phone, Bare, ReactionKind.Like);

        var read = new TaskCompletionSource<HttpResponseMessage>();
        wire.OnRead = ("/comments?", () => read.Task);
        wire.Clear();
        var first = TapAsync(phone, Bare, ReactionKind.Like);
        await TapAsync(phone, Bare, ReactionKind.Like);
        read.SetResult(Wire.Answered(500));
        await first;

        await Assert.That(wire.Read).HasSingleItem();
        await Assert.That(wire.Written).HasSingleItem();
    }

    [Test]
    public async Task Reactions_and_likes_go_one_after_the_other()
    {
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        var wire = new Wire { Until = first.Task };
        using var phone = await OpenAsync(wire);
        var pull = phone.App.Session!.PullRequest(4821);
        await pull.OpenAsync();
        var thread = pull.Threads.First(t => t.Comments.Any(c => c.Id == 2));
        var reaction = TapAsync(phone, Bare, ReactionKind.Heart);
        await wire.Arrived;
        wire.Until = second.Task;
        var like = phone.App.Session!.Likes.TapAsync(pull, thread.Id, 2);
        await TapAsync(phone, Bare, ReactionKind.Heart);
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(like.IsCompleted).IsFalse();
        await Assert.That(phone.App.Session!.OnItsWay?.Now).IsEqualTo("Your heart on work item 4101 is being sent.");

        // The first went through: what is named is the one on its way now.
        first.SetResult();
        await reaction;
        await Assert.That(phone.App.Session!.OnItsWay?.Now).IsEqualTo("Your like on !4821 is being sent.");
        second.SetResult();
        await like;
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(phone.App.Session!.OnItsWay).IsNull();
    }

    [Test]
    public async Task Two_that_are_refused_are_said_once()
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task, Answer = _ => Wire.Answered(403) };
        using var phone = await OpenAsync(wire);
        var first = TapAsync(phone, Bare, ReactionKind.Heart);
        var second = TapAsync(phone, Bare, ReactionKind.Hooray);
        until.SetResult();
        await first;
        await second;
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(phone.App.Navigation.Stack.Count(s => s is WriteRefusedSheet)).IsEqualTo(1);
        await Assert.That(phone.App.TakeWords()).IsNull();
    }

    [Test]
    [Arguments(404)]
    [Arguments(500)]
    public async Task Away_from_the_item_it_is_said_which_reaction_on_what(int status)
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task, Answer = _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire);
        var tap = TapAsync(phone, Bare, ReactionKind.Heart);
        await wire.Arrived;
        phone.App.Navigation.Back();
        until.SetResult();
        await tap;
        await Assert.That(phone.App.TakeWords()).StartsWith("Your heart on work item 4101: ");
    }

    [Test]
    public async Task A_read_that_began_before_it_does_not_undo_it()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var held = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        wire.Hold = path =>
        {
            if (!path.Contains("/comments?", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            wire.Hold = null;
            held.SetResult();
            return release.Task;
        };
        var older = Page(phone).ReadCommentsAsync();
        await held.Task;
        var answer = new TaskCompletionSource();
        wire.Until = answer.Task;
        var tap = TapAsync(phone, Bare, ReactionKind.Like);
        await wire.Arrived;
        wire.OnRead = ("/comments?", () => Task.FromResult(Wire.Answered(500)));
        answer.SetResult();
        release.SetResult();
        await older;
        await tap;

        await Assert.That(Shown(phone, Bare)).IsEquivalentTo(["Like 1 mine"]);
    }

    [Test]
    public async Task The_page_that_is_opened_again_shows_what_was_taken()
    {
        // Accepted, and the invented comments are not told: what is read afterwards has none of it.
        var wire = new Wire { Answer = _ => Wire.Answered(200) };
        using var phone = await OpenAsync(wire);
        var left = Page(phone);
        wire.OnRead = ("/comments?", () => Task.FromResult(Wire.Answered(500)));
        await TapAsync(phone, Bare, ReactionKind.Like);
        wire.OnRead = null;

        phone.App.Navigation.Back();
        phone.App.Session!.Keep(phone.App.Navigation.Stack);
        phone.App.Navigation.Push(new WorkItemScreen(Story) { Tab = WorkItemTab.Discussion });
        var again = Page(phone);
        await Assert.That(ReferenceEquals(again, left)).IsFalse();
        await again.OpenAsync();

        // Read after it was taken, so the read says how it is.
        await Assert.That(Shown(phone, Bare)).IsEmpty();
    }

    [Test]
    public async Task A_refusal_hides_nothing_and_has_the_sheet_a_comment_has()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(403) };
        using var phone = await OpenAsync(wire);
        wire.Clear();
        await TapAsync(phone, Liked, ReactionKind.Like);

        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WriteRefusedSheet());
        await Assert.That(wire.Read).DoesNotContain(r => r.Contains("/comments?", StringComparison.Ordinal));
        await Assert.That(Of(phone, Liked).CanTap).IsTrue();
        await Assert.That(Shown(phone, Liked)).Contains("Like 3 mine");
    }

    [Test]
    [Arguments(404)]
    [Arguments(429)]
    public async Task One_that_was_not_taken_says_so_and_changes_nothing(int status)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire);
        await TapAsync(phone, Bare, ReactionKind.Like);
        await Assert.That(phone.App.TakeWords()).IsNotNull();
        await Assert.That(Shown(phone, Bare)).IsEmpty();
    }

    [Test]
    public async Task An_item_of_another_project_shows_counts_only_and_one_that_moved_gets_nothing()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        wire.Project = "Another Project";
        await TapAsync(phone, Bare, ReactionKind.Like);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(phone.App.TakeWords()).Contains("another project");

        await Page(phone).RefreshAsync();
        await Assert.That(Of(phone, Liked).CanTap).IsFalse();
        await Assert.That(Shown(phone, Liked)).IsNotEmpty();
        await TapAsync(phone, Liked, ReactionKind.Like);
        await Assert.That(wire.Written).IsEmpty();
    }

    [Test]
    public async Task A_card_is_the_same_for_two_reads_that_differ_in_reactions_alone()
    {
        using var phone = await OpenAsync(new Wire());
        var comment = Comment(phone, Liked);
        await Page(phone).ReadCommentsAsync();
        var again = Comment(phone, Liked);
        await Assert.That(again.WithoutReactions).IsEqualTo((comment with { Reactions = [] }).WithoutReactions);
        await Assert.That((comment with { Reactions = [new(ReactionKind.Smile, 2, false)] }).WithoutReactions).IsEqualTo(again.WithoutReactions);
    }

    private static async Task<InventedApp> OpenAsync(Wire wire)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        phone.App.Navigation.Push(new WorkItemScreen(Story) { Tab = WorkItemTab.Discussion });
        await Page(phone).OpenAsync();
        return phone;
    }

    private static WorkItemPage Page(InventedApp phone) => phone.App.Session!.WorkItem(Story);

    private static WorkItemCommentSnapshot Comment(InventedApp phone, int comment) => Page(phone).Discussion.Value!.Comments.Single(c => c.Id == comment);

    private static ShownReactions Of(InventedApp phone, int comment) => phone.App.Session!.Reactions.Of(Page(phone), Comment(phone, comment));

    private static string[] Shown(InventedApp phone, int comment) =>
        [.. Of(phone, comment).Reactions.Select(r => $"{r.Kind} {r.Count}{(r.IsMine ? " mine" : string.Empty)}")];

    private static Task TapAsync(InventedApp phone, int comment, ReactionKind kind) => phone.App.Session!.Reactions.TapAsync(Page(phone), comment, kind);
}
