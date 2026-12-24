using System.Net;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.Actions;

/// <summary>
/// The two-phase action shape (<see cref="ActionForm"/>) through the pipeline, with an invented form: Confirm only after a
/// dry run of exactly the request shown, a change after it disables Confirm again, a refused dry run sends nothing, a form
/// that is not ready refuses to send whoever calls it, the name to type (exact, case counts, ends trimmed), and a form
/// without a dry run.
/// </summary>
public class ActionFormTests
{
    [Test]
    public async Task Confirm_enables_only_after_a_dry_run_of_the_request_shown_and_a_change_disables_it_again()
    {
        var pipeline = new ActionPipeline();
        var form = new SampleForm();
        var running = pipeline.RunAsync(ActionRequest.ForForm("Send it?", "Sends it.", form, "Send"));

        await Assert.That(pipeline.PendingForm).IsEqualTo(form);
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(pipeline.PendingReadyText).IsEqualTo("Check (dry run) first: Confirm enables once Azure DevOps accepts exactly these choices.");
        await Assert.That(pipeline.PendingDetails).IsEqualTo("POST https://dev.azure.com/sample-org/x\n{\"value\":\"a\"}");
        await Assert.That(pipeline.PendingSubject).IsEqualTo("sample");

        await CheckAsync(form);
        await Assert.That(form.State).IsEqualTo(DryRunState.Passed);
        await Assert.That(form.DryRuns).IsEquivalentTo(["{\"value\":\"a\"}"]);
        await Assert.That(pipeline.CanConfirm).IsTrue();
        await Assert.That(pipeline.PendingReadyText).IsNull();

        // A change after the dry run: Confirm off, the dialog says why; changing it back does not count either.
        form.Value = "b";
        await Assert.That(form.State).IsEqualTo(DryRunState.Changed);
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(pipeline.PendingReadyText).IsEqualTo("The choices changed since the dry run: check again before Confirm enables.");
        await Assert.That(pipeline.PendingDetails!).Contains("\"b\"");

        await CheckAsync(form);
        await Assert.That(pipeline.CanConfirm).IsTrue();
        pipeline.Confirm();
        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(form.Sent).IsEquivalentTo(["{\"value\":\"b\"}"]);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Sent b.");
    }

    [Test]
    public async Task A_form_that_asks_again_opens_as_it_was_left_and_sends_nothing_by_itself()
    {
        var pipeline = new ActionPipeline();
        var form = new AskingForm();
        var refreshed = 0;
        var running = pipeline.RunAsync(ActionRequest.ForForm("Send it?", "Sends it.", form, "Send") with { Refresh = () => refreshed++ });
        for (var i = 1; i <= 2; i++)
        {
            pipeline.Confirm();
            await Wait.UntilAsync(() => pipeline.PendingForm == form && form.Tries == i, "the dialog again");
            await Assert.That(running.IsCompleted).IsFalse();
        }

        // Its own way on, or Cancel: the send that worked ends it.
        form.MaySend = true;
        pipeline.Confirm();
        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That((form.Tries, pipeline.Pending, pipeline.LastResult!.Succeeded)).IsEqualTo((3, null, true));
    }

    private sealed class AskingForm : ActionForm
    {
        public int Tries { get; private set; }

        public bool MaySend { get; set; }

        public override IReadOnlyList<WriteRequest> Requests => [];

        public override string Subject => "sample";

        protected override Task SendCoreAsync(CancellationToken cancellationToken)
        {
            Tries++;
            AsksAgain = !MaySend;
            return MaySend ? Task.CompletedTask : throw new ActionNotSentException("Nothing was sent yet.");
        }
    }

    [Test]
    public async Task A_refused_dry_run_sends_nothing_and_a_form_that_is_not_ready_refuses_to_send()
    {
        var pipeline = new ActionPipeline();
        var form = new SampleForm { Refuse = true };
        var running = pipeline.RunAsync(ActionRequest.ForForm("Send it?", "Sends it.", form, "Send"));

        await CheckAsync(form);
        await Assert.That(form.State).IsEqualTo(DryRunState.Refused);
        await Assert.That(form.CheckMessage!).StartsWith("Azure DevOps refused the dry run; nothing else was sent. ");
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(pipeline.ConfirmCommand.CanExecute(null)).IsFalse();

        // Whoever calls Send, nothing goes out.
        var refused = await Assert.ThrowsAsync<ActionFailedException>(() => form.SendAsync(CancellationToken.None));
        await Assert.That(refused!.Message).StartsWith("Nothing was sent: Azure DevOps refused the dry run");
        await Assert.That(form.Sent).IsEmpty();

        // Another choice resets it to not checked.
        form.Value = "c";
        await Assert.That(form.State).IsEqualTo(DryRunState.NotChecked);
        pipeline.Cancel();
        await Assert.That(await running).IsEqualTo(ActionOutcome.Cancelled);
        await Assert.That(form.Sent).IsEmpty();
    }

