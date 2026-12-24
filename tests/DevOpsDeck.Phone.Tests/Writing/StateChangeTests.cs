using System.Net;
using System.Text;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Changing the state of a work item, over the whole app without its screens.</summary>
public sealed class StateChangeTests
{
    private const int Story = 4101;
    private const string Before = "Ready to verify";
    private const string Unsure = "The app did not hear whether Azure DevOps changed it to Active. What is shown may be from before: it is known when the work item is read again.";

    /// <summary>What can be chosen is what Azure DevOps says of the item's own type, in its order.</summary>
    [Test]
    public async Task The_choice_is_the_states_of_its_type()
    {
        using var phone = await OpenAsync(new Wire());
        var choices = Choices(phone);
        await Assert.That(choices.Select(c => c.State.Name)).IsEquivalentTo(["New", "Active", "In review", "Resolved", "Ready to verify", "Closed", "Removed"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(choices.Single(c => c.Move is null).State.Name).IsEqualTo(Before);
        await Assert.That(choices.Where(c => c.Move?.AsksFirst == true).Select(c => c.State.Name)).IsEquivalentTo(["Closed", "Removed"]);
        await Assert.That(choices.Select(c => c.Colour)).DoesNotContain((string?)null);
    }

    /// <summary>What was sent, byte for byte, once; that it is shown at once, and as it was read after it.</summary>
    [Test]
    public async Task One_that_goes_at_once_is_sent_once_and_read_back()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        wire.Clear();
        await TapAsync(phone, "Active");

        await Assert.That(wire.Written).IsEquivalentTo([Patch(9, "Active")]);
        await Assert.That(StateOf(phone)).IsEqualTo("Active");
        await Assert.That(phone.App.Session!.WorkItem(Story).Read.IsOutdated).IsFalse();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(Story));
        await Assert.That(phone.App.TakeWords()).IsEqualTo("4101 is now Active.");
        await Assert.That(States(phone).WordsOf(Story)).IsNull();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();

        // The check of its project, and the item itself in its two parts: nothing around it.
        await Assert.That(wire.Read.Count).IsEqualTo(3).Because(string.Join('\n', wire.Read));
    }

    /// <summary>The way back tests the revision that Azure DevOps answered with, and works once.</summary>
    [Test]
    public async Task Undo_goes_back_from_the_new_revision_once()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        await TapAsync(phone, "Active");
        var undo = States(phone).Undo!;
        await States(phone).TapAsync(undo);
        await Assert.That(wire.Written).IsEquivalentTo([Patch(9, "Active"), Patch(10, Before)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(StateOf(phone)).IsEqualTo(Before);

        // The same again: the item is not as it was.
        await States(phone).TapAsync(undo);
        await Assert.That(StateOf(phone)).IsEqualTo(Before);
        await Assert.That(States(phone).WordsOf(Story)).StartsWith("Nothing was changed: it is not as it was shown any more");
    }

    [Test]
    [Arguments("Closed")]
    [Arguments("Removed")]
    public async Task One_that_asks_is_sent_by_its_button_only(string state)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        await TapAsync(phone, state);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new StateAskSheet(Story));
        var asked = States(phone).Asking!;
        await Assert.That((asked.Question, asked.Words, asked.Confirm)).IsEqualTo(
            ($"Move 4101 to {state}?", $"Export invoices as CSV goes from Ready to verify to {state}, for everyone on the team.", $"Move to {state}"));

