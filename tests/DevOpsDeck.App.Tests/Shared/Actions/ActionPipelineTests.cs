using System.Net;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.Actions;

public class ActionPipelineTests
{
    [Test]
    public async Task Confirm_sends_reports_success_and_refreshes()
    {
        var pipeline = new ActionPipeline();
        var sent = 0;
        var refreshed = 0;
        var action = Action(() => sent++) with { Refresh = () => refreshed++ };

        var running = pipeline.RunAsync(action);

        await Assert.That(pipeline.Pending).IsEqualTo(action);
        await Assert.That(pipeline.ConfirmCommand.CanExecute(null)).IsTrue();
        await Assert.That(sent).IsEqualTo(0);
        pipeline.Confirm();
        var outcome = await running;

        await Assert.That(outcome).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(sent).IsEqualTo(1);
        await Assert.That(refreshed).IsEqualTo(1);
        await Assert.That(pipeline.Pending).IsNull();
        await Assert.That(pipeline.LastResult).IsEqualTo(new ActionResult(true, "Sent it."));
        await Assert.That(pipeline.ResultSucceeded).IsTrue();
    }

    [Test]
    public async Task A_caller_can_wait_for_the_dialog_and_for_the_end_of_an_action_it_did_not_await()
    {
        var pipeline = new ActionPipeline();
        var asked = pipeline.WhenConfirmingAsync();
        await Assert.That(asked.IsCompleted).IsFalse();

        var action = Action(() => { });
        _ = pipeline.RunAsync(action);

        await Assert.That(await asked).IsEqualTo(action);
        await Assert.That(await pipeline.WhenConfirmingAsync()).IsEqualTo(action);
        pipeline.Cancel();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Cancelled);
        await Assert.That(pipeline.WhenConfirmingAsync().IsCompleted).IsFalse();
    }

    [Test]
    public async Task What_must_not_cut_an_action_short_waits_for_the_dialog_and_the_sending()
    {
        var pipeline = new ActionPipeline();
        await Assert.That(pipeline.WhenFreeAsync().IsCompleted).IsTrue();
        var sending = new TaskCompletionSource();
        var running = pipeline.RunAsync(Action(() => { }) with { Send = _ => sending.Task });
        var free = pipeline.WhenFreeAsync();

        pipeline.Confirm();
        await Assert.That(free.IsCompleted).IsFalse();
        sending.SetResult();
        await running;

        await Wait.UntilAsync(() => free.IsCompleted, "the end of the wait");
        await Assert.That(pipeline.IsBusy).IsFalse();
    }

    [Test]
    public async Task Cancel_sends_nothing_and_refreshes_nothing()
    {
        var pipeline = new ActionPipeline();
        var sent = 0;
        var refreshed = 0;

        var running = pipeline.RunAsync(Action(() => sent++) with { Refresh = () => refreshed++ });
        pipeline.Cancel();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Cancelled);
        await Assert.That(sent).IsEqualTo(0);
        await Assert.That(refreshed).IsEqualTo(0);
        await Assert.That(pipeline.Pending).IsNull();
        await Assert.That(pipeline.LastResult).IsNull();
        await Assert.That(pipeline.ConfirmCommand.CanExecute(null)).IsFalse();
    }

    [Test]
    public async Task Cancelling_the_token_while_asking_counts_as_cancel()
    {
        var pipeline = new ActionPipeline();
        using var cancellation = new CancellationTokenSource();
        var sent = 0;

        var running = pipeline.RunAsync(Action(() => sent++), cancellation.Token);
        await cancellation.CancelAsync();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Cancelled);
        await Assert.That(sent).IsEqualTo(0);
    }

    [Test]
    public async Task An_Azure_DevOps_error_is_reported_with_its_safe_message_and_nothing_is_refreshed()
    {
        var pipeline = new ActionPipeline();
        var refreshed = 0;
        var action = Action(() => throw new AdoApiException(AdoErrorKind.Forbidden, "Azure DevOps refused: the token lacks Code (read and write).", HttpStatusCode.Forbidden))
            with
        { Refresh = () => refreshed++ };

        var running = pipeline.RunAsync(action);
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult).IsEqualTo(new ActionResult(false, "Azure DevOps refused: the token lacks Code (read and write)."));
        await Assert.That(pipeline.ResultFailed).IsTrue();
        await Assert.That(refreshed).IsEqualTo(0);
        await Assert.That(pipeline.IsBusy).IsFalse();
    }

    [Test]
    public async Task Any_other_exception_is_reported_without_its_message()
    {
        var pipeline = new ActionPipeline();
        var action = Action(() => throw new InvalidOperationException("secret detail"));

        var running = pipeline.RunAsync(action);
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("It failed unexpectedly (InvalidOperationException).");
    }

    [Test]
    public async Task An_action_that_needs_no_confirmation_runs_at_once()
    {
        var pipeline = new ActionPipeline();
        var sent = 0;

        var outcome = await pipeline.RunAsync(ActionRequest.Copy("the id", "4821", "Copied 4821", _ => { sent++; return Task.FromResult(true); }));

        await Assert.That(outcome).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(sent).IsEqualTo(1);
    }

    [Test]
    public async Task A_second_action_while_one_is_asking_is_refused()
    {
        var pipeline = new ActionPipeline();
        var first = pipeline.RunAsync(Action(() => { }));

        var second = await pipeline.RunAsync(Action(() => { }));
        pipeline.Cancel();

        await Assert.That(second).IsEqualTo(ActionOutcome.Busy);
        await Assert.That(await first).IsEqualTo(ActionOutcome.Cancelled);
    }

    [Test]
    public async Task A_failure_before_the_action_is_reported_and_can_be_dismissed()
    {
        var pipeline = new ActionPipeline();

        pipeline.ReportFailure("Could not read who you are.");

        await Assert.That(pipeline.ResultFailed).IsTrue();
        pipeline.DismissResult();
        await Assert.That(pipeline.HasResult).IsFalse();
    }

    private static ActionRequest Action(Action send) => new(
        "Do it?",
        "It happens.",
        "PUT https://dev.azure.com/sample-org/x\n{}",
        "Do it",
        _ =>
        {
            send();
            return Task.CompletedTask;
        })
    {
        SuccessMessage = "Sent it.",
    };
}
