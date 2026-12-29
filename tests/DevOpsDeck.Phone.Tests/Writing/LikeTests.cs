using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Liking a comment of a pull request, over the whole app without its screens.</summary>
public sealed class LikeTests
{
    private const int PullRequest = 4821;

    private const string Likes = "/fabrikam-sample/Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821/threads/";

    // Thread 2: Noor's first comment, which Noor and the person like, and the person's own answer, which nobody does.
    private const int Thread = 2;
    private const int Liked = 1;
    private const int Own = 2;

    [Test]
    public async Task A_tap_likes_without_a_question_and_the_next_takes_it_back()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = Page(phone);
        await Assert.That(Thumb(phone, Own)).IsEqualTo(new LikeThumb(0, IsMine: false, CanTap: true));
        await Assert.That(Thumb(phone, Own).Name).IsEqualTo("Like");
        wire.Clear();

        await TapAsync(phone, Own);
        await Assert.That(wire.Written).IsEquivalentTo([$"POST {Likes}{Thread}/comments/{Own}/likes?api-version=7.1 "]);
        await Assert.That(Thumb(phone, Own)).IsEqualTo(new LikeThumb(1, IsMine: true, CanTap: true));
        await Assert.That(Thumb(phone, Own).Name).IsEqualTo("Remove your like, 1 like");
        await Assert.That(wire.Read).HasSingleItem().And.Contains(r => r.Contains("/threads?", StringComparison.Ordinal));
        await Assert.That(phone.App.TakeWords()).IsNull();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new PullRequestScreen(PullRequest) { Tab = PullRequestTab.Comments });

        wire.Written.Clear();
        wire.Clear();
        await TapAsync(phone, Own);
        await Assert.That(wire.Written).IsEquivalentTo([$"DELETE {Likes}{Thread}/comments/{Own}/likes?api-version=7.1 "]);
        await Assert.That(Thumb(phone, Own)).IsEqualTo(new LikeThumb(0, IsMine: false, CanTap: true));
        await Assert.That(wire.Read).HasSingleItem();
        await Assert.That(page.Details.Trouble).IsNull();
    }

    [Test]
    public async Task It_counts_the_others_and_says_who_it_is_for()
    {
        using var phone = await OpenAsync(new Wire());
        await Assert.That(Thumb(phone, Liked)).IsEqualTo(new LikeThumb(2, IsMine: true, CanTap: true));
        await Assert.That(Thumb(phone, Liked).Name).IsEqualTo("Remove your like, 2 likes");
        await TapAsync(phone, Liked);
        await Assert.That(Thumb(phone, Liked).Name).IsEqualTo("Like, 1 like");
    }

    [Test]
    public async Task While_it_is_on_its_way_nothing_changes_and_no_second_tap_sends()
    {
        var answer = new TaskCompletionSource();
        var wire = new Wire { Until = answer.Task };
        using var phone = await OpenAsync(wire);
        var first = TapAsync(phone, Own);
        await wire.Arrived;

        await TapAsync(phone, Own);
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(Thumb(phone, Own)).IsEqualTo(new LikeThumb(0, IsMine: false, CanTap: true));
        await Assert.That(phone.App.Session!.OnItsWay?.Now).IsEqualTo("Your like on !4821 is being sent.");

        // Pulled down meanwhile: what it reads does not have it, and it is shown once Azure DevOps has taken it.
        await Page(phone).RefreshAsync();
        await Assert.That(Thumb(phone, Own).IsMine).IsFalse();
        answer.SetResult();
        await first;
        await Assert.That(Thumb(phone, Own)).IsEqualTo(new LikeThumb(1, IsMine: true, CanTap: true));
        await Assert.That(phone.App.Session!.OnItsWay).IsNull();
    }

    [Test]
    [Arguments(Own, true)]
    [Arguments(Liked, false)]
    public async Task One_that_is_so_already_is_shown_so_and_is_no_error(int comment, bool isLiked)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(409) };
        using var phone = await OpenAsync(wire);

        // Without the read after it, what is shown is what the answer alone said.
        wire.OnRead = ("/threads?", () => Task.FromResult(Wire.Answered(500)));
        await TapAsync(phone, comment);
        await Assert.That(Thumb(phone, comment).IsMine).IsEqualTo(isLiked);
        await Assert.That(phone.App.TakeWords()).IsNull();
        await Assert.That(wire.Written).HasSingleItem();
    }

    [Test]
    public async Task Without_an_answer_nothing_is_sent_again_until_the_comments_were_read()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        wire.OnRead = ("/threads?", () => Task.FromResult(Wire.Answered(500)));
        await TapAsync(phone, Own);
        await Assert.That(phone.App.TakeWords()).Contains("like");
        await Assert.That(Thumb(phone, Own).IsMine).IsFalse();

        // A tap reads first, and sends nothing: also when that read fails.
        await TapAsync(phone, Own);
        await Assert.That(wire.Written).HasSingleItem();
        wire.OnRead = null;
        await TapAsync(phone, Own);
        await Assert.That(wire.Written).HasSingleItem();

        wire.Answer = null;
        await TapAsync(phone, Own);
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(Thumb(phone, Own).IsMine).IsTrue();
    }

    [Test]
    public async Task No_answer_is_said_in_the_desktops_words_and_read_at_once()
    {
        var wire = new Wire { Answer = _ => throw new HttpRequestException(HttpRequestError.ResponseEnded) };
        using var phone = await OpenAsync(wire);
        wire.Clear();
        await TapAsync(phone, Own);
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Not known whether the like was sent: Azure DevOps did not answer. The comment shows as it is at the next refresh.");
        await Assert.That(wire.Read).HasSingleItem();

        // It was read, so the next tap is a new try.
        await TapAsync(phone, Own);
        await Assert.That(wire.Written.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_refusal_is_said_as_a_comments_is_and_then_there_is_no_thumb()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(403) };
        using var phone = await OpenAsync(wire);
        wire.Clear();
        await TapAsync(phone, Own);

        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WriteRefusedSheet());
        await Assert.That(wire.Read).IsEmpty();

        // The thumb stays, as an own comment's Edit does: the next tap is another try.
        await Assert.That(Thumb(phone, Own)).IsEqualTo(new LikeThumb(0, IsMine: false, CanTap: true));
    }

    [Test]
    [Arguments(404)]
    [Arguments(429)]
    public async Task One_that_was_not_taken_says_so_and_changes_nothing(int status)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire);
        await TapAsync(phone, Own);
        await Assert.That(phone.App.TakeWords()).IsNotNull();
        await Assert.That(Thumb(phone, Own)).IsEqualTo(new LikeThumb(0, IsMine: false, CanTap: true));
    }

    [Test]
    public async Task A_completed_pull_request_shows_the_count_only()
    {
        var wire = new Wire { IsCompleted = true };
        using var phone = await OpenAsync(wire);
        await Assert.That(Thumb(phone, Liked)).IsEqualTo(new LikeThumb(2, IsMine: true, CanTap: false));
        await TapAsync(phone, Liked);
        await Assert.That(wire.Written).IsEmpty();
    }

    [Test]
    public async Task Without_knowing_who_it_is_there_is_nothing_to_tap()
    {
        using var phone = await OpenAsync(new Wire());
        var pr = Page(phone).Details.Value!.Snapshot;
        await Assert.That(CommentLikeRules.Check(pr, [], me: null, removes: false).CanRun).IsFalse();
        await Assert.That(CommentLikeRules.Check(pr, [], Guid.NewGuid(), removes: false).CanRun).IsTrue();
    }

    [Test]
    public async Task A_read_that_was_on_its_way_is_changed_too()
    {
        var load = new Load<string>(ReadSubject.PullRequest, TimeProvider.System);
        var read = new TaskCompletionSource<string>();
        var running = load.RunAsync(_ => read.Task);
        load.Change(v => $"{v}, liked");
        read.SetResult("old");
        await running;
        await Assert.That(load.Value).IsEqualTo("old, liked");
        await Assert.That(load.IsOutdated).IsFalse();
    }

    [Test]
    public async Task A_read_that_began_before_a_like_does_not_undo_it()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var late = HoldOnce(wire);

        // The first like's read is out while the second is taken, and the second's fails.
        var first = TapAsync(phone, Own);
        await late.Held;
        wire.OnRead = ("/threads?", () => Task.FromResult(Wire.Answered(500)));
        await TapAsync(phone, Liked);
        await Assert.That(Thumb(phone, Liked).IsMine).IsFalse();
        wire.OnRead = null;
        late.Release();
        await first;

        await Assert.That(Thumb(phone, Own).IsMine).IsTrue();
        await Assert.That(Thumb(phone, Liked)).IsEqualTo(new LikeThumb(1, IsMine: false, CanTap: true));
    }

    [Test]
    public async Task A_read_of_all_of_it_that_began_before_a_like_does_not_undo_it()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var late = HoldOnce(wire);
        var pulled = Page(phone).RefreshAsync();
        await late.Held;
        wire.OnRead = ("/threads?", () => Task.FromResult(Wire.Answered(500)));
        await TapAsync(phone, Own);
        wire.OnRead = null;
        late.Release();
        await pulled;

        await Assert.That(Thumb(phone, Own).IsMine).IsTrue();
    }

    [Test]
    public async Task An_older_read_of_the_comments_does_not_take_the_place_of_a_newer_one()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var late = HoldOnce(wire);
        var older = Page(phone).ReadThreadsAsync();
        await late.Held;
        wire.Rewrite = (_, text) => text.Replace("Holding my vote", "Holding my vote still", StringComparison.Ordinal);
        await Page(phone).ReadThreadsAsync();
        late.Release();
        await older;

        await Assert.That(Comment(phone, Liked).Content).StartsWith("Holding my vote still");
    }

    [Test]
    public async Task The_page_that_is_opened_again_shows_what_was_taken_meanwhile()
    {
        var answer = new TaskCompletionSource();
        var wire = new Wire { Until = answer.Task };
        using var phone = await OpenAsync(wire);
        var left = Page(phone);
        var sending = TapAsync(phone, Own);
        await wire.Arrived;

        phone.App.Navigation.Back();
        phone.App.Session!.Keep(phone.App.Navigation.Stack);
        phone.App.Navigation.Push(new PullRequestScreen(PullRequest) { Tab = PullRequestTab.Comments });
        var again = Page(phone);
        await Assert.That(ReferenceEquals(again, left)).IsFalse();
        await again.OpenAsync();
        await Assert.That(Thumb(phone, Own).IsMine).IsFalse();
        answer.SetResult();
        await sending;

        await Assert.That(Thumb(phone, Own)).IsEqualTo(new LikeThumb(1, IsMine: true, CanTap: true));
    }

    [Test]
    public async Task After_no_answer_one_read_at_a_time_and_it_is_said_that_it_is_still_not_known()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        wire.OnRead = ("/threads?", () => Task.FromResult(Wire.Answered(500)));
        await TapAsync(phone, Own);
        _ = phone.App.TakeWords();

        var read = new TaskCompletionSource<HttpResponseMessage>();
        wire.OnRead = ("/threads?", () => read.Task);
        wire.Clear();
        var first = TapAsync(phone, Own);
        await TapAsync(phone, Own);
        await TapAsync(phone, Own);
        read.SetResult(Wire.Answered(500));
        await first;

        await Assert.That(wire.Read).HasSingleItem();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(phone.App.TakeWords()).IsEqualTo("It is still not known whether your like on !4821 was sent: the comments could not be read.");
    }

    [Test]
    public async Task Likes_of_two_comments_go_one_after_the_other()
    {
        var answer = new TaskCompletionSource();
        var wire = new Wire { Until = answer.Task };
        using var phone = await OpenAsync(wire);
        var first = TapAsync(phone, Own);
        await wire.Arrived;
        var second = TapAsync(phone, Liked);
        await TapAsync(phone, Liked);
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(second.IsCompleted).IsFalse();

        answer.SetResult();
        await first;
        await second;
        await Assert.That(wire.Written).IsEquivalentTo([$"POST {Likes}{Thread}/comments/{Own}/likes?api-version=7.1 ", $"DELETE {Likes}{Thread}/comments/{Liked}/likes?api-version=7.1 "]);
        await Assert.That(Thumb(phone, Own).IsMine).IsTrue();
        await Assert.That(Thumb(phone, Liked).IsMine).IsFalse();
        await Assert.That(phone.App.Session!.OnItsWay).IsNull();
    }

    [Test]
    public async Task A_sign_in_that_is_not_accepted_for_it_is_a_refusal_and_a_token_that_reads_nothing_is_said()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(401) };
        using var phone = await OpenAsync(wire);
        await TapAsync(phone, Own);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WriteRefusedSheet());

        phone.App.Navigation.Back();
        wire.OnRead = ("connectionData", () => Task.FromResult(Wire.Answered(401)));
        await TapAsync(phone, Own);
        await Assert.That(phone.App.TakeWords()).Contains("token");
        await Assert.That(Thumb(phone, Own).IsMine).IsFalse();
    }

    [Test]
    public async Task The_same_comments_read_again_keep_their_cards()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = Page(phone);
        var cards = page.Threads.Select(page.CardOf).ToList();
        var file = phone.App.Session!.File(PullRequest, "/src/Export/RetryBudget.cs");
        await file.OpenAsync();
        var rows = file.Rows.OfType<ThreadRow>().ToList();
        await Assert.That(rows).IsNotEmpty();

        await TapAsync(phone, Own);
        await page.RefreshAsync();
        await file.RefreshAsync();
        await Assert.That(cards.SequenceEqual(page.Threads.Select(page.CardOf), ReferenceEqualityComparer.Instance)).IsTrue();
        await Assert.That(file.Rows.OfType<ThreadRow>()).IsEquivalentTo(rows);

        wire.Rewrite = (_, text) => text.Replace("Holding my vote", "Holding my vote still", StringComparison.Ordinal);
        await page.ReadThreadsAsync();
        await Assert.That(cards.Zip(page.Threads.Select(page.CardOf)).Count(c => !ReferenceEquals(c.First, c.Second))).IsEqualTo(1);
    }

    // The next read of the comments is answered when it is released, with what was true when it was asked.
    private static (Task Held, Action Release) HoldOnce(Wire wire)
    {
        var held = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        wire.Hold = path =>
        {
            if (!path.Contains("/threads?", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            wire.Hold = null;
            held.SetResult();
            return release.Task;
        };
        return (held.Task, release.SetResult);
    }

    private static async Task<InventedApp> OpenAsync(Wire wire)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        phone.App.Navigation.Push(new PullRequestScreen(PullRequest) { Tab = PullRequestTab.Comments });
        await Page(phone).OpenAsync();
        return phone;
    }

    private static PullRequestPage Page(InventedApp phone) => phone.App.Session!.PullRequest(PullRequest);

    private static ThreadComment Comment(InventedApp phone, int comment) => Page(phone).Threads.Single(t => t.Id == Thread).Comments.Single(c => c.Id == comment);

    private static LikeThumb Thumb(InventedApp phone, int comment) => phone.App.Session!.Likes.Of(Page(phone), Thread, Comment(phone, comment));

    private static Task TapAsync(InventedApp phone, int comment) => phone.App.Session!.Likes.TapAsync(Page(phone), Thread, comment);
}
