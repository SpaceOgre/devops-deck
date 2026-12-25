using System.Net;
using System.Text;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;
using static DevOpsDeck.Phone.Tests.Writing.AutoCompleteTests;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Auto-complete that may have been set or cancelled, and auto-complete beside a vote: one at a time, and nothing is ever sent twice.</summary>
public sealed class AutoCompleteUnheardTests
{
    private const int Own = 4821;
    private const int Theirs = 4830;
    private const string Me = "5a3c1e00-0000-4000-8000-000000000001";

    /// <summary>No answer, or a yes that does not show it: it is read, not sent again, and no button is on until a read says what is there.</summary>
    [Test]
    [Arguments(AutoCompleteChange.Set, "breaks")]
    [Arguments(AutoCompleteChange.Set, "500")]
    [Arguments(AutoCompleteChange.Set, "nothing")]
    [Arguments(AutoCompleteChange.Set, "another pull request")]
    [Arguments(AutoCompleteChange.Set, "another person")]
    [Arguments(AutoCompleteChange.Set, "another strategy")]
    [Arguments(AutoCompleteChange.Cancel, "breaks")]
    [Arguments(AutoCompleteChange.Cancel, "nothing")]
    [Arguments(AutoCompleteChange.Cancel, "another person")]
    public async Task Without_a_word_it_is_read_and_never_sent_again(AutoCompleteChange change, string how)
    {
        var wire = new Wire();
        wire.Answer = _ =>
        {
            Silence(wire);
            return how switch
            {
                "breaks" => throw new HttpRequestException(HttpRequestError.ResponseEnded, "broken"),
                "500" => Wire.Answered(500),
                "nothing" => Json("{}"),
                "another pull request" => Json(Answer(4822, Me, "squash")),
                "another person" => Json(Answer(Own, "5a3c1e00-0000-4000-8000-000000000011", "squash")),
                _ => Json(Answer(Own, Me, "rebase")),
            };
        };
        using var phone = await OpenAsync(wire, Own, change == AutoCompleteChange.Set ? Pretend.NoAutoComplete : Pretend.Nothing);
        _ = await AskAsync(phone, Own, change);
        await ConfirmAsync(phone);
        var done = change == AutoCompleteChange.Set ? "set" : "cancelled";
        await Assert.That(phone.App.TakeWords()).StartsWith($"Auto-complete on !4821 may have been {done}: the app did not hear from Azure DevOps.");
        await Assert.That(Auto(phone).WordsOf(Own)).StartsWith($"Auto-complete may have been {done}");
        foreach (var other in Enum.GetValues<AutoCompleteChange>())
        {
            await Auto(phone).TapAsync(Page(phone, Own), other);
        }

        // Nor a vote: it can merge what may be set.
        phone.App.Session!.Votes.Seen(Page(phone, Own).Details.Value!.Snapshot, 0);
        await Assert.That(phone.App.Session.Votes.Check(Page(phone, Own), PullRequestVote.Approve).CanRun).IsFalse();
        await Assert.That(Auto(phone).Asking).IsNull();
        Auto(phone).Seen(Page(phone, Own).Details.Value!.Snapshot, moment: 0);
        await Assert.That(Auto(phone).WordsOf(Own)).Contains("may have been");

        wire.OnRead = null;
        await Page(phone, Own).RefreshAsync();
        await Assert.That(Auto(phone).WordsOf(Own)).IsEqualTo($"It was read again, and auto-complete is {(change == AutoCompleteChange.Set ? "not set" : "set by Alex Example")}. That may yet change.");
        await Assert.That(Auto(phone).Check(Page(phone, Own), change).CanRun).IsTrue();
        await Assert.That(phone.App.Session.Votes.Check(Page(phone, Own), PullRequestVote.Approve).CanRun).IsTrue();
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>Somebody else set it meanwhile, or closed it: that is what is said, beside the button that is there then.</summary>
    [Test]
    [Arguments("set by Noor", "It was read again, and Noor Sample has set auto-complete. Yours is not there.", true)]
    [Arguments("closed", "It was read again. This pull request is abandoned.", false)]
    public async Task What_is_there_instead_is_said(string what, string words, bool canCancel)
    {
        var wire = Silent();
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        _ = await AskAsync(phone, Own, AutoCompleteChange.Set);
        await ConfirmAsync(phone);
        wire.OnRead = null;
        Change(wire, what);
        await Page(phone, Own).RefreshAsync();
        await Assert.That((Auto(phone).WordsOf(Own), Auto(phone).Check(Page(phone, Own), AutoCompleteChange.Cancel).CanRun)).IsEqualTo((words, canCancel));
    }

    /// <summary>It did arrive, though nobody said so: the read after it shows that, also when it merged the pull request.</summary>
    [Test]
    [Arguments(AutoCompleteChange.Set, Pretend.NoAutoComplete)]
    [Arguments(AutoCompleteChange.Set, Pretend.NothingOpen)]
    [Arguments(AutoCompleteChange.Cancel, Pretend.Nothing)]
    public async Task One_that_arrived_without_a_word_is_found(AutoCompleteChange change, Pretend pretend)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, pretend);
        _ = await AskAsync(phone, Own, change);
        var until = new TaskCompletionSource();
        wire.Until = until.Task;
        var sending = ConfirmAsync(phone);
        await wire.Arrived;

