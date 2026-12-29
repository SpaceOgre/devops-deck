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
        await TapAsync(phone, Liked);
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
        await Assert.That(Thumb(phone, Own)).IsEqualTo(new LikeThumb(0, IsMine: false, CanTap: false));
        await Assert.That(Thumb(phone, Liked)).IsEqualTo(new LikeThumb(2, IsMine: true, CanTap: false));
        await Assert.That(Thumb(phone, Liked).Name).IsEqualTo("2 likes");
        await TapAsync(phone, Liked);
        await Assert.That(wire.Written).HasSingleItem();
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
    [Arguments(false, false, false)]
    [Arguments(true, false, true)]
    [Arguments(true, true, false)]
    public async Task What_the_app_knows_of_the_token_is_the_last_write_until_a_check(bool isRefused, bool isCheckedAfter, bool hides)
    {
        var at = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
        var notes = new TokenNotes
        {
            Writes = [new("a comment on a pull request itself", at, !isRefused), new("a comment on a work item", at.AddHours(1), Worked: false)],
            Check = isCheckedAfter ? new(at.AddMinutes(1), "Alex Example", IsRefused: false, []) : new(at.AddMinutes(-1), "Alex Example", IsRefused: false, []),
        };
        await Assert.That(notes.WasThreadWriteRefused).IsEqualTo(hides);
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

    private static async Task<InventedApp> OpenAsync(Wire wire)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        phone.App.Navigation.Push(new PullRequestScreen(PullRequest) { Tab = PullRequestTab.Comments });
        await Page(phone).OpenAsync();
        return phone;
    }

    private static PullRequestPage Page(InventedApp phone) => phone.App.Session!.PullRequest(PullRequest);

    private static LikeThumb Thumb(InventedApp phone, int comment) =>
        phone.App.Session!.Likes.Of(Page(phone), Page(phone).Threads.Single(t => t.Id == Thread).Comments.Single(c => c.Id == comment));

    private static Task TapAsync(InventedApp phone, int comment) => phone.App.Session!.Likes.TapAsync(Page(phone), Thread, comment);
}
