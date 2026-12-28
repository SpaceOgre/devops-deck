using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>What is said of a vote when the phone fails, Android stops the app, or the connection is another meanwhile.</summary>
public sealed class VoteUnheardTests
{
    private const int Theirs = 4830;

    /// <summary>Whoever listens to how a write ended can fail, as on a full phone: the vote is there, and that is what is said.</summary>
    [Test]
    public async Task A_listener_that_fails_does_not_change_how_it_ended()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.App.Session!.Send.Ended += (_, _) => throw new IOException("Full.");
        await VoteAsync(phone);
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Approved !4830.");
        await Assert.That((Votes(phone).WordsOf(Theirs), Page(phone).Details.Value!.Snapshot.MyVote, wire.Written.Count)).IsEqualTo((null, 10, 1));
    }

    [Test]
    public async Task One_that_cannot_be_stored_first_is_not_sent()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.Keys.Made = () => throw new Phone.Storage.TokenKeyException("no");
        await VoteAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(Votes(phone).WordsOf(Theirs)).StartsWith("Nothing was sent: the phone could not store");
        phone.Keys.Made = null;
        await VoteAsync(phone);
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
    }

    /// <summary>The token is stored anew, or Android stopped the app: it is still not known, until the pull request is read.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task It_is_remembered_over_a_new_session(bool isRestart)
    {
        var wire = Silent();
        using var phone = await OpenAsync(wire);
        await VoteAsync(phone);
        await Assert.That(Votes(phone).WordsOf(Theirs)).Contains("may have been sent");
        wire.OnRead = null;
        await AnewAsync(phone, isRestart);
        await Assert.That(Votes(phone).WordsOf(Theirs)).Contains("may have been sent");
        await Assert.That(phone.App.TakeWords()).Contains("!4830");
        await Assert.That(phone.App.TakeWords()).IsNull();

        await Page(phone).OpenAsync();
        await Assert.That(Votes(phone).WordsOf(Theirs)).IsEqualTo("It was read again, and your last vote is not there. It may yet arrive.");
        await AnewAsync(phone, isRestart: false);
        await Assert.That((Votes(phone).WordsOf(Theirs), wire.Written.Count)).IsEqualTo((null, 1));
    }

    /// <summary>The token is stored anew while the vote is out, which ends the wait for its answer: said once, and the new session reads what became of it.</summary>
    [Test]
    public async Task One_that_is_out_is_followed_by_the_next_session()
    {
        var wire = new Wire { Until = new TaskCompletionSource().Task };
        using var phone = await OpenAsync(wire);
        var before = Votes(phone);
        var sending = VoteAsync(phone);
        await wire.Arrived;
        await AnewAsync(phone, isRestart: false);
        await sending;
        await Assert.That(Votes(phone)).IsNotSameReferenceAs(before);
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Your vote on !4830 may have been sent: the app did not hear from Azure DevOps. Open it to see your vote.");
        await Assert.That((phone.App.TakeWords(), Votes(phone).WordsOf(Theirs)?.Contains("may have been sent", StringComparison.Ordinal))).IsEqualTo((null, true));
        await Page(phone).OpenAsync();
        await Assert.That(Votes(phone).WordsOf(Theirs)).EndsWith("It may yet arrive.");
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>The session before this one ends late: without a word it is not known, whatever was read until then; with one it is.</summary>
    [Test]
    public async Task What_the_session_before_hears_late_counts()
    {
        using var phone = await OpenAsync(new Wire());
        var before = Votes(phone);
        await AnewAsync(phone, isRestart: false);
        await Page(phone).OpenAsync();
        var read = Votes(phone).Moment;
        Votes(phone).TakeLate(before, Theirs, PullRequestVote.Approve);
        Votes(phone).Seen(Page(phone).Details.Value!.Snapshot, read);
        await Assert.That(Votes(phone).WordsOf(Theirs)).Contains("may have been sent");
        Votes(phone).Heard(Theirs);
        await Assert.That((Votes(phone).WordsOf(Theirs), Votes(phone).Check(Page(phone), PullRequestVote.Approve).CanRun)).IsEqualTo((null, true));
    }

    /// <summary>Confirmed, and the token is another before it went out: it does not go, and that is said.</summary>
    [Test]
    public async Task One_that_does_not_go_with_a_new_token_says_so()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        await Votes(phone).TapAsync(Page(phone), PullRequestVote.Approve);
        var (read, reading) = (new TaskCompletionSource(), new TaskCompletionSource());
        wire.OnRead = ("/pullrequests/4830", async () =>
        {
            reading.TrySetResult();
            await read.Task;
            throw new HttpRequestException("gone");
        }
        );
        var sending = Votes(phone).ConfirmAsync(Votes(phone).Asking!, _ => Task.FromResult(true));
        await reading.Task;
        await AnewAsync(phone, isRestart: false);
        read.SetResult();
        await sending;
        await Assert.That(phone.App.TakeWords()).StartsWith("Your vote on !4830 was not sent.");
        await Assert.That((wire.Written.Count, Votes(phone).WordsOf(Theirs))).IsEqualTo((0, null));
    }

    /// <summary>What another person's token finds on the phone.</summary>
    [Test]
    public async Task Another_person_is_told_nothing_of_it()
    {
        var wire = Silent();
        using var phone = await OpenAsync(wire);
        await VoteAsync(phone);
        await phone.App.SaveAsync(phone.Invented.Connection with { UserId = Guid.NewGuid() }, InventedAzureDevOps.Token);
        await Assert.That(Votes(phone).WordsOf(Theirs)).IsNull();
        await phone.App.SaveAsync(phone.Invented.Connection, InventedAzureDevOps.Token);
        await Assert.That(Votes(phone).WordsOf(Theirs)).IsNull();
    }

    /// <summary>A number does not break after its mark, and no other text is touched.</summary>
    [Test]
    [Arguments("Approve your own !4821?", "Approve your own !\u20604821?")]
    [Arguments("Done! 12", "Done! 12")]
    [Arguments("Not approved yet!", "Not approved yet!")]
    public async Task A_number_stays_on_one_line(string text, string kept) =>
        await Assert.That(Phone.Reading.NumberText.KeepTogether(text)).IsEqualTo(kept);

    // No answer to the vote, and the read after it fails too.
    private static Wire Silent()
    {
        var wire = new Wire();
        wire.Answer = _ =>
        {
            wire.OnRead = ("/pullrequests/4830", () => throw new HttpRequestException("gone"));
            throw new HttpRequestException(HttpRequestError.ResponseEnded, "broken");
        };
        return wire;
    }

    private static async Task<InventedApp> OpenAsync(Wire wire)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        phone.App.Navigation.Push(new PullRequestScreen(Theirs));
        await Page(phone).OpenAsync();
        return phone;
    }

    private static Task AnewAsync(InventedApp phone, bool isRestart) =>
        isRestart ? phone.Again().StartAsync() : phone.App.SaveAsync(phone.Invented.Connection, InventedAzureDevOps.Token);

    private static async Task VoteAsync(InventedApp phone)
    {
        await Votes(phone).TapAsync(Page(phone), PullRequestVote.Approve);
        await Votes(phone).ConfirmAsync(Votes(phone).Asking!, _ => Task.FromResult(true));
    }

    private static PullRequestVotes Votes(InventedApp phone) => phone.App.Session!.Votes;

    private static PullRequestPage Page(InventedApp phone) => phone.App.Session!.PullRequest(Theirs);
}