        // It is there, and the answer is lost.
        wire.Rewrite = null;
        using (var client = new HttpClient(phone.Invented.Network, disposeHandler: false))
        {
            var body = wire.Written[0][wire.Written[0].IndexOf('{', StringComparison.Ordinal)..];
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var _ = await client.PatchAsync(new Uri("https://dev.azure.com" + wire.Written[0].Split(' ')[1]), content);
        }

        wire.Answer = _ => throw new HttpRequestException(HttpRequestError.ResponseEnded, "broken");
        until.SetResult();
        await sending;
        await Assert.That(Auto(phone).WordsOf(Own)).IsNull();
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>The token is stored anew, or Android stopped the app: it is still not known, and it is no vote.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task It_is_remembered_over_a_new_session(bool isRestart)
    {
        var wire = Silent();
        using var phone = await OpenAsync(wire, Own);
        _ = await AskAsync(phone, Own, AutoCompleteChange.Cancel);
        await ConfirmAsync(phone);
        wire.OnRead = null;
        await AnewAsync(phone, isRestart);
        await Assert.That(Auto(phone).WordsOf(Own)).Contains("may have been cancelled");
        await Assert.That(phone.App.Session!.Votes.WordsOf(Own)).IsNull();
        await Assert.That(phone.App.TakeWords()).Contains("uto-complete on !4821");
        await Assert.That(phone.App.TakeWords()).IsNull();
        await Page(phone, Own).OpenAsync();
        await Assert.That(Auto(phone).WordsOf(Own)).IsEqualTo("It was read again, and auto-complete is set by Alex Example. That may yet change.");
        await AnewAsync(phone, isRestart: false);
        await Assert.That((Auto(phone).WordsOf(Own), wire.Written.Count)).IsEqualTo((null, 1));
    }

    /// <summary>A vote on the same number is its own: read again, each says only what became of itself.</summary>
    [Test]
    public async Task A_vote_without_a_word_is_not_taken_for_it()
    {
        var wire = Silent();
        using var phone = await OpenAsync(wire, Own);
        var votes = phone.App.Session!.Votes;
        await votes.TapAsync(Page(phone, Own), PullRequestVote.Reject);
        await votes.ConfirmAsync(votes.Asking!, _ => Task.FromResult(true));
        await Assert.That((votes.IsUnheard(Own), Auto(phone).IsUnheard(Own))).IsEqualTo((true, false));
        await Assert.That(Auto(phone).Check(Page(phone, Own), AutoCompleteChange.Cancel).CanRun).IsFalse();
        await AnewAsync(phone, isRestart: true);
        await Assert.That((phone.App.Session!.Votes.IsUnheard(Own), Auto(phone).IsUnheard(Own))).IsEqualTo((true, false));

        // On another pull request it holds nothing back.
        phone.App.Navigation.Push(new PullRequestScreen(4826));
        wire.OnRead = null;
        await Page(phone, 4826).OpenAsync();
        await Assert.That(Auto(phone).Check(Page(phone, 4826), AutoCompleteChange.Cancel).CanRun).IsTrue();
    }