        // Not after a restart: nobody has just tapped anything.
        await Assert.That(phone.App.Navigation.Save()).DoesNotContain("tateAsk").And.DoesNotContain(state);
        phone.App.Back();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(Story));
        await Assert.That(wire.Written).IsEmpty();

        await TapAsync(phone, state);
        phone.App.Back();
        await Task.WhenAll(States(phone).ConfirmAsync(), States(phone).ConfirmAsync());
        await States(phone).ConfirmAsync();
        await Assert.That(wire.Written).IsEquivalentTo([Patch(9, state)]);
        await Assert.That(StateOf(phone)).IsEqualTo(state);
        await Assert.That(States(phone).Undo!.AsksFirst).IsFalse();
    }

    /// <summary>Back to a state that asks, Undo asks too; and so does a state of a kind the app does not know, or one without a way back.</summary>
    [Test]
    public async Task What_has_no_easy_way_back_asks()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        await TapAsync(phone, "Closed");
        await States(phone).ConfirmAsync();
        await TapAsync(phone, "Active");
        await States(phone).TapAsync(States(phone).Undo!);
        await Assert.That(States(phone).Asking!.Target.Name).IsEqualTo("Closed");
        await Assert.That(wire.Written.Count).IsEqualTo(2);

        var move = Choices(phone).First(c => c.Move is not null).Move!;
        await Assert.That(move.AsksFirst).IsFalse();
        await Assert.That((move with { From = "Of an older process" }).AsksFirst).IsTrue();
        await Assert.That((move with { Target = move.Target with { Category = WorkItemStateCategory.Unknown } }).AsksFirst).IsTrue();
    }

    [Test]
    public async Task A_double_tap_sends_one_and_no_other_write_goes_beside_it()
    {
        var answer = new TaskCompletionSource();
        var wire = new Wire { Until = answer.Task };
        using var phone = await OpenAsync(wire);
        var comment = phone.App.Session!.Comment(new CommentScreen(CommentOn.WorkItem, Story));
        await comment.OpenAsync();
        comment.Write("Hello");
        var move = Move(phone, "Active");
        var first = States(phone).TapAsync(move);
        await Assert.That(States(phone).TapAsync(move).IsCompleted).IsTrue();
        await Assert.That(Choices(phone)).IsEmpty();
        await Assert.That(States(phone).GoingTo(Story)).IsEqualTo("Active");
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await comment.SendAsync();
        await Assert.That(comment.NotSent!.Outcome).IsEqualTo(SendOutcome.NotSent);
        await Assert.That(StateOf(phone)).IsEqualTo(Before);
        answer.SetResult();
        await first;
        await Assert.That(wire.Written).HasSingleItem();
    }

    [Test]
    public async Task None_goes_while_a_comment_is_on_its_way()
    {
        var answer = new TaskCompletionSource();
        var wire = new Wire { Until = answer.Task };
        using var phone = await OpenAsync(wire);
        var comment = phone.App.Session!.Comment(new CommentScreen(CommentOn.WorkItem, Story));
        await comment.OpenAsync();
        comment.Write("Hello");
        var sending = comment.SendAsync();
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await TapAsync(phone, "New");
        await Assert.That(States(phone).WordsOf(Story)).IsEqualTo("A comment is on its way. Try again when it is sent.");
        answer.SetResult();
        await sending;
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>Whatever the answer: it went once, nothing is shown as changed, and what the token does read goes on.</summary>
    [Test]
    [Arguments(400, null)]
    [Arguments(401, "refused")]
    [Arguments(403, "refused")]
    [Arguments(203, "refused")]
    [Arguments(404, "It is gone, or you may not see it any more.")]
    [Arguments(409, null)]
    [Arguments(412, null)]
    [Arguments(429, "Azure DevOps asks the app to wait")]
    [Arguments(302, null)]
    [Arguments(408, null)]
    [Arguments(500, null)]
    [Arguments(503, null)]
    public async Task An_answer_that_is_no_yes(int status, string? words)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire);
        await TapAsync(phone, "Active");
        await Assert.That(wire.Written).IsEquivalentTo([Patch(9, "Active")]);
        await Assert.That(StateOf(phone)).IsEqualTo(Before);
        await Assert.That(States(phone).Undo).IsNull();
        await Assert.That(phone.App.TakeWords()).IsNull();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(words == "refused" ? new WriteRefusedSheet() : new WorkItemScreen(Story));
        if (words is not (null or "refused"))
        {
            await Assert.That(States(phone).WordsOf(Story)).StartsWith(words);
        }

        await phone.App.Session!.Lists.RefreshAsync(Place.MyWork, pulled: true);
        await Assert.That(phone.App.Session.Lists.Created.Trouble).IsNull();
    }

    /// <summary>What the item says of an answer after which it is read again, until it is.</summary>
    [Test]
    [Arguments(400, "Azure DevOps did not change it: a server's own words")]
    [Arguments(409, "Nothing was changed: it is not as it was shown any more, so somebody else may have changed it. It is read again.")]
    [Arguments(412, "Nothing was changed: it is not as it was shown any more, so somebody else may have changed it. It is read again.")]
    [Arguments(500, Unsure)]
    public async Task What_the_item_says_after_a_no(int status, string words)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var held = new TaskCompletionSource<HttpResponseMessage>();
        wire.Answer = _ =>
        {
            wire.OnRead = ("workitemsbatch", () => held.Task);
            return Wire.Answered(status);
        };
        var ended = new TaskCompletionSource();
        States(phone).Ended += (_, _, _) => ended.SetResult();
        var change = TapAsync(phone, "Active");
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(States(phone).GoingTo(Story)).IsNull();
        await Assert.That(States(phone).WordsOf(Story)).IsEqualTo(words);
        await Assert.That(phone.App.Session!.WorkItem(Story).Read.IsOutdated).IsTrue();
        held.SetResult(Wire.Answered(500));
        await change;

        // The read failed: what is not known is not said to be known, and nothing can be changed on a guess.
        await Assert.That(States(phone).WordsOf(Story)).IsEqualTo(words);
        await Assert.That(Choices(phone).Count == 0).IsEqualTo(status == 500);
        wire.OnRead = null;
        await phone.App.Session.WorkItem(Story).RefreshAsync();
        await Assert.That(States(phone).WordsOf(Story)).IsEqualTo(status == 500
            ? "It was read again, and is Ready to verify. The change to Active did not arrive, or something else changed it since."
            : words);
        await Assert.That(Choices(phone)).IsNotEmpty();
        States(phone).Forget(Story);
        await Assert.That(States(phone).WordsOf(Story)).IsNull();
        await Assert.That(wire.Written).HasSingleItem();
    }

    [Test]
    [Arguments(HttpRequestError.NameResolutionError, false)]
    [Arguments(HttpRequestError.ConnectionError, false)]
    [Arguments(HttpRequestError.SecureConnectionError, false)]
    [Arguments(HttpRequestError.ResponseEnded, true)]
    [Arguments(HttpRequestError.Unknown, true)]
    public async Task A_connection_that_was_not_there_and_one_that_broke(HttpRequestError error, bool mayHaveArrived)
    {
        var wire = new Wire { Answer = _ => throw new HttpRequestException(error) };
        using var phone = await OpenAsync(wire);
        phone.App.Back();
        await States(phone).TapAsync(Move(phone, "Active"));
        await Assert.That(phone.App.TakeWords()).IsEqualTo(mayHaveArrived
            ? "4101 may have been changed to Active: the app did not hear from Azure DevOps. Open it to see its state."
            : "4101 is not changed to Active. There is no connection to Azure DevOps.");
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>The whole network is gone: the check of its project fails, and nothing was sent.</summary>
    [Test]
    public async Task Without_a_network_nothing_was_sent()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.Invented.Pretends = Pretend.NoNetwork;
        await TapAsync(phone, "Active");
        await Assert.That(States(phone).WordsOf(Story)).IsEqualTo("There is no connection to Azure DevOps.");
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
    }

    [Test]
    public async Task A_token_that_may_only_read_changes_nothing_and_reads_on()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.Invented.Pretends = Pretend.OnlyReads;
        await TapAsync(phone, "Active");
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WriteRefusedSheet());
        await phone.App.Session!.WorkItem(Story).RefreshAsync();
        await Assert.That(StateOf(phone)).IsEqualTo(Before);
        await Assert.That(Choices(phone)).IsNotEmpty();
    }

    [Test]
    public async Task A_token_that_works_nowhere_asks_for_a_new_one()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(401) };
        using var phone = await OpenAsync(wire);
        var move = Move(phone, "Active");
        phone.Invented.Pretends = Pretend.TokenExpired;
        await States(phone).TapAsync(move);
        await Assert.That(States(phone).WordsOf(Story)).EndsWith("It has expired or was revoked. Nothing was changed.");
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(Story));
    }

    /// <summary>It arrived, and its answer was lost: nothing is sent again, and the read after it says what it is.</summary>
    [Test]
    public async Task One_whose_answer_is_lost_is_read_and_never_sent_again()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.Invented.Pretends = Pretend.BreaksWhileSending;
        await TapAsync(phone, "Active");
        await Assert.That(StateOf(phone)).IsEqualTo("Active");
        await Assert.That(States(phone).WordsOf(Story)).IsNull();
        await Assert.That(States(phone).Undo).IsNull();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(phone.App.Unsure.Flush()).IsTrue();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
    }

    /// <summary>Android stops the app while a change is on its way: the next start says so once, sends nothing, and knows it when it is read.</summary>
    [Test]
    public async Task An_app_that_ends_while_sending_says_so_at_the_next_start()
    {
        var wire = new Wire { Until = new TaskCompletionSource().Task };
        using var phone = await OpenAsync(wire);
        var sending = TapAsync(phone, "Active");
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(PlainText.Find(phone.Folder, "\"State\":\"Active\"").Found).IsEmpty();
        var next = phone.Again();
        await next.StartAsync();
        await sending;
        await Assert.That(next.TakeWords()).IsEqualTo("The app did not hear whether 4101 was changed to Active. Open it to see its state.");
        await Assert.That(next.TakeWords()).IsNull();
        await Assert.That(next.Session!.States.WordsOf(Story)).IsEqualTo(Unsure);
        await next.Session.WorkItem(Story).OpenAsync();
        await Assert.That(next.Session.States.WordsOf(Story)).StartsWith("It was read again, and is Ready to verify.");
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(next.Unsure.Flush()).IsTrue();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
    }

    /// <summary>The next start could not know that it may have been sent, so it is not.</summary>
    [Test]
    public async Task One_that_cannot_be_stored_first_is_not_sent()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.Keys.Made = () => throw new TokenKeyException("no");
        await TapAsync(phone, "Active");
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(States(phone).WordsOf(Story)).StartsWith("The phone could not store that it may be changed");
        phone.Keys.Made = () => throw new InvalidOperationException("invented");
        await TapAsync(phone, "Active");
        await Assert.That(States(phone).WordsOf(Story)).IsEqualTo("The app could not make it ready to send.");
        await Assert.That(States(phone).GoingTo(Story)).IsNull();
        phone.Keys.Made = null;
        await TapAsync(phone, "Active");
        await Assert.That(wire.Written).HasSingleItem();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task What_is_stored_goes_with_the_connection_and_with_the_lists(bool disconnects)
    {
        var wire = new Wire { Until = new TaskCompletionSource().Task };
        using var phone = await OpenAsync(wire);
        _ = TapAsync(phone, "Active");
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsTrue();
        if (disconnects)
        {
            phone.App.Disconnect();
            await Assert.That(phone.Keys.Names).IsEmpty();
        }
        else
        {
            phone.App.Set(s => s with { RememberLists = false });
        }

        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
    }

    /// <summary>What another person's token finds on the phone.</summary>
    [Test]
    public async Task Another_person_is_told_nothing_of_it()
    {
        var wire = new Wire { Until = new TaskCompletionSource().Task };
        using var phone = await OpenAsync(wire);
        _ = TapAsync(phone, "Active");
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await phone.App.SaveAsync(phone.Invented.Connection with { UserId = Guid.NewGuid() }, InventedAzureDevOps.Token);
        await Assert.That(States(phone).WordsOf(Story)).IsNull();
        await phone.App.SaveAsync(phone.Invented.Connection, InventedAzureDevOps.Token);
        await Assert.That(States(phone).WordsOf(Story)).IsNull();
    }

    /// <summary>The line with Undo lies over the lock too: whoever finds the phone cannot tap it there.</summary>
    [Test]
    public async Task Undo_is_gone_once_the_app_is_locked()
    {
        using var phone = await OpenAsync(new Wire());
        phone.App.Set(s => s with { AskFingerprint = true });
        await TapAsync(phone, "Active");
        phone.App.Left();
        phone.App.Returned();
        await Assert.That(phone.App.IsLocked).IsFalse();
        await Assert.That(States(phone).Undo).IsNotNull();
        phone.App.Left();
        phone.Wait(120);
        phone.App.Returned();
        await Assert.That(phone.App.IsLocked).IsTrue();
        await Assert.That(States(phone).Undo).IsNull();
    }

    /// <summary>It was changed, and the answer says too little to go back from it.</summary>
    [Test]
    public async Task Without_a_new_revision_there_is_no_undo()
    {
        var wire = new Wire { Answer = _ => new(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") } };
        using var phone = await OpenAsync(wire);
        await TapAsync(phone, "Active");
        await Assert.That(phone.App.TakeWords()).IsEqualTo("4101 was changed. Azure DevOps did not say its new revision, so there is no Undo.");
        await Assert.That(States(phone).Undo).IsNull();
        await Assert.That(phone.App.Session!.WorkItem(Story).Read.IsOutdated).IsFalse();
    }

    /// <summary>The state Azure DevOps answers with is the one that is shown, also when a rule of the process made it another.</summary>
    [Test]
    public async Task What_it_is_now_is_what_the_answer_says()
    {
        var wire = new Wire { Answer = _ => new(HttpStatusCode.OK) { Content = new StringContent("""{"id":4101,"rev":10,"fields":{"System.State":"In review"}}""", Encoding.UTF8, "application/json") } };
        using var phone = await OpenAsync(wire);
        await TapAsync(phone, "Active");
        await Assert.That(phone.App.TakeWords()).IsEqualTo("4101 is now In review.");
    }

    /// <summary>Every page that has the item says the new state before it reads again, and reads again when it is shown.</summary>
    [Test]
    public async Task Every_page_that_shows_it_has_the_new_state()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var session = phone.App.Session!;
        var task = session.WorkItem(Story).Family.Value!.Children[0].Id;
        phone.App.Navigation.Push(new WorkItemScreen(task));
        await session.WorkItem(task).OpenAsync();
        await session.Sprints.OpenAsync();
        await session.Lists.RefreshAsync(Place.MyWork, pulled: true);
        await Assert.That(session.WorkItem(task).Family.Value!.Parent!.State).IsEqualTo(Before);
        await Assert.That(session.Sprints.Find(Story)!.State).IsEqualTo(Before);
        await Assert.That(session.Lists.WorkItems.Value!.Select(w => w.Id)).Contains(Story);

        await States(phone).TapAsync(Move(phone, "In review"));
        await Assert.That(session.WorkItem(task).Family.Value!.Parent!.State).IsEqualTo("In review");
        await Assert.That(session.Sprints.Find(Story)!.State).IsEqualTo("In review");
        await Assert.That(session.Lists.WorkItems.Value!.Single(w => w.Id == Story).State).IsEqualTo("In review");
        await Assert.That(session.Lists.WorkItems.IsDue).IsTrue();
        await Assert.That(session.Sprints.Shown.IsDue).IsTrue();
        await session.Sprints.OpenAsync();
        await Assert.That(session.Sprints.Shown.IsDue).IsFalse();
        await Assert.That(session.Sprints.Find(Story)!.State).IsEqualTo("In review");

        // Done, it is not among mine any more.
        await States(phone).TapAsync(Move(phone, "Closed"));
        await States(phone).ConfirmAsync();
        await Assert.That(session.Lists.WorkItems.Value!.Select(w => w.Id)).DoesNotContain(Story);
    }

    /// <summary>A pull request's work items, and what a search found, which Azure DevOps' index would still answer as before.</summary>
    [Test]
    public async Task A_pull_request_and_a_search_follow_it_too()
    {
        using var phone = await OpenAsync(new Wire());
        var session = phone.App.Session!;
        phone.App.Navigation.Push(new PullRequestScreen(4821));
        var pr = session.PullRequest(4821);
        await pr.OpenAsync();
        var id = pr.WorkItems.Value![0].Id;
        phone.App.Navigation.Push(new WorkItemScreen(id));
        var item = session.WorkItem(id);
        await item.OpenAsync();
        var move = States(phone).ChoicesOf(item).First(c => c.Move?.AsksFirst == false).Move!;
        await States(phone).TapAsync(move);
        await Assert.That(pr.WorkItems.Value[0].State).IsEqualTo(move.Target.Name);
        await Assert.That(pr.WorkItems.IsDue).IsTrue();
        await pr.OpenAsync();
        await Assert.That(pr.WorkItems.Value[0].State).IsEqualTo(move.Target.Name);
        await Assert.That(pr.WorkItems.IsDue).IsFalse();

        var search = session.Search();
        search.Type("invoice");
        await search.AskAsync();
        var found = search.Found.Value!.Rows[0];
        search.Follow(new Phone.WorkItems.ChangedState(found.Id, 99, "Of now", WorkItemStateCategory.InProgress, null));
        await Assert.That(search.Found.Value.Rows[0].State).IsEqualTo("Of now");
    }

    /// <summary>A mark that can never be read again is no reason not to send: it says only that an item may have been changed.</summary>
    [Test]
    public async Task A_stored_mark_that_cannot_be_read_stops_nothing()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        await File.WriteAllTextAsync(Path.Combine(phone.Folder, "changes"), "no such file, invented");
        var next = phone.Again();
        await next.StartAsync();
        await Assert.That(next.TakeWords()).IsNull();
        await next.Session!.WorkItem(Story).OpenAsync();
        await TapAsync(phone, "Active");
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(next.TakeWords()).IsEqualTo("4101 is now Active.");
    }

    /// <summary>A read that was on its way while the state was changed may have the old one: it is not shown as new, nor taken for a read of now.</summary>
    [Test]
    public async Task A_read_from_before_the_change_does_not_bring_the_old_state_back()
    {
        var time = TimeProvider.System;
        var load = new Load<string>(ReadSubject.WorkItem, time);
        var answer = new TaskCompletionSource<string>();
        var reading = load.RunAsync(_ => answer.Task);
        load.Outdate(s => s.Replace("old", "new", StringComparison.Ordinal));
        load.Outdate(null);
        load.Outdate(s => s + "!");
        answer.SetResult("old");
        await reading;
        await Assert.That(load.Value).IsEqualTo("new!");
        await Assert.That(load.IsDue).IsTrue();
        await load.RunAsync(_ => Task.FromResult("read"));
        await Assert.That(load.Value).IsEqualTo("read");
        await Assert.That(load.IsDue).IsFalse();
    }

    /// <summary>An item of another project, one that is not read, and one whose states are not known: there is nothing to choose.</summary>
    [Test]
    public async Task Where_nothing_can_be_changed_nothing_is_offered()
    {
        var wire = new Wire { Project = "Elsewhere" };
        using var phone = await OpenAsync(wire);
        await Assert.That(phone.App.Session!.WorkItem(Story).OtherProject).IsEqualTo("Elsewhere");
        await Assert.That(Choices(phone)).IsEmpty();
        await Assert.That(States(phone).ChoicesOf(phone.App.Session.WorkItem(4102))).IsEmpty();
    }

    /// <summary>It moved to another project after it was shown: the client asks first, and nothing is sent.</summary>
    [Test]
    public async Task One_that_moved_to_another_project_is_not_changed()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var move = Move(phone, "Active");
        wire.Project = "Elsewhere";
        await States(phone).TapAsync(move);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(States(phone).WordsOf(Story)).IsNotNull();
    }

    /// <summary>Opening, coming back, reading again and a restart, with a change that was asked and not confirmed.</summary>
    [Test]
    public async Task Nothing_but_a_tap_sends()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.App.Navigation.Push(new StateSheet(Story));
        await Assert.That(phone.App.Navigation.Save()).DoesNotContain("tateSheet");
        await TapAsync(phone, "Closed");
        phone.App.Left();
        phone.App.Returned();
        await phone.App.Session!.WorkItem(Story).RefreshAsync();
        var next = phone.Again();
        await next.StartAsync();
        await next.Session!.WorkItem(Story).OpenAsync();
        await Assert.That(next.Session.States.Asking).IsNull();
        await Assert.That(wire.Written).IsEmpty();
    }

    private static async Task<InventedApp> OpenAsync(Wire wire)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        phone.App.Navigation.Push(new WorkItemScreen(Story));
        await phone.App.Session!.WorkItem(Story).OpenAsync();
        return phone;
    }

    private static StateChanges States(InventedApp phone) => phone.App.Session!.States;

    private static IReadOnlyList<StateChoice> Choices(InventedApp phone) => States(phone).ChoicesOf(phone.App.Session!.WorkItem(Story));

    private static StateMove Move(InventedApp phone, string state) => Choices(phone).Single(c => c.State.Name == state).Move!;

    private static Task TapAsync(InventedApp phone, string state) => States(phone).TapAsync(Move(phone, state));

    private static string StateOf(InventedApp phone) => phone.App.Session!.WorkItem(Story).Read.Value!.Item.State;

    private static string Patch(int rev, string state) =>
        $$"""PATCH /fabrikam-sample/_apis/wit/workitems/4101?api-version=7.1 [{"op":"test","path":"/rev","value":{{rev}}},{"op":"add","path":"/fields/System.State","value":"{{state}}"}]""";
}
