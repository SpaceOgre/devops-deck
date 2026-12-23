using DevOpsDeck.App.Shared.Actions;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Shared.Actions;

public class BoundActionsTests
{
    private static readonly ActionDescriptor _approve = new("approve", "Sample: approve", "Approve", "A");
    private static readonly ActionDescriptor _open = new("open", "Sample: open", "Open", "O");

    [Test]
    public async Task Without_a_subject_every_action_is_off_without_a_reason_and_starts_nothing()
    {
        var pipeline = new ActionPipeline();
        var actions = new BoundActions<Subject>(pipeline, () => null);
        var created = 0;
        var approve = actions.Add(_approve, _ => ActionAvailability.Unavailable("Not now."), _ => { created++; return Request(); });
        var open = actions.Add(_open, null, _ => { created++; return Request(); });

        await Assert.That(approve.Availability).IsNull();
        await Assert.That(approve.CanRun).IsFalse();
        await Assert.That(approve.UnavailableReason).IsNull();
        await Assert.That(open.CanRun).IsFalse();
        await Assert.That(open.Command.CanExecute(null)).IsFalse();
        await Assert.That(actions.Start("open")).IsFalse();
        await Assert.That(created).IsEqualTo(0);
        await Assert.That(pipeline.Pending).IsNull();
    }

    [Test]
    public async Task The_check_decides_on_the_current_subject_and_gives_the_reason()
    {
        var subject = new Subject(Mine: true);
        var actions = new BoundActions<Subject>(new ActionPipeline(), () => subject);
        var approve = actions.Add(_approve, s => s.Mine ? ActionAvailability.Unavailable("It is yours.") : ActionAvailability.Available, _ => Request());
        var open = actions.Add(_open, null, _ => Request());

        await Assert.That(approve.CanRun).IsFalse();
        await Assert.That(approve.UnavailableReason).IsEqualTo("It is yours.");
        await Assert.That(approve.Command.CanExecute(null)).IsFalse();
        await Assert.That(open.CanRun).IsTrue();
        await Assert.That(open.UnavailableReason).IsNull();

        subject = new Subject(Mine: false);

        await Assert.That(approve.CanRun).IsTrue();
        await Assert.That(approve.UnavailableReason).IsNull();
        await Assert.That(approve.Command.CanExecute(null)).IsTrue();
        await Assert.That(actions.All).IsEquivalentTo([approve, open], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Start_runs_the_named_action_through_the_pipeline_on_the_current_subject()
    {
        var pipeline = new ActionPipeline();
        var subject = new Subject(Mine: false);
        Subject? createdFor = null;
        var request = Request();
        var actions = new BoundActions<Subject>(pipeline, () => subject);
        _ = actions.Add(_open, null, _ => Request());
        _ = actions.Add(_approve, _ => ActionAvailability.Available, s => { createdFor = s; return request; });

        await Assert.That(actions.Start("APPROVE")).IsTrue();

        // The pipeline gets the action as created, named by its descriptor (what the log names it by).
        await Assert.That(await pipeline.WhenConfirmingAsync()).IsEqualTo(request with { Name = _approve.Name });
        await Assert.That(createdFor).IsEqualTo(subject);
        pipeline.Cancel();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Cancelled);
        await Assert.That(actions.Start("unknown")).IsFalse();
    }

    [Test]
    public async Task Start_refuses_an_action_that_does_not_apply_and_sends_nothing()
    {
        var pipeline = new ActionPipeline();
        var created = 0;
        var actions = new BoundActions<Subject>(pipeline, () => new Subject(Mine: true));
        _ = actions.Add(_approve, _ => ActionAvailability.Unavailable("It is yours."), _ => { created++; return Request(); });

        await Assert.That(actions.Start("approve")).IsFalse();
        await Assert.That(created).IsEqualTo(0);
        await Assert.That(pipeline.Pending).IsNull();
    }

    [Test]
    public async Task An_async_create_that_gives_null_sends_nothing()
    {
        var pipeline = new ActionPipeline();
        var actions = new BoundActions<Subject>(pipeline, () => new Subject(Mine: false));
        var approve = actions.Add(_approve, null, async _ =>
        {
            await Task.Yield();
            return (ActionRequest?)null;
        });

        await approve.Command.ExecuteAsync(null);

        await Assert.That(pipeline.Pending).IsNull();
        await Assert.That(pipeline.LastResult).IsNull();
    }

    [Test]
    public async Task The_command_checks_again_when_it_runs()
    {
        var pipeline = new ActionPipeline();
        var mine = false;
        var created = 0;
        var actions = new BoundActions<Subject>(pipeline, () => new Subject(mine));
        var approve = actions.Add(_approve, s => s.Mine ? ActionAvailability.Unavailable("It is yours.") : ActionAvailability.Available, _ => { created++; return Request(); });

        mine = true;
        await approve.Command.ExecuteAsync(null);

        await Assert.That(created).IsEqualTo(0);
        await Assert.That(pipeline.Pending).IsNull();
    }

    [Test]
    public async Task Refresh_tells_the_bindings_and_the_command_that_what_applies_may_have_changed()
    {
        var actions = new BoundActions<Subject>(new ActionPipeline(), () => new Subject(Mine: false));
        var approve = actions.Add(_approve, null, _ => Request());
        var changed = new List<string>();
        var canExecuteChanged = 0;
        approve.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? string.Empty);
        approve.Command.CanExecuteChanged += (_, _) => canExecuteChanged++;

        actions.Refresh();

        await Assert.That(changed).IsEquivalentTo(
            [nameof(BoundAction.Availability), nameof(BoundAction.CanRun), nameof(BoundAction.UnavailableReason)]);
        await Assert.That(canExecuteChanged).IsEqualTo(1);
        await Assert.That(approve.Action).IsEqualTo(_approve);
    }

