using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// Editing an own comment and the description of the fixtures' !4821. What must never happen: a text is saved over one the
/// person has not seen, a cut text is saved, one save is sent twice, or what was typed is lost.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PullRequestEditingTests
{
    private const string CommentPath = "/pullRequests/4821/threads/9/comments/2?";
    private const string DescriptionRead = "/_apis/git/pullrequests/4821?";
    private const string Original = "Yes, it uses `Interlocked.CompareExchange` on its own counter.";
    private const string Noor = "@<5A3C1E00-0000-4000-8000-000000000011>";

    [Test]
    public async Task The_pencil_is_on_own_comments_only_by_id_and_on_none_while_that_is_not_known()
    {
        await using var open = await Pane.OpenAsync();
        var own = open.Panel.Detail.Selected!.Threads!.SelectMany(t => t.Comments).Where(open.Editing.CanEdit).ToList();

        await Assert.That(own.Count).IsEqualTo(6);
        await Assert.That(own.All(c => c.AuthorId == DefaultFixtures.Me.ToString())).IsTrue();
        await Assert.That(open.Row(9, 2).Edit).IsNotNull();
        await Assert.That(open.Row(9, 1).Edit).IsNull();
        await Assert.That(open.Editing.CanEdit(own[0] with { AuthorId = null })).IsFalse();
        await Assert.That(open.Editing.Start(9, 1)).IsFalse();
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("Only your own comments can be edited here.");

        await using var unknown = await Pane.OpenAsync(knowsUserId: false);
        await Assert.That(EditPullRequestComment.IsMine(own[0], null)).IsFalse();
    }

    [Test]
    public async Task A_comment_is_read_alone_read_again_and_then_changed_once()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();

        await Assert.That(open.Actions.PendingTitle).IsEqualTo("Edit your comment on !4821?");
        await Assert.That(open.Actions.Comment).IsEqualTo(Original);
        await Assert.That(open.Actions.Editing.FootNote).IsEqualTo("Azure DevOps shows that it was edited.");
        await Assert.That(open.Reads(CommentPath)).IsEqualTo(1);
        await Assert.That(open.Actions.CanConfirm).IsFalse();
        await Assert.That(open.Actions.PendingReadyText).IsEqualTo("Nothing is changed yet.");

        open.Actions.Comment = "  ";
        await Assert.That(open.Actions.CanConfirm).IsFalse();
        open.Actions.Comment = "No, a lock.";
        await Assert.That(open.Actions.PendingDetails).Contains("PATCH ");
        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(open.Reads(CommentPath)).IsEqualTo(2);
        await Assert.That(open.Patches.Single().Body).IsEqualTo("""{"content":"No, a lock."}""");
        await Assert.That(open.Test.ReadLog()).DoesNotContain("a lock");
    }

    [Test]
    public async Task The_whole_description_is_edited_not_the_part_a_list_gives()
    {
        await using var open = await Pane.OpenAsync();
        var whole = Pane.ValueOf("pr-4821.json", "description");
        string? foot = "", mentions = "";
        open.Actions.Editing.PropertyChanged += (_, _) => foot = open.Actions.Editing.FootNote;
        open.Actions.PropertyChanged += (_, e) => mentions = e.PropertyName == nameof(ActionPipeline.PendingMentionsText) ? open.Actions.PendingMentionsText : mentions;
        await Assert.That(open.Panel.Detail.StartAction("edit-description")).IsTrue();
        await open.Actions.WhenConfirmingAsync();

        await Assert.That(whole.Length).IsGreaterThan(400);
        await Assert.That(open.Actions.SentComment).IsEqualTo(whole);
        await Assert.That(open.Actions.Comment).Contains("Design reviewed with @Noor Sample;");
        await Assert.That(open.Actions.Editing.FootNote).IsEqualTo($"{whole.Length} of 4,000 characters");

        // As the dialog hears of them, not only when asked: the text is there before the dialog is.
        await Assert.That(foot).IsEqualTo(open.Actions.Editing.FootNote);
        await Assert.That(mentions).IsNull();

        var shown = open.Actions.Comment;
        open.Actions.Comment = shown + new string('x', 4001 - whole.Length);
        await Assert.That(open.Actions.CanConfirm).IsFalse();
        await Assert.That(open.Actions.PendingReadyText).IsEqualTo("It is 4,001 characters long and can have 4,000.");

        open.Actions.Comment = shown + "\n\nMore.";
        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(JsonNode.Parse(open.Patches.Single().Body)!.AsObject().Single().Key).IsEqualTo("description");
        await Assert.That(open.SentText("description")).IsEqualTo(whole + "\n\nMore.");
        await Assert.That(open.Panel.Detail.Selected!.Description).IsEqualTo(whole + "\n\nMore.");
    }

    [Test]
    public async Task A_text_changed_meanwhile_sends_nothing_and_shows_both()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        open.Now = "Theirs, from the browser";

        await open.SaveAndComeBackAsync();

        await Assert.That(open.Patches).IsEmpty();
        await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
        await Assert.That(open.Actions.Editing.TheirText).IsEqualTo("Theirs, from the browser");
        await Assert.That(open.Actions.CanConfirm).IsFalse();
        await Assert.That(open.Actions.PendingReadyText).IsEqualTo("Decide about the other text first.");

        // Mine on the new version is not a save: that is its own press, and it compares again.
        open.Actions.Editing.ReplaceTheirs();
        await Assert.That(open.Patches).IsEmpty();
        await Assert.That(open.Actions.CanConfirm).IsTrue();
        open.Now = "Theirs, once more";
        await open.SaveAndComeBackAsync();
        await Assert.That(open.Patches).IsEmpty();
        await Assert.That(open.Actions.Editing.TheirText).IsEqualTo("Theirs, once more");

        open.Actions.Editing.ReplaceTheirs();
        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.SentText("content")).IsEqualTo("Mine");
    }

    [Test]
    public async Task Use_theirs_puts_their_text_in_the_box_and_saves_nothing()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        open.Now = $"Ask {Noor} first";
        await open.SaveAndComeBackAsync();
        await Assert.That(open.Actions.Editing.TheirText).IsEqualTo("Ask @Noor Sample first");

        open.Actions.Editing.UseTheirs();

        await Assert.That(open.Actions.Comment).IsEqualTo("Ask @Noor Sample first");
        await Assert.That(open.Actions.SentComment).IsEqualTo($"Ask {Noor} first");
        await Assert.That(open.Actions.PendingReadyText).IsEqualTo("Nothing is changed yet.");
        await Assert.That(open.Patches).IsEmpty();
    }

    [Test]
    public async Task Mentions_links_images_and_line_endings_nobody_touched_go_back_as_they_came()
    {
        await using var open = await Pane.OpenAsync();
        const string Whole = "Ask " + Noor + " or @<00000000-0000-4000-8000-000000009999>\r\n\r\n![x](https://dev.azure.com/a/b.png) and [y](https://example.test)\r\nLast";
        open.Now = Whole;
        await open.EditCommentAsync();

        await Assert.That(open.Actions.Comment).Contains("@Noor Sample or @<00000000-0000-4000-8000-000000009999>");
        await Assert.That(open.Actions.PendingMentionsText).IsNull();
        open.Actions.Comment = open.Actions.Comment.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("Last", "Last line", StringComparison.Ordinal);
        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(open.SentText("content")).IsEqualTo(Whole + " line");
    }

    [Test]
    public async Task Only_a_person_new_in_the_text_is_named_and_may_be_notified()
    {
        await using var open = await Pane.OpenAsync();
        open.Now = $"Ask {Noor}";
        await open.EditCommentAsync();

        open.Actions.Comment += " or @Robin Sample";
        open.Actions.Mentions!.Draft.Mark(open.Actions.Comment.IndexOf("@Robin", StringComparison.Ordinal), Guid.Parse("5a3c1e00-0000-4000-8000-000000000002"), "Robin Sample");

        await Assert.That(open.Actions.PendingMentionsText).IsEqualTo("Newly mentions Robin Sample, who may be notified.");
    }

    [Test]
    [Arguments("arrived", ActionOutcome.Sent, null)]
    [Arguments("not there", null, "There was no clear answer")]
    [Arguments("unreadable", null, "Not known whether it was saved")]
    [Arguments("another", null, null)]
    public async Task No_answer_is_looked_at_again_and_never_sent_again(string found, ActionOutcome? outcome, string? title)
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        var lost = false;
        open.Fixtures.Capture.NoAnswer = (method, uri) =>
        {
            if (method == "PATCH")
            {
                lost = true;
                open.Now = found switch { "arrived" => "Mine", "another" => "Theirs", _ => open.Now };
                return true;
            }

            return lost && found == "unreadable" && uri.Contains(CommentPath, StringComparison.Ordinal);
        };

        if (outcome is { } ended)
        {
            await Assert.That(await open.SaveAsync()).IsEqualTo(ended);
        }
        else
        {
            await open.SaveAndComeBackAsync();
            await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
            await Assert.That(open.Actions.Editing.Notice?.Title).IsEqualTo(title);
            await Assert.That(open.Actions.Editing.Conflict is not null).IsEqualTo(found == "another");
        }

        await Assert.That(open.PatchesTried).IsEqualTo(1);
    }

    [Test]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.BadRequest)]
    public async Task A_refusal_brings_the_dialog_back_with_the_text_and_the_reason(HttpStatusCode refused)
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        open.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? refused : null;

        await open.SaveAndComeBackAsync();

        await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
        await Assert.That(open.Actions.Editing.Notice!.Title).IsEqualTo("Not saved");
        await Assert.That(open.Actions.Editing.Notice.Detail).StartsWith("Azure DevOps did not take the text. ");
        await Assert.That(open.Actions.CanConfirm).IsTrue();
        await Assert.That(open.PatchesTried).IsEqualTo(1);
    }

    [Test]
    public async Task What_could_not_be_read_again_is_not_sent_over()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        open.Fixtures.Capture.Status = (method, uri) => method == "GET" && uri.Contains(CommentPath, StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;

        await open.SaveAndComeBackAsync();

        await Assert.That(open.PatchesTried).IsEqualTo(0);
        await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
        await Assert.That(open.Actions.Editing.Notice!.Detail).StartsWith("What the text says now could not be read, so nothing was sent.");
    }

    [Test]
    public async Task A_reload_while_it_is_edited_keeps_the_box_and_says_what_changed()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";

        // The same text again: nothing is read or said.
        open.Reload(Original);
        await Assert.That(open.Reads(CommentPath)).IsEqualTo(1);

        open.Now = "Theirs";
        open.Reload("Theirs");
        open.Reload("Theirs");
        await Wait.UntilAsync(() => open.Actions.Editing.Conflict is not null);
        await Assert.That(open.Reads(CommentPath)).IsEqualTo(2);
        await Assert.That(open.Actions.IsConfirming).IsTrue();
        await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
        await Assert.That(open.Actions.Editing.TheirText).IsEqualTo("Theirs");
    }

    [Test]
    public async Task A_comment_deleted_meanwhile_is_said_and_the_text_stays_to_be_copied()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        open.Fixtures.Capture.Status = (method, uri) => method == "GET" && uri.Contains(CommentPath, StringComparison.Ordinal) ? HttpStatusCode.NotFound : null;

        open.Reload(null);
        await Wait.UntilAsync(() => open.Actions.Editing.Notice is not null);

        await Assert.That(open.Actions.Editing.Notice!.Detail).IsEqualTo("The comment was deleted, or cannot be read any more. Your text is still in the box, to copy.");
        await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
        await Assert.That(open.Actions.CanConfirm).IsFalse();
    }

    [Test]
    public async Task A_text_that_did_not_go_through_is_kept_when_the_dialog_is_closed()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        open.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.Forbidden : null;
        await open.SaveAndComeBackAsync();
        open.Actions.Cancel();
        await open.Actions.LastRun;
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("It is not saved. Your text is kept until the app closes: Edit opens it again.");

        // Changed since: it opens as a conflict, never as if the new text had been seen.
        open.Fixtures.Capture.Status = null;
        open.Now = "Theirs";
        await open.EditCommentAsync();
        await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
        await Assert.That(open.Actions.Editing.TheirText).IsEqualTo("Theirs");
        await Assert.That(open.Actions.CanConfirm).IsFalse();
        open.Actions.Editing.ReplaceTheirs();
        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);

        // Saved: nothing is kept any more.
        open.Now = "Mine";
        await open.EditCommentAsync();
        await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
        await Assert.That(open.Actions.Editing.Notice).IsNull();
    }

    [Test]
    public async Task A_changed_text_is_kept_when_its_dialog_is_closed_until_it_is_discarded()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        await open.CloseAsync();
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("It is not saved. Your text is kept until the app closes: Edit opens it again.");

        await open.EditCommentAsync();
        await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
        await Assert.That(open.Actions.Editing.Notice!.Title).IsEqualTo("Your text from before is back");
        await open.CloseAsync();
        await Assert.That(open.Actions.LastResult!.FollowUp!.Label).IsEqualTo("Discard");
        open.Actions.RunFollowUpCommand.Execute(null);

        await open.EditCommentAsync();
        await Assert.That(open.Actions.Comment).IsEqualTo(Original);
        await open.CloseAsync();
        await Assert.That(open.PatchesTried).IsEqualTo(0);

        // Nothing typed, nothing kept.
        await Assert.That(open.Actions.LastResult?.Message ?? string.Empty).DoesNotContain("kept");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task What_was_typed_before_Use_theirs_is_kept_when_the_dialog_is_closed(bool typesOn)
    {
        await using var open = await Pane.OpenAsync();
        await open.ConflictAsync();
        open.Actions.Editing.UseTheirs();
        if (typesOn)
        {
            open.Actions.Comment = "Theirs, and more";
        }

        await open.CloseAsync();
        await open.EditCommentAsync();
        if (typesOn)
        {
            // Typed on theirs, which is still there; under it the text from before, until this one is saved or discarded.
            await Assert.That(open.Actions.Comment).IsEqualTo("Theirs, and more");
            await Assert.That(open.Actions.Editing.Conflict).IsNull();
            await Assert.That(open.Actions.Editing.Notice!.Detail).Contains("What you typed before that is kept too");
            await open.CloseAsync();
            open.Actions.RunFollowUpCommand.Execute(null);
            await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("Discarded. What you typed before that is still kept: Edit opens it.");
            await open.EditCommentAsync();
        }

        await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
        await Assert.That(open.Actions.Editing.TheirText).IsEqualTo("Theirs");
        await Assert.That(open.Actions.CanConfirm).IsFalse();
        await Assert.That(open.PatchesTried).IsEqualTo(0);
    }

    [Test]
    [Arguments("replace")]
    [Arguments("use and undo")]
    public async Task A_decision_counts_only_while_its_dialog_is_open(string decision)
    {
        await using var open = await Pane.OpenAsync();
        await open.ConflictAsync();
        if (decision == "replace")
        {
            open.Actions.Editing.ReplaceTheirs();
        }
        else
        {
            open.Actions.Editing.UseTheirs();
            await Assert.That(open.Actions.Editing.Notice!.Title).IsEqualTo("Their text is in the box");
            open.Actions.Comment = "Mine"; // as Undo does
        }

        await Assert.That(open.Actions.Editing.Notice!.Title).IsEqualTo("Your text replaces theirs");
        await Assert.That(open.Actions.CanConfirm).IsTrue();
        await open.CloseAsync();
        await open.EditCommentAsync();

        await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
        await Assert.That(open.Actions.Editing.TheirText).IsEqualTo("Theirs");
        await Assert.That(open.Actions.CanConfirm).IsFalse();

        // Decided again, it says again what goes away.
        open.Actions.Editing.ReplaceTheirs();
        await Assert.That(open.Actions.PendingDetails).EndsWith("This text goes away:\nTheirs");
        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.SentText("content")).IsEqualTo("Mine");
    }

    [Test]
    public async Task An_emptied_box_keeps_the_text_from_before()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        await open.CloseAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = " ";
        await open.CloseAsync();
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("It is not saved. What you typed before is kept until the app closes: Edit opens it again.");

        await open.EditCommentAsync();
        await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
    }

    [Test]
    public async Task A_kept_text_whose_comment_is_gone_is_offered_to_be_copied()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        await open.CloseAsync();

        // Another notice is not taken away for it; the next read says it, once.
        open.Reload(null);
        await Assert.That(open.Actions.LastResult!.FollowUp!.Label).IsEqualTo("Discard");
        open.Actions.DismissResult();
        open.Reload(null);
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("A text you typed here was not saved, and it can no longer be edited here. It is kept until the app closes.");
        await open.CopyAsync("Mine");
        open.Actions.DismissResult();
        open.Reload(null);
        await Assert.That(open.Actions.LastResult).IsNull();
    }

    [Test]
    public async Task Edit_is_not_promised_to_open_a_text_whose_comment_is_gone()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        open.Reload(null); // its own read still answers
        await open.CloseAsync();

        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("It is not saved, and it can no longer be edited here. Your text is kept until the app closes.");
        await open.CopyAsync("Mine");
    }

    [Test]
    [Arguments("gone")]
    [Arguments("closed")]
    [Arguments("another author")]
    [Arguments("another kind")]
    public async Task A_text_that_can_not_be_saved_any_more_is_kept_and_can_be_copied(string why)
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        var map = open.Fixtures.Capture.MapBody!;
        open.Fixtures.Capture.Status = (method, uri) => why == "gone" && method == "GET" && uri.Contains(CommentPath, StringComparison.Ordinal) ? HttpStatusCode.NotFound : null;
        open.Fixtures.Capture.MapBody = (uri, body) =>
            why == "closed" && uri.Contains(DescriptionRead, StringComparison.Ordinal) ? body.Replace("\"status\": \"active\"", "\"status\": \"completed\"", StringComparison.Ordinal)
            : why == "another author" && uri.Contains(CommentPath, StringComparison.Ordinal) ? body.Replace(DefaultFixtures.Me.ToString(), Guid.Empty.ToString(), StringComparison.Ordinal)
            : why == "another kind" && uri.Contains(CommentPath, StringComparison.Ordinal) ? body.Replace("\"commentType\": \"text\"", "\"commentType\": \"new\"", StringComparison.Ordinal)
            : map(uri, body);

        await open.SaveAndComeBackAsync();
        await Assert.That(open.PatchesTried).IsEqualTo(0);
        await Assert.That(open.Actions.CanConfirm).IsFalse();
        await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
        await Assert.That(open.Actions.Editing.Notice!.Title).IsEqualTo("It cannot be saved any more");

        await open.CloseAsync();
        await Assert.That(open.Actions.LastResult!.Message).EndsWith("Your text is kept until the app closes.");
        await open.CopyAsync("Mine");

        // Pressed again: it does not open, and the text is still there to copy.
        await Assert.That(open.Editing.Start(9, 2)).IsTrue();
        await open.Actions.Editing.Reading;
        if (why == "closed")
        {
            // The list does not know yet: it opens with the text, and Save says it again.
            await Wait.ForAsync(open.Actions.WhenConfirmingAsync());
            await Assert.That(open.Actions.Comment).IsEqualTo("Mine");
            return;
        }

        await Wait.UntilAsync(() => open.Actions.LastResult is { Succeeded: false });
        await Assert.That(open.Actions.IsConfirming).IsFalse();
        await open.CopyAsync("Mine");
    }

    [Test]
    public async Task A_change_that_was_throttled_is_not_sent_again_before_the_text_is_read_again()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        open.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.TooManyRequests : null;
        await open.SaveAndComeBackAsync();
        await Assert.That(open.PatchesTried).IsEqualTo(1);
        await Assert.That(open.Actions.Editing.Notice!.Title).IsEqualTo("Not saved");

        open.Fixtures.Capture.Status = null;
        open.Now = "Theirs";
        await open.SaveAndComeBackAsync();
        await Assert.That(open.PatchesTried).IsEqualTo(1);
        await Assert.That(open.Actions.Editing.TheirText).IsEqualTo("Theirs");
    }

    [Test]
    public async Task An_answer_with_another_text_than_was_sent_is_said()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine <b>x</b>";
        var map = open.Fixtures.Capture.MapBody!;
        open.Fixtures.Capture.MapBody = (uri, body) => open.PatchesTried > 0 && uri.Contains(CommentPath, StringComparison.Ordinal) ? """{ "id": 2, "content": "Mine x" }""" : map(uri, body);
        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("Saved your comment on !4821. Azure DevOps answered with another text than was sent: read it through.");

        // Only white space at the end: not worth a word.
        open.Fixtures.Capture.MapBody = (uri, body) => open.PatchesTried > 1 && uri.Contains(CommentPath, StringComparison.Ordinal) ? """{ "id": 2, "content": "Mine" }""" : map(uri, body);
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine\n";
        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("Saved your comment on !4821.");
    }

    [Test]
    public async Task Only_other_line_endings_are_no_change_and_those_there_are_written()
    {
        await using var open = await Pane.OpenAsync();
        open.Now = "One\nTwo\nThree";
        await open.EditCommentAsync();
        open.Actions.Comment = "One\nTwo\nThree!";
        open.Now = "One\r\nTwo\r\nThree";

        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.SentText("content")).IsEqualTo("One\r\nTwo\r\nThree!");
    }

    [Test]
    public async Task Each_kept_text_keeps_its_own_images_and_one_without_its_image_is_not_sent()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "See:";
        await open.AddImageAsync();
        await open.CloseAsync();
        await open.EditCommentAsync(10);
        open.Actions.Comment = "Another";
        await open.CloseAsync();

        await open.EditCommentAsync();
        await Assert.That(open.Actions.Comment).Contains("![a](a.png)");
        await Assert.That(open.Actions.Imaging.Images!.Rows.Count).IsEqualTo(1);
        await Assert.That(open.Actions.CanConfirm).IsTrue();

        // The line pasted into another text names an image that is not there.
        await open.CloseAsync();
        await open.EditCommentAsync(10);
        open.Actions.Comment = "![a](a.png)";
        await Assert.That(open.Actions.CanConfirm).IsFalse();
        await Assert.That(open.Actions.PendingReadyText).IsEqualTo("a.png is not among the images: add it again, or take the line out.");
    }

    [Test]
    public async Task The_length_counts_the_address_an_image_will_have()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditDescriptionAsync();
        open.Actions.Comment = new string('x', 3960);
        await open.AddImageAsync();

        await Assert.That(open.Actions.Comment.Length).IsLessThan(4000);
        await Assert.That(open.Actions.CanConfirm).IsFalse();
        await Assert.That(open.Actions.PendingReadyText).EndsWith(" characters long and can have 4,000.");

        open.Actions.Comment = open.Actions.Comment.Replace("xxx", string.Empty, StringComparison.Ordinal);
        var expected = int.Parse(open.Actions.Editing.FootNote!.Split("· ")[1].Split(' ')[0].Replace(",", string.Empty, StringComparison.Ordinal), System.Globalization.CultureInfo.InvariantCulture);
        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.SentText("description").Length).IsLessThanOrEqualTo(expected);
        await Assert.That(open.SentText("description").Length).IsGreaterThan(expected - 40);
    }

    [Test]
    public async Task A_later_change_of_the_description_shows_after_a_save_and_an_older_read_does_not()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditDescriptionAsync();
        open.Actions.Comment = "Mine";
        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);
        var row = open.Panel.Detail.Selected!;
        await Wait.UntilAsync(() => !open.Panel.Lists.IsRefreshing);
        var older = ReadMarks.Take();
        SavedDescriptions.For(open.Fixtures.Connection).Add(4821, "Mine");
        var pr = row.Snapshot!;

        // A read under way when it was saved has the old text; one that began after has it as it is.
        row.ShowListed(pr with { Description = "Before" }, older);
        await Assert.That(row.Description).IsEqualTo("Mine");
        row.ShowListed(pr with { Description = "Mine" }, ReadMarks.Take());
        await Assert.That(row.Description).IsEqualTo("Mine");

        open.Fixtures.Capture.MapBody = (uri, body) => uri.Contains("/pullrequests?", StringComparison.OrdinalIgnoreCase)
            ? System.Text.RegularExpressions.Regex.Replace(body, "\"description\": \"Export jobs[^\"]*\"", "\"description\": \"Theirs\"") : body;
        await open.Panel.Lists.CreatedSource.RefreshNowAsync();
        await Assert.That(row.Description).IsEqualTo("Theirs");
    }

    [Test]
    public async Task Every_row_of_a_pull_request_hears_of_its_saved_description()
    {
        await using var open = await Pane.OpenAsync();
        var whole = open.Panel.Detail.Selected!.Description;
        var saved = SavedDescriptions.For(open.Fixtures.Connection);
        using var tab = new PullRequestItemTab(4821, open.Fixtures.Connection, open.Test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await Assert.That(tab.Detail.Selected!.Description).IsEqualTo(whole);

        // A row of another list that was read whole before, and one whose first read began before the save.
        var listed = new PullRequestRowViewModel(4821);
        listed.Update(open.Panel.Detail.Selected.Snapshot!, DateTimeOffset.UnixEpoch);
        listed.ShowWhole(whole, ReadMarks.Take());
        var before = ReadMarks.Take();
        var changed = whole + " Only the end changed.";
        await open.EditDescriptionAsync();
        open.Actions.Comment += " Only the end changed.";
        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(tab.Detail.Selected.Description).IsEqualTo(changed);
        open.Panel.Detail.Selected = listed;
        await Assert.That(listed.Description).IsEqualTo(changed);

        // What was on its way when it was saved has the old text.
        listed.ShowWhole(whole, before);
        listed.ApplyDetails(listed.Snapshot! with { Description = whole }, DateTimeOffset.UnixEpoch, before);
        await Assert.That(listed.Description).IsEqualTo(changed);

        // A row listed since the save only lets go of the older one, and is read again.
        var later = new PullRequestRowViewModel(4821);
        later.Update(listed.Snapshot!, DateTimeOffset.UnixEpoch);
        later.ShowWhole(whole, before);
        later.ShowListed(listed.Snapshot!, ReadMarks.Take());
        saved.Tell(later);
        await Assert.That(later.FullDescription).IsNull();
    }

    [Test]
    public async Task A_read_by_id_that_began_before_a_save_does_not_bring_the_old_description_back()
    {
        await using var open = await Pane.OpenAsync();
        var row = open.Panel.Detail.Selected!;
        var whole = row.Description;
        var held = new TaskCompletionSource();
        row.ForgetWhole();
        await open.Panel.Detail.AllLoaded;
        open.Fixtures.Capture.Hold = uri => uri.Contains(DescriptionRead, StringComparison.Ordinal) ? held.Task : Task.CompletedTask;
        row.ForgetWhole();
        await Assert.That(open.Panel.Detail.AllLoaded.IsCompleted).IsFalse();

        SavedDescriptions.For(open.Fixtures.Connection).Add(4821, whole + " New.");
        held.SetResult();
        await open.Panel.Detail.AllLoaded;

        await Assert.That(row.Description).IsEqualTo(whole + " New.");
    }

    [Test]
    public async Task A_person_only_their_text_mentions_is_shown_by_name()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        var unknown = Guid.Parse("5a3c1e00-0000-4000-8000-0000000000ee");
        var map = open.Fixtures.Capture.MapBody!;
        open.Fixtures.Capture.AtOnce = uri => uri.Contains("/_apis/identities?", StringComparison.Ordinal) && uri.Contains(unknown.ToString("N"), StringComparison.Ordinal)
            ? $$"""{ "count": 1, "value": [{ "id": "{{unknown}}", "providerDisplayName": "Uma Sample" }] }""" : null;
        open.Now = $"Ask @<{unknown}>";

        await open.SaveAndComeBackAsync();
        await Wait.UntilAsync(() => open.Actions.Editing.TheirText == "Ask @Uma Sample");
        await Assert.That(open.Fixtures.Capture.Sent.Count(s => s.Uri.Contains("/_apis/identities?", StringComparison.Ordinal) && s.Uri.Contains(unknown.ToString("N"), StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task What_replacing_takes_away_is_in_the_technical_details()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "Mine";
        open.Now = "Theirs";
        await open.SaveAndComeBackAsync();
        await Assert.That(open.Actions.PendingDetails).DoesNotContain("goes away");

        open.Actions.Editing.ReplaceTheirs();

        await Assert.That(open.Actions.Editing.Notice!.Title).IsEqualTo("Your text replaces theirs");
        await Assert.That(open.Actions.PendingDetails).EndsWith("This text goes away:\nTheirs");
    }

    [Test]
    public async Task No_image_is_uploaded_for_a_text_that_was_changed_meanwhile()
    {
        await using var open = await Pane.OpenAsync();
        await open.EditCommentAsync();
        open.Actions.Comment = "See:";
        await open.Actions.Imaging.Images!.AddAsync([new ImageFile("a.png", () => Task.FromResult<byte[]?>(SampleImages.Png(4, 3)))]);
        await Assert.That(open.Actions.Editing.FootNote).IsEqualTo("Uploads 1 image · Azure DevOps shows that it was edited.");
        open.Now = "Theirs";

        await open.SaveAndComeBackAsync();

        await Assert.That(open.Uploads).IsEqualTo(0);
        await Assert.That(open.Actions.Editing.Conflict).IsNotNull();
        await Assert.That(open.Actions.Imaging.Images!.Rows.Count).IsEqualTo(1);

        open.Actions.Editing.ReplaceTheirs();
        await Assert.That(await open.SaveAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.Uploads).IsEqualTo(1);
        await Assert.That(open.SentText("content")).Contains("![a](https://dev.azure.com/fabrikam-sample/");
    }

    [Test]
    public async Task An_edit_whose_pull_request_is_left_while_it_is_read_does_not_open()
    {
        await using var open = await Pane.OpenAsync();
        var held = new TaskCompletionSource();
        open.Fixtures.Capture.Hold = uri => uri.Contains(CommentPath, StringComparison.Ordinal) ? held.Task : Task.CompletedTask;
        await Assert.That(open.Editing.Start(9, 2)).IsTrue();
        await Assert.That(open.Actions.Pages.Doing).IsEqualTo("Reading your comment…");

        open.Panel.Detail.Selected = open.Panel.CreatedByMe.First(r => r.Id != 4821);
        held.SetResult();
        await open.Actions.Editing.Reading;

        await Assert.That(open.Actions.IsConfirming).IsFalse();
        await Assert.That(open.Actions.Pages.Doing).IsNull();
    }

    [Test]
    [Arguments("page")]
    [Arguments("palette")]
    [Arguments("typing")]
    [Arguments("tab")]
    public async Task An_edit_does_not_open_over_what_was_begun_while_it_was_read(string begun)
    {
        await using var open = await Pane.OpenAsync();
        var held = new TaskCompletionSource();
        open.Fixtures.Capture.Hold = uri => uri.Contains(CommentPath, StringComparison.Ordinal) ? held.Task : Task.CompletedTask;
        await Assert.That(open.Editing.Start(9, 2)).IsTrue();

        open.Panel.Detail.Selection.IsShown = begun != "page";
        var isOpen = begun == "palette";
        open.Actions.Editing.Watch(() => null, () => isOpen);
        if (begun == "typing")
        {
            open.Actions.Editing.TypedInWindow();
        }
        else if (begun == "tab")
        {
            open.Panel.Detail.ShowTab(PullRequestTab.Overview);
        }

        held.SetResult();
        await open.Actions.Editing.Reading;

        await Assert.That(open.Actions.IsConfirming).IsFalse();
        await Assert.That(open.Actions.Pages.Doing).IsNull();
        if (begun == "page")
        {
            await Assert.That(open.Actions.LastResult).IsNull();
            return;
        }

        // Still there: the notice opens it, with the text read again.
        isOpen = false;
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("Your comment is read. Its box did not open over what you are doing.");
        await Assert.That(open.Actions.LastResult.FollowUp!.Label).IsEqualTo("Open");
        open.Actions.RunFollowUpCommand.Execute(null);
        await Wait.ForAsync(open.Actions.WhenConfirmingAsync());
        await Assert.That(open.Actions.Comment).IsEqualTo(Original);
        await Assert.That(open.Reads(CommentPath)).IsEqualTo(2);
    }

    [Test]
    public async Task A_second_pencil_waits_for_a_read_that_is_still_wanted_and_ends_one_that_is_not()
    {
        await using var open = await Pane.OpenAsync();
        var held = new TaskCompletionSource();
        open.Fixtures.Capture.Hold = uri => uri.Contains(CommentPath, StringComparison.Ordinal) ? held.Task : Task.CompletedTask;
        await Assert.That(open.Editing.Start(9, 2)).IsTrue();
        await Assert.That(open.Editing.Start(10, 2)).IsFalse();
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo("Still reading your comment: its box opens in a moment.");

        // Another place meanwhile: the read of before is not waited for.
        open.Actions.Editing.Watch(() => "elsewhere", () => false);
        await Assert.That(open.Editing.Start(10, 2)).IsTrue();
        await Wait.ForAsync(open.Actions.WhenConfirmingAsync());
        var title = open.Actions.Comment;
        held.SetResult();
        await open.Actions.Editing.Reading;
        await Assert.That(open.Actions.Comment).IsEqualTo(title);
        await Assert.That(title).IsNotEqualTo(Original);
    }

    [Test]
    public async Task The_fixtures_single_comments_say_what_their_lists_say()
    {
        static JsonNode Read(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "default", file)))!;

        var threads = Read("pullrequests/threads-4821.json")["value"]!.AsArray();
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "fixtures", "default", "pullrequests", "comments"), "4821-*.json");
        await Assert.That(files.Length).IsEqualTo(6);
        foreach (var file in files)
        {
            var (thread, comment) = Path.GetFileNameWithoutExtension(file).Split('-') is [_, var t, var c] ? (t, c) : default;
            var listed = threads.Single(x => x!["id"]!.ToString() == thread)!["comments"]!.AsArray().Single(x => x!["id"]!.ToString() == comment);
            await Assert.That(JsonNode.DeepEquals(JsonNode.Parse(await File.ReadAllTextAsync(file)), listed)).IsTrue().Because(file);
        }

        var one = Read("workitems/comments/4101-205.json");
        var all = Read("workitems/comments/4101.json")["comments"]!.AsArray();
        await Assert.That(all.Any(x => JsonNode.DeepEquals(x, one))).IsTrue();
    }

    // !4821's pane, and what its comment 9/2 says now, as the server has it.
    private sealed class Pane : IAsyncDisposable
    {
        public required DefaultFixtures Fixtures { get; init; }

        public required TestServices Test { get; init; }

        public required PullRequestPanel Panel { get; init; }

        public string Now { get; set; } = Original;

        public ActionPipeline Actions => Test.Services.Actions;

        public PullRequestEditing Editing => Panel.Detail.Comments.Editing;

        public IReadOnlyList<(string Method, string Uri, string Body)> Patches =>
            [.. Fixtures.Bodies.Where(b => b.Method == "PATCH" && Fixtures.Requests.Any(r => r.StartsWith("PATCH ", StringComparison.Ordinal)))];

        public int PatchesTried => Fixtures.Capture.Sent.Count(s => s.Method == "PATCH");

        public int Uploads => Fixtures.Capture.Sent.Count(s => s.Method == "POST" && s.Uri.Contains("/attachments", StringComparison.Ordinal));

        public static async Task<Pane> OpenAsync(bool knowsUserId = true)
        {
            var fixtures = new DefaultFixtures(knowsUserId);
            var test = fixtures.Services();
            var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
            await panel.WhenLoadedAsync();
            panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            await panel.Detail.AllLoaded;
            panel.Detail.ShowTab(PullRequestTab.Comments);
            var pane = new Pane { Fixtures = fixtures, Test = test, Panel = panel };
            fixtures.Capture.MapBody = (uri, body) =>
                uri.Contains(CommentPath, StringComparison.Ordinal) ? body.Replace($"\"{Original}\"", JsonSerializer.Serialize(pane.Now), StringComparison.Ordinal) : body;
            return pane;
        }

        public ThreadCommentRow Row(int thread, int comment) => Panel.Detail.Comments.UnresolvedThreads.Concat(Panel.Detail.Comments.ResolvedThreads)
            .Single(t => t.Id == thread).Items.OfType<ThreadCommentRow>().Single(c => c.Id == comment);

        public int Reads(string part) => Fixtures.Capture.Sent.Count(s => s.Method == "GET" && s.Uri.Contains(part, StringComparison.Ordinal));

        public string SentText(string field) => JsonNode.Parse(Patches[^1].Body)![field]!.GetValue<string>();

        public static string ValueOf(string file, string field) =>
            JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "default", "pullrequests", file)))![field]!.GetValue<string>();

        public async Task EditCommentAsync(int thread = 9)
        {
            await Assert.That(Editing.Start(thread, 2)).IsTrue();
            await Wait.ForAsync(Actions.WhenConfirmingAsync());
        }

        public async Task EditDescriptionAsync()
        {
            await Assert.That(Panel.Detail.StartAction("edit-description")).IsTrue();
            await Wait.ForAsync(Actions.WhenConfirmingAsync());
        }

        // "Mine" typed, and "Theirs" there meanwhile.
        public async Task ConflictAsync()
        {
            await EditCommentAsync();
            Actions.Comment = "Mine";
            Now = "Theirs";
            await SaveAndComeBackAsync();
        }

        public Task AddImageAsync() => Actions.Imaging.Images!.AddAsync([new ImageFile("a.png", () => Task.FromResult<byte[]?>(SampleImages.Png(4, 3)))]);

        public async Task CloseAsync()
        {
            var running = Actions.LastRun;
            Actions.Cancel();
            await Wait.ForAsync(running);
        }

        // "Copy" in the notice.
        public async Task CopyAsync(string text)
        {
            Test.Clipboard.Copied.Clear();
            await Assert.That(Actions.LastResult!.FollowUp!.Label).IsEqualTo("Copy");
            Actions.RunFollowUpCommand.Execute(null);
            await Actions.LastRun;
            await Assert.That(Test.Clipboard.Copied).IsEquivalentTo([text]);
        }

        public async Task<ActionOutcome> SaveAsync()
        {
            var running = Actions.LastRun;
            Actions.Confirm();
            return await Wait.ForAsync(running);
        }

        public Task SaveAndComeBackAsync() => Actions.ConfirmAndComeBackAsync();

        // The threads are read again; this is what the list says of the comment (null: it is gone).
        public void Reload(string? content)
        {
            var row = Panel.Detail.Selected!;
            IReadOnlyList<PullRequestThread> threads = [.. row.Threads!.Select(t => t.Id != 9 ? t : t with
            {
                Comments = [.. t.Comments.Where(c => c.Id != 2 || content is not null).Select(c => c.Id == 2 ? c with { Content = content! } : c)],
            })];
            Panel.Detail.Comments.ApplyThreads(row, threads, row.ThreadsIteration, Fixtures.Time.GetUtcNow());
        }

        public async ValueTask DisposeAsync()
        {
            Actions.Cancel();
            await Actions.LastRun;
            Panel.Dispose();
            Test.Dispose();
            Fixtures.Dispose();
        }
    }
}
