using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Requests;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Setting and cancelling auto-complete, over the whole app without its screens.</summary>
public sealed class AutoCompleteTests
{
    private const int Own = 4821;
    private const int Undecided = 4809;
    private const int Theirs = 4830;
    private const int TheirsWithIt = 4826;
    private const string Me = "5a3c1e00-0000-4000-8000-000000000001";
    private const string Noor = "5a3c1e00-0000-4000-8000-000000000011";
    private const string SetBody = """{"autoCompleteSetBy":{"id":"5a3c1e00-0000-4000-8000-000000000001"},"completionOptions":{"mergeStrategy":"squash","deleteSourceBranch":true,"transitionWorkItems":true}}""";
    private const string CancelBody = """{"autoCompleteSetBy":{"id":"00000000-0000-0000-0000-000000000000"}}""";
    private const string Off = "Nothing was sent: Change pull requests is off in Settings.";

    /// <summary>What is sent, byte for byte and once; who it is is asked first, always; and it is read back.</summary>
    [Test]
    public async Task Set_is_asked_sent_once_and_read_back()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        wire.Clear();
        var question = await AskAsync(phone, Own, AutoCompleteChange.Set);
        await Assert.That((wire.Read.Count, wire.Written.Count)).IsEqualTo((2, 0));
        await Assert.That((question.Title, question.AsksWho, question.IsReady, question.Merges, question.Ways.Count)).IsEqualTo(("Set auto-complete on !4821?", true, true, null, 0));
        await Assert.That(question.Words).IsEqualTo("Azure DevOps merges it as you, once every check and review it waits for has passed.");
        await Assert.That(string.Join("\n", question.Facts.Select(f => $"{f.Name}: {string.Join(" | ", f.Lines)}"))).IsEqualTo(string.Join("\n",
        [
            "Merge: Squash commit | Already chosen on the pull request",
            "Then: feature/export-retry is deleted | Linked work items move on to their next state (such as Resolved or Closed)",
            "Waits for: Noor Sample | orders-api CI | At least 2 approvals (the author's own does not count)",
        ]));
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new AutoCompleteAskSheet(question));

        var asked = 0;
        await ConfirmAsync(phone, q =>
        {
            asked++;
            return Task.FromResult(q == question && wire.Written.Count == 0);
        });
        await Assert.That(asked).IsEqualTo(1);
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Own, SetBody)]);
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Auto-complete set on !4821 (squash commit).");
        await Assert.That(Page(phone, Own).Details.Value!.Snapshot.AutoCompleteSetBy).IsEqualTo("Alex Example");
        await Assert.That((phone.App.Navigation.Top, Auto(phone).IsBusy, Auto(phone).WordsOf(Own))).IsEqualTo((new PullRequestScreen(Own), false, null));
        await Assert.That(phone.App.Session!.Lists.Created.IsDue).IsTrue();
        await Assert.That((Auto(phone).Check(Page(phone, Own), AutoCompleteChange.Set).CanRun, Auto(phone).Check(Page(phone, Own), AutoCompleteChange.Cancel).CanRun)).IsEqualTo((false, true));
    }

    /// <summary>Cancelling is asked, without who it is; on my own and on others', whoever set it.</summary>
    [Test]
    [Arguments(Own, "Alex Example")]
    [Arguments(TheirsWithIt, "Ivo Sample")]
    public async Task Cancel_is_asked_and_sent_once(int id, string by)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, id);
        phone.HasScreenLock = false;
        wire.Clear();
        var question = await AskAsync(phone, id, AutoCompleteChange.Cancel);
        await Assert.That((wire.Read.Count, wire.Written.Count, question.AsksWho, question.Facts.Count, question.Decline)).IsEqualTo((0, 0, false, 0, "Keep it"));
        await Assert.That(question.Words).IsEqualTo($"The pull request stays open until someone completes it; auto-complete was set by {by}.");
        await ConfirmAsync(phone, _ => throw new InvalidOperationException("Not asked who it is."));
        await Assert.That(wire.Written).IsEquivalentTo([Sent(id, CancelBody)]);
        await Assert.That(phone.App.TakeWords()).IsEqualTo($"Auto-complete cancelled on !{id}.");
        await Assert.That(Page(phone, id).Details.Value!.Snapshot.AutoCompleteSetBy).IsNull();
    }

    /// <summary>With a merge queue in the team profile that auto-complete joins, what it does to that is said, with its place; without one nothing.</summary>
    [Test]
    public async Task The_merge_queue_of_the_profile_is_said()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own);
        phone.App.Session!.Use(ProfileWithQueue());
        wire.Clear();
        var question = await AskAsync(phone, Own, AutoCompleteChange.Cancel);
        await Assert.That(wire.Read).HasSingleItem();
        await Assert.That(wire.Read[0]).Contains("/statuses");
        await Assert.That(question.Words).Contains("It leaves the merge queue");
        phone.App.Back();

        phone.Invented.Pretends = Pretend.NoAutoComplete;
        await Page(phone, Own).RefreshAsync();
        question = await AskAsync(phone, Own, AutoCompleteChange.Set);
        await Assert.That(question.Facts.Single(f => f.Name == "Merge queue").Lines[0]).StartsWith("It joins the merge queue of orders-api → main.");
    }

    /// <summary>Off, as it is until the person turns it on, and after a disconnect: no question, no read, and no permit whatever asks for one.</summary>
    [Test]
    public async Task While_the_switch_is_off_nothing_can_be_sent()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, isOn: false);
        var count = wire.Read.Count;
        await Auto(phone).TapAsync(Page(phone, Own), AutoCompleteChange.Cancel);
        phone.Invented.Pretends = Pretend.NoAutoComplete;
        await Auto(phone).TapAsync(Page(phone, Own), AutoCompleteChange.Set);
        await Assert.That((Auto(phone).IsOn, Auto(phone).Asking, wire.Read.Count)).IsEqualTo((false, null, count));
        var send = phone.App.Session!.Send;
        await Assert.That(await SendAsync(send, AutoCompleteChange.Set)).IsEqualTo((SendOutcome.NotSent, Off));
        await Assert.That(await SendAsync(send, AutoCompleteChange.Cancel)).IsEqualTo((SendOutcome.NotSent, Off));
        await phone.App.CheckTokenAsync();
        await Assert.That(phone.App.Checking.Writes.Select(w => w.Name)).DoesNotContain("Cancel auto-complete").And.DoesNotContain("Set auto-complete on pull requests");

        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        await phone.App.CheckTokenAsync();
        await Assert.That(phone.App.Checking.Writes.Select(w => w.Name)).Contains("Cancel auto-complete").And.Contains("Set auto-complete on pull requests");
        phone.App.Disconnect();
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        await Assert.That(await SendAsync(send, AutoCompleteChange.Set)).IsEqualTo((SendOutcome.NotSent, Off));
        await Assert.That(await SendAsync(send, AutoCompleteChange.Cancel)).IsEqualTo((SendOutcome.NotSent, Off));
        await Assert.That(wire.Written).IsEmpty();
    }

    [Test]
    public async Task Turned_off_with_the_question_open_it_does_not_go()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        _ = await AskAsync(phone, Own, AutoCompleteChange.Set);
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = false }));
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>Which ones it can be set on: the desktop's rule, and never one that is told to pass over its policies.</summary>
    [Test]
    [Arguments("draft", "A draft cannot auto-complete; publish it first.")]
    [Arguments("closed", "This pull request is abandoned.")]
    [Arguments("bypass", "It is told to merge without what its policies ask for. The app does not do that: set auto-complete in the browser.")]
    [Arguments("set by Noor", "Auto-complete is already set by Noor Sample.")]
    public async Task It_is_set_on_an_open_one_only(string what, string why)
    {
        var wire = new Wire();
        Change(wire, what);
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        var check = Auto(phone).Check(Page(phone, Own), AutoCompleteChange.Set);
        await Assert.That((check.CanRun, check.Reason)).IsEqualTo((false, why));
        await Auto(phone).TapAsync(Page(phone, Own), AutoCompleteChange.Set);
        await Assert.That(Auto(phone).Asking).IsNull();
    }

    /// <summary>On another's too, with the same question and who it is: whose it is is said, here and in Android's own prompt, and who sets it is me, never its author.</summary>
    [Test]
    public async Task On_anothers_it_is_set_as_me()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs);
        await Assert.That(Page(phone, Theirs).Details.Value!.Snapshot.Author).IsEqualTo("Noor Sample");
        wire.Clear();
        var question = await AskAsync(phone, Theirs, AutoCompleteChange.Set);
        await Assert.That((wire.Read.Count, question.AsksWho, question.OpenedBy)).IsEqualTo((2, true, "Opened by Noor Sample"));
        await Assert.That(question.PromptText).IsEqualTo($"Opened by Noor Sample: {question.PullRequest.Title}");
        if (!question.IsReady)
        {
            Auto(phone).Choose(question, question.Ways.Single(w => w.Strategy == PullRequestMergeStrategy.Squash));
        }

        var asked = 0;
        await ConfirmAsync(phone, _ =>
        {
            asked++;
            return Task.FromResult(true);
        });
        await Assert.That((asked, wire.Written.Count)).IsEqualTo((1, 1));
        await Assert.That(wire.Written[0]).Contains($"/pullRequests/{Theirs}?").And.Contains($$$"""{"autoCompleteSetBy":{"id":"{{{Me}}}"},""").And.DoesNotContain(Noor);
        await Assert.That(Page(phone, Theirs).Details.Value!.Snapshot.AutoCompleteSetBy).IsEqualTo("Alex Example");
    }

    /// <summary>My own says nothing of whose it is.</summary>
    [Test]
    public async Task On_my_own_nobody_is_named()
    {
        using var phone = await OpenAsync(new Wire(), Own, Pretend.NoAutoComplete);
        var question = await AskAsync(phone, Own, AutoCompleteChange.Set);
        await Assert.That((question.OpenedBy, question.PromptText)).IsEqualTo((null, question.PullRequest.Title));
    }

    /// <summary>Without who it is, another's gets nothing either.</summary>
    [Test]
    public async Task On_anothers_a_no_to_who_it_is_sends_nothing()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs);
        var question = await AskAsync(phone, Theirs, AutoCompleteChange.Set);
        if (!question.IsReady)
        {
            Auto(phone).Choose(question, question.Ways[0]);
        }

        await ConfirmAsync(phone, _ => Task.FromResult(false));
        await Assert.That((wire.Written.Count, question.Problem is not null)).IsEqualTo((0, true));
    }

    /// <summary>Nothing says how it is merged: it is asked, and until then the button does nothing.</summary>
    [Test]
    [Arguments(false, 4)]
    [Arguments(true, 2)]
    public async Task An_unknown_way_to_merge_is_asked(bool hasPolicy, int ways)
    {
        var wire = new Wire();
        if (hasPolicy)
        {
            Policies(wire, all => all.Add((JsonNode)MergePolicy(squash: false, noFastForward: false)));
        }

        using var phone = await OpenAsync(wire, Undecided);
        var question = await AskAsync(phone, Undecided, AutoCompleteChange.Set);
        await Assert.That((question.IsReady, question.Ways.Count, question.WhyAsked is not null)).IsEqualTo((false, ways, true));
        await Assert.That(question.Facts.Select(f => f.Name)).IsEquivalentTo(["Then", "Waits for"]);
        await Assert.That(question.Facts[0].Lines).IsEquivalentTo(["Linked work items are left as they are", "The pull request does not say, so this is the app's usual choice."]);
        var asked = 0;
        await ConfirmAsync(phone, _ =>
        {
            asked++;
            return Task.FromResult(false);
        });
        await Assert.That((asked, Auto(phone).Asking, wire.Written.Count)).IsEqualTo((0, question, 0));

        // One of another question is not one of these.
        Auto(phone).Choose(question, new AutoCompleteWay(PullRequestMergeStrategy.Squash, "main"));
        await Assert.That(question.IsReady).IsFalse();

        Auto(phone).Choose(question, question.Ways.Single(w => w.Strategy == PullRequestMergeStrategy.RebaseMerge));
        await Assert.That(question.IsReady).IsTrue();
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(wire.Written[0]).EndsWith($$$"""{"autoCompleteSetBy":{"id":"{{{Me}}}"},"completionOptions":{"mergeStrategy":"rebaseMerge","deleteSourceBranch":true,"transitionWorkItems":false}}""");
    }

    /// <summary>The pull request does not say what becomes of its branch: the person does, and what the switch shows at the yes is what is sent.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task The_branch_is_deleted_or_kept_as_chosen(bool isDeleted)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Undecided);
        var question = await AskAsync(phone, Undecided, AutoCompleteChange.Set);
        await Assert.That((question.AsksBranch, question.DeletesBranch)).IsEqualTo((true, true));
        await Assert.That(question.BranchWords).IsEqualTo($"On deletes {question.PullRequest.SourceBranch} after the merge, off keeps it");
        var facts = question.Facts.SelectMany(f => f.Lines).ToList();
        Auto(phone).Choose(question, question.Ways.Single(w => w.Strategy == PullRequestMergeStrategy.Squash));
        Auto(phone).ChooseBranch(question, false);
        await Assert.That(question.DeletesBranch).IsFalse();
        Auto(phone).ChooseBranch(question, isDeleted);

        // No line beside the switch speaks of the branch, in either position.
        await Assert.That(question.Facts.SelectMany(f => f.Lines)).IsEquivalentTo(facts);
        await Assert.That(facts.Where(l => l.Contains(question.PullRequest.SourceBranch, StringComparison.Ordinal))).IsEmpty();
        await ConfirmAsync(phone, asked =>
        {
            // After the yes nothing changes it.
            Auto(phone).ChooseBranch(asked, !isDeleted);
            return Task.FromResult(true);
        });
        await Assert.That(question.DeletesBranch).IsEqualTo(isDeleted);
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(wire.Written[0]).EndsWith($$$"""{"autoCompleteSetBy":{"id":"{{{Me}}}"},"completionOptions":{"mergeStrategy":"squash","deleteSourceBranch":{{{(isDeleted ? "true" : "false")}}},"transitionWorkItems":false}}""");
    }

    /// <summary>
    /// The pull request says it itself: shown, not asked, and its own is sent. Options without the value keep the branch, as Azure DevOps leaves out what is false.
    /// </summary>
    [Test]
    [Arguments("as it is", "is deleted", ",\"deleteSourceBranch\":true")]
    [Arguments("keeps the branch", "is kept", ",\"deleteSourceBranch\":false")]
    [Arguments("no word of the branch", "is kept", "")]
    public async Task What_the_pull_request_says_of_its_branch_is_not_asked(string what, string words, string sent)
    {
        var wire = new Wire();
        if (what != "as it is")
        {
            Change(wire, what);
        }

        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        var question = await AskAsync(phone, Own, AutoCompleteChange.Set);
        Auto(phone).ChooseBranch(question, !question.DeletesBranch);
        await Assert.That((question.AsksBranch, question.DeletesBranch)).IsEqualTo((false, true));
        await Assert.That(question.Facts.Single(f => f.Name == "Then").Lines[0]).IsEqualTo($"feature/export-retry {words}");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Own, SetBody.Replace(",\"deleteSourceBranch\":true", sent, StringComparison.Ordinal))]);
    }

    /// <summary>It says it since it was asked, and just what the app would have: the choice does not go over it. Asked anew, nothing is remembered.</summary>
    [Test]
    public async Task A_choice_does_not_go_over_what_the_pull_request_says_since()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Undecided);
        var question = await AskAsync(phone, Undecided, AutoCompleteChange.Set);
        Auto(phone).Choose(question, question.Ways.Single(w => w.Strategy == PullRequestMergeStrategy.Squash));
        Auto(phone).ChooseBranch(question, false);
        wire.Rewrite = (path, body) =>
        {
            if (!path.Contains($"/pullrequests/{Undecided}?", StringComparison.OrdinalIgnoreCase))
            {
                return body;
            }

            var pr = JsonNode.Parse(body)!.AsObject();
            pr["completionOptions"] = new JsonObject { ["deleteSourceBranch"] = true, ["transitionWorkItems"] = false };
            return pr.ToJsonString();
        };
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(((StoppedWriteSheet)phone.App.Navigation.Top).Stop.Text).IsEqualTo("How it is merged, or what happens after that, was changed meanwhile.");
        phone.App.Back();
        wire.Rewrite = null;
        await Page(phone, Undecided).RefreshAsync();
        question = await AskAsync(phone, Undecided, AutoCompleteChange.Set);
        await Assert.That((question.AsksBranch, question.DeletesBranch)).IsEqualTo((true, true));
    }

    /// <summary>Nothing is open: that it merges at once is said when it is certain, else that it can.</summary>
    [Test]
    [Arguments(true, "This merges it at once")]
    [Arguments(false, "This can merge it")]
    public async Task At_once_is_said_only_when_it_is_certain(bool isCertain, string title)
    {
        var wire = new Wire();
        if (!isCertain)
        {
            Change(wire, "merge not tried");
        }

        using var phone = await OpenAsync(wire, Own, Pretend.NothingOpen);
        var question = await AskAsync(phone, Own, AutoCompleteChange.Set);
        await Assert.That(question.Merges!.Title).IsEqualTo(title);
        await Assert.That(question.Facts.Select(f => f.Name)).DoesNotContain("Waits for");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEquivalentTo([Sent(Own, SetBody)]);
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Auto-complete was set, and !4821 is merged.");
        await Assert.That(Page(phone, Own).Details.Value!.Snapshot.State).IsEqualTo(PullRequestState.Completed);
    }

    /// <summary>Only a required reviewer has not voted, and no policy asks for that: that Azure DevOps waits is not certain, so it is not said.</summary>
    [Test]
    public async Task A_reviewer_no_policy_asks_for_can_be_passed_over()
    {
        var wire = new Wire();
        Policies(wire, all => all.Clear());
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        var question = await AskAsync(phone, Own, AutoCompleteChange.Set);
        await Assert.That(question.Merges!.Title).IsEqualTo("This can merge it");
        await Assert.That(question.Facts.Select(f => f.Name)).DoesNotContain("Waits for");
        await Assert.That(question.Facts.Single(f => f.Name == "Has not voted yet").Lines).IsEquivalentTo(["Noor Sample"]);
        await Assert.That(question.Merges.Text).IsEqualTo("A required reviewer has not voted, and it is not certain that Azure DevOps waits for the vote.");
    }

    /// <summary>It was asked as one that can merge, and now it is certain that it does: asked anew, with that.</summary>
    [Test]
    public async Task Certain_only_after_the_yes_it_is_asked_anew()
    {
        var wire = new Wire();
        Change(wire, "merge not tried");
        using var phone = await OpenAsync(wire, Own, Pretend.NothingOpen);
        var question = await AskAsync(phone, Own, AutoCompleteChange.Set);
        await Assert.That((question.Merges!.Title, question.Merges.Text)).IsEqualTo(("This can merge it", "Azure DevOps does not say now whether it merges without conflicts."));
        wire.Rewrite = null;
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(((StoppedWriteSheet)phone.App.Navigation.Top).Stop.Text).IsEqualTo("Nothing holds it any more, so this would merge it at once.");
        phone.App.Back();
        question = await AskAsync(phone, Own, AutoCompleteChange.Set);
        await Assert.That(question.Merges!.Title).IsEqualTo("This merges it at once");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>That it is merged is said by the answer itself, also when nothing can be read after it; or by the read, when the answer still says that it is open.</summary>
    [Test]
    [Arguments("completed", false)]
    [Arguments("active", true)]
    public async Task That_it_is_merged_is_said(string status, bool isReadAfter)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, Pretend.NothingOpen);
        _ = await AskAsync(phone, Own, AutoCompleteChange.Set);
        wire.Answer = _ =>
        {
            if (isReadAfter)
            {
                Change(wire, "completed");
            }
            else
            {
                wire.OnRead = ("/pullrequests/4821", () => throw new HttpRequestException("gone"));
            }

            return new(HttpStatusCode.OK) { Content = new StringContent($$$"""{"pullRequestId":4821,"status":"{{{status}}}","autoCompleteSetBy":{"id":"{{{Me}}}"},"completionOptions":{"mergeStrategy":"squash"}}""", Encoding.UTF8, "application/json") };
        };
        await ConfirmAsync(phone);
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Auto-complete was set, and !4821 is merged.");
    }

    /// <summary>The session ended between storing and sending: the switch, which is on, is not the reason. For a vote too.</summary>
    [Test]
    public async Task An_ended_permission_is_not_blamed_on_the_switch()
    {
        using var phone = await OpenAsync(new Wire(), Own);
        var send = phone.App.Session!.Send;
        await phone.App.SaveAsync(phone.Invented.Connection, InventedAzureDevOps.Token);
        await Assert.That((phone.App.Settings.Shown!.ChangePullRequests, send.MayChangePullRequests())).IsEqualTo((true, false));
        var cancel = new AutoCompletePermission(Own, AutoCompleteChange.Cancel, string.Empty, string.Empty, TimeProvider.System);
        cancel.End();
        await Assert.That(ResultOf(await send.CancelAutoCompleteAsync(cancel, Guid.NewGuid(), Own))).IsEqualTo((SendOutcome.NotSent, PullRequestTurn.GoneWords));
        var vote = new VotePermission(Own, PullRequestVote.Approve, "c1", TimeProvider.System);
        vote.End();
        await Assert.That(ResultOf(await send.VoteAsync(vote, Guid.NewGuid(), Own, PullRequestVote.Approve, "c1", Guid.Parse(Me)))).IsEqualTo((SendOutcome.NotSent, PullRequestTurn.GoneWords));
    }

    /// <summary>What was shown is what is sent: another one now, and nothing is, and the sheet says what is new.</summary>
    [Test]
    [Arguments("pushed", "New changes were pushed after you opened this. They would be merged too.")]
    [Arguments("draft", "A draft cannot auto-complete; publish it first.")]
    [Arguments("closed", "This pull request is abandoned.")]
    [Arguments("target", "It goes into release now, not into main.")]
    [Arguments("set by Noor", "Noor Sample has set it meanwhile.")]
    [Arguments("set by me", "You have set it meanwhile.")]
    [Arguments("no commit", "Azure DevOps does not say which commit it is at now, so the app does not know what would be merged.")]
    [Arguments("bypass", "It is told to merge without what its policies ask for. The app does not do that: set auto-complete in the browser.")]
    [Arguments("keeps the branch", "How it is merged, or what happens after that, was changed meanwhile.")]
    [Arguments("another strategy", "How it is merged, or what happens after that, was changed meanwhile.")]
    [Arguments("not allowed", "Main does not allow this way to merge any more: Squash commit.")]
    [Arguments("other ways", "Main allows other ways to merge now.")]
    [Arguments("nothing open", "Nothing holds it any more, so this would merge it at once.")]
    [Arguments("only the reviewer left", "It is not certain any more that something holds it, so this could merge it at once.")]
    public async Task Another_one_than_was_shown_gets_nothing(string what, string why)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        _ = await AskAsync(phone, Own, AutoCompleteChange.Set);
        switch (what)
        {
            case "not allowed" or "other ways":
                Policies(wire, all => all.Add((JsonNode)MergePolicy(squash: what == "other ways", noFastForward: true)));
                break;
            case "only the reviewer left":
                Policies(wire, all => all.Clear());
                break;
            case "nothing open":
                phone.Invented.Pretends = Pretend.NothingOpen;
                break;
            default:
                Change(wire, what);
                break;
        }

        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        var stop = ((StoppedWriteSheet)phone.App.Navigation.Top).Stop;
        await Assert.That((stop.Id, stop.Title, stop.HasNewChanges)).IsEqualTo((Own, "Auto-complete was not set", what == "pushed"));
        await Assert.That(stop.Text).IsEqualTo(why).IgnoringCase();
        await Assert.That((Auto(phone).IsBusy, Auto(phone).Asking)).IsEqualTo((false, null));
    }

    /// <summary>It was another already when it was tapped: it is not even asked.</summary>
    [Test]
    [Arguments("pushed")]
    [Arguments("target")]
    [Arguments("set by Noor")]
    public async Task Another_one_at_the_tap_is_not_asked_about(string what)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        Change(wire, what);
        await Auto(phone).TapAsync(Page(phone, Own), AutoCompleteChange.Set);
        await Assert.That((Auto(phone).Asking, phone.App.Navigation.Top is StoppedWriteSheet)).IsEqualTo((null, true));
    }

    /// <summary>A cancel stops when there is nothing to cancel, or it is another's now. New code does not hold it up: it merges nothing.</summary>
    [Test]
    [Arguments("closed", "This pull request is abandoned.")]
    [Arguments("not set", "It is not set any more.")]
    [Arguments("set by Noor", "Noor Sample has set it anew meanwhile.")]
    [Arguments("pushed", null)]
    [Arguments("target", null)]
    public async Task A_cancel_is_for_what_was_shown(string what, string? why)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own);
        _ = await AskAsync(phone, Own, AutoCompleteChange.Cancel);
        Change(wire, what);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written.Count).IsEqualTo(why is null ? 1 : 0);
        await Assert.That((phone.App.Navigation.Top as StoppedWriteSheet)?.Stop).IsEqualTo(why is null ? null : new StoppedWrite(Own, "Auto-complete was not cancelled", why));
    }

    /// <summary>What it rests on cannot be read, before the question or before the send: nothing is assumed, and nothing goes.</summary>
    [Test]
    [Arguments("/policy/evaluations")]
    [Arguments("/pullrequests/4821?")]
    public async Task What_cannot_be_read_is_not_assumed(string part)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        wire.OnRead = (part, () => Task.FromResult(Wire.Answered(403)));
        await Auto(phone).TapAsync(Page(phone, Own), AutoCompleteChange.Set);
        await Assert.That(Auto(phone).Asking).IsNull();
        await Assert.That(Auto(phone).WordsOf(Own)).StartsWith("The app reads the pull request before it asks, and could not.");
        wire.OnRead = null;
        _ = await AskAsync(phone, Own, AutoCompleteChange.Set);
        wire.OnRead = (part, () => Task.FromResult(Wire.Answered(403)));
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(Auto(phone).WordsOf(Own)).StartsWith("Nothing was sent: it could not be read again just before.");
    }

    /// <summary>Android does not say who it is, or cannot ask, or the app is left meanwhile: nothing is sent.</summary>
    [Test]
    [Arguments("no")]
    [Arguments("fails")]
    [Arguments("left")]
    [Arguments("no lock")]
    public async Task Without_who_it_is_it_is_not_set(string how)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        var question = await AskAsync(phone, Own, AutoCompleteChange.Set);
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
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(question.Problem).IsNotNull();
        await Assert.That(Auto(phone).IsBusy).IsFalse();
    }

    [Test]
    public async Task Left_before_it_is_sent_it_is_not()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        _ = await AskAsync(phone, Own, AutoCompleteChange.Set);
        wire.Rewrite = (_, body) =>
        {
            phone.App.Left();
            return body;
        };
        await ConfirmAsync(phone);
        await Assert.That((wire.Written.Count, Auto(phone).WordsOf(Own))).IsEqualTo((0, PullRequestTurn.GoneWords));
    }

    /// <summary>A no is told with its own words, and is no "may have been sent".</summary>
    [Test]
    [Arguments(401, true)]
    [Arguments(403, true)]
    [Arguments(409, false)]
    public async Task A_no_is_said(int status, bool isRefused)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire, Own, Pretend.NoAutoComplete);
        _ = await AskAsync(phone, Own, AutoCompleteChange.Set);
        await ConfirmAsync(phone);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(isRefused ? new WriteRefusedSheet(NeedsCode: true) : new PullRequestScreen(Own));
        await Assert.That(Auto(phone).WordsOf(Own)).IsNotNull().And.DoesNotContain("Auto-complete may have been").And.DoesNotContain("a server's own words").And.DoesNotContain("vote");
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>A permission is for one of the two, on one pull request, at one commit, with one set of options, once, and for a minute.</summary>
    [Test]
    public async Task A_permission_is_for_one_change()
    {
        AutoCompletePermission New() => new(Own, AutoCompleteChange.Set, "c1", "o1", TimeProvider.System);
        await Assert.That(New().TryUse(Theirs, AutoCompleteChange.Set, "c1", "o1")).IsFalse();
        await Assert.That(New().TryUse(Own, AutoCompleteChange.Cancel, "c1", "o1")).IsFalse();
        await Assert.That(New().TryUse(Own, AutoCompleteChange.Set, "c2", "o1")).IsFalse();
        await Assert.That(New().TryUse(Own, AutoCompleteChange.Set, "c1", "o2")).IsFalse();
        var one = New();
        await Assert.That((one.TryUse(Own, AutoCompleteChange.Set, "c1", "o1"), one.TryUse(Own, AutoCompleteChange.Set, "c1", "o1"))).IsEqualTo((true, false));

        // Given for one set of options, and another is to be sent.
        using var phone = await OpenAsync(new Wire(), Own);
        var permission = new AutoCompletePermission(Own, AutoCompleteChange.Set, "c1", AutoCompleteQuestion.TextOf(new(PullRequestMergeStrategy.Squash, false, false)), TimeProvider.System);
        await Assert.That(ResultOf(await phone.App.Session!.Send.SetAutoCompleteAsync(permission, Guid.NewGuid(), Own, new(PullRequestMergeStrategy.Squash, true, false), "c1", Guid.Parse(Me))))
            .IsEqualTo((SendOutcome.NotSent, PullRequestTurn.GoneWords));
    }

    /// <summary>The body sets auto-complete, cancels it, publishes, or changes the description, and does nothing else: every other thing that can be changed there is refused, beside it and inside its options.</summary>
    [Test]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME"},"completionOptions":{"mergeStrategy":"squash"}}""", "set")]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME"},"completionOptions":{"mergeStrategy":"rebaseMerge","deleteSourceBranch":false,"transitionWorkItems":true,"squashMerge":true,"mergeCommitMessage":"x","autoCompleteIgnoreConfigIds":[3,4]}}""", "set")]
    [Arguments("""{"autoCompleteSetBy":{"id":"00000000-0000-0000-0000-000000000000"}}""", "cancel")]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME"}}""", null)]
    [Arguments("""{"autoCompleteSetBy":{"id":"00000000-0000-0000-0000-000000000000"},"completionOptions":{"mergeStrategy":"squash"}}""", null)]
    [Arguments("""{"autoCompleteSetBy":{"id":"me"},"completionOptions":{"mergeStrategy":"squash"}}""", null)]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME","displayName":"x"},"completionOptions":{"mergeStrategy":"squash"}}""", null)]
    [Arguments("""{"autoCompleteSetBy":null,"completionOptions":{"mergeStrategy":"squash"}}""", null)]
    [Arguments("""{"completionOptions":{"mergeStrategy":"squash"}}""", null)]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME"},"completionOptions":{}}""", null)]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME"},"completionOptions":{"deleteSourceBranch":true}}""", null)]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME"},"completionOptions":{"mergeStrategy":"octopus"}}""", null)]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME"},"completionOptions":{"mergeStrategy":2}}""", null)]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME"},"completionOptions":{"mergeStrategy":"squash","mergeStrategy":"rebase"}}""", null)]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME"},"completionOptions":{"mergeStrategy":"squash","deleteSourceBranch":"yes"}}""", null)]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME"},"completionOptions":{"mergeStrategy":"squash","autoCompleteIgnoreConfigIds":["3"]}}""", null)]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME"},"completionOptions":{"mergeStrategy":"squash","mergeCommitMessage":7}}""", null)]
    [Arguments("""{"autoCompleteSetBy":{"id":"ME"},"completionOptions":["mergeStrategy"]}""", null)]
    [Arguments("""{"description":"x"}""", "description")]
    [Arguments("""{"description":"x","description":"y"}""", null)]
    [Arguments("""{"description":" \n"}""", null)]
    [Arguments("""{"description":""}""", null)]
    [Arguments("""{"description":null}""", null)]
    [Arguments("""{"description":7}""", null)]
    [Arguments("""{"description":"x","title":"y"}""", null)]
    [Arguments("""{"description":"x","status":"completed"}""", null)]
    [Arguments("""{"description":"x","autoCompleteSetBy":{"id":"00000000-0000-0000-0000-000000000000"}}""", null)]
    [Arguments("""{"description":"x","autoCompleteSetBy":{"id":"ME"},"completionOptions":{"mergeStrategy":"squash"}}""", null)]
    [Arguments("""{"isDraft":false}""", "publish")]
    [Arguments("""{"isDraft":true}""", null)]
    [Arguments("""{"isDraft":null}""", null)]
    [Arguments("""{"isDraft":0}""", null)]
    [Arguments("""{"isDraft":"false"}""", null)]
    [Arguments("""{"isDraft":false,"isDraft":false}""", null)]
    [Arguments("""{"isDraft":true,"isDraft":false}""", null)]
    [Arguments("""{"IsDraft":false}""", null)]
    [Arguments("""{"isDraft":false,"status":"active"}""", null)]
    [Arguments("""{"isDraft":false,"description":"x"}""", null)]
    [Arguments("""{"isDraft":false,"autoCompleteSetBy":{"id":"00000000-0000-0000-0000-000000000000"}}""", null)]
    [Arguments("""{"isDraft":false,"autoCompleteSetBy":{"id":"ME"},"completionOptions":{"mergeStrategy":"squash"}}""", null)]
    [Arguments("""{}""", null)]
    [Arguments("""[]""", null)]
    public async Task The_body_is_one_of_the_four_and_nothing_else(string body, string? what) =>
        await Assert.That(KindOf(body)).IsEqualTo(what);

    /// <summary>By name, what would complete it, pass over its policies, or change its branch, text or state.</summary>
    [Test]
    [Arguments("status", "\"completed\"")]
    [Arguments("targetRefName", "\"refs/heads/release\"")]
    [Arguments("title", "\"x\"")]
    [Arguments("description", "\"x\"")]
    [Arguments("isDraft", "false")]
    [Arguments("isDraft", "true")]
    [Arguments("bypassPolicy", "true")]
    [Arguments("bypassReason", "\"x\"")]
    [Arguments("lastMergeSourceCommit", "{}")]
    [Arguments("reviewers", "[]")]
    [Arguments("triggeredByAutoComplete", "true")]
    public async Task No_other_field_goes_with_it(string name, string value)
    {
        const string setter = "\"autoCompleteSetBy\":{\"id\":\"ME\"}";
        const string options = "\"mergeStrategy\":\"squash\"";
        await Assert.That(KindOf($"{{{setter},\"completionOptions\":{{{options}}}}}")).IsEqualTo("set");
        await Assert.That(KindOf($"{{{setter},\"completionOptions\":{{{options}}},\"{name}\":{value}}}")).IsNull();
        await Assert.That(KindOf($"{{{setter},\"completionOptions\":{{{options},\"{name}\":{value}}}}}")).IsNull();
        await Assert.That(KindOf($"{{{CancelBody[1..^1]},\"{name}\":{value}}}")).IsNull();
        await Assert.That(KindOf($"{{\"{name}\":{value}}}")).IsEqualTo((name, value) switch
        {
            ("description", _) => "description",
            ("isDraft", "false") => "publish",
            _ => null,
        });
        await Assert.That(KindOf($"{{\"description\":\"x\",\"{name}\":{value}}}")).IsNull();
    }

    /// <summary>As long as Azure DevOps takes, and not a character longer.</summary>
    [Test]
    public async Task A_description_has_an_end()
    {
        await Assert.That(KindOf($"{{\"description\":\"{new string('x', 4000)}\"}}")).IsEqualTo("description");
        await Assert.That(KindOf($"{{\"description\":\"{new string('x', 4001)}\"}}")).IsNull();
    }

    private static string? KindOf(string body)
    {
        var json = JsonElement.Parse(body.Replace("ME", Me, StringComparison.Ordinal));
        return PhoneWrites.All.Where(w => w.Request.Path == "{name}/_apis/git/repositories/{id}/pullRequests/{n}" && w.Body is JsonBody { Is: var isIt } && isIt(json)).Select(w => w.Request.Client).ToList() switch
        {
            [] => null,
            ["GitClient.SetAutoCompleteAsync"] => "set",
            ["GitClient.CancelAutoCompleteAsync"] => "cancel",
            ["GitClient.SetDraftAsync"] => "publish",
            ["GitClient.UpdateDescriptionAsync"] => "description",
            _ => "both",
        };
    }

    internal static async Task<InventedApp> OpenAsync(Wire wire, int id, Pretend pretend = Pretend.Nothing, bool isOn = true)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        phone.Invented.Pretends = pretend;
        await phone.App.StartAsync();
        phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = isOn }));
        phone.App.Navigation.Push(new PullRequestScreen(id));
        await Page(phone, id).OpenAsync();
        return phone;
    }

    internal static PullRequestAutoComplete Auto(InventedApp phone) => phone.App.Session!.AutoComplete;

    internal static PullRequestPage Page(InventedApp phone, int id) => phone.App.Session!.PullRequest(id);

    internal static async Task<AutoCompleteQuestion> AskAsync(InventedApp phone, int id, AutoCompleteChange change)
    {
        await Auto(phone).TapAsync(Page(phone, id), change);
        return Auto(phone).Asking ?? throw new InvalidOperationException($"Not asked: {Auto(phone).WordsOf(id) ?? Auto(phone).Check(Page(phone, id), change).Reason ?? phone.App.Navigation.Top.ToString()}");
    }

    internal static Task ConfirmAsync(InventedApp phone, Func<AutoCompleteQuestion, Task<bool>>? ask = null) => Auto(phone).ConfirmAsync(Auto(phone).Asking!, ask ?? (_ => Task.FromResult(true)));

    // Straight to the step that sends, with a permission that is good: what the screens would never do.
    private static async Task<(SendOutcome, string)> SendAsync(SendStep send, AutoCompleteChange change)
    {
        var options = new GitPullRequestCompletionOptions(PullRequestMergeStrategy.Squash, true, false);
        return ResultOf(change == AutoCompleteChange.Set
            ? await send.SetAutoCompleteAsync(new(Own, change, "c1", AutoCompleteQuestion.TextOf(options), TimeProvider.System), Guid.NewGuid(), Own, options, "c1", Guid.Parse(Me))
            : await send.CancelAutoCompleteAsync(new(Own, change, string.Empty, string.Empty, TimeProvider.System), Guid.NewGuid(), Own));
    }

    internal static (SendOutcome, string) ResultOf(PullRequestAnswered answered) => answered switch
    {
        SendResult result => (result.Outcome, result.Text),
        SendIsBusy => throw new InvalidOperationException("Busy."),
    };

    private static string Sent(int id, string body) =>
        $"PATCH /fabrikam-sample/Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/{id}?api-version=7.1 {body}";

    private static ConnectionProfile ProfileWithQueue() =>
        ConnectionProfile.None with { MergeQueue = new MergeQueueSettings("release-train/position", null, JoinedBy: MergeQueueSettings.AutoComplete) };

    private static JsonObject MergePolicy(bool squash, bool noFastForward) => new()
    {
        ["evaluationId"] = "5a3c1e00-0000-4000-8000-00000000e001",
        ["status"] = "approved",
        ["configuration"] = new JsonObject
        {
            ["id"] = 99,
            ["isEnabled"] = true,
            ["isBlocking"] = true,
            ["type"] = new JsonObject { ["id"] = "fa4e907d-c16b-4a4c-9dfa-4916e5d171ab" },
            ["settings"] = new JsonObject { ["allowSquash"] = squash, ["allowNoFastForward"] = noFastForward, ["allowRebase"] = true, ["allowRebaseMerge"] = true },
        },
    };

    private static void Policies(Wire wire, Action<JsonArray> change) => wire.Rewrite = (path, body) =>
    {
        if (!path.Contains("/policy/evaluations", StringComparison.Ordinal))
        {
            return body;
        }

        var all = JsonNode.Parse(body)!;
        change(all["value"]!.AsArray());
        return all.ToJsonString();
    };

    // From now on every read of the one pull request says this.
    internal static void Change(Wire wire, string what, int id = Own) => wire.Rewrite = (path, body) =>
    {
        if (!path.Contains($"/pullrequests/{id}?", StringComparison.OrdinalIgnoreCase))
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
            case "published":
                pr["isDraft"] = false;
                break;
            case "completed":
                pr["status"] = "completed";
                break;
            case "closed":
                pr["status"] = "abandoned";
                break;
            case "target":
                pr["targetRefName"] = "refs/heads/release";
                break;
            case "set by Noor" or "set by me":
                pr["autoCompleteSetBy"] = new JsonObject { ["id"] = what == "set by me" ? Me : Noor, ["displayName"] = what == "set by me" ? "Alex Example" : "Noor Sample" };
                break;
            case "set by a namesake":
                pr["autoCompleteSetBy"] = new JsonObject { ["id"] = Noor, ["displayName"] = pr["autoCompleteSetBy"]!["displayName"]!.GetValue<string>() };
                break;
            case "not set":
                pr.Remove("autoCompleteSetBy");
                break;
            case "bypass":
                (pr["completionOptions"] ??= new JsonObject())["bypassPolicy"] = true;
                break;
            case "keeps the branch":
                (pr["completionOptions"] ??= new JsonObject())["deleteSourceBranch"] = false;
                break;
            case "no word of the branch":
                pr["completionOptions"]!.AsObject().Remove("deleteSourceBranch");
                break;
            case "another strategy":
                (pr["completionOptions"] ??= new JsonObject())["mergeStrategy"] = "rebase";
                break;
            case "merge not tried":
                pr["mergeStatus"] = "queued";
                break;
            default:
                throw new ArgumentException(what, nameof(what));
        }

        return pr.ToJsonString();
    };
}