    [Test]
    public async Task A_problem_disables_the_check_and_the_name_must_be_typed_exactly()
    {
        var pipeline = new ActionPipeline();
        var form = new SampleForm { DryRun = false, Name = "Prod" };
        var running = pipeline.RunAsync(ActionRequest.ForForm("Send it?", "Sends it.", form, "Send"));

        await Assert.That(form.HasDryRun).IsFalse();
        await Assert.That(pipeline.PendingRequiredName).IsEqualTo("Prod");
        await Assert.That(pipeline.TypedNameLabel).IsEqualTo("Type Prod to confirm");
        await Assert.That(pipeline.PendingReadyText).IsEqualTo("Type the environment's name, Prod, exactly to enable Confirm.");
        await Assert.That(pipeline.CanConfirm).IsFalse();

        foreach (var wrong in new[] { "prod", "PROD", "Pro", "Prod.", "P rod" })
        {
            pipeline.TypedName = wrong;
            await Assert.That(pipeline.CanConfirm).IsFalse();
        }

        pipeline.TypedName = "  Prod ";
        await Assert.That(pipeline.CanConfirm).IsTrue();

        form.Value = "";
        await Assert.That(form.Problem).IsEqualTo("Type a value.");
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(pipeline.PendingReadyText).IsEqualTo("Type a value.");

        form.Value = "d";
        pipeline.Confirm();
        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(form.Sent).IsEquivalentTo(["{\"value\":\"d\"}"]);
    }

    [Test]
    public async Task The_typed_name_rule_is_ordinal_with_the_ends_trimmed()
    {
        await Assert.That(ActionPipeline.IsTypedName("Prod", "Prod")).IsTrue();
        await Assert.That(ActionPipeline.IsTypedName("\tProd\n", "Prod")).IsTrue();
        await Assert.That(ActionPipeline.IsTypedName("prod", "Prod")).IsFalse();
        await Assert.That(ActionPipeline.IsTypedName(null, "Prod")).IsFalse();
        await Assert.That(ActionPipeline.IsTypedName("", "Prod")).IsFalse();
    }

    [Test]
    public async Task A_new_dialog_starts_with_nothing_typed()
    {
        var pipeline = new ActionPipeline();
        var first = pipeline.RunAsync(ActionRequest.ForForm("Send it?", "Sends it.", new SampleForm { DryRun = false, Name = "Prod" }, "Send"));
        pipeline.TypedName = "Prod";
        pipeline.Cancel();
        await first;

        var second = pipeline.RunAsync(ActionRequest.ForForm("Send it?", "Sends it.", new SampleForm { DryRun = false, Name = "Prod" }, "Send"));
        await Assert.That(pipeline.TypedName).IsEqualTo(string.Empty);
        await Assert.That(pipeline.CanConfirm).IsFalse();
        pipeline.Cancel();
        await second;
    }

    private static async Task CheckAsync(ActionForm form)
    {
        await Assert.That(form.CheckCommand.CanExecute(null)).IsTrue();
        form.CheckCommand.Execute(null);
        await form.WhenCheckedAsync();
    }

    [Test]
    [Arguments(HttpStatusCode.BadRequest, false)]
    [Arguments(HttpStatusCode.RequestTimeout, true)]
    [Arguments(HttpStatusCode.InternalServerError, true)]
    [Arguments(HttpStatusCode.ServiceUnavailable, true)]
    public async Task A_server_error_or_a_timeout_on_the_check_is_no_refusal(HttpStatusCode status, bool isNoAnswer)
    {
        var pipeline = new ActionPipeline();
        var form = new SampleForm { Refuse = true, RefusedWith = status };
        var running = pipeline.RunAsync(ActionRequest.ForForm("Send it?", "Sends it.", form, "Send"));
        await CheckAsync(form);

        await Assert.That(form.CheckMessage!.Contains("did not answer", StringComparison.Ordinal)).IsEqualTo(isNoAnswer);
        await Assert.That(form.CheckMessage).Contains($"HTTP {(int)status}");
        await Assert.That(pipeline.CanConfirm).IsFalse();
        pipeline.CancelCommand.Execute(null);
        await running;
    }

    internal sealed class SampleForm : ActionForm
    {
        public bool Refuse { get; init; }

        public HttpStatusCode RefusedWith { get; init; } = HttpStatusCode.BadRequest;

        public bool DryRun { get; init; } = true;

        public string? Name { get; init; }

        public List<string> DryRuns { get; } = [];

        public List<string> Sent { get; } = [];

        public string Value
        {
            get;
            set
            {
                field = value;
                ChoicesChanged();
            }
        } = "a";

        private string Body => $"{{\"value\":\"{Value}\"}}";

        public override IReadOnlyList<WriteRequest> Requests =>
            [new WriteRequest("POST", new Uri("https://dev.azure.com/sample-org/x"), Body)];

        public override string Subject => "sample";

        public override string? DryRunText => DryRun ? "Check (dry run)" : null;

        public override string? RequiredName => Name;

        public override string? Problem => Value.Length == 0 ? "Type a value." : null;

        protected override Task DryRunAsync(CancellationToken cancellationToken)
        {
            DryRuns.Add(Body);
            return Refuse
                ? throw new AdoApiException(AdoErrorKind.Unexpected, $"Azure DevOps answered with HTTP {(int)RefusedWith}.", RefusedWith)
                : Task.CompletedTask;
        }

        protected override Task SendCoreAsync(CancellationToken cancellationToken)
        {
            Sent.Add(Body);
            SuccessMessage = $"Sent {Value}.";
            return Task.CompletedTask;
        }
    }
}
