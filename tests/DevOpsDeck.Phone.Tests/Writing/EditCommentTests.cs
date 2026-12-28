using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>
/// Changing an own comment, over the whole app without its screens: nobody's text is overwritten, nothing is sent twice, and what
/// was typed is never lost.
/// </summary>
public sealed class EditCommentTests
{
    private const string Mine = "My new text, *invented*: \"å\" 👍";
    private const string Theirs = "Changed on another device";
    private const string OnItemPath = "/_apis/wit/workItems/4101/comments/205";
    private const string OnPullRequestPath = "/pullRequests/4821/threads/5/comments/2";

    private static readonly CommentScreen _onItem = new(CommentOn.WorkItem, 4101, new OwnComment(205));
    private static readonly CommentScreen _onPullRequest = new(CommentOn.PullRequest, 4821, new OwnComment(2, 5));

    public static IEnumerable<Func<CommentScreen>> Both() => [() => _onItem, () => _onPullRequest];

    // ---- What is sent ----

    /// <summary>The whole request, byte for byte, and that the comment's own read is the last before it.</summary>
    [Test]
    public async Task One_on_a_work_item_is_changed_with_one_request_right_after_its_own_read()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var page = await PageAsync(phone, _onItem);
        page.Write(Mine);
        await Assert.That(wire.Written).IsEmpty();
        wire.Clear();
        List<string> before = [];
        wire.Answer = _ =>
        {
            before = [.. wire.Read];
            return Said($$"""{"id":205,"text":{{Json(Mine)}},"format":"markdown"}""");
        };
        await page.SendAsync();
        await Assert.That(wire.Written).IsEquivalentTo(
            ["PATCH /fabrikam-sample/Sample%20Project/_apis/wit/workItems/4101/comments/205?format=markdown&api-version=7.2-preview.4 {\"text\":" + Json(Mine) + "}"]);
        await Assert.That(before.Count).IsEqualTo(2);
        await Assert.That(before[0]).Contains("/_apis/wit/workitemsbatch");
        await Assert.That(before[1]).Contains(OnItemPath);
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Saved your comment on 4101.");
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4101) { Tab = WorkItemTab.Discussion });
        await Assert.That(Kept(phone, _onItem)).IsNull();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "comments"))).IsFalse();
    }

    [Test]
    public async Task One_on_a_pull_request_is_changed_with_one_request_right_after_its_own_read()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onPullRequest);
        var page = await PageAsync(phone, _onPullRequest);
        page.Write(Mine);
        wire.Clear();
        List<string> before = [];
        wire.Answer = _ =>
        {
            before = [.. wire.Read];
            return Said($$"""{"id":2,"content":{{Json(Mine)}}}""");
        };
        await page.SendAsync();
        await Assert.That(wire.Written).IsEquivalentTo(
        [
            "PATCH /fabrikam-sample/Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821/threads/5/comments/2?api-version=7.1 {\"content\":"
                + Json(Mine) + "}",
        ]);
        await Assert.That(before.Count).IsEqualTo(2);
        await Assert.That(before[0]).Contains("/pullrequests/4821?");
        await Assert.That(before[1]).Contains(OnPullRequestPath);
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Saved your comment on !4821.");
    }

    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task What_was_saved_is_in_the_list_and_in_the_next_opening(CommentScreen screen)
    {
        using var phone = await OpenAsync(new Wire(), screen);
        var page = await PageAsync(phone, screen);
        page.Write(Mine);
        await page.SendAsync();
        var session = phone.App.Session!;
        var shown = screen.On == CommentOn.WorkItem
            ? session.WorkItem(4101).Discussion.Value!.Comments.Single(c => c.Id == 205).RawText
            : session.PullRequest(4821).Threads.Single(t => t.Id == 5).Comments.Single(c => c.Id == 2).Content;
        await Assert.That(shown).IsEqualTo(Mine);
        phone.App.Navigation.Push(screen);
        await Assert.That((await PageAsync(phone, screen)).Text).IsEqualTo(Mine);
    }

    /// <summary>Opening, typing, deciding, closing, leaving, coming back and a restart send nothing.</summary>
    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task Nothing_but_the_button_sends(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, screen);
        var page = await PageAsync(phone, screen);
        page.Write(Mine);
        phone.App.Left();
        phone.App.Returned();
        phone.App.Back();
        phone.App.Navigation.Push(screen);
        SaysInstead(wire, screen, Theirs);
        page = await AgainAsync(phone, screen);
        await Assert.That(page.Edit!.Stage is EditOvertaken).IsTrue();
        page.UseTheirs();
        page.BringBack();
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>The source text, whole: a mention shows a name and goes back as the same id, and the lines nobody touched as they were.</summary>
    [Test]
    public async Task A_name_goes_back_as_the_same_id_and_lines_end_as_they_did()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var before = "Ask @<5A3C1E00-0000-4000-8000-000000000011> first.\r\nAnd @<5A3C1E00-0000-4000-8000-0000000000FF>.\r\nThe end";
        SaysInstead(wire, _onItem, before);
        var page = await PageAsync(phone, _onItem);
        await Assert.That(page.Text).DoesNotContain("000000000011").And.Contains("@<5A3C1E00-0000-4000-8000-0000000000FF>");
        await Assert.That(page.People).HasSingleItem();
        await Assert.That(page.CanSend).IsFalse();
        await Assert.That(page.Notified).IsEqualTo("Azure DevOps shows that it was edited.");
        page.Write(page.Text.ReplaceLineEndings("\n") + ", really");
        await Assert.That(page.CanSend).IsTrue();

        // Nobody new is in it, so nobody is said to hear of it.
        await Assert.That(page.Notified).IsEqualTo("Azure DevOps shows that it was edited.");
        await page.SendAsync();
        await Assert.That(Sent(wire)).IsEqualTo(before + ", really");
    }

    [Test]
    public async Task Only_who_is_new_in_the_text_may_be_notified()
    {
        using var phone = await OpenAsync(new Wire(), _onItem);
        var page = await PageAsync(phone, _onItem);
        page.Write(page.Text + " @<5A3C1E00-0000-4000-8000-0000000000FE>");
        await Assert.That(page.Notified).IsEqualTo("A person known only by id may be notified. Azure DevOps shows that it was edited.");
    }

    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task An_empty_or_unchanged_text_is_not_sent(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, screen);
        var page = await PageAsync(phone, screen);
        var there = page.Text;
        foreach (var text in new[] { there, there + "x", there, string.Empty, " \n\t " })
        {
            page.Write(text);
            await Assert.That(page.CanSend).IsEqualTo(text == there + "x");
        }

        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();

        // Emptied is given up: the next opening has what is there.
        await Assert.That((await AgainAsync(phone, screen)).Text).IsEqualTo(there);
    }

    // ---- Somebody was faster ----

    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task Another_text_there_is_not_overwritten(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, screen);
        var page = await PageAsync(phone, screen);
        page.Write(Mine);
        SaysInstead(wire, screen, Theirs);
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(page.Edit!.Stage).IsEqualTo(new EditOvertaken(Theirs, "Your text is still here. Nothing was saved."));
        await Assert.That(page.Text).IsEqualTo(Mine);
        await Assert.That(page.NotSent).IsNull();
        await Assert.That(page.CanSend).IsFalse();
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>Both ways lead back to the box, and saving is a tap of its own that reads again.</summary>
    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task To_replace_the_other_text_is_decided_and_then_saved(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OvertakenAsync(wire, screen);
        var page = phone.App.Session!.Comment(screen);
        page.KeepMine();
        await Assert.That(page.Edit!.Stage).IsEqualTo(new EditChosen(IsTheirsInBox: false));
        await Assert.That(page.Text).IsEqualTo(Mine);
        await Assert.That(wire.Written).IsEmpty();

        // Changed once more: that one was not seen.
        SaysInstead(wire, screen, "And once more");
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(page.Edit.Stage is EditOvertaken { Theirs: "And once more" }).IsTrue();
        page.KeepMine();
        await page.SendAsync();
        await Assert.That(Sent(wire)).IsEqualTo(Mine);
    }

    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task The_other_text_can_be_used_and_ones_own_comes_back(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OvertakenAsync(wire, screen);
        var page = phone.App.Session!.Comment(screen);
        page.UseTheirs();
        await Assert.That(page.Text).IsEqualTo(Theirs);
        await Assert.That(page.CanSend).IsFalse();
        await Assert.That(page.Edit!.HasEarlier).IsTrue();
        page.Write(Theirs + " and mine");
        page.BringBack();
        await Assert.That(page.Text).IsEqualTo(Mine);
        page.BringBack();
        await Assert.That(page.Text).IsEqualTo(Theirs + " and mine");
        await page.SendAsync();
        await Assert.That(Sent(wire)).IsEqualTo(Theirs + " and mine");

        // Saved: the earlier one goes too.
        await Assert.That(Kept(phone, screen)).IsNull();
    }

    /// <summary>A decision counts while its screen is open; what was typed outlives both.</summary>
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task A_decision_is_asked_again_after_the_screen_was_closed(bool usesTheirs, bool restarts)
    {
        var wire = new Wire();
        using var phone = await OvertakenAsync(wire, _onItem);
        var page = phone.App.Session!.Comment(_onItem);
        if (usesTheirs)
        {
            page.UseTheirs();
        }
        else
        {
            page.KeepMine();
        }

        page = await (restarts ? AgainAsync(phone, _onItem) : ReopenAsync(phone, _onItem));
        await Assert.That(page.Text).IsEqualTo(Mine);
        await Assert.That(page.Edit!.Stage is EditOvertaken { Theirs: Theirs }).IsTrue();
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>Typed on their text: both texts are there after a restart.</summary>
    [Test]
    public async Task A_text_that_gave_way_is_kept_beneath_the_new_one()
    {
        var wire = new Wire();
        using var phone = await OvertakenAsync(wire, _onItem);
        var page = phone.App.Session!.Comment(_onItem);
        page.UseTheirs();
        page.Write(Theirs + " and mine");
        page = await AgainAsync(phone, _onItem);
        await Assert.That(page.Text).IsEqualTo(Theirs + " and mine");
        await Assert.That(page.Edit!.Stage is EditOpen { Note.Title: "Your text from before is back" }).IsTrue();
        page.BringBack();
        await Assert.That(page.Text).IsEqualTo(Mine);

        // Written from an older text than the one there, which the person has seen.
        await Assert.That(page.Edit.Stage).IsEqualTo(new EditChosen(IsTheirsInBox: false));
    }

    // ---- Closed and opened again ----

    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task What_was_typed_is_there_again_and_knows_what_it_was_written_from(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, screen);
        (await PageAsync(phone, screen)).Write(Mine);
        var page = await AgainAsync(phone, screen);
        await Assert.That(page.Text).IsEqualTo(Mine);
        await Assert.That(page.Edit!.Stage).IsEqualTo(new EditOpen(new EditNote("Your text from before is back", "It was not saved then.")));
        SaysInstead(wire, screen, Theirs);
        page = await AgainAsync(phone, screen);
        await Assert.That(page.Edit!.Stage is EditOvertaken { Theirs: Theirs }).IsTrue();
        await Assert.That(page.Text).IsEqualTo(Mine);
    }

    /// <summary>A new comment on the item and the change of an old one are two texts.</summary>
    [Test]
    public async Task It_is_kept_apart_from_a_new_comment()
    {
        using var phone = await OpenAsync(new Wire(), _onItem);
        (await PageAsync(phone, _onItem)).Write(Mine);
        var other = phone.App.Session!.Comment(new CommentScreen(CommentOn.WorkItem, 4101));
        await other.OpenAsync();
        await Assert.That(other.Text).IsEmpty();
        other.Write("A new one");
        await Assert.That(phone.App.Session.Comment(_onItem).Text).IsEqualTo(Mine);
        await Assert.That((await AgainAsync(phone, _onItem)).Text).IsEqualTo(Mine);
    }

    [Test]
    public async Task What_was_typed_is_on_the_phone_encrypted_only()
    {
        using var phone = await OvertakenAsync(new Wire(), _onItem);
        phone.App.Session!.Comment(_onItem).UseTheirs();
        phone.App.Left();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "comments"))).IsTrue();
        await Assert.That(PlainText.Find(phone.Folder, "My new text").Found).IsEmpty();
        await Assert.That(phone.App.Navigation.Save()).DoesNotContain("My new text");
    }

    /// <summary>A start brings the screen back before it is known who is signed in: one's own comment is not taken for another's.</summary>
    [Test]
    public async Task Who_is_signed_in_is_known_before_it_is_said_whose_it_is()
    {
        var who = new TaskCompletionSource();
        var wire = new Wire();
        wire.OnRead = ("/_apis/connectionData", async () =>
        {
            await who.Task;
            return Said("""{"authenticatedUser":{"id":"5a3c1e00-0000-4000-8000-000000000001","providerDisplayName":"Alex Example"}}""");
        }
        );
        using var phone = await OpenAsync(wire, _onItem);
        var page = phone.App.Session!.Comment(_onItem);
        var opening = page.OpenAsync();
        await Assert.That(page.Edit!.Stage is EditBeingRead).IsTrue();
        who.SetResult();
        await opening;
        await Assert.That(page.Edit.Stage).IsEqualTo(new EditOpen());
    }

    /// <summary>The caret is at the end as soon as the text is there: a screen that is drawn in between would keep it at the start.</summary>
    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task The_caret_comes_with_the_text(CommentScreen screen)
    {
        using var phone = await OpenAsync(new Wire(), screen);
        var page = phone.App.Session!.Comment(screen);
        List<(int Caret, int Length)> drawn = [];
        page.Changed += () => drawn.Add((page.Caret, page.Text.Length));
        await page.OpenAsync();
        await Assert.That(drawn.Where(d => d.Length > 0)).IsNotEmpty();
        await Assert.That(drawn.Where(d => d.Caret != d.Length)).IsEmpty();
    }

    // ---- What an answer means ----

    [Test]
    [Arguments(400, SendOutcome.NotSent)]
    [Arguments(401, SendOutcome.Refused)]
    [Arguments(403, SendOutcome.Refused)]
    [Arguments(404, SendOutcome.NotSent)]
    [Arguments(429, SendOutcome.NotSent)]
    public async Task An_answer_that_says_no_keeps_the_text(int status, SendOutcome wanted)
    {
        foreach (var screen in new[] { _onItem, _onPullRequest })
        {
            var wire = new Wire { Answer = _ => Wire.Answered(status) };
            using var phone = await OpenAsync(wire, screen);
            var page = await PageAsync(phone, screen);
            page.Write(Mine);
            await page.SendAsync();
            await Assert.That(page.NotSent!.Outcome).IsEqualTo(wanted);
            await Assert.That(page.NotSent.Text).DoesNotContain("a server's own words");
            await Assert.That(page.Text).IsEqualTo(Mine);
            await Assert.That(page.CanSend).IsTrue();
            await Assert.That(wire.Written).HasSingleItem();
            await Assert.That(phone.App.Navigation.Top).IsEqualTo(wanted == SendOutcome.Refused ? new WriteRefusedSheet() : screen);

            // It is known not to be there, also after a restart.
            wire.Answer = null;
            page = await AgainAsync(phone, screen);
            await Assert.That(page.Edit!.Stage is EditOpen { Note.Title: "Your text from before is back" }).IsTrue();
        }
    }

    /// <summary>It arrived, and its answer was lost: the read says so, and nothing is sent again.</summary>
    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task Without_an_answer_the_comment_is_read_and_a_saved_one_is_saved(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, screen);
        var page = await PageAsync(phone, screen);
        page.Write(Mine);
        phone.Invented.Pretends = Pretend.BreaksWhileSending;
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(phone.App.TakeWords()).StartsWith("Saved your comment on ");
        await Assert.That(Kept(phone, screen)).IsNull();
    }

    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task Without_an_answer_and_with_the_old_text_there_only_a_tap_sends_again(CommentScreen screen)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(503) };
        using var phone = await OpenAsync(wire, screen);
        var page = await PageAsync(phone, screen);
        page.Write(Mine);
        await page.SendAsync();
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(page.Edit!.Stage is EditOpen { Note.Title: "There was no clear answer" }).IsTrue();
        await Assert.That(page.Text).IsEqualTo(Mine);
        await Assert.That(page.NotSent).IsNull();

        // A restart still knows it.
        page = await AgainAsync(phone, screen);
        await Assert.That(page.Edit!.Stage is EditOpen { Note.Title: "There was no clear answer" }).IsTrue();

        // It came late: that is told and nothing is left to send.
        SaysInstead(wire, screen, Mine);
        page = await AgainAsync(phone, screen);
        await Assert.That(page.Edit!.Stage is EditOpen { Note.Title: "Your change was saved" }).IsTrue();
        await Assert.That(page.CanSend).IsFalse();
        await Assert.That(wire.Written).HasSingleItem();
    }

    [Test]
    public async Task Without_an_answer_and_without_a_read_it_is_not_known()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var page = await PageAsync(phone, _onItem);
        page.Write(Mine);
        wire.Answer = _ =>
        {
            wire.OnRead = (OnItemPath, () => throw new HttpRequestException(HttpRequestError.NameResolutionError));
            return Wire.Answered(500);
        };
        await page.SendAsync();
        await Assert.That(page.Edit!.Stage is EditOpen { Note.Title: "Not known whether it was saved" }).IsTrue();
        await Assert.That(wire.Written).HasSingleItem();

        // Neither the old text nor mine by now.
        (wire.OnRead, wire.Answer) = (null, null);
        SaysInstead(wire, _onItem, Theirs);
        await page.SendAsync();
        await Assert.That(page.Edit.Stage is EditOvertaken).IsTrue();
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>Already there when it is saved: nothing is sent, and it counts as saved.</summary>
    [Test]
    public async Task What_is_there_already_is_not_sent()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var page = await PageAsync(phone, _onItem);
        page.Write(Mine);
        SaysInstead(wire, _onItem, Mine);
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Saved your comment on 4101.");
    }

    /// <summary>A yes that does not say the text that was sent is not known to be saved: the comment is read, and what was typed stays until then.</summary>
    [Test]
    [Arguments("""{"id":205,"text":"Something else","format":"markdown"}""", "Azure DevOps answered with another text than was sent")]
    [Arguments("""{"id":205}""", "Azure DevOps did not say what it saved")]
    public async Task A_yes_without_the_text_that_was_sent_is_looked_at(string answer, string why)
    {
        foreach (var there in new[] { Theirs, Mine })
        {
            var wire = new Wire();
            using var phone = await OpenAsync(wire, _onItem);
            var page = await PageAsync(phone, _onItem);
            page.Write(Mine);
            wire.Answer = _ =>
            {
                SaysInstead(wire, _onItem, there);
                return Said(answer);
            };
            await page.SendAsync();
            await Assert.That(wire.Written).HasSingleItem();
            if (there == Mine)
            {
                await Assert.That(phone.App.TakeWords()).IsEqualTo("Saved your comment on 4101.");
                continue;
            }

            await Assert.That(page.Edit!.Stage).IsEqualTo(new EditOvertaken(Theirs, $"{why}, and the comment is now neither the old one nor yours. Your text is still here."));
            await Assert.That(page.Text).IsEqualTo(Mine);
            await Assert.That(phone.App.TakeWords()).IsNull();
        }
    }

    /// <summary>What a token gives is learned from an answer to the write itself, never from the reads before it or from somebody else's change.</summary>
    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task Only_an_answer_to_the_change_itself_is_noted_about_the_token(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OvertakenAsync(wire, screen);
        var page = phone.App.Session!.Comment(screen);
        page.KeepMine();
        foreach (var status in new[] { 401, 403 })
        {
            wire.OnRead = (PathOf(screen), () => Task.FromResult(Wire.Answered(status)));
            await page.SendAsync();
        }

        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(phone.App.Settings.Shown?.AboutToken?.Writes ?? []).IsEmpty();

        wire.OnRead = null;
        wire.Answer = _ => Wire.Answered(403);
        await page.SendAsync();
        await Assert.That(Noted()).IsEqualTo((LineOf(screen), false));
        wire.Answer = null;
        await page.SendAsync();
        await Assert.That(Noted()).IsEqualTo((LineOf(screen), true));

        (string, bool) Noted() => phone.App.Settings.Shown!.AboutToken!.Writes.Single() is var write ? (write.Line, write.Worked) : default;
        static string LineOf(CommentScreen screen) => screen.On == CommentOn.WorkItem ? "the text of an own comment on a work item" : "the text of an own comment on a pull request";
    }

    // ---- It cannot be changed ----

    /// <summary>What the read right before says no to, whatever the list said: each keeps the text and sends nothing.</summary>
    [Test]
    [Arguments("isDeleted", "true", "The comment was deleted, or cannot be read any more.")]
    [Arguments("format", "\"html\"", WorkItemCommentText.NotMarkdown)]
    [Arguments("createdBy", """{"id":"5a3c1e00-0000-4000-8000-000000000011","displayName":"Alex Example"}""", "Only your own comments can be edited here.")]
    public async Task One_that_is_no_longer_to_be_changed_is_over(string name, string value, string reason)
    {
        foreach (var isOpen in new[] { true, false })
        {
            var wire = new Wire();
            using var phone = await OpenAsync(wire, _onItem);
            var page = phone.App.Session!.Comment(_onItem);
            if (isOpen)
            {
                await page.OpenAsync();
                page.Write(Mine);
            }

            wire.Rewrite = (path, text) => path.Contains(OnItemPath, StringComparison.OrdinalIgnoreCase) ? With(text, name, value) : text;
            await (isOpen ? page.SendAsync() : page.OpenAsync());
            await Assert.That(page.Edit!.Stage).IsEqualTo(new EditOver(reason));
            await Assert.That(page.CanSend).IsFalse();
            await Assert.That(page.Text).IsEqualTo(isOpen ? Mine : string.Empty);
            await Assert.That(wire.Written).IsEmpty();
        }
    }

    [Test]
    public async Task An_item_that_went_to_another_project_is_not_written_to()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var page = await PageAsync(phone, _onItem);
        page.Write(Mine);
        wire.Project = "Another Project";
        await page.SendAsync();
        await Assert.That(page.Edit!.Stage is EditOver).IsTrue();
        await Assert.That(wire.Written).IsEmpty();
    }

    [Test]
    public async Task A_pull_request_that_was_completed_meanwhile_takes_no_change()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onPullRequest);
        var page = await PageAsync(phone, _onPullRequest);
        page.Write(Mine);
        wire.IsCompleted = true;
        await page.SendAsync();
        await Assert.That(page.Edit!.Stage).IsEqualTo(new EditOver("!4821 is not open any more."));
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(page.Text).IsEqualTo(Mine);
    }

    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task One_that_cannot_be_read_is_read_again_by_a_tap(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, screen);
        wire.OnRead = (PathOf(screen), () => throw new HttpRequestException(HttpRequestError.NameResolutionError));
        var page = await PageAsync(phone, screen);
        await Assert.That(page.Edit!.Stage).IsEqualTo(new EditNotRead(new Trouble(TroubleKind.NoNetwork, "No network.")));
        page.Write(Mine);
        await Assert.That(page.Text).IsEmpty();
        wire.OnRead = null;
        await page.ReadEditAsync();
        await Assert.That(page.Edit.Stage is EditOpen).IsTrue();
        page.Write(Mine);

        // And it cannot be read right before the save.
        wire.OnRead = (PathOf(screen), () => Task.FromResult(Wire.Answered(500)));
        await page.SendAsync();
        await Assert.That(page.NotSent!.Text).StartsWith("What the comment says now could not be read, so nothing was sent.").And.DoesNotContain("own words");
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(page.Text).IsEqualTo(Mine);
    }

    // ---- Closed while it is on its way ----

    [Test]
    public async Task Closing_the_screen_does_not_stop_it_and_what_was_decided_is_forgotten()
    {
        var answer = new TaskCompletionSource();
        var wire = new Wire { Until = answer.Task, Answer = _ => Wire.Answered(400) };
        using var phone = await OvertakenAsync(wire, _onItem);
        var page = phone.App.Session!.Comment(_onItem);
        page.KeepMine();
        var sending = page.SendAsync();
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        Close(phone);
        phone.App.Navigation.Push(_onItem);
        await page.OpenAsync();
        answer.SetResult();
        await sending;
        await Assert.That(phone.App.Session!.Comment(_onItem)).IsSameReferenceAs(page);
        await Assert.That(page.Edit!.Stage is EditOvertaken { Theirs: Theirs }).IsTrue();
        await Assert.That(page.Text).IsEqualTo(Mine);
    }

    // ---- Images ----

    [Test]
    public async Task An_image_goes_before_the_text_and_only_for_a_text_that_can_be_saved()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        SaysInstead(wire, _onItem, "Old ![there](there.png)");
        var page = await PageAsync(phone, _onItem);
        phone.App.BeginImage(_onItem);
        phone.App.ChooseImage(_ => new ChosenFile("Ledger import.png", SampleImages.Png()));
        await CommentImagesTests.AddedAsync(page);
        await Assert.That(page.Images.All).HasSingleItem();

        // What the comment named already is nobody's mistake.
        await Assert.That(page.Images.Missing).IsNull();
        await Assert.That(page.CanSend).IsTrue();

        SaysInstead(wire, _onItem, Theirs);
        await page.SendAsync();
        await Assert.That(wire.Written).IsEmpty();
        page.KeepMine();
        await page.SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(wire.Written[0]).StartsWith("POST ").And.Contains("/attachments?");
        await Assert.That(wire.Written[1]).StartsWith("PATCH ").And.Contains("/_apis/wit/attachments/");
    }

    /// <summary>
    /// Android ended the app under the picker, or there is no network: the image is ready before the comment was read. It waits, and
    /// never stands alone in a box that says nothing of the comment.
    /// </summary>
    [Test]
    [Arguments("unchanged", null)]
    [Arguments("begun", null)]
    [Arguments("overtaken", "The comment was changed meanwhile. Decide about that first, and add it again.")]
    [Arguments("html", WorkItemCommentText.NotMarkdown)]
    [Arguments("unread", "The comment has to be read first. Add it again when its text is there.")]
    public async Task An_image_waits_for_the_text_it_comes_into(string what, string? refused)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var page = await PageAsync(phone, _onItem);
        var there = page.Text;
        if (what is "begun" or "overtaken")
        {
            page.Write(Mine);
        }

        phone.App.Left();
        await phone.Again().StartAsync();
        Push(phone, _onItem);
        wire.Rewrite = (path, text) => !path.Contains(OnItemPath, StringComparison.OrdinalIgnoreCase) ? text
            : what switch { "overtaken" => With(text, "text", Json(Theirs)), "html" => With(text, "format", "\"html\""), _ => text };
        var read = new TaskCompletionSource();
        var isAsked = new TaskCompletionSource();
        wire.OnRead = ("/_apis/connectionData", async () =>
        {
            isAsked.TrySetResult();
            await read.Task;
            return what == "unread" ? throw new HttpRequestException(HttpRequestError.NameResolutionError)
                : Said("""{"authenticatedUser":{"id":"5a3c1e00-0000-4000-8000-000000000001","providerDisplayName":"Alex Example"}}""");
        }
        );
        if (what == "unread")
        {
            wire.OnRead = (OnItemPath, async () =>
            {
                isAsked.TrySetResult();
                await read.Task;
                throw new HttpRequestException(HttpRequestError.NameResolutionError);
            }
            );
        }

        page = phone.App.Session!.Comment(_onItem);
        var opening = page.OpenAsync();
        await isAsked.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var adding = page.AddImageAsync(new ImageRead(_ => new ChosenFile("one.png", SampleImages.Png()), TimeProvider.System), phone.App.Environment.MakeSmaller);
        await Assert.That(page.Images.IsAdding).IsTrue();
        await Task.WhenAny(page.Edit!.Awaited, adding).WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(adding.IsCompleted).IsFalse();
        await Assert.That(page.Text).DoesNotContain("one.png");
        await Assert.That(page.Images.All).IsEmpty();

        wire.OnRead = null;
        read.SetResult();
        await opening;
        await adding;
        await Assert.That(page.Images.Refusal).IsEqualTo(refused);
        await Assert.That(page.Images.All.Count).IsEqualTo(refused is null ? 1 : 0);
        await Assert.That(page.Text).IsEqualTo(what switch
        {
            "unchanged" => there + "\n\n![one](one.png)",
            "begun" => Mine + "\n\n![one](one.png)",
            "overtaken" => Mine,
            _ => string.Empty,
        });
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(page.CanAddImage).IsEqualTo(refused is null);
    }

    /// <summary>Closed before the text was there: it goes nowhere, and the comment is not held for it.</summary>
    [Test]
    public async Task An_image_for_a_text_that_was_closed_unread_is_dropped()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        var page = phone.App.Session!.Comment(_onItem);
        var adding = page.AddImageAsync(new ImageRead(_ => new ChosenFile("one.png", SampleImages.Png()), TimeProvider.System), phone.App.Environment.MakeSmaller);
        Close(phone);
        await adding.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(page.IsBusy).IsFalse();
        await Assert.That(Kept(phone, _onItem)).IsNull();
        phone.App.Navigation.Push(_onItem);
        page = await PageAsync(phone, _onItem);
        await Assert.That(page.Edit!.Stage).IsEqualTo(new EditOpen());
        await Assert.That(page.Images.All).IsEmpty();
    }

    /// <summary>The picture the comment has is shown as in the discussion; one that was typed or pasted asks for nothing.</summary>
    [Test]
    public async Task The_preview_shows_the_pictures_that_were_there()
    {
        const string Own = "https://dev.azure.com/fabrikam-sample/_apis/wit/attachments/5a3c1e00-0000-4000-8000-0000000000aa?fileName=was.png";
        const string Elsewhere = "https://pictures.example.com/was.png";
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        SaysInstead(wire, _onItem, $"![was]({Own}) ![web]({Elsewhere})");
        var page = await PageAsync(phone, _onItem);
        var typed = Own.Replace("aa?", "ab?", StringComparison.Ordinal);
        page.Write($"{page.Text} ![new]({typed})");
        wire.OnRead = ("0000000000a", () => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(SampleImages.Png()) }));
        wire.Clear();
        await using (var picture = await page.Pictures.OpenAsync(new Uri(Own), CancellationToken.None))
        {
            await Assert.That(picture.Length).IsEqualTo(SampleImages.Png().Length);
        }

        await Assert.That(wire.Read).HasSingleItem();
        await Assert.That(async () => await page.Pictures.OpenAsync(new Uri(typed), CancellationToken.None)).Throws<NotSupportedException>();
        await Assert.That(async () => await page.Pictures.OpenAsync(new Uri(Elsewhere), CancellationToken.None)).Throws<NotSupportedException>();
        await Assert.That(wire.Read).HasSingleItem();
    }

    /// <summary>A name that only the person typed has no picture, also after a restart.</summary>
    [Test]
    public async Task A_picture_that_is_only_named_in_ones_own_text_is_told_again()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        SaysInstead(wire, _onItem, "Old ![there](there.png)");
        var page = await PageAsync(phone, _onItem);
        page.Write(page.Text + " ![typed](typed.png)");
        var told = page.Images.Missing;
        await Assert.That(told).StartsWith("typed.png is in the text");
        page = await AgainAsync(phone, _onItem);
        await Assert.That(page.Images.Missing).IsEqualTo(told);
    }

    // ---- What the review found ----

    /// <summary>Saved, closed at once and opened while the comments are read: the new opening is not ended by the old save.</summary>
    [Test]
    public async Task Opened_again_while_the_comments_are_read_it_can_be_typed_in()
    {
        var answer = new TaskCompletionSource();
        var list = new TaskCompletionSource();
        var isListed = new TaskCompletionSource();
        var wire = new Wire { Until = answer.Task };
        using var phone = await OpenAsync(wire, _onItem);
        var page = await PageAsync(phone, _onItem);
        page.Write(Mine);
        var sending = page.SendAsync();
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        Close(phone);
        wire.OnRead = ("/workItems/4101/comments?", async () =>
        {
            isListed.TrySetResult();
            await list.Task;
            return Wire.Answered(500);
        }
        );
        answer.SetResult();
        await isListed.Task.WaitAsync(TimeSpan.FromSeconds(30));
        phone.App.Navigation.Push(_onItem);
        page = await PageAsync(phone, _onItem);
        await Assert.That(page.Edit!.Stage).IsEqualTo(new EditOpen());
        list.SetResult();
        await sending;
        await Assert.That(page.Edit.Stage).IsEqualTo(new EditOpen());
        await Assert.That(page.Text).IsEqualTo(Mine);
    }

    /// <summary>Azure DevOps may not keep white space at the end: one's own text without it is no change by somebody else.</summary>
    [Test]
    [MethodDataSource(nameof(Both))]
    public async Task White_space_at_the_end_is_nobodys_change(CommentScreen screen)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, screen);
        var page = await PageAsync(phone, screen);
        page.Write(page.Text + " \n");
        await Assert.That(page.CanSend).IsFalse();

        // Read after no answer.
        page.Write(Mine + " \n");
        wire.Answer = _ =>
        {
            SaysInstead(wire, screen, Mine);
            return Wire.Answered(503);
        };
        await page.SendAsync();
        await Assert.That(phone.App.TakeWords()).StartsWith("Saved your comment on ");

        // Read at the next opening.
        wire.Rewrite = null;
        phone.App.Navigation.Push(screen);
        page = await ReopenAsync(phone, screen);
        page.Write("Another " + Mine + " ");
        wire.Answer = _ => Wire.Answered(503);
        await page.SendAsync();
        SaysInstead(wire, screen, "Another " + Mine);
        page = await AgainAsync(phone, screen);
        await Assert.That(page.Edit!.Stage is EditOpen { Note.Title: "Your change was saved" }).IsTrue();
    }

    /// <summary>After a try without an answer it is not said that nothing was saved: that one may have arrived.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task An_earlier_try_that_may_have_arrived_is_told(bool restarts)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(503) };
        using var phone = await OpenAsync(wire, _onItem);
        var page = await PageAsync(phone, _onItem);
        page.Write(Mine);
        await page.SendAsync();
        wire.Answer = _ => Wire.Answered(400);
        await page.SendAsync();
        await Assert.That(page.NotSent!.Text).EndsWith("There was no clear answer to an earlier try, which may have arrived.");
        SaysInstead(wire, _onItem, Theirs);
        if (restarts)
        {
            page = await AgainAsync(phone, _onItem);
        }
        else
        {
            await page.SendAsync();
        }

        await Assert.That(page.Edit!.Stage).IsEqualTo(new EditOvertaken(Theirs, restarts
            ? "Your text from before is still here. There was no clear answer when you saved it, so it may have been there before this one."
            : "Your text is still here. This time nothing was saved. There was no clear answer to an earlier try, which may have arrived."));
    }

    /// <summary>Whatever the comment is by now, a text that is kept can be given up, and nothing is sent for it.</summary>
    [Test]
    [Arguments("open")]
    [Arguments("overtaken")]
    [Arguments("used")]
    [Arguments("unread")]
    [Arguments("completed")]
    public async Task What_was_typed_can_be_given_up(string what)
    {
        var wire = new Wire();
        var screen = what == "completed" ? _onPullRequest : _onItem;
        using var phone = await OpenAsync(wire, screen);
        var page = await PageAsync(phone, screen);
        await Assert.That(page.Edit!.HasOwn).IsFalse();
        page.Write(Mine);
        await Assert.That(page.Edit.HasOwn).IsTrue();
        wire.IsCompleted = what == "completed";
        if (what is "overtaken" or "used")
        {
            SaysInstead(wire, screen, Theirs);
        }
        else if (what == "unread")
        {
            wire.OnRead = (OnItemPath, () => throw new HttpRequestException(HttpRequestError.NameResolutionError));
        }

        page = await AgainAsync(phone, screen);
        if (what == "used")
        {
            page.UseTheirs();
        }

        await Assert.That(page.Edit!.HasOwn).IsTrue();
        page.Remove();
        await Assert.That(page.Edit.HasOwn).IsFalse();
        await Assert.That(page.CanSend).IsFalse();

        // The box is empty and the comment is not: nothing is typed into that.
        page.Write("A letter that came late");
        await Assert.That(page.Text).IsEmpty();
        await Assert.That(Kept(phone, screen)).IsNull();
        wire.OnRead = null;
        page = await ReopenAsync(phone, screen);
        await Assert.That(page.Text).DoesNotContain(Mine).And.IsNotEmpty();
        await Assert.That(page.Edit!.Stage).IsEqualTo(new EditOpen());
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>Android's back goes from the other text to one's own, as the button does, and then closes.</summary>
    [Test]
    public async Task Back_goes_from_their_text_to_ones_own()
    {
        var wire = new Wire();
        using var phone = await OvertakenAsync(wire, _onItem);
        var page = phone.App.Session!.Comment(_onItem);
        page.LookAtTheirs(looks: true);
        await Assert.That(page.LooksAtTheirs).IsTrue();
        phone.App.Back();
        await Assert.That(page.LooksAtTheirs).IsFalse();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(_onItem);
        page.LookAtTheirs(looks: true);
        page.KeepMine();
        await Assert.That(page.LooksAtTheirs).IsFalse();
        phone.App.Back();
        await Assert.That(phone.App.Navigation.Top is WorkItemScreen).IsTrue();
    }

    // ---- The way to it ----

    [Test]
    public async Task The_way_to_it_stands_beside_ones_own_comments_only()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onItem);
        await PageAsync(phone, _onItem);
        var session = phone.App.Session!;
        var item = session.WorkItem(4101);
        var owners = item.Discussion.Value!.Comments.ToDictionary(c => c.Id, c => session.OwnComments.Of(item, c));
        await Assert.That(owners.Where(o => o.Value is not NotOwn).Select(o => o.Key)).IsEquivalentTo([205]);
        await Assert.That(owners[205]).IsEqualTo(new OwnEdit(_onItem, IsBegun: false));

        // By id: one of the same name is somebody else's, and mine under another name is mine.
        var mine = item.Discussion.Value.Comments.Single(c => c.Id == 205);
        await Assert.That(session.OwnComments.Of(item, mine with { Author = mine.Author with { Id = "5a3c1e00-0000-4000-8000-000000000011" } }) is NotOwn).IsTrue();
        await Assert.That(session.OwnComments.Of(item, mine with { Author = mine.Author with { Name = "Somebody" } }) is OwnEdit).IsTrue();

        // Kept as HTML, or not said to be Markdown: the browser.
        await Assert.That(session.OwnComments.Of(item, mine with { Text = mine.Text with { IsGuessed = true } })).IsEqualTo(new OwnInBrowser(WorkItemCommentText.NotMarkdown));

        var pr = session.PullRequest(4821);
        await pr.OpenAsync();
        var edits = pr.Threads.SelectMany(t => t.Comments.Select(c => session.OwnComments.Of(pr, t, c))).Select(o => o is OwnEdit { Screen.Edit: var edit } ? edit : null).OfType<OwnComment>();
        await Assert.That(edits).IsEquivalentTo([new OwnComment(2, 2), new OwnComment(2, 5)]);
    }

    /// <summary>Begun, and the comment is gone or the pull request closed: the text can still be reached, and given up.</summary>
    [Test]
    public async Task A_text_that_was_begun_stays_in_reach()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, _onPullRequest);
        var page = await PageAsync(phone, _onPullRequest);
        page.Write(Mine);
        wire.IsCompleted = true;
        await page.ReadCommentsAsync();
        var session = phone.App.Session!;
        var pr = session.PullRequest(4821);
        var thread = pr.Threads.Single(t => t.Id == 5);
        var item = new CommentScreen(CommentOn.PullRequest, 4821);
        await Assert.That(session.OwnComments.Of(pr, thread, thread.Comments.Single(c => c.Id == 2))).IsEqualTo(new OwnEdit(_onPullRequest, IsBegun: true));
        await Assert.That(session.OwnComments.NotInSight(item, [])).IsEquivalentTo([new OwnEdit(_onPullRequest, IsBegun: true)]);
        await Assert.That(session.OwnComments.NotInSight(item, [_onPullRequest.Edit!])).IsEmpty();
        await Assert.That(session.CommentEntry(item, isOnComments: true)).IsNull();
        page.Remove();
        await Assert.That(session.OwnComments.NotInSight(item, [])).IsEmpty();
        await Assert.That(page.Text).IsEmpty();
    }

    /// <summary>A stack or a text of the version before has no comment to change in it, and is read as it was.</summary>
    [Test]
    public async Task The_screen_is_saved_with_the_comment_it_changes()
    {
        var navigation = new Navigation();
        navigation.Push(_onPullRequest);
        await Assert.That(Restored(navigation.Save())).IsEqualTo(_onPullRequest);
        navigation.Back();
        navigation.Push(_onPullRequest with { Edit = null });
        var old = System.Text.RegularExpressions.Regex.Replace(navigation.Save(), ",\"[Ee]dit\":null", string.Empty);
        await Assert.That(old).DoesNotContain("dit\"");
        await Assert.That(Restored(old)).IsEqualTo(_onPullRequest with { Edit = null });

        static Screen Restored(string saved)
        {
            var next = new Navigation();
            next.Restore(saved);
            return next.Top;
        }
    }

    private static string PathOf(CommentScreen screen) => screen.On == CommentOn.WorkItem ? OnItemPath : OnPullRequestPath;

    private static string? Kept(InventedApp phone, CommentScreen screen) =>
        phone.App.Session!.OwnComments.NotInSight(screen with { Edit = null }, []).Any(e => e.Screen == screen) ? "kept" : null;

    /// <summary>The comment has this text from now on, whatever was sent.</summary>
    private static void SaysInstead(Wire wire, CommentScreen screen, string there) =>
        wire.Rewrite = (path, text) => path.Contains(PathOf(screen), StringComparison.OrdinalIgnoreCase) ? With(text, screen.On == CommentOn.WorkItem ? "text" : "content", Json(there)) : text;

    private static string With(string json, string name, string value)
    {
        var node = JsonNode.Parse(json)!;
        node[name] = JsonNode.Parse(value);
        return node.ToJsonString();
    }

    private static string Sent(Wire wire)
    {
        var body = JsonNode.Parse(wire.Written.Single()[(wire.Written.Single().IndexOf(" {", StringComparison.Ordinal) + 1)..])!;
        return (string)(body["text"] ?? body["content"])!;
    }

    private static HttpResponseMessage Said(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string Json(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    private static async Task<InventedApp> OpenAsync(Wire wire, CommentScreen screen)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around);
        await phone.App.StartAsync();
        Push(phone, screen);
        return phone;
    }

    private static void Push(InventedApp phone, CommentScreen screen)
    {
        phone.App.Navigation.Push(screen.On == CommentOn.WorkItem
            ? new WorkItemScreen(screen.Id) { Tab = WorkItemTab.Discussion }
            : new PullRequestScreen(screen.Id) { Tab = PullRequestTab.Comments });
        phone.App.Navigation.Push(screen);
    }

    private static async Task<CommentPage> PageAsync(InventedApp phone, CommentScreen screen)
    {
        var page = phone.App.Session!.Comment(screen);
        await page.OpenAsync();
        return page;
    }

    // As the shell does it after each step.
    private static void Close(InventedApp phone)
    {
        phone.App.Back();
        phone.App.Session!.Keep(phone.App.Navigation.Stack);
    }

    private static async Task<CommentPage> ReopenAsync(InventedApp phone, CommentScreen screen)
    {
        Close(phone);
        phone.App.Navigation.Push(screen);
        return await PageAsync(phone, screen);
    }

    private static async Task<CommentPage> AgainAsync(InventedApp phone, CommentScreen screen)
    {
        phone.App.Left();
        await phone.Again().StartAsync();
        Push(phone, screen);
        return await PageAsync(phone, screen);
    }

    // My text in the box, theirs in Azure DevOps, and the save that found out.
    private static async Task<InventedApp> OvertakenAsync(Wire wire, CommentScreen screen)
    {
        var phone = await OpenAsync(wire, screen);
        var page = await PageAsync(phone, screen);
        page.Write(Mine);
        SaysInstead(wire, screen, Theirs);
        await page.SendAsync();
        await Assert.That(page.Edit!.Stage is EditOvertaken).IsTrue();
        return phone;
    }
}