    /// <summary>While one is asked about or on its way, the other is neither asked nor sent.</summary>
    [Test]
    public async Task A_vote_and_auto_complete_go_one_at_a_time()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own);
        var votes = phone.App.Session!.Votes;
        _ = await AskAsync(phone, Own, AutoCompleteChange.Cancel);
        wire.Clear();
        await votes.TapAsync(Page(phone, Own), PullRequestVote.Approve);
        await Assert.That((votes.Asking, votes.WordsOf(Own), wire.Read.Count)).IsEqualTo((null, null, 0));

        // Nothing is on its way yet, so the page does not say so.
        await Assert.That(votes.Check(Page(phone, Own), PullRequestVote.Approve).CanRun).IsTrue();

        var until = new TaskCompletionSource();
        wire.Until = until.Task;
        var sending = ConfirmAsync(phone);
        await wire.Arrived;
        await votes.TapAsync(Page(phone, Own), PullRequestVote.Approve);
        await Assert.That((votes.Asking, votes.Check(Page(phone, Own), PullRequestVote.Approve).Reason)).IsEqualTo((null, "Something else is on its way to a pull request."));
        until.SetResult();
        await sending;

        // And the other way round.
        until = new TaskCompletionSource();
        wire.Until = until.Task;
        await votes.TapAsync(Page(phone, Own), PullRequestVote.WaitForAuthor);
        await Auto(phone).TapAsync(Page(phone, Own), AutoCompleteChange.Set);
        await Assert.That((votes.Asking is null, Auto(phone).Asking)).IsEqualTo((false, null));
        sending = votes.ConfirmAsync(votes.Asking!, _ => Task.FromResult(true));
        await Auto(phone).TapAsync(Page(phone, Own), AutoCompleteChange.Set);
        await Assert.That((Auto(phone).Asking, Auto(phone).IsBusy)).IsEqualTo((null, false));
        until.SetResult();
        await sending;
        await Assert.That(Auto(phone).Check(Page(phone, Own), AutoCompleteChange.Set).CanRun).IsTrue();
        await Assert.That(wire.Written).Count().IsEqualTo(2);
    }

    /// <summary>Whoever listens to how it ended can fail: it is there, and that is what is said.</summary>
    [Test]
    public async Task A_listener_that_fails_does_not_change_how_it_ended()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own);
        phone.App.Session!.Send.Ended += (_, _) => throw new IOException("Full.");
        _ = await AskAsync(phone, Own, AutoCompleteChange.Cancel);
        await ConfirmAsync(phone);
        await Assert.That((phone.App.TakeWords(), Auto(phone).WordsOf(Own), wire.Written.Count)).IsEqualTo(("Auto-complete cancelled on !4821.", null, 1));
    }

    [Test]
    public async Task One_that_cannot_be_stored_first_is_not_sent()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        _ = await AskAsync(phone, Own, AutoCompleteChange.Set);
        phone.Keys.Made = () => throw new Phone.Storage.TokenKeyException("no");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(Auto(phone).WordsOf(Own)).StartsWith("Nothing was sent: the phone could not store");
        phone.Keys.Made = null;
    }

    /// <summary>The token is stored anew while it is out: said once, and the new session reads what became of it.</summary>
    [Test]
    public async Task One_that_is_out_is_followed_by_the_next_session()
    {
        var wire = new Wire { Until = new TaskCompletionSource().Task };
        using var phone = await OpenAsync(wire, Own);
        _ = await AskAsync(phone, Own, AutoCompleteChange.Cancel);
        var sending = ConfirmAsync(phone);
        await wire.Arrived;
        await AnewAsync(phone, isRestart: false);
        await sending;
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Auto-complete on !4821 may have been cancelled: the app did not hear from Azure DevOps. Open it to see whether it is set.");
        await Assert.That((phone.App.TakeWords(), Auto(phone).IsUnheard(Own), phone.App.Session!.Votes.IsUnheard(Own))).IsEqualTo((null, true, false));
        await Page(phone, Own).OpenAsync();
        await Assert.That(Auto(phone).WordsOf(Own)).EndsWith("That may yet change.");
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>
    /// A vote is asked about, and only then nobody hears of a change that a session before this one sent: the question does not know of it, so
    /// it is not sent, and no button is on before a new read.
    /// </summary>
    [Test]
    public async Task A_vote_asked_before_it_was_unheard_is_not_sent()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        var votes = phone.App.Session!.Votes;
        await votes.TapAsync(Page(phone, Own), PullRequestVote.Reject);
        var question = votes.Asking!;
        Silence(wire);
        Auto(phone).TakeLate(Auto(phone), Own, AutoCompleteChange.Set);
        await Assert.That(Auto(phone).IsUnheard(Own)).IsTrue();
        wire.OnRead = null;
        await votes.ConfirmAsync(question, _ => Task.FromResult(true));
        await Assert.That(question.Problem).StartsWith("Nothing was sent: what you did before may have been sent");
        await Assert.That((wire.Written.Count, votes.Check(Page(phone, Own), PullRequestVote.Reject).CanRun)).IsEqualTo((0, false));
    }

    /// <summary>Disconnected before it went out, it does not go; after that, the screen that connects says that nobody heard of it.</summary>
    [Test]
    [Arguments(false, "Your last change of auto-complete was not sent.")]
    [Arguments(true, "The app did not hear whether your last change of auto-complete arrived. Look at the pull request in the browser.")]
    public async Task A_disconnect_ends_it_or_says_so(bool isOut, string words)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        _ = await AskAsync(phone, Own, AutoCompleteChange.Set);
        var until = new TaskCompletionSource();
        Task sending;
        if (isOut)
        {
            wire.Until = until.Task;
            sending = ConfirmAsync(phone);
            await wire.Arrived;
            phone.App.Disconnect();
        }
        else
        {
            wire.Rewrite = (_, body) =>
            {
                phone.App.Disconnect();
                return body;
            };
            sending = ConfirmAsync(phone);
        }

        until.SetResult();
        await sending;
        await Assert.That(wire.Written.Count).IsEqualTo(isOut ? 1 : 0);
        await Assert.That(phone.App.Connecting!.Reason).EndsWith(words);
    }

    [Test]
    public async Task A_closed_question_and_a_second_tap_send_nothing()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own);
        var question = await AskAsync(phone, Own, AutoCompleteChange.Cancel);
        phone.App.Back();
        await Auto(phone).ConfirmAsync(question, _ => Task.FromResult(true));
        await Assert.That((Auto(phone).Asking, wire.Written.Count)).IsEqualTo((null, 0));

        question = await AskAsync(phone, Own, AutoCompleteChange.Cancel);
        var until = new TaskCompletionSource();
        wire.Until = until.Task;
        var first = ConfirmAsync(phone);
        await wire.Arrived;
        await Auto(phone).ConfirmAsync(question, _ => Task.FromResult(true));
        await Assert.That(Auto(phone).WordsOf(Own)).IsEqualTo("Auto-complete is being cancelled");
        until.SetResult();
        await first;
        await Assert.That(wire.Written).HasSingleItem();
    }

    private static string Answer(int id, string setter, string strategy) =>
        $$$"""{"pullRequestId":{{{id}}},"status":"active","autoCompleteSetBy":{"id":"{{{setter}}}"},"completionOptions":{"mergeStrategy":"{{{strategy}}}"}}""";

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static void Silence(Wire wire) => wire.OnRead = ("/pullrequests/4821", () => throw new HttpRequestException("gone"));

    // No answer to the write, and the read after it fails too.
    private static Wire Silent()
    {
        var wire = new Wire();
        wire.Answer = _ =>
        {
            Silence(wire);
            throw new HttpRequestException(HttpRequestError.ResponseEnded, "broken");
        };
        return wire;
    }

    private static Task AnewAsync(InventedApp phone, bool isRestart) =>
        isRestart ? phone.Again().StartAsync() : phone.App.SaveAsync(phone.Invented.Connection, InventedAzureDevOps.Token);
}
