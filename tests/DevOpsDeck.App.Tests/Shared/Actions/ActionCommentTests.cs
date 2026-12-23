using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Tests.Shared.Actions;

/// <summary>The optional comment typed in the confirm dialog: the shown request follows it, and the send receives it.</summary>
public class ActionCommentTests
{
    private static readonly Uri _uri = new("https://dev.azure.com/sample-org/Sample%20Project/_apis/pipelines/approvals?api-version=7.1");

    private static ActionRequest Commented(List<string> sent) => ActionRequest.ForWriteWithComment(
        "Approve the deployment?",
        "Deploy to Prod starts.",
        comment => new WriteRequest("PATCH", _uri, comment.Length == 0 ? """[{"status":"approved"}]""" : $$"""[{"status":"approved","comment":"{{comment}}"}]"""),
        "web Deploy · release-1",
        "Approve",
        "Comment (optional)",
        "Why, for the other approvers",
        (comment, _) =>
        {
            sent.Add(comment);
            return Task.CompletedTask;
        });

    [Test]
    public async Task The_shown_request_follows_the_comment_and_the_send_receives_it()
    {
        var pipeline = new ActionPipeline();
        var sent = new List<string>();
        var running = pipeline.RunAsync(Commented(sent));

        await Assert.That(pipeline.HasComment).IsTrue();
        await Assert.That(pipeline.Comment).IsEqualTo(string.Empty);
        await Assert.That(pipeline.Pending!.Comment!.Label).IsEqualTo("Comment (optional)");
        await Assert.That(pipeline.PendingDetails).IsEqualTo($"PATCH {_uri.AbsoluteUri}\n[{{\"status\":\"approved\"}}]");
        await Assert.That(pipeline.PendingSubject).IsEqualTo("web Deploy · release-1");

        var changed = new List<string?>();
        pipeline.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        pipeline.Comment = "Release notes checked";

        await Assert.That(changed).Contains(nameof(ActionPipeline.PendingDetails));
        await Assert.That(pipeline.PendingDetails).Contains("\"comment\":\"Release notes checked\"");
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(sent).IsEquivalentTo(["Release notes checked"]);
    }

    [Test]
    public async Task A_new_dialog_starts_with_an_empty_comment_and_an_action_without_one_has_no_field()
    {
        var pipeline = new ActionPipeline();
        var sent = new List<string>();
        var first = pipeline.RunAsync(Commented(sent));
        pipeline.Comment = "typed, then cancelled";
        pipeline.Cancel();
        await Assert.That(await first).IsEqualTo(ActionOutcome.Cancelled);
        await Assert.That(sent).IsEmpty();

        var second = pipeline.RunAsync(Commented(sent));
        await Assert.That(pipeline.Comment).IsEqualTo(string.Empty);
        pipeline.Confirm();
        await second;
        await Assert.That(sent).IsEquivalentTo([string.Empty]);

        var plain = ActionRequest.ForWrite("Do it?", "It happens.", new WriteRequest("PUT", _uri, "{}"), "subject", "Do", _ => Task.CompletedTask);
        var third = pipeline.RunAsync(plain);
        await Assert.That(pipeline.HasComment).IsFalse();
        await Assert.That(pipeline.PendingDetails).IsEqualTo(plain.Details);
        pipeline.Cancel();
        await third;
    }
}
