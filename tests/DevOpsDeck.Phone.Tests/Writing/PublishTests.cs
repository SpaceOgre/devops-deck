using System.Net;
using System.Text;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;
using static DevOpsDeck.Phone.Tests.Writing.AutoCompleteTests;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Publishing a draft, over the whole app without its screens.</summary>
public sealed class PublishTests
{
    private const int Draft = 4802;
    private const int TheirDraft = 4824;
    private const int Own = 4821;
    private const string Off = "Nothing was sent: Change pull requests is off in Settings.";
    private const string MayBe = "!4802 may have been published: the app did not hear from Azure DevOps.";

    /// <summary>One tap reads nothing and asks; the yes reads it once, sends one body once, and reads the page again, which then has a vote and auto-complete.</summary>
    [Test]
    public async Task It_is_asked_sent_once_and_read_back()
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire);
        phone.HasScreenLock = false;
        wire.Clear();
        var question = Ask(phone);
        await Assert.That((wire.Read.Count, wire.Written.Count)).IsEqualTo((0, 0));
        await Assert.That((question.Title, question.Confirm, question.Decline, question.AsksWho, question.Merges)).IsEqualTo(("Publish !4802?", "Publish", "Cancel", false, null));
        await Assert.That(question.Subject).IsEqualTo(question.PullRequest.Title);
        await Assert.That(question.Words).IsEqualTo(
            "It is no longer a draft: the required reviewers of main are added and notified, reviewers can vote, and the branch's required checks and policies start to apply (build validation runs).");
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new PublishAskSheet(question));

        var readBefore = -1;
        wire.Answer = null;
        var until = new TaskCompletionSource();
        wire.Until = until.Task;
        var sending = ConfirmAsync(phone, _ => throw new InvalidOperationException("Not asked who it is."));
        await wire.Arrived;
        readBefore = wire.Read.Count;
        until.SetResult();
        await sending;
        await Assert.That(readBefore).IsEqualTo(1);
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(wire.Written[0]).StartsWith("PATCH /fabrikam-sample/Sample%20Project/_apis/git/repositories/").And.EndsWith("/pullRequests/4802?api-version=7.1 {\"isDraft\":false}");
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Published !4802.");
        await Assert.That(wire.Read.Count).IsEqualTo(5);
        await Assert.That((Page(phone, Draft).Details.Value!.Snapshot.IsDraft, phone.App.Navigation.Top, Publishing(phone).IsBusy)).IsEqualTo((false, new PullRequestScreen(Draft), false));
        await Assert.That(Publishing(phone).Check(Page(phone, Draft)).CanRun).IsFalse();
        await Assert.That((PullRequestFoot.Of(phone.App.Session!, Page(phone, Draft))!.Buttons[0], PullRequestFoot.Of(phone.App.Session!, Page(phone, Draft))!.Under)).IsEqualTo((new FootButton.SetAutoComplete(true, true), null));
    }

    /// <summary>With auto-complete it can merge: that is said, with who set it, and Android asks who it is, about this and once.</summary>
    [Test]
    public async Task With_auto_complete_it_says_so_and_asks_who_it_is()
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire, Pretend.DraftHasAutoComplete);
        var question = Ask(phone);
        await Assert.That((question.AsksWho, question.Merges)).IsEqualTo((true, new VoteNote("Auto-complete is on, so this can merge it", "You have set it. Once this is published, Azure DevOps can merge it, as soon as nothing holds it.")));
        await Assert.That((question.PromptTitle, question.PromptText)).IsEqualTo(("Publish !4802", question.PullRequest.Title));
        var asked = 0;
        await ConfirmAsync(phone, q =>
        {
            asked++;
            return Task.FromResult(q == question && wire.Written.Count == 0);
        });
        await Assert.That((asked, wire.Written.Count, phone.App.TakeWords())).IsEqualTo((1, 1, "Published !4802."));
    }

    /// <summary>With auto-complete: Android does not say who it is, or cannot ask, or the app is left meanwhile. Nothing is sent.</summary>
    [Test]
    [Arguments("no")]
    [Arguments("fails")]
    [Arguments("left")]
    [Arguments("no lock")]
    public async Task Without_who_it_is_one_that_can_merge_is_not_published(string how)
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire, Pretend.DraftHasAutoComplete);
        var question = Ask(phone);
        phone.HasScreenLock = how != "no lock";
        await ConfirmAsync(phone, _ =>
        {
            if (how == "left")
            {
                phone.App.Left();
            }

            return how switch
            {
                "no" => Task.FromResult(false),
                "left" => Task.FromResult(true),
                "no lock" => throw new InvalidOperationException("It is not asked."),
                _ => throw new IOException("no"),
            };
        });
        await Assert.That((wire.Written.Count, Publishing(phone).IsBusy)).IsEqualTo((0, false));
        await Assert.That(question.Problem).IsNotNull();
        if (how == "no lock")
        {
            await Assert.That(question.Problem).IsEqualTo(PullRequestPublish.Refusal(InventedApp.NoLock));
        }
    }

    /// <summary>Which ones: the desktop's rule, and never one that merges past its policies.</summary>
    [Test]
    [Arguments(TheirDraft, "", "Only the author publishes a draft; Tove Sample opened this one.")]
    [Arguments(Own, "", "It is already published.")]
    [Arguments(Draft, "closed", "This pull request is abandoned.")]
    [Arguments(Draft, "bypass", "Its auto-complete is told to merge without what its policies ask for. The app does not do that: publish it in the browser.")]
    [Arguments(Draft, "no commit", "Azure DevOps does not say which commit it is at, so the app does not know what you would publish. Pull down to read it again.")]
    public async Task Only_an_open_draft_of_my_own_is(int id, string what, string why)
    {
        var wire = new Wire();
        if (what.Length > 0)
        {
            Change(wire, what, id);
        }

        using var phone = await OpenAsync(wire, id, Pretend.DraftHasAutoComplete);
        var check = Publishing(phone).Check(Page(phone, id));
        await Assert.That((check.CanRun, check.Reason)).IsEqualTo((false, why));
        Publishing(phone).Tap(Page(phone, id));
        await Assert.That((Publishing(phone).Asking, wire.Written.Count)).IsEqualTo((null, 0));
    }

    /// <summary>Another one now than was shown: nothing goes, and the sheet says what is new.</summary>
    [Test]
    [Arguments("published", "It is already published.")]
    [Arguments("closed", "This pull request is abandoned.")]
    [Arguments("completed", "!4802 is completed; nothing more can be sent to it.")]
    [Arguments("pushed", "New changes were pushed after you opened this. They would be published too.")]
    [Arguments("no commit", "Azure DevOps does not say which commit it is at now, so the app does not know what you would publish.")]
    [Arguments("target", "It goes into release now, not into main.")]
    [Arguments("set by me", "You have set auto-complete meanwhile, so publishing it can merge it now.")]
    [Arguments("set by Noor", "Noor Sample has set auto-complete meanwhile, so publishing it can merge it now.")]
    public async Task Another_one_than_was_shown_gets_nothing(string what, string why)
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire);
        _ = Ask(phone);
        Change(wire, what, Draft);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(((StoppedWriteSheet)phone.App.Navigation.Top).Stop).IsEqualTo(new StoppedWrite(Draft, "It was not published", why, HasNewChanges: what == "pushed"));
        await Assert.That((Publishing(phone).IsBusy, Publishing(phone).Asking)).IsEqualTo((false, null));
    }

    /// <summary>It had auto-complete when it was asked: another's now is not what the person said yes to, one that is gone merges less.</summary>
    [Test]
    [Arguments("set by Noor", 0)]
    [Arguments("bypass", 0)]
    [Arguments("not set", 1)]
    public async Task Auto_complete_that_was_said_can_only_go(string what, int written)
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire, Pretend.DraftHasAutoComplete);
        _ = Ask(phone);
        Change(wire, what, Draft);
        await ConfirmAsync(phone);
        await Assert.That((wire.Written.Count, phone.App.Navigation.Top is StoppedWriteSheet)).IsEqualTo((written, written == 0));
    }

    /// <summary>Somebody else set it, by id and not by name, or it merges in another way than when it was asked.</summary>
    [Test]
    [Arguments("set by a namesake", "Alex Example has set auto-complete meanwhile, so publishing it can merge it now.")]
    [Arguments("another strategy", "How it is merged, or what happens after that, was changed meanwhile.")]
    [Arguments("keeps the branch", "How it is merged, or what happens after that, was changed meanwhile.")]
    public async Task Auto_complete_that_is_another_now_stops_it(string what, string why)
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire, Pretend.DraftHasAutoComplete);
        _ = Ask(phone);
        Change(wire, what, Draft);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(((StoppedWriteSheet)phone.App.Navigation.Top).Stop).IsEqualTo(new StoppedWrite(Draft, "It was not published", why));
    }

    /// <summary>The lists it is in are read again: they were not due before.</summary>
    [Test]
    public async Task The_lists_are_due_once_it_is_published()
    {
        using var phone = await OpenDraftAsync(new Wire());
        var lists = phone.App.Session!.Lists;
        await lists.RefreshAsync(Place.MyWork, pulled: true);
        await Assert.That((lists.Created.IsDue, lists.ToReview.IsDue)).IsEqualTo((false, false));
        _ = Ask(phone);
        await ConfirmAsync(phone);
        await Assert.That((lists.Created.IsDue, lists.ToReview.IsDue)).IsEqualTo((true, true));
    }

    [Test]
    public async Task What_cannot_be_read_again_is_not_published()
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire);
        _ = Ask(phone);
        wire.OnRead = ("/pullrequests/4802?", () => Task.FromResult(Wire.Answered(403)));
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(Publishing(phone).WordsOf(Draft)).StartsWith("Nothing was sent: it could not be read again just before.");
    }

    [Test]
    public async Task Left_before_it_is_sent_it_is_not()
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire);
        _ = Ask(phone);
        wire.Rewrite = (_, body) =>
        {
            phone.App.Left();
            return body;
        };
        await ConfirmAsync(phone);
        await Assert.That((wire.Written.Count, Publishing(phone).WordsOf(Draft))).IsEqualTo((0, PullRequestTurn.GoneWords));
    }

    /// <summary>Off, and after a disconnect: nothing goes, whatever asks for it.</summary>
    [Test]
    public async Task While_the_switch_is_off_nothing_can_be_sent()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Draft, isOn: false);
        Publishing(phone).Tap(Page(phone, Draft));
        await Assert.That((Publishing(phone).IsOn, Publishing(phone).Asking)).IsEqualTo((false, null));
        var send = phone.App.Session!.Send;
        async Task<(SendOutcome, string)> SendAsync() => ResultOf(await send.PublishAsync(new(Draft, "c1", TimeProvider.System), Guid.NewGuid(), Draft, "c1"));
        await Assert.That(await SendAsync()).IsEqualTo((SendOutcome.NotSent, Off));
        await phone.App.CheckTokenAsync();
        await Assert.That(phone.App.Checking.Writes.Select(w => w.Name)).DoesNotContain("Publish your drafts");

        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        await phone.App.CheckTokenAsync();
        await Assert.That(phone.App.Checking.Writes.Select(w => w.Name)).Contains("Publish your drafts");
        phone.App.Disconnect();
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        await Assert.That(await SendAsync()).IsEqualTo((SendOutcome.NotSent, Off));
        await Assert.That(wire.Written).IsEmpty();
    }

    [Test]
    public async Task Turned_off_with_the_question_open_it_does_not_go()
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire);
        _ = Ask(phone);
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = false }));
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>A permission is for one pull request at one commit, and once.</summary>
    [Test]
    public async Task A_permission_is_for_one_draft_and_once()
    {
        PublishPermission New() => new(Draft, "c1", TimeProvider.System);
        await Assert.That((New().TryUse(Own, "c1"), New().TryUse(Draft, "c2"))).IsEqualTo((false, false));
        var one = New();
        await Assert.That((one.TryUse(Draft, "c1"), one.TryUse(Draft, "c1"))).IsEqualTo((true, false));
        var ended = New();
        ended.End();
        await Assert.That(ended.TryUse(Draft, "c1")).IsFalse();

        // And the step that sends asks it.
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire);
        var send = phone.App.Session!.Send;
        await Assert.That(ResultOf(await send.PublishAsync(New(), Guid.NewGuid(), Draft, "c2"))).IsEqualTo((SendOutcome.NotSent, PullRequestTurn.GoneWords));
        await Assert.That(ResultOf(await send.PublishAsync(one, Guid.NewGuid(), Draft, "c1"))).IsEqualTo((SendOutcome.NotSent, PullRequestTurn.GoneWords));
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>A no is told with its own words, and is no "may have been published".</summary>
    [Test]
    [Arguments(401, true)]
    [Arguments(403, true)]
    [Arguments(409, false)]
    public async Task A_no_is_said(int status, bool isRefused)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(status) };
        using var phone = await OpenDraftAsync(wire);
        _ = Ask(phone);
        await ConfirmAsync(phone);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(isRefused ? new WriteRefusedSheet(NeedsCode: true) : new PullRequestScreen(Draft));
        await Assert.That(Publishing(phone).WordsOf(Draft)).IsNotNull().And.DoesNotContain("may have been published").And.DoesNotContain("a server's own words").And.DoesNotContain("vote");
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>No answer, or a yes that does not say that this one is no draft: it is read, never sent again, and nothing else is offered until it is known.</summary>
    [Test]
    [Arguments("breaks")]
    [Arguments("500")]
    [Arguments("{}")]
    [Arguments("""{"pullRequestId":4802}""")]
    [Arguments("""{"pullRequestId":4802,"isDraft":true}""")]
    [Arguments("""{"pullRequestId":4803,"isDraft":false}""")]
    public async Task Without_a_word_it_is_read_and_never_sent_again(string how)
    {
        var wire = Silent(how);
        using var phone = await OpenDraftAsync(wire, Pretend.DraftHasAutoComplete);
        _ = Ask(phone);
        await ConfirmAsync(phone);
        await Assert.That(phone.App.TakeWords()).StartsWith(MayBe);
        await Assert.That(Publishing(phone).WordsOf(Draft)).Contains("may have been published");
        Publishing(phone).Tap(Page(phone, Draft));
        await Assert.That((Publishing(phone).Asking, phone.App.Session!.Votes.IsUnheard(Draft), Auto(phone).IsUnheard(Draft))).IsEqualTo((null, false, false));
        await Assert.That(Auto(phone).Check(Page(phone, Draft), AutoCompleteChange.Cancel).CanRun).IsFalse();
        var foot = PullRequestFoot.Of(phone.App.Session, Page(phone, Draft))!;
        await Assert.That(foot.Buttons[0]).IsEqualTo(new FootButton.Publish(IsOn: false));
        await Assert.That(foot.Above).Contains("may have been published");

        wire.OnRead = null;
        await Page(phone, Draft).RefreshAsync();
        await Assert.That(Publishing(phone).WordsOf(Draft)).IsEqualTo("It was read again, and it is a draft. That may yet change.");
        await Assert.That((Publishing(phone).Check(Page(phone, Draft)).CanRun, Auto(phone).Check(Page(phone, Draft), AutoCompleteChange.Cancel).CanRun)).IsEqualTo((true, true));
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>It did arrive, though nobody said so: the read after it shows that.</summary>
    [Test]
    public async Task One_that_arrived_without_a_word_is_found()
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire);
        _ = Ask(phone);
        wire.Answer = _ =>
        {
            Change(wire, "published", Draft);
            throw new HttpRequestException(HttpRequestError.ResponseEnded, "broken");
        };
        await ConfirmAsync(phone);
        await Assert.That((Publishing(phone).WordsOf(Draft), Page(phone, Draft).Details.Value!.Snapshot.IsDraft, wire.Written.Count)).IsEqualTo((null, false, 1));
    }

    /// <summary>The token is stored anew, or Android stopped the app: it is still not known, and it is neither a vote nor auto-complete.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task It_is_remembered_over_a_new_session(bool isRestart)
    {
        var wire = Silent("breaks");
        using var phone = await OpenDraftAsync(wire);
        _ = Ask(phone);
        await ConfirmAsync(phone);
        wire.OnRead = null;
        await (isRestart ? phone.Again().StartAsync() : phone.App.SaveAsync(phone.Invented.Connection, InventedAzureDevOps.Token));
        await Assert.That((Publishing(phone).IsUnheard(Draft), phone.App.Session!.Votes.IsUnheard(Draft), Auto(phone).IsUnheard(Draft))).IsEqualTo((true, false, false));
        await Assert.That(phone.App.TakeWords()).Contains("!4802");
        await Assert.That(phone.App.TakeWords()).IsNull();
        await Page(phone, Draft).OpenAsync();
        await Assert.That(Publishing(phone).WordsOf(Draft)).IsEqualTo("It was read again, and it is a draft. That may yet change.");
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>A file from before drafts were published says nothing of that: a vote and auto-complete in it are what they were.</summary>
    [Test]
    public async Task An_older_file_is_read()
    {
        using var phone = new InventedApp();
        _ = Directory.CreateDirectory(phone.Folder);
        var path = Path.Combine(phone.Folder, "older");
        var project = Guid.NewGuid();
        ChangeFor vote = new("o", null, project, 1, IsPullRequest: true);
        var before = new UnsureChanges(path, phone.Keys, isOn: true);
        before.Note(vote, "Approve");
        before.Note(vote with { Id = 2, IsAutoComplete = true }, "Set");
        await Assert.That(before.Flush()).IsTrue();

        const string about = "changes without an answer";
        var file = new EncryptedFile(path, phone.Keys, "devopsdeck-changes");
        var text = Encoding.UTF8.GetString(file.Read(about)!);
        var older = System.Text.RegularExpressions.Regex.Replace(text, ",\"isPublish\":false", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        await Assert.That(older.Length).IsEqualTo(text.Length - (2 * ",\"isPublish\":false".Length));
        file.Write(about, Encoding.UTF8.GetBytes(older));

        var now = new UnsureChanges(path, phone.Keys, isOn: true);
        await now.LoadAsync();
        await Assert.That(now.VotesOf("o", null, project).Select(v => (v.Item, v.Change.State))).IsEquivalentTo([(vote, "Approve")]);
        await Assert.That(now.AutoCompletesOf("o", null, project).Select(v => v.Item.Id)).IsEquivalentTo([2]);
        await Assert.That(now.PublishedOf("o", null, project)).IsEmpty();
    }

    [Test]
    public async Task One_that_cannot_be_stored_first_is_not_sent()
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire);
        _ = Ask(phone);
        phone.Keys.Made = () => throw new TokenKeyException("no");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(Publishing(phone).WordsOf(Draft)).StartsWith("Nothing was sent: the phone could not store");
        phone.Keys.Made = null;
    }

    /// <summary>One at a time with auto-complete, and a second yes or a closed question sends nothing.</summary>
    [Test]
    public async Task They_go_one_at_a_time_and_once()
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire, Pretend.DraftHasAutoComplete);
        var question = Ask(phone);
        phone.App.Back();
        await Publishing(phone).ConfirmAsync(question, _ => Task.FromResult(true));
        await Assert.That((Publishing(phone).Asking, wire.Written.Count)).IsEqualTo((null, 0));

        _ = await AskAsync(phone, Draft, AutoCompleteChange.Cancel);
        Publishing(phone).Tap(Page(phone, Draft));
        await Assert.That(Publishing(phone).Asking).IsNull();
        phone.App.Back();

        question = Ask(phone);
        await Auto(phone).TapAsync(Page(phone, Draft), AutoCompleteChange.Cancel);
        await Assert.That(Auto(phone).Asking).IsNull();
        var until = new TaskCompletionSource();
        wire.Until = until.Task;
        var first = ConfirmAsync(phone);
        await wire.Arrived;
        await Publishing(phone).ConfirmAsync(question, _ => Task.FromResult(true));
        await Assert.That(Publishing(phone).WordsOf(Draft)).IsEqualTo("It is being published");
        await Assert.That(Auto(phone).Check(Page(phone, Draft), AutoCompleteChange.Cancel).Reason).IsEqualTo("Something else is on its way to a pull request.");
        until.SetResult();
        await first;
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>Disconnected before it went out, it does not go; after that, the screen that connects says that nobody heard of it.</summary>
    [Test]
    [Arguments(false, "Your last draft was not published.")]
    [Arguments(true, "The app did not hear whether your last draft was published. Look at the pull request in the browser.")]
    public async Task A_disconnect_ends_it_or_says_so(bool isOut, string words)
    {
        var wire = new Wire();
        using var phone = await OpenDraftAsync(wire);
        _ = Ask(phone);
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

    private static Task<InventedApp> OpenDraftAsync(Wire wire, Pretend pretend = Pretend.Nothing) => OpenAsync(wire, Draft, pretend);

    private static PullRequestPublish Publishing(InventedApp phone) => phone.App.Session!.Publishing;

    private static PublishQuestion Ask(InventedApp phone)
    {
        Publishing(phone).Tap(Page(phone, Draft));
        return Publishing(phone).Asking ?? throw new InvalidOperationException($"Not asked: {Publishing(phone).Check(Page(phone, Draft)).Reason}");
    }

    private static Task ConfirmAsync(InventedApp phone, Func<PublishQuestion, Task<bool>>? ask = null) =>
        Publishing(phone).ConfirmAsync(Publishing(phone).Asking!, ask ?? (_ => Task.FromResult(true)));

    // The write ends like this, and the read after it fails.
    private static Wire Silent(string how)
    {
        var wire = new Wire();
        wire.Answer = _ =>
        {
            wire.OnRead = ("/pullrequests/4802", () => throw new HttpRequestException("gone"));
            return how switch
            {
                "breaks" => throw new HttpRequestException(HttpRequestError.ResponseEnded, "broken"),
                "500" => Wire.Answered(500),
                _ => new(HttpStatusCode.OK) { Content = new StringContent(how, Encoding.UTF8, "application/json") },
            };
        };
        return wire;
    }
}
