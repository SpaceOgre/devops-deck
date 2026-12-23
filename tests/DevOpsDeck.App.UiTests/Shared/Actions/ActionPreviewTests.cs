using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Actions;

/// <summary>
/// Write and Preview in a message dialog (a reply, a new comment): the pipeline's state, which holds no Avalonia type,
/// and the dialog's keys in a real (headless) visual tree.
/// </summary>
public class ActionPreviewTests
{
    private static readonly Uri _uri = new("https://dev.azure.com/sample-org/Sample%20Project/_apis/git/repositories/r/pullRequests/1/threads/1/comments?api-version=7.1");

    private static ActionRequest Message(List<string> sent) => ActionRequest.ForWriteWithMessage(
        "Reply?",
        "Adds your reply.",
        text => new WriteRequest("POST", _uri, $$"""{"content":"{{text}}"}"""),
        "orders-api · Add retry budget",
        "Reply",
        "Reply (Ctrl+Enter sends)",
        "Write your reply",
        (text, _) =>
        {
            sent.Add(text);
            return Task.CompletedTask;
        });

    [Test]
    public async Task A_message_dialog_opens_in_write_and_toggles_to_preview()
    {
        var pipeline = new ActionPipeline();
        var sent = new List<string>();
        var running = pipeline.RunAsync(Message(sent));

        await Assert.That(pipeline.CanPreview).IsTrue();
        await Assert.That(pipeline.IsPreviewing).IsFalse();
        await Assert.That(pipeline.IsPreviewEmpty).IsTrue();
        await Assert.That(pipeline.PreviewMarkdown).IsEqualTo(string.Empty);

        pipeline.Comment = "**Done**";
        await Assert.That(pipeline.PreviewMarkdown).IsEqualTo(string.Empty);
        pipeline.TogglePreview();
        await Assert.That(pipeline.IsPreviewing).IsTrue();
        await Assert.That(pipeline.IsPreviewEmpty).IsFalse();
        await Assert.That(pipeline.PreviewMarkdown).IsEqualTo("**Done**");

        // Confirm sends from the preview as from the box.
        await Assert.That(pipeline.CanConfirm).IsTrue();
        pipeline.Confirm();
        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(sent).IsEquivalentTo(["**Done**"]);
        await Assert.That(pipeline.IsPreviewing).IsFalse();
    }

    [Test]
    public async Task The_next_dialog_starts_in_write_and_a_comment_or_plain_dialog_has_no_preview()
    {
        var pipeline = new ActionPipeline();
        var first = pipeline.RunAsync(Message([]));
        pipeline.TogglePreview();
        pipeline.Cancel();
        await first;

        var second = pipeline.RunAsync(Message([]));
        await Assert.That(pipeline.IsPreviewing).IsFalse();
        pipeline.Cancel();
        await second;

        var commented = ActionRequest.ForWriteWithComment(
            "Approve?", "It starts.", c => new WriteRequest("PATCH", _uri, "[]"), "subject", "Approve", "Comment", "Why", (_, _) => Task.CompletedTask);
        var third = pipeline.RunAsync(commented);
        await Assert.That(pipeline.CanPreview).IsFalse();
        await Assert.That(pipeline.TogglePreviewCommand.CanExecute(null)).IsFalse();
        pipeline.IsPreviewing = true;
        await Assert.That(pipeline.IsPreviewing).IsFalse();
        pipeline.Cancel();
        await third;
    }

    [Test]
    public async Task Ctrl_shift_p_switches_and_ctrl_enter_sends_from_the_preview()
    {
        var pipeline = new ActionPipeline();
        var sent = new List<string>();
        var (previewing, previewShown, emptyLine, back) = await HeadlessApp.RunAsync(async () =>
        {
            var running = pipeline.RunAsync(Message(sent));
            var window = new Window { Width = 1000, Height = 800, Content = new ActionOverlay { DataContext = pipeline } };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single();
            var box = dialog.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == ConfirmDialog.CommentPart);
            box.Focus();
            Dispatcher.UIThread.RunJobs();

            window.KeyPress(Key.P, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.P, "P");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var nothing = window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Nothing to preview." && t.IsEffectivelyVisible);
            var isPreviewing = pipeline.IsPreviewing;
            var shown = !box.IsEffectivelyVisible;

            window.KeyPress(Key.P, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.P, "P");
            Dispatcher.UIThread.RunJobs();
            var backToWrite = !pipeline.IsPreviewing && box.IsEffectivelyVisible;

            pipeline.Comment = "Thanks";
            window.KeyPress(Key.P, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.P, "P");
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            Dispatcher.UIThread.RunJobs();
            await running;
            window.Close();
            return (isPreviewing, shown, nothing, backToWrite);
        });

        await Assert.That(previewing).IsTrue();
        await Assert.That(previewShown).IsTrue();
        await Assert.That(emptyLine).IsTrue();
        await Assert.That(back).IsTrue();
        await Assert.That(sent).IsEquivalentTo(["Thanks"]);
    }
}
