using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Requests;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Voting on a pull request, over the whole app without its screens.</summary>
public sealed class VoteTests
{
    private const int Theirs = 4830;
    private const int Own = 4821;
    private const string Me = "5a3c1e00-0000-4000-8000-000000000001";

    /// <summary>What is sent, byte for byte and once, to my own entry; and it is read back.</summary>
    [Test]
    [Arguments(PullRequestVote.Approve, 10, "Approved !4830.")]
    [Arguments(PullRequestVote.ApproveWithSuggestions, 5, "Approved !4830 with suggestions.")]
    [Arguments(PullRequestVote.WaitForAuthor, -5, "Voted \"waiting for author\" on !4830.")]
    [Arguments(PullRequestVote.Reject, -10, "Rejected !4830.")]
    public async Task Each_vote_is_asked_sent_once_and_read_back(PullRequestVote vote, int number, string words)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs);
        var question = await AskAsync(phone, Theirs, vote);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That((question.AsksWho, phone.App.Navigation.Top)).IsEqualTo((false, (Screen)new VoteAskSheet(question)));
        await ConfirmAsync(phone, _ => throw new InvalidOperationException("Not asked who it is."));

        await Assert.That(wire.Written).IsEquivalentTo([Sent(Theirs, number)]);
        await Assert.That(wire.Written[0]).EndsWith($"/pullRequests/4830/reviewers/{Me}?api-version=7.1 {{\"vote\":{number}}}");
        await Assert.That(phone.App.TakeWords()).IsEqualTo(words);
        await Assert.That(Page(phone, Theirs).Details.Value!.Snapshot.MyVote).IsEqualTo(number);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new PullRequestScreen(Theirs));
        await Assert.That((Votes(phone).IsBusy, Votes(phone).WordsOf(Theirs), Votes(phone).Check(Page(phone, Theirs), vote).CanRun)).IsEqualTo((false, null, false));

        // The lists it can be in are read again.
        await Assert.That(phone.App.Session!.Lists.ToReview.IsDue).IsTrue();

        // And it can be taken back, once more with a question.
        _ = await AskAsync(phone, Theirs, PullRequestVote.Reset);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written[^1]).IsEqualTo(Sent(Theirs, 0));
        await Assert.That(wire.Written).Count().IsEqualTo(2);
    }

    /// <summary>Off, as it is until the person turns it on: no button, no other read, and no permit whatever asks for one.</summary>
    [Test]
    public async Task While_the_switch_is_off_nothing_can_be_sent()
    {
        var (off, on) = (new Wire(), new Wire());
        using var phone = await OpenAsync(off, Theirs, isOn: false);
        using var other = await OpenAsync(on, Theirs);
        await Assert.That(off.Read.Order()).IsEquivalentTo(on.Read.Order());
        await Assert.That((new PhoneProject(phone.App.Settings.Connection!).ChangePullRequests, phone.App.Settings.Shown!.ChangePullRequests, Votes(phone).IsOn)).IsEqualTo((false, false, false));
        var count = off.Read.Count;
        foreach (var vote in Enum.GetValues<PullRequestVote>())
        {
            await Votes(phone).TapAsync(Page(phone, Theirs), vote);
        }

        await Assert.That((Votes(phone).Asking, off.Read.Count)).IsEqualTo((null, count));
        await Assert.That(await SendAsync(phone)).IsEqualTo((SendOutcome.NotSent, "Nothing was sent: Change pull requests is off in Settings."));
        await Assert.That(off.Written).IsEmpty();
        await phone.App.CheckTokenAsync();
        await other.App.CheckTokenAsync();
        await Assert.That(phone.App.Checking.Writes.Select(w => w.Name)).DoesNotContain("Vote on pull requests");
        await Assert.That(other.App.Checking.Writes.Select(w => w.Name)).Contains("Vote on pull requests");
    }

    /// <summary>Turned off with the question open, or after a disconnect: the send step itself says no.</summary>
    [Test]
    public async Task Turned_off_or_disconnected_the_send_step_gives_no_permit()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs);
        _ = await AskAsync(phone, Theirs, PullRequestVote.Approve);
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = false }));
        await ConfirmAsync(phone);
        await Assert.That(await SendAsync(phone)).IsEqualTo((SendOutcome.NotSent, "Nothing was sent: Change pull requests is off in Settings."));

        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        var send = phone.App.Session!.Send;
        phone.App.Disconnect();
        await Assert.That(phone.App.Settings.Shown).IsNull();
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        await Assert.That(await SendAsync(phone, send)).IsEqualTo((SendOutcome.NotSent, "Nothing was sent: Change pull requests is off in Settings."));
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>It was turned on for one person in one project. Another team, or a new token of that person, is still that.</summary>
    [Test]
    [Arguments("team", true)]
    [Arguments("project", false)]
    [Arguments("person", false)]
    [Arguments("organisation", false)]
    public async Task It_is_of_one_connection(string other, bool isOn)
    {
        using var phone = await OpenAsync(new Wire(), Theirs);
        var saved = phone.App.Session!.Saved;
        var now = other switch
        {
            "team" => saved with { Team = "Another team" },
            "project" => saved with { ProjectId = Guid.NewGuid() },
            "person" => saved with { UserId = Guid.NewGuid() },
            _ => saved with { Organisation = "https://dev.azure.com/another-sample" },
        };
        await phone.App.SaveAsync(now, InventedAzureDevOps.Token);
        await Assert.That(phone.App.Settings.Shown!.ChangePullRequests).IsEqualTo(isOn);
    }

    /// <summary>With auto-complete set, an approval can merge it: that is said, and Android asks who it is.</summary>
    [Test]
    [Arguments(true, "This can merge it at once", "Noor Sample has set auto-complete, and by the policies of main yours is the last approval it waits for.")]
    [Arguments(false, "Auto-complete is on, so this can merge it", "Noor Sample has set it.")]
    public async Task An_approval_that_can_merge_asks_who_it_is(bool isLast, string title, string text)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs, Pretend.VoteMerges);
        if (!isLast)
        {
            // The policy does not say whom it leaves out: then it is not certain.
            wire.Rewrite = (path, body) => path.Contains("/policy/evaluations", StringComparison.Ordinal) ? body.Replace("\"blockLastPusherVote\":false", "\"x\":0", StringComparison.Ordinal) : body;
        }

        // Another vote merges nothing.
        await Assert.That((await AskAsync(phone, Theirs, PullRequestVote.Reject)).AsksWho).IsFalse();
        phone.App.Back();

        var question = await AskAsync(phone, Theirs, PullRequestVote.Approve);
        await Assert.That((question.AsksWho, question.Merges)).IsEqualTo((true, new VoteNote(title, text)));

        phone.HasScreenLock = false;
        await ConfirmAsync(phone);
        await Assert.That(question.Problem).IsEqualTo(PullRequestVotes.Refusal(InventedApp.NoLock));
        phone.HasScreenLock = true;
        await ConfirmAsync(phone, _ => Task.FromResult(false));
        await Assert.That(question.Problem).IsEqualTo("Nothing was sent: the phone did not say who you are.");
        await ConfirmAsync(phone, _ => throw new InvalidOperationException());
        await ConfirmAsync(phone, _ =>
        {
            phone.App.Left();
            return Task.FromResult(true);
        });
        await Assert.That(question.Problem).Contains("The app was left");
        await Assert.That(wire.Written).IsEmpty();
        phone.App.Returned();

        var asked = 0;
        await ConfirmAsync(phone, q =>
        {
            asked++;
            return Task.FromResult(q == question);
        });
        await Assert.That((asked, wire.Written.Count)).IsEqualTo((1, 1));
        await Assert.That(Page(phone, Theirs).Details.Value!.Snapshot.State).IsEqualTo(PullRequestState.Completed);
    }

    /// <summary>My own: whether it counts is what its policies say, read then; the drawing's four.</summary>
    [Test]
    [Arguments(Pretend.OwnVoteCounts, "Your approval shows on the pull request, and counts toward the 2 approvals that main needs.", null)]
    [Arguments(Pretend.Nothing, "Your approval shows on the pull request.", "It will not count on main")]
    [Arguments(Pretend.IPushedLast, "Your approval shows on the pull request.", "It will not count now")]
    [Arguments(Pretend.PoliciesFailLater, "Your approval shows on the pull request.", "Not known whether it counts")]
    public async Task An_own_one_says_whether_it_counts(Pretend pretend, string words, string? note)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, pretend);
        wire.Clear();
        var question = await AskAsync(phone, Own, PullRequestVote.Approve);
        await Assert.That((question.Title, question.Words, question.Note?.Title)).IsEqualTo(("Approve your own !4821?", words, note));

        // I set auto-complete on it myself.
        await Assert.That((question.AsksWho, question.Merges!.Title, question.Merges.Text)).IsEqualTo(
            pretend is Pretend.Nothing or Pretend.IPushedLast
                ? (true, "Auto-complete is on", "You have set it. It merges when what it waits for is there, and your approval does not count toward that.")
                : (true, "Auto-complete is on, so this can merge it", "You have set it."));

        // The pull request and its policies; who pushed only where a policy asks it.
        await Assert.That(wire.Read.Count).IsEqualTo(pretend == Pretend.IPushedLast ? 3 : 2).Because(string.Join('\n', wire.Read));
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Own, 10)]);
    }

    /// <summary>What was shown is what is voted on: another one now, and nothing is sent.</summary>
    [Test]
    [Arguments("pushed", true)]
    [Arguments("draft", false)]
    [Arguments("closed", false)]
    [Arguments("my vote", false)]
    [Arguments("target", false)]
    [Arguments("auto-complete", false)]
    [Arguments("no commit", false)]
    public async Task Another_one_than_was_shown_gets_no_vote(string what, bool hasNewChanges)
    {
        // Between the question and the yes.
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs);
        _ = await AskAsync(phone, Theirs, PullRequestVote.Approve);
        Change(wire, what);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        var stop = ((StoppedWriteSheet)phone.App.Navigation.Top).Stop;
        await Assert.That((stop.Id, stop.Title, stop.HasNewChanges)).IsEqualTo((Theirs, hasNewChanges ? "Not approved yet" : "Your vote was not sent", hasNewChanges));
        await Assert.That((Votes(phone).IsBusy, Votes(phone).Asking)).IsEqualTo((false, null));

        // What is shown is still what was shown, until the person reads it again: the same tap stops before it asks.
        phone.App.Back();
        if (what != "auto-complete")
        {
            await Votes(phone).TapAsync(Page(phone, Theirs), PullRequestVote.Approve);
            await Assert.That((Votes(phone).Asking, phone.App.Navigation.Top)).IsEqualTo((null, (Screen)new StoppedWriteSheet(stop)));
        }

        // A vote without a read before its question is held by the read before the send.
        if (what is not ("auto-complete" or "my vote"))
        {
            phone.App.Back();
            _ = await AskAsync(phone, Theirs, PullRequestVote.Reject);
            await ConfirmAsync(phone);
            await Assert.That(((StoppedWriteSheet)phone.App.Navigation.Top).Stop.Title).IsEqualTo("Your vote was not sent");
        }

        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>The files are of an older commit than what was read since: a vote is for what the files show.</summary>
    [Test]
    public async Task The_files_that_are_shown_are_what_is_voted_on()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs);
        var page = Page(phone, Theirs);
        var shown = page.ShownCommit;
        Change(wire, "pushed");
        await page.ReadCommentsAsync();
        await Assert.That(page.Details.Value!.Snapshot.SourceCommit).IsNotEqualTo(shown);
        await Assert.That(page.ShownCommit).IsEqualTo(shown);
        await Votes(phone).TapAsync(page, PullRequestVote.Approve);
        await Assert.That(((StoppedWriteSheet)phone.App.Navigation.Top).Stop.HasNewChanges).IsTrue();

        phone.App.Back();
        await page.RefreshAsync();
        _ = await AskAsync(phone, Theirs, PullRequestVote.Approve);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>No answer, or a yes without my vote in it: it is read, not sent again, and no button is on until a read says what is there.</summary>
    [Test]
    [Arguments("breaks")]
    [Arguments("500")]
    [Arguments("another's")]
    [Arguments("another vote")]
    [Arguments("nothing")]
    public async Task Without_a_word_it_is_read_and_never_sent_again(string how)
    {
        var wire = new Wire();
        wire.Answer = _ =>
        {
            wire.OnRead = ("/pullrequests/4830", () => throw new HttpRequestException("gone"));
            return how switch
            {
                "breaks" => throw new HttpRequestException(HttpRequestError.ResponseEnded, "broken"),
                "500" => Wire.Answered(500),
                "another's" => Json("""{"id":"5a3c1e00-0000-4000-8000-0000000000ff","vote":10}"""),
                "another vote" => Json($$"""{"id":"{{Me}}","vote":0}"""),
                _ => Json("{}"),
            };
        };
        using var phone = await OpenAsync(wire, Theirs);
        _ = await AskAsync(phone, Theirs, PullRequestVote.Approve);
        await ConfirmAsync(phone);
        await Assert.That(phone.App.TakeWords()).StartsWith("Your vote on !4830 may have been sent");
        await Assert.That(Votes(phone).WordsOf(Theirs)).Contains("may have been sent");
        foreach (var vote in Enum.GetValues<PullRequestVote>())
        {
            await Assert.That(Votes(phone).Check(Page(phone, Theirs), vote).CanRun).IsFalse();
        }

        // A read that began before it says nothing about it.
        Votes(phone).Seen(Page(phone, Theirs).Details.Value!.Snapshot, moment: 0);
        await Assert.That(Votes(phone).WordsOf(Theirs)).Contains("may have been sent");

        wire.OnRead = null;
        await Page(phone, Theirs).RefreshAsync();
        await Assert.That(Votes(phone).WordsOf(Theirs)).IsEqualTo("It was read again, and your last vote is not there. It may yet arrive.");
        await Assert.That(Votes(phone).Check(Page(phone, Theirs), PullRequestVote.Approve).CanRun).IsTrue();
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>It did arrive, though nobody said so: the read after it shows that.</summary>
    [Test]
    public async Task One_that_arrived_without_a_word_is_found()
    {
        var wire = new Wire();
        wire.Answer = _ =>
        {
            Change(wire, "it arrived");
            throw new HttpRequestException(HttpRequestError.ResponseEnded, "broken");
        };
        using var phone = await OpenAsync(wire, Theirs);
        _ = await AskAsync(phone, Theirs, PullRequestVote.Approve);
        await ConfirmAsync(phone);
        await Assert.That((Votes(phone).WordsOf(Theirs), Page(phone, Theirs).Details.Value!.Snapshot.MyVote)).IsEqualTo((null, 10));
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>What Azure DevOps says no to was not done, and the page says why.</summary>
    [Test]
    [Arguments(400, "did not take your vote")]
    [Arguments(404, "did not take your vote")]
    [Arguments(409, "did not take your vote")]
    [Arguments(412, "did not take your vote")]
    [Arguments(401, null)]
    [Arguments(403, null)]
    public async Task A_no_is_said(int status, string? words)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire, Theirs);
        _ = await AskAsync(phone, Theirs, PullRequestVote.Approve);
        await ConfirmAsync(phone);
        var said = Votes(phone).WordsOf(Theirs);
        await Assert.That(said).IsNotNull();
        await Assert.That(said!).DoesNotContain("a server's own words");
        await Assert.That(said).DoesNotContain("may have been sent");
        if (words is not null)
        {
            await Assert.That(said).Contains(words);
        }

        await Assert.That(phone.App.Navigation.Top).IsEqualTo(status is 401 or 403 ? new WriteRefusedSheet(NeedsCode: true) : new PullRequestScreen(Theirs));
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>The app is left while the pull request is read for the last time: the yes is worth nothing any more.</summary>
    [Test]
    public async Task Left_before_it_is_sent_it_is_not()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs);
        _ = await AskAsync(phone, Theirs, PullRequestVote.Approve);
        wire.Rewrite = (path, body) =>
        {
            phone.App.Left();
            return body;
        };
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(Votes(phone).WordsOf(Theirs)).IsEqualTo(PullRequestTurn.GoneWords);
    }

    /// <summary>The files say themselves which commit they are of, whatever the pull request said a moment before; and no drawing in between finds the buttons off.</summary>
    [Test]
    public async Task What_is_shown_is_the_files_own_commit()
    {
        var wire = new Wire { Rewrite = (path, body) => path.Contains("/4830/iterations?", StringComparison.OrdinalIgnoreCase) ? WithCommit(body, "a000000000000000000000000000000000000001") : body };
        using var phone = await OpenAsync(wire, Theirs);
        await Assert.That(Page(phone, Theirs).ShownCommit).IsEqualTo("a000000000000000000000000000000000000001");
        await Votes(phone).TapAsync(Page(phone, Theirs), PullRequestVote.Approve);
        await Assert.That(((StoppedWriteSheet)phone.App.Navigation.Top).Stop.HasNewChanges).IsTrue();

        using var other = new InventedApp(startsConnected: true);
        await other.App.StartAsync();
        other.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        other.App.Navigation.Push(new PullRequestScreen(Theirs));
        var page = Page(other, Theirs);
        List<string?> shown = [];
        page.Changed += () =>
        {
            if (page.Details is { Value: not null, IsReading: false })
            {
                shown.Add(page.ShownCommit);
            }
        };
        await page.OpenAsync();
        await Assert.That(shown).IsNotEmpty();
        await Assert.That(shown).DoesNotContain((string?)null);

        static string WithCommit(string body, string commit)
        {
            var read = JsonNode.Parse(body)!;
            read["value"]!.AsArray()[^1]!["sourceRefCommit"] = new JsonObject { ["commitId"] = commit };
            return read.ToJsonString();
        }
    }

    /// <summary>Taking back a vote that holds it can merge it too: that is said, and one who was not told of it is stopped.</summary>
    [Test]
    public async Task Taking_back_a_vote_that_holds_it_says_that_it_can_merge()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs, Pretend.VoteMerges);
        await Assert.That((await AskAsync(phone, Theirs, PullRequestVote.Reject)).Merges).IsNull();
        await ConfirmAsync(phone);
        var question = await AskAsync(phone, Theirs, PullRequestVote.Reset);
        await Assert.That((question.Merges?.Title, question.AsksWho)).IsEqualTo(("Auto-complete is on, so this can merge it", false));

        var later = new Wire();
        using var other = await OpenAsync(later, Theirs);
        _ = await AskAsync(other, Theirs, PullRequestVote.Reject);
        await ConfirmAsync(other);
        _ = await AskAsync(other, Theirs, PullRequestVote.Reset);
        later.Rewrite = (path, body) =>
        {
            if (!path.Contains("/pullrequests/4830?", StringComparison.OrdinalIgnoreCase))
            {
                return body;
            }

            var pr = JsonNode.Parse(body)!.AsObject();
            pr["autoCompleteSetBy"] = new JsonObject { ["id"] = "5a3c1e00-0000-4000-8000-000000000011", ["displayName"] = "Noor Sample" };
            return pr.ToJsonString();
        };
        await ConfirmAsync(other);
        await Assert.That(((StoppedWriteSheet)other.App.Navigation.Top).Stop.Text).Contains("auto-complete");
        await Assert.That(later.Written).HasSingleItem();
    }

    /// <summary>The page is left and opened again while the vote is out: it is the same page, and it reads the vote.</summary>
    [Test]
    public async Task Left_and_opened_again_the_page_shows_the_vote()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs);
        _ = await AskAsync(phone, Theirs, PullRequestVote.Approve);
        var until = new TaskCompletionSource();
        wire.Until = until.Task;
        var sending = ConfirmAsync(phone);
        await wire.Arrived;
        var page = Page(phone, Theirs);
        phone.App.Navigation.Go(Place.MyWork);

        // As the shell does after each step.
        phone.App.Session!.Keep([phone.App.Navigation.Top]);
        phone.App.Navigation.Push(new PullRequestScreen(Theirs));
        await page.OpenAsync();
        until.SetResult();
        await sending;
        await Assert.That(Page(phone, Theirs)).IsSameReferenceAs(page);
        await Assert.That(page.Details.Value!.Snapshot.MyVote).IsEqualTo(10);
    }

    /// <summary>Disconnected before it went out, it does not go; after that, the screen that connects says that nobody heard of it.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_disconnect_ends_it_or_says_so(bool isOut)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs);
        _ = await AskAsync(phone, Theirs, PullRequestVote.Approve);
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
        await Assert.That(phone.App.Connecting!.Reason).EndsWith(isOut ? PhoneApp.VoteNotHeard : PhoneApp.VoteNotSent);
    }

    /// <summary>A question that is closed is not asked any more, and one yes is one vote.</summary>
    [Test]
    public async Task A_closed_question_and_a_second_tap_send_nothing()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs);
        var question = await AskAsync(phone, Theirs, PullRequestVote.Approve);
        phone.App.Back();
        await Votes(phone).ConfirmAsync(question, _ => Task.FromResult(true));
        await Assert.That((Votes(phone).Asking, wire.Written.Count)).IsEqualTo((null, 0));

        question = await AskAsync(phone, Theirs, PullRequestVote.Approve);
        var until = new TaskCompletionSource();
        wire.Until = until.Task;
        var first = ConfirmAsync(phone);
        await wire.Arrived;
        await Votes(phone).ConfirmAsync(question, _ => Task.FromResult(true));
        await Votes(phone).TapAsync(Page(phone, Theirs), PullRequestVote.Reject);
        await Assert.That((Votes(phone).IsBusy, Votes(phone).Asking, Votes(phone).WordsOf(Theirs))).IsEqualTo((true, null, "Your vote is being sent"));
        until.SetResult();
        await first;
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>The app was left while it read what to ask: nothing comes up when one is back.</summary>
    [Test]
    public async Task Left_before_it_asks_it_does_not()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs);
        wire.Rewrite = (_, body) =>
        {
            phone.App.Left();
            return body;
        };
        await Votes(phone).TapAsync(Page(phone, Theirs), PullRequestVote.Approve);
        await Assert.That((Votes(phone).Asking, Votes(phone).IsBusy, phone.App.Navigation.Top)).IsEqualTo((null, false, (Screen)new PullRequestScreen(Theirs)));
    }

    /// <summary>A permission is for one vote, on one pull request, at one commit, once, and for a minute.</summary>
    [Test]
    public async Task A_permission_is_for_one_vote()
    {
        var clock = new HandClock();
        VotePermission New() => new(Theirs, PullRequestVote.Approve, "c1", clock);
        await Assert.That(New().TryUse(Own, PullRequestVote.Approve, "c1")).IsFalse();
        await Assert.That(New().TryUse(Theirs, PullRequestVote.ApproveWithSuggestions, "c1")).IsFalse();
        await Assert.That(New().TryUse(Theirs, PullRequestVote.Approve, "c2")).IsFalse();
        var one = New();
        await Assert.That((one.TryUse(Theirs, PullRequestVote.Approve, "c1"), one.TryUse(Theirs, PullRequestVote.Approve, "c1"))).IsEqualTo((true, false));
        var ended = New();
        ended.End();
        await Assert.That(ended.TryUse(Theirs, PullRequestVote.Approve, "c1")).IsFalse();
        var late = New();
        clock.Now += 60_000;
        await Assert.That(late.TryUse(Theirs, PullRequestVote.Approve, "c1")).IsFalse();
    }

    /// <summary>Its body is one of the five votes and nothing else.</summary>
    [Test]
    [Arguments("""{"vote":10}""", true)]
    [Arguments("""{"vote":-5}""", true)]
    [Arguments("""{"vote":1}""", false)]
    [Arguments("""{"vote":"10"}""", false)]
    [Arguments("""{"vote":10,"isRequired":true}""", false)]
    [Arguments("""{"vote":10,"vote":-10}""", false)]
    [Arguments("""{"isFlagged":true}""", false)]
    [Arguments("""{}""", false)]
    [Arguments("""[{"vote":10}]""", false)]
    public async Task The_body_is_a_vote_and_nothing_else(string body, bool may)
    {
        var line = PhoneWrites.All.Single(w => w.Request.Client == "GitClient.SetVoteAsync");
        await Assert.That(line.Body is JsonBody { Is: var isIt } && isIt(JsonElement.Parse(body))).IsEqualTo(may);
    }

    private static async Task<InventedApp> OpenAsync(Wire wire, int id, Pretend pretend = Pretend.Nothing, bool isOn = true)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        phone.Invented.Pretends = pretend;
        await phone.App.StartAsync();
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = isOn }));
        phone.App.Navigation.Push(new PullRequestScreen(id));
        await Page(phone, id).OpenAsync();
        return phone;
    }

    private static PullRequestVotes Votes(InventedApp phone) => phone.App.Session!.Votes;

    private static PullRequestPage Page(InventedApp phone, int id) => phone.App.Session!.PullRequest(id);

    private static async Task<VoteQuestion> AskAsync(InventedApp phone, int id, PullRequestVote vote)
    {
        await Votes(phone).TapAsync(Page(phone, id), vote);
        return Votes(phone).Asking ?? throw new InvalidOperationException($"Not asked: {Votes(phone).WordsOf(id) ?? Votes(phone).Check(Page(phone, id), vote).Reason ?? phone.App.Navigation.Top.ToString()}");
    }

    private static Task ConfirmAsync(InventedApp phone, Func<VoteQuestion, Task<bool>>? ask = null) => Votes(phone).ConfirmAsync(Votes(phone).Asking!, ask ?? (_ => Task.FromResult(true)));

    // Straight to the step that sends, with a permission that is good: what the screens would never do.
    private static async Task<(SendOutcome, string)> SendAsync(InventedApp phone, SendStep? send = null)
    {
        var permission = new VotePermission(Theirs, PullRequestVote.Approve, "c1", TimeProvider.System);
        return await (send ?? phone.App.Session!.Send).VoteAsync(permission, Guid.NewGuid(), Theirs, PullRequestVote.Approve, "c1", Guid.Parse(Me)) switch
        {
            SendResult result => (result.Outcome, result.Text),
            SendIsBusy => throw new InvalidOperationException("Busy."),
        };
    }

    private static string Sent(int id, int vote) =>
        $$"""PUT /fabrikam-sample/Sample%20Project/_apis/git/repositories/{{(id == Own ? Repository : TheirRepository)}}/pullRequests/{{id}}/reviewers/{{Me}}?api-version=7.1 {"vote":{{vote}}}""";

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    // From now on every read of the one pull request says this.
    private static void Change(Wire wire, string what) => wire.Rewrite = (path, body) =>
    {
        if (!path.Contains("/pullrequests/4830?", StringComparison.OrdinalIgnoreCase))
        {
            return body;
        }

        var pr = JsonNode.Parse(body)!.AsObject();
        switch (what)
        {
            case "pushed":
                pr["lastMergeSourceCommit"]!["commitId"] = "e000000000000000000000000000000000000001";
                break;
            case "no commit":
                pr.Remove("lastMergeSourceCommit");
                break;
            case "draft":
                pr["isDraft"] = true;
                break;
            case "closed":
                pr["status"] = "abandoned";
                break;
            case "target":
                pr["targetRefName"] = "refs/heads/release";
                break;
            case "auto-complete":
                pr["autoCompleteSetBy"] = new JsonObject { ["id"] = "5a3c1e00-0000-4000-8000-000000000011", ["displayName"] = "Noor Sample" };
                break;
            default:
                pr["reviewers"]!.AsArray().Single(r => (string?)r!["id"] == Me)!["vote"] = what == "it arrived" ? 10 : -5;
                break;
        }

        return pr.ToJsonString();
    };

    private const string Repository = "5a3c1e00-0000-4000-8000-000000000501";
    private const string TheirRepository = "5a3c1e00-0000-4000-8000-000000000503";

    private sealed class HandClock : TimeProvider
    {
        internal long Now { get; set; }

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => Now;
    }
}