    [Test]
    public async Task A_confirmed_descriptor_may_build_a_local_request_that_runs_at_once()
    {
        var pipeline = new ActionPipeline();
        var opened = 0;
        var actions = new BoundActions<Subject>(pipeline, () => new Subject(Mine: false));
        _ = actions.Add(_open, null, _ => ActionRequest.OpenInBrowser("!1", "the pull request's", new Uri("https://dev.azure.com/sample-org/x"), _ => { opened++; return Task.FromResult(true); }));

        await Assert.That(actions.Start("open")).IsTrue();

        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(opened).IsEqualTo(1);
        await Assert.That(pipeline.Pending).IsNull();
    }

    [Test]
    public async Task A_direct_descriptor_may_still_ask_first_when_its_request_is_confirmed()
    {
        // A move to Closed: the descriptor (next-state) is direct, its request this time is confirmed.
        var pipeline = new ActionPipeline();
        var sent = 0;
        var nextState = new ActionDescriptor("next-state", "Sample: next state", "Next state", "T") { Kind = ActionKind.Direct };
        var actions = new BoundActions<Subject>(pipeline, () => new Subject(Mine: false));
        _ = actions.Add(nextState, null, _ => ActionRequest.ForWrite("Move to Closed?", "It closes.", new WriteRequest("PATCH", new Uri("https://dev.azure.com/sample-org/x"), "[]"), "s", "Move", _ => { sent++; return Task.CompletedTask; }));

        await Assert.That(actions.Start("next-state")).IsTrue();

        await Assert.That(pipeline.IsConfirming).IsTrue();
        await Assert.That(pipeline.Pending!.Name).IsEqualTo("next-state");
        await Assert.That(sent).IsEqualTo(0);
        pipeline.Cancel();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Cancelled);
    }

    [Test]
    public async Task Starting_while_its_dialog_is_open_says_finish_the_open_action_first()
    {
        var pipeline = new ActionPipeline();
        var actions = new BoundActions<Subject>(pipeline, () => new Subject(Mine: false));
        _ = actions.Add(_approve, null, _ => ActionRequest.ForWrite("Approve?", "Approves.", new WriteRequest("PUT", new Uri("https://dev.azure.com/sample-org/x"), "{}"), "s", "Approve", _ => Task.CompletedTask));

        await Assert.That(actions.Start("approve")).IsTrue();
        await Assert.That(pipeline.IsConfirming).IsTrue();

        // The same action again (its command still running), and another: neither starts, both say so.
        await Assert.That(actions.Start("approve")).IsFalse();
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(ActionPipeline.FinishTheOpenActionFirst);
        pipeline.DismissResult();
        _ = actions.Add(_open, null, _ => ActionRequest.OpenInBrowser("!1", "the pull request's", new Uri("https://dev.azure.com/sample-org/x"), _ => Task.FromResult(true)));
        await Assert.That(actions.Start("open")).IsFalse();
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(ActionPipeline.FinishTheOpenActionFirst);
        pipeline.Cancel();
    }

    private static ActionRequest Request() => new(
        "Do it?",
        "It happens.",
        "PUT https://dev.azure.com/sample-org/x\n{}",
        "Do it",
        _ => Task.CompletedTask);

    private sealed record Subject(bool Mine);
}
