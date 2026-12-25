using System.Net;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shared.Images;

/// <summary>
/// Images in a message's dialog over the default fixtures: a comment on work item 4101 and one on !4821. What must never
/// happen: a file leaves before Confirm, one is uploaded twice, or a text goes without its images.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DialogImagesTests
{
    private const string Uploads = "/_apis/wit/attachments?";
    private const string Address = "https://dev.azure.com/fabrikam-sample/_apis/wit/attachments/5a3c1e00-0000-4000-8000-000000004101?fileName=";

    private static ImageFile File(string? name) => new(name, () => Task.FromResult<byte[]?>(SampleImages.Png(4, 3)));

    [Test]
    public async Task Nothing_leaves_before_Confirm_then_each_image_goes_once_and_the_text_with_their_addresses()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        open.Actions.Comment = "The import stops:";
        await open.AddAsync(File("ledger.png"), File("other.png"), File("unused.png"));
        open.Images.RemoveCommand.Execute(open.Images.Rows[1]);
        open.Actions.Comment = open.Actions.Comment.Replace("![unused](unused.png)", "`![unused](unused.png)`", StringComparison.Ordinal);

        await Assert.That(open.Actions.Comment).StartsWith("The import stops:\n\n![ledger](ledger.png)");
        await Assert.That(open.Actions.Comment).DoesNotContain("other");
        await Assert.That(open.Images.Rows.Select(r => r.Line.Split(", ", 2)[1])).IsEquivalentTo(
            ["uploaded when you send", "not in the text, so not uploaded"], CollectionOrdering.Matching);
        await Assert.That(open.Images.CountText).IsEqualTo("Uploads 1 image");
        await Assert.That(open.Actions.PendingConsequence).EndsWith("1 image is uploaded to Azure DevOps first, for User Story 4101.");
        await Assert.That(open.Actions.PendingDetails).StartsWith(
            "POST https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/wit/attachments?fileName=ledger.png&api-version=7.1\nContent-Type: application/octet-stream\n(the image ledger.png, ");
        await Assert.That(open.Actions.PendingDetails).Contains("![ledger]((the address ledger.png gets when it is uploaded))");
        await Assert.That(open.Posts).IsEmpty();

        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(open.Posts.Select(p => p.Contains(Uploads, StringComparison.Ordinal) ? "image" : "text")).IsEquivalentTo(["image", "text"], CollectionOrdering.Matching);
        await Assert.That(open.LastBody).Contains($"![ledger]({Address}ledger.png)");
        await Assert.That(open.LastBody).Contains("`![unused](unused.png)`");
        await Assert.That(open.Fixtures.Handler.Unmapped).IsEmpty();
        await Assert.That(open.Test.ReadLog()).DoesNotContain("ledger");
    }

    [Test]
    public async Task Cancel_uploads_nothing_and_the_next_dialog_starts_without_images()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        await open.AddAsync(File("a.png"));
        open.Actions.CancelCommand.Execute(null);
        await Assert.That(await open.Running).IsEqualTo(ActionOutcome.Cancelled);
        await Assert.That(open.Posts).IsEmpty();

        open.Start();
        await Assert.That(open.Images.Rows).IsEmpty();
        await Assert.That(open.Actions.Comment).IsEmpty();
    }

    [Test]
    public async Task A_refused_upload_brings_the_dialog_back_and_Try_again_goes_on_with_the_rest()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        List<bool> refusedWrites = [];
        open.Actions.TrackWrite = (_, _) => ex => refusedWrites.Add(ex is not null);
        open.Actions.Comment = "Two:";
        await open.AddAsync(File("first.png"), File("not-allowed.png"));
        var typed = open.Actions.Comment;

        await open.ConfirmAndComeBackAsync();

        await Assert.That(open.Posts.Count).IsEqualTo(2);
        await Assert.That(open.Posts.All(p => p.Contains(Uploads, StringComparison.Ordinal))).IsTrue();
        await Assert.That(refusedWrites).IsEmpty();
        await Assert.That(open.Actions.Comment).IsEqualTo(typed);
        await Assert.That(open.Images.Failure!.Title).IsEqualTo("Not sent");
        await Assert.That(open.Images.Failure.Detail).StartsWith("not-allowed.png could not be uploaded, so the comment was not sent either. Your text and the images are still here. 1 image is in Azure DevOps already and is not uploaded again.");
        await Assert.That(open.Images.Rows.Select(r => r.HasFailed)).IsEquivalentTo([false, true], CollectionOrdering.Matching);
        await Assert.That(open.Images.Rows[1].Line).IsEqualTo("Not uploaded");
        await Assert.That(open.Actions.PendingConfirmText).IsEqualTo("Try again");
        await Assert.That(open.Actions.LastResult).IsNull();

        // Allowed now: only what is missing goes.
        open.Fixtures.Capture.MapUri = uri => uri.Replace("not-allowed.png", "allowed.png", StringComparison.Ordinal);
        open.Fixtures.Capture.MapBody = (uri, body) => uri.Contains(Uploads, StringComparison.Ordinal) ? body.Replace("allowed.png", "not-allowed.png", StringComparison.Ordinal) : body;
        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(open.Posts.Count(p => p.Contains("fileName=first.png", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(open.Posts.Count(p => p.Contains("/comments", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(open.LastBody).Contains($"![first]({Address}first.png)");
        await Assert.That(open.LastBody).Contains($"![not-allowed]({Address}not-allowed.png)");
    }

    [Test]
    public async Task A_text_refused_after_its_image_was_taken_is_sent_again_without_another_upload()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        open.Actions.Comment = "refuse this comment";
        await open.AddAsync(File("a.png"));

        await open.ConfirmAndComeBackAsync();

        await Assert.That(open.Images.Failure!.Detail).Contains("1 image is in Azure DevOps already and is not uploaded again.");
        await Assert.That(open.Images.Rows[0].Line).EndsWith("in Azure DevOps already");
        await Assert.That(open.Images.CountText).IsNull();

        open.Actions.Comment = open.Actions.Comment.Replace("refuse this comment", "Better", StringComparison.Ordinal);
        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.Posts.Count(p => p.Contains(Uploads, StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(open.LastBody).Contains($"![a]({Address}a.png)");
    }

    [Test]
    public async Task A_text_that_may_have_arrived_never_brings_the_dialog_back()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        await open.AddAsync(File("a.png"));
        open.Fixtures.Capture.NoAnswer = (method, uri) => method == "POST" && uri.Contains("/comments", StringComparison.Ordinal);

        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(open.Actions.Pending).IsNull();
        await Assert.That(open.Posts.Count).IsEqualTo(2);
    }

    [Test]
    public async Task An_upload_without_an_answer_says_so_and_the_text_is_not_sent()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        await open.AddAsync(File("a.png"));
        open.Fixtures.Capture.NoAnswer = (_, uri) => uri.Contains(Uploads, StringComparison.Ordinal);

        await open.ConfirmAndComeBackAsync();

        await Assert.That(open.Posts.Count).IsEqualTo(1);
        await Assert.That(open.Images.Failure!.Detail).StartsWith("There was no clear answer to the upload of a.png, so the comment was not sent either.");
        await Assert.That(open.Images.Failure.Detail).Contains("can leave a copy");
    }

    [Test]
    [Arguments("https://evil.example/_apis/wit/attachments/5a3c1e00-0000-4000-8000-000000004101?fileName=a.png")]
    [Arguments("https://dev.azure.com/other-org/_apis/wit/attachments/5a3c1e00-0000-4000-8000-000000004101?fileName=a.png")]
    [Arguments("")]
    public async Task An_answer_with_an_address_that_is_not_the_files_is_not_used_and_not_asked_for_again(string url)
    {
        await using var open = await Dialog.OnWorkItemAsync();
        open.Actions.Comment = "Text";
        await open.AddAsync(File("a.png"));
        open.Fixtures.Capture.MapBody = (uri, body) => uri.Contains(Uploads, StringComparison.Ordinal) ? $$"""{"url":"{{url}}"}""" : body;

        await open.ConfirmAndComeBackAsync();

        await Assert.That(open.Posts.Count).IsEqualTo(1);
        await Assert.That(open.Images.Problem).IsEqualTo("Remove a.png first.");
        await Assert.That(open.Actions.ConfirmCommand.CanExecute(null)).IsFalse();

        open.Images.RemoveCommand.Execute(open.Images.Rows[0]);
        await Assert.That(open.Images.Failure).IsNull();
        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.Posts.Count).IsEqualTo(2);
        await Assert.That(open.LastBody).DoesNotContain("a.png");
    }

    [Test]
    public async Task What_is_no_image_or_too_much_is_refused_in_words_and_the_text_stays()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        open.Actions.Comment = "Text";
        await open.AddAsync(
            new ImageFile("drawing.svg", () => Task.FromResult<byte[]?>("<svg/>"u8.ToArray())),
            new ImageFile("big.png", () => Task.FromResult<byte[]?>(null)),
            new ImageFile("gone.png", () => Task.FromException<byte[]?>(new IOException("D:/private/gone.png"))));

        await Assert.That(open.Images.Rows).IsEmpty();
        await Assert.That(open.Actions.Comment).IsEqualTo("Text");
        await Assert.That(open.Images.Refusal!.Split('\n').Length).IsEqualTo(3);
        await Assert.That(open.Images.Refusal).Contains("20 MB");
        await Assert.That(open.Images.Refusal).EndsWith("gone.png could not be read.");

        // Added at once, from two pastes: names of their own, and ten at most.
        await Task.WhenAll(open.AddAsync([.. Enumerable.Repeat(File(null), 6)]), open.AddAsync([.. Enumerable.Repeat(File(null), 6)]));
        await Assert.That(open.Images.Rows.Select(r => r.Name).Distinct().Count()).IsEqualTo(10);
        await Assert.That(open.Images.Refusal).Contains("10 images");
        await Assert.That(open.Images.CountText).IsEqualTo("Uploads 10 images");
    }

    [Test]
    public async Task While_an_image_is_read_nothing_can_be_sent()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        open.Actions.Comment = "Text";
        var reading = new TaskCompletionSource<byte[]?>();
        var adding = open.Images.AddAsync([new ImageFile("a.png", () => reading.Task)]);
        await Assert.That(open.Actions.ConfirmCommand.CanExecute(null)).IsFalse();
        reading.SetResult(SampleImages.Png(2, 2));
        await adding;
        await Assert.That(open.Actions.ConfirmCommand.CanExecute(null)).IsTrue();
    }

    [Test]
    public async Task The_preview_has_the_texts_own_images_and_asks_for_no_other()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        await open.AddAsync(File("a.png"));
        var preview = open.Images.Preview;

        await Assert.That(preview.Resolve("https://example.test/x.png", isImage: true)).IsNull();
        await Assert.That(preview.Resolve("a.png", isImage: false)).IsNull();
        await using var content = await preview.OpenAsync(new Uri(preview.Resolve("a.png", isImage: true)!), CancellationToken.None);
        await Assert.That(content.Length).IsEqualTo(open.Images.Rows[0].Image.Content.Length);
        await Assert.That(async () => await preview.OpenAsync(new Uri("https://dev.azure.com/fabrikam-sample/x.png"), CancellationToken.None)).Throws<NotSupportedException>();
        await Assert.That(open.Posts).IsEmpty();
    }

    // ---- A pull request: names in the address, and drafts ----

    [Test]
    public async Task On_a_pull_request_two_images_of_one_name_are_two_files_and_an_unclear_one_gets_another_name()
    {
        await using var open = await Dialog.OnPullRequestAsync();
        open.Actions.Comment = "Look";
        await open.AddAsync(File("a.png"));
        var shown = open.Actions.PendingDetails!.Split('\n')[0]["POST ".Length..];
        await Assert.That(shown).Matches("/pullRequests/4821/attachments/a-[0-9a-f]{12}\\.png\\?api-version=7\\.1$");
        open.Fixtures.Capture.NoAnswer = (_, uri) => uri.Contains("/attachments/", StringComparison.Ordinal);
        await open.ConfirmAndComeBackAsync();
        await Assert.That(open.Posts.Single()).IsEqualTo(shown);

        open.Fixtures.Capture.NoAnswer = null;
        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.Posts.Count).IsEqualTo(3);
        await Assert.That(open.Posts[1]).IsNotEqualTo(shown);
        await Assert.That(open.LastBody).Contains($"![a]({open.Posts[1].Split('?')[0].Replace("/Sample%20Project", string.Empty, StringComparison.Ordinal)})");
        await Assert.That(open.Drafts.All).IsEmpty();
        await Assert.That(open.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_draft_cannot_hold_images_and_says_so()
    {
        await using var open = await Dialog.OnPullRequestAsync();
        open.Actions.Comment = "Look";
        await open.AddAsync(File("a.png"));
        open.Actions.Drafting.Save();

        await Assert.That(open.Actions.PendingWarning).Contains("A draft cannot hold images yet");
        await Assert.That(open.Drafts.All).IsEmpty();

        open.Images.RemoveCommand.Execute(open.Images.Rows[0]);
        await Assert.That(open.Actions.PendingWarning ?? string.Empty).DoesNotContain("draft cannot");
        open.Actions.Drafting.Save();
        await Assert.That(open.Drafts.All.Single().Text.Trim()).IsEqualTo("Look");
    }

    [Test]
    public async Task A_refused_comment_with_images_comes_back_and_leaves_no_draft_but_an_unclear_one_does_with_the_address()
    {
        await using var open = await Dialog.OnPullRequestAsync();
        open.Actions.Comment = "Look";
        await open.AddAsync(File("a.png"));
        open.Fixtures.Capture.Status = (method, uri) => method == "POST" && uri.Contains("/threads", StringComparison.Ordinal) ? HttpStatusCode.BadRequest : null;
        await open.ConfirmAndComeBackAsync();
        await Assert.That(open.Drafts.All).IsEmpty();

        open.Fixtures.Capture.Status = null;
        open.Fixtures.Capture.NoAnswer = (method, uri) => method == "POST" && uri.Contains("/threads", StringComparison.Ordinal);
        await Assert.That(await open.ConfirmAsync()).IsNotEqualTo(ActionOutcome.Sent);
        await Assert.That(open.Actions.Pending).IsNull();
        var kept = open.Drafts.All.Single();
        await Assert.That(kept.Text).Contains("](https://dev.azure.com/fabrikam-sample/_apis/git/repositories/");
        await Assert.That(open.Posts.Count(p => p.Contains("/attachments/", StringComparison.Ordinal))).IsEqualTo(1);
    }

    private static bool IsThread(string method, string uri) => method == "POST" && uri.Contains("/threads", StringComparison.Ordinal);

    [Test]
    public async Task A_text_refused_again_after_its_images_were_removed_is_not_lost()
    {
        await using var open = await Dialog.OnPullRequestAsync();
        open.Actions.Comment = "Look";
        await open.AddAsync(File("a.png"));
        open.Fixtures.Capture.Status = (method, uri) => IsThread(method, uri) ? HttpStatusCode.BadRequest : null;
        await open.ConfirmAndComeBackAsync();
        open.Images.RemoveCommand.Execute(open.Images.Rows[0]);

        await open.ConfirmAndComeBackAsync();
        await Assert.That(open.Actions.Comment.Trim()).IsEqualTo("Look");
        await Assert.That(open.Images.Failure!.Detail).DoesNotContain("already");
        await Assert.That(open.Drafts.All).IsEmpty();

        // The answer that says nothing for certain: a draft, as for any comment.
        open.Fixtures.Capture.Status = null;
        open.Fixtures.Capture.NoAnswer = IsThread;
        await Assert.That(await open.ConfirmAsync()).IsNotEqualTo(ActionOutcome.Sent);
        await Assert.That(open.Drafts.All.Single().Text.Trim()).IsEqualTo("Look");
    }

    [Test]
    public async Task A_dialog_that_came_back_and_is_closed_leaves_a_draft_with_what_was_typed_last_and_says_what_is_not_in_it()
    {
        await using var open = await Dialog.OnPullRequestAsync();
        open.Actions.Comment = "Look";
        await open.AddAsync(File("a.png"), File("not-allowed.png"));
        open.Fixtures.Capture.Status = (_, uri) => uri.Contains("/not-allowed-", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        await open.ConfirmAndComeBackAsync();
        open.Actions.Comment = open.Actions.Comment.Replace("Look", "Look again", StringComparison.Ordinal);
        open.Actions.EscapeCommand.Execute(null);

        await Assert.That(await open.Running).IsEqualTo(ActionOutcome.Cancelled);
        var kept = open.Drafts.All.Single();
        await Assert.That(kept.Text).StartsWith("Look again\n\n![a](https://dev.azure.com/fabrikam-sample/_apis/git/repositories/");
        await Assert.That(kept.Text).DoesNotContain("not-allowed");
        await Assert.That(open.Actions.LastResult!.Message).IsEqualTo(
            "It was not sent. Your text is kept as a draft. not-allowed.png is not in it, as a draft cannot hold images yet: add it again.");
        await Assert.That(kept.Refusal).Contains("not-allowed.png is not in it");
    }

    [Test]
    public async Task A_dialog_closed_before_anything_failed_leaves_no_draft()
    {
        await using var open = await Dialog.OnPullRequestAsync();
        open.Actions.Comment = "Look";
        await open.AddAsync(File("a.png"));
        open.Actions.EscapeCommand.Execute(null);
        await open.Running;
        await Assert.That(open.Drafts.All).IsEmpty();
    }

    [Test]
    public async Task A_text_saved_as_a_draft_after_it_came_back_is_one_draft()
    {
        await using var open = await Dialog.OnPullRequestAsync();
        open.Actions.Comment = "Look";
        await open.AddAsync(File("a.png"));
        open.Fixtures.Capture.Status = (method, uri) => IsThread(method, uri) ? HttpStatusCode.BadRequest : null;
        await open.ConfirmAndComeBackAsync();
        open.Actions.Drafting.Save();
        await open.Running;
        await Assert.That(open.Drafts.All.Single().Text).Contains("![a](https://dev.azure.com/");
    }

    [Test]
    public async Task A_connection_that_changes_during_the_uploads_leaves_a_draft_with_the_addresses_known()
    {
        await using var open = await Dialog.OnPullRequestAsync();
        open.Actions.Comment = "Look";
        await open.AddAsync(File("a.png"), File("b.png"));
        open.Fixtures.Capture.MapBody = (uri, body) =>
        {
            if (uri.Contains("/attachments/a-", StringComparison.Ordinal))
            {
                open.Actions.ForgetUndo(); // what a change of connection, profile or project does
            }

            return body;
        };

        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Failed);

        await Assert.That(open.Posts.Count).IsEqualTo(1);
        var kept = open.Drafts.All.Single();
        await Assert.That(kept.Text).StartsWith("Look\n\n![a](https://dev.azure.com/");
        await Assert.That(kept.Text).DoesNotContain("![b]");
        await Assert.That(open.Actions.LastResult!.Message).StartsWith("The connection changed, so nothing more was sent. Your text is kept as a draft. b.png is not in it");
    }

    [Test]
    public async Task An_image_removed_comes_back_with_its_line()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        await open.AddAsync(File("a.png"));
        var typed = open.Actions.Comment;
        open.Images.RemoveCommand.Execute(open.Images.Rows[0]);
        await Assert.That(open.Images.Rows).IsEmpty();

        // Another of its name meanwhile is told apart from it.
        await open.AddAsync(File("a.png"));
        await Assert.That(open.Images.Rows.Single().Name).IsEqualTo("a-2.png");

        open.Actions.Comment = typed;
        await Assert.That(open.Images.Rows.Select(r => (r.Name, r.IsInText))).IsEquivalentTo([("a-2.png", false), ("a.png", true)], CollectionOrdering.Matching);
        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.LastBody).Contains($"![a]({Address}a.png)");
    }

    [Test]
    public async Task A_line_that_names_no_image_of_the_text_is_said_before_it_is_sent()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        open.Actions.Comment = "![a](other.png) `![b](code.png)` ![c](https://example.com/c.png)";
        await Assert.That(open.Actions.PendingConsequence).EndsWith("other.png is in the text but not among its images, so no picture shows there.");
        open.Actions.Comment = "Text";
        await Assert.That(open.Actions.PendingConsequence).DoesNotContain("not among");
    }

    [Test]
    public async Task An_image_never_takes_a_name_the_text_already_uses()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        open.Actions.Comment = "![old](image-1.png)";
        await open.AddAsync(File("image-1.png"));
        await Assert.That(open.Images.Rows.Single().Name).IsEqualTo("image-1-2.png");
        await Assert.That(await open.ConfirmAsync()).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(open.LastBody).Contains("![old](image-1.png)");
    }

    [Test]
    public async Task A_draft_waits_for_an_image_being_read_and_a_paste_counts_from_its_start()
    {
        await using var open = await Dialog.OnPullRequestAsync();
        open.Actions.Comment = "Look";
        var clipboard = new TaskCompletionSource<IReadOnlyList<ImageFile>>();
        var adding = open.Images.AddAsync(() => clipboard.Task);
        await Assert.That(open.Actions.ConfirmCommand.CanExecute(null)).IsFalse();
        open.Actions.Drafting.Save();
        await Assert.That(open.Drafts.All).IsEmpty();
        await Assert.That(open.Actions.PendingWarning).Contains("still being read");

        // Text was on it: nothing is added.
        clipboard.SetResult([]);
        await adding;
        await Assert.That(open.Actions.ConfirmCommand.CanExecute(null)).IsTrue();
        await Assert.That(open.Actions.PendingWarning ?? string.Empty).DoesNotContain("still being read");
    }

    [Test]
    [Arguments("One\n|", "One\n\n![a](a.png)")]
    [Arguments("One\n\n|", "One\n\n![a](a.png)")]
    [Arguments("One|\nTwo", "One\n\n![a](a.png)\n\nTwo")]
    [Arguments("One\n|\nTwo", "One\n\n![a](a.png)\n\nTwo")]
    [Arguments("|One", "![a](a.png)\n\nOne")]
    public async Task An_image_has_an_empty_line_between_it_and_any_text(string text, string expected)
    {
        await using var open = await Dialog.OnWorkItemAsync();
        open.Images.Box = new Box(open, text.IndexOf('|', StringComparison.Ordinal), null);
        open.Actions.Comment = text.Replace("|", string.Empty, StringComparison.Ordinal);
        await open.AddAsync(File("a.png"));
        await Assert.That(open.Actions.Comment).IsEqualTo(expected);
    }

    [Test]
    public async Task An_image_whose_line_does_not_fit_is_refused_and_the_text_stays()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        open.Actions.Comment = "Text";
        open.Images.Box = new Box(open, 4, "\n\n![a](a.png)".Length - 1);
        await open.AddAsync(File("a.png"));
        await Assert.That(open.Actions.Comment).IsEqualTo("Text");
        await Assert.That(open.Images.Rows).IsEmpty();
        await Assert.That(open.Images.Refusal).IsEqualTo("The text has no room left for a.png, so it was not added.");
        open.Images.Box = new Box(open, 4, "\n\n![a](a.png)".Length);
        await open.AddAsync(File("a.png"));
        await Assert.That(open.Images.Rows.Count).IsEqualTo(1);
    }

    [Test]
    public async Task An_image_the_app_will_not_show_says_so_when_it_is_added()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        var large = SampleImages.Png(4, 3, SampleImages.Chunk("IDAT", new byte[11 * 1024 * 1024]));
        await open.AddAsync(new ImageFile("large.png", () => Task.FromResult<byte[]?>(large)), File("a.png"));
        await Assert.That(open.Images.Rows[0].Line).IsEqualTo("11 MB, uploaded when you send. Over 10 MB, so this app shows only its name; the browser shows it.");
        await Assert.That(open.Images.Rows[1].Line).DoesNotContain("10 MB");
    }

    private sealed class Box(Dialog open, int caret, int? room) : ITextImageBox
    {
        public (string Text, int Caret) Now => (open.Actions.Comment, caret);

        public int? Room => room;

        public void Replace(int start, int length, string text) => open.Actions.Comment = open.Actions.Comment.Remove(start, length).Insert(start, text);
    }

    [Test]
    public async Task The_people_in_a_text_stand_where_they_did_once_addresses_are_in_it()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        await open.AddAsync(File("a.png"));
        await open.ConfirmAndComeBackIfAsync("refuse this comment");
        var text = "![a](a.png) @Robin Sample";
        var moved = open.Actions.Imaging.WithAddresses(new DraftText(text, [new DraftMention(12, Guid.Empty, "Robin Sample")]));

        await Assert.That(moved.Text.Substring(moved.Mentions[0].Start, "@Robin Sample".Length)).IsEqualTo("@Robin Sample");
    }

    [Test]
    public async Task Once_the_connection_changed_no_other_image_is_uploaded()
    {
        await using var open = await Dialog.OnWorkItemAsync();
        await open.AddAsync(File("a.png"), File("b.png"));
        var goesOn = true;
        open.Fixtures.Capture.MapBody = (uri, body) =>
        {
            goesOn = !uri.Contains(Uploads, StringComparison.Ordinal);
            return body;
        };

        await Assert.That(async () => await open.Images.UploadAsync(open.Actions.Comment, () => goesOn, 0, CancellationToken.None)).Throws<ActionFailedException>();
        await Assert.That(open.Posts.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Only_a_confirmed_send_reaches_an_upload()
    {
        // The clients' upload is called by the target alone, the target's by the list, the list's by the three sends.
        var app = AppFiles();
        await Assert.That(Callers(app, ".UploadAttachmentAsync(")).IsEquivalentTo(["ImageTarget.cs"]);
        await Assert.That(Callers(app, "_target.UploadAsync(")).IsEquivalentTo(["TextImages.cs"]);
        await Assert.That(Callers(app, ".UploadAsync(")).IsEquivalentTo(["TextImages.cs", "DialogImages.cs", "EditImages.cs", "EditWorkItemForm.cs", "WikiEditing.cs"]);
    }

    private static List<string> AppFiles() => [.. Directory.EnumerateFiles(Path.Combine(AppSources.Root(), "src", "DevOpsDeck.App"), "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Split(Path.DirectorySeparatorChar).Contains("obj"))];

    private static IEnumerable<string> Callers(IEnumerable<string> files, string call) => files
        .Where(f => System.IO.File.ReadLines(f).Any(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal) && l.Contains(call, StringComparison.Ordinal)))
        .Select(f => Path.GetFileName(f));

    private sealed class Dialog : IAsyncDisposable
    {
        private readonly Func<ActionRequest> _request;
        private readonly IDisposable _page;

        private Dialog(DefaultFixtures fixtures, TestServices test, IDisposable page, Func<ActionRequest> request)
        {
            (Fixtures, Test, _page, _request) = (fixtures, test, page, request);
            Start();
        }

        public DefaultFixtures Fixtures { get; }

        public TestServices Test { get; }

        public Task<ActionOutcome> Running { get; private set; } = null!;

        public ActionPipeline Actions => Test.Services.Actions;

        public TextImages Images => Actions.Imaging.Images!;

        public ConnectionDrafts Drafts => Test.Services.CommentDrafts.For(Fixtures.Connection.CacheKey);

        /// <summary>What was sent that writes: a batch read is a POST too.</summary>
        public IReadOnlyList<string> Posts => [.. Fixtures.Capture.Sent
            .Where(s => s.Method == "POST" && !s.Uri.Contains("workitemsbatch", StringComparison.Ordinal)).Select(s => s.Uri)];

        public string LastBody => System.Text.Json.Nodes.JsonNode.Parse(Fixtures.Bodies.Last(b => b.Method == "POST" && b.Body.StartsWith('{')).Body)!
            is var body && body["text"] is { } text ? text.GetValue<string>() : body["comments"]![0]!["content"]!.GetValue<string>();

        public static async Task<Dialog> OnWorkItemAsync()
        {
            var fixtures = new DefaultFixtures(withApprovals: false);
            var test = fixtures.Services();
            var tab = new WorkItemItemTab(4101, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            var item = tab.Detail.Selected!.Snapshot!;
            return new Dialog(fixtures, test, tab, () => AddWorkItemComment.Create(fixtures.Connection, item, null));
        }

        public static async Task<Dialog> OnPullRequestAsync()
        {
            var fixtures = new DefaultFixtures();
            var test = fixtures.Services();
            var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
            await panel.WhenLoadedAsync();
            var row = panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            await panel.Detail.AllLoaded;
            return new Dialog(fixtures, test, panel, () =>
                AddPullRequestComment.Create(fixtures.Connection, row.Snapshot!, null).WithDraft(panel.Detail.Comments.Drafts.ForNewComment(row.Snapshot!)));
        }

        public void Start() => Running = Actions.RunAsync(_request());

        public Task AddAsync(params ImageFile[] files) => Images.AddAsync(files);

        public async Task<ActionOutcome> ConfirmAsync()
        {
            Actions.ConfirmCommand.Execute(null);
            return await Running;
        }

        public async Task ConfirmAndComeBackAsync()
        {
            Actions.ConfirmCommand.Execute(null);
            await Wait.UntilAsync(() => Running.IsCompleted || (Actions.Pending is not null && Images.Failure is not null), "the dialog opens again");
            if (Running.IsCompleted)
            {
                throw new InvalidOperationException($"It ended instead: {Actions.LastResult?.Message}");
            }
        }

        public async Task ConfirmAndComeBackIfAsync(string text)
        {
            Actions.Comment = $"{text}\n\n{Actions.Comment}";
            await ConfirmAndComeBackAsync();
        }

        public async ValueTask DisposeAsync()
        {
            Actions.CancelCommand.Execute(null);
            await Running;
            _page.Dispose();
            Test.Dispose();
            Fixtures.Dispose();
        }
    }
}
