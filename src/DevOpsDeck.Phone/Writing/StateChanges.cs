using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.WorkItems;

namespace DevOpsDeck.Phone.Writing;

/// <summary>A work item from the state it was shown in to another. It holds the revision that was shown: a change since then stops it.</summary>
/// <param name="Id">The work item's number.</param>
/// <param name="Title">Its title.</param>
/// <param name="Rev">The revision that was shown.</param>
/// <param name="From">The state it was shown in.</param>
/// <param name="Target">The state it goes to.</param>
/// <param name="States">The states of its type.</param>
public sealed record StateMove(int Id, string Title, int Rev, string From, WorkItemState Target, IReadOnlyList<WorkItemState> States)
{
    /// <summary>It asks first, as on the desktop: also when its type does not list the state it is in, as then there is no way back.</summary>
    public bool AsksFirst => WorkItemStateRules.AsksFirst(Target) || Back is null;

    public string Question => $"Move {Id} to {Target.Name}?";

    public string Words => $"{Title} goes from {From} to {Target.Name}, for everyone on the team.";

    public string Confirm => $"Move to {Target.Name}";

    internal WorkItemState? Back => WorkItemStateRules.Named(States, From);
}

/// <summary>One state of the choice.</summary>
/// <param name="State">The state.</param>
/// <param name="Status">Its category's colour.</param>
/// <param name="Colour">Its own colour in Azure DevOps, or null.</param>
/// <param name="Move">The way to it; null for the one the item is in.</param>
public sealed record StateChoice(WorkItemState State, StatusKind Status, string? Colour, StateMove? Move);

/// <summary>
/// Changing the state of a work item: what can be chosen, what is on its way, and what became of it. <see cref="TapAsync"/> and
/// <see cref="ConfirmAsync"/> are for a tap and nothing else. One change at a time; none is ever sent again by itself. Before one
/// is sent it is stored that it may have been (<see cref="UnsureChanges"/>), and that is taken back when its answer came, or when
/// the item was read again.
/// </summary>
public sealed class StateChanges
{
    private readonly SendStep _send;
    private readonly UnsureChanges _unsure;
    private readonly Func<int, ChangeFor> _keyOf;
    private readonly Action<int, ChangedState?> _outdate;
    private readonly Func<int, Task> _readAgain;

    // The state an item may have, until it is read again; and why the last change of one did not happen.
    private readonly Dictionary<int, string> _mayBe = [];
    private readonly Dictionary<int, string> _problems = [];
    private StateMove? _sending;

    /// <param name="send">What sends.</param>
    /// <param name="unsure">Where it is stored that one may have been sent.</param>
    /// <param name="keyOf">Which item that is of.</param>
    /// <param name="outdate">Tells every page that an item was changed: to what, or null when that is not known.</param>
    /// <param name="readAgain">Reads an item again when its page is open.</param>
    internal StateChanges(SendStep send, UnsureChanges unsure, Func<int, ChangeFor> keyOf, Action<int, ChangedState?> outdate, Func<int, Task> readAgain) =>
        (_send, _unsure, _keyOf, _outdate, _readAgain) = (send, unsure, keyOf, outdate, readAgain);

    public event Action? Changed;

    /// <summary>A change asks first (<see cref="Asking"/>).</summary>
    internal event Action<StateMove>? Asks;

    /// <summary>A change has ended, whether its item is still shown or not: how, and the state Azure DevOps answered with its new revision, or null.</summary>
    internal event Action<StateMove, SendResult, string?>? Ended;

    /// <summary>What is asked now, until it is confirmed or another change is tapped; else null.</summary>
    public StateMove? Asking { get; private set; }

    /// <summary>The way back from the last change, while it is offered; else null.</summary>
    public StateMove? Undo { get; private set; }

    /// <summary>The state an item is on its way to, or null.</summary>
    public string? GoingTo(int id) => _sending is { } move && move.Id == id ? move.Target.Name : null;

    /// <summary>What to say on an item's page of the last change, when it did not happen or nobody knows; else null.</summary>
    public string? WordsOf(int id) => GoingTo(id) is not null ? null
        : _mayBe.TryGetValue(id, out var state) ? $"The app did not hear whether Azure DevOps changed it to {state}. What is shown may be from before: it is known when the work item is read again."
        : _problems.GetValueOrDefault(id);

    /// <summary>
    /// The states an item can be moved to, in Azure DevOps' order, with the one it is in; empty when it cannot be changed here: it
    /// is not read, or not since a change that may have arrived, its states are not known, or it is in another project.
    /// </summary>
    public IReadOnlyList<StateChoice> ChoicesOf(WorkItemPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page is not { OtherProject: null, Read.Value: { Item: { Rev: > 0 } item, Type.States: { Count: > 0 } states } }
            || _mayBe.ContainsKey(page.Id) || GoingTo(page.Id) is not null)
        {
            return [];
        }

        return
        [
            .. states.Select(s => new StateChoice(s, WorkItemRules.Status(s.Category), HexColour.Parse(s.Color)?.ToString(),
                WorkItemStateRules.Check(item, states, s.Name).CanRun ? new StateMove(item.Id, item.Title, item.Rev, item.State, s, states) : null)),
        ];
    }

    /// <summary>The person tapped a state, or Undo: it asks first, or is sent. Nothing happens while another is on its way.</summary>
    public Task TapAsync(StateMove move)
    {
        ArgumentNullException.ThrowIfNull(move);
        if (_sending is not null)
        {
            return Task.CompletedTask;
        }

        DropUndo();
        if (!move.AsksFirst)
        {
            return SendAsync(move);
        }

        Asking = move;
        Asks?.Invoke(move);
        return Task.CompletedTask;
    }

    /// <summary>The person tapped the button of what was asked. A second tap does nothing.</summary>
    public Task ConfirmAsync() => Asking is { } move && _sending is null ? SendAsync(move) : Task.CompletedTask;

    /// <summary>The way back is offered no longer: its toast is gone, or something else is said in its place.</summary>
    public void DropUndo() => Undo = null;

    /// <summary>The person read the item again by hand, or left it: why the last change did not happen is old.</summary>
    public void Forget(int id)
    {
        if (_problems.Remove(id))
        {
            Changed?.Invoke();
        }
    }

    /// <summary>An item was read after all that is known here, in <paramref name="state"/>: what its page shows is how it is.</summary>
    internal void Seen(int id, string state)
    {
        if (GoingTo(id) is null && _mayBe.Remove(id, out var wanted))
        {
            // Else the words go and the old state stays, and nobody says which of the two is true.
            if (!string.Equals(state, wanted, StringComparison.OrdinalIgnoreCase))
            {
                _problems[id] = $"It was read again, and is {state}. The change to {wanted} did not arrive, or something else changed it since.";
            }

            _unsure.Note(_keyOf(id), null);
            _ = Task.Run(_unsure.Flush);
            Changed?.Invoke();
        }
    }

    /// <summary>What was stored before the app was stopped, of changes whose answer it did not hear: in words, once, or null.</summary>
    internal string? TakeStored(IReadOnlyList<(ChangeFor Item, string State)> stored)
    {
        foreach (var (item, state) in stored)
        {
            _mayBe[item.Id] = state;
            _outdate(item.Id, null);
        }

        return stored switch
        {
            [] => null,
            [var (item, state)] => $"The app did not hear whether {item.Id} was changed to {state}. Open it to see its state.",
            _ => $"The app did not hear whether {string.Join(", ", stored.Select(s => s.Item.Id))} were changed. Open them to see their states.",
        };
    }

    private async Task SendAsync(StateMove move)
    {
        // At once: a second tap finds it here.
        _sending = move;
        Asking = null;
        _problems.Remove(move.Id);
        Changed?.Invoke();

        var key = _keyOf(move.Id);
        var answer = new StateAnswer(new SendResult(SendOutcome.NotSent, "The app could not make it ready to send."));
        try
        {
            // First on the phone: when Android stops the app before the answer, the next start says that it may have been changed.
            _unsure.Note(key, move.Target.Name);
            answer = await Task.Run(_unsure.Flush)
                ? await _send.ChangeStateAsync(move.Id, move.Rev, move.Target.Name)
                    ?? new StateAnswer(new SendResult(SendOutcome.NotSent, "A comment is on its way. Try again when it is sent."))
                : new StateAnswer(new SendResult(SendOutcome.NotSent, "The phone could not store that it may be changed, and it does that before it sends a change. Try again."));
        }
#pragma warning disable CA1031 // The send step tells whatever happens once it has begun: what comes here left before that.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
        finally
        {
            _sending = null;
        }

        var (outcome, text) = answer.Result;
        if (outcome == SendOutcome.MayHaveBeenSent)
        {
            _mayBe[move.Id] = move.Target.Name;
        }
        else
        {
            _unsure.Note(key, null);
            if (outcome is not (SendOutcome.Sent or SendOutcome.Refused))
            {
                _problems[move.Id] = text;
            }
        }

        Task? reading = null;
        ChangedState? now = null;
        if (outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected)
        {
            // An answer without a revision says too little to show, or to go back from.
            now = outcome == SendOutcome.Sent && answer.Rev > 0 ? ChangedState.Of(move.Id, answer.Rev, answer.State ?? move.Target.Name, move.States) : null;
            Undo = now is not null && move.Back is { } back
                ? move with { Rev = now.Rev, From = now.State, Target = back }
                : null;
            _outdate(move.Id, now);
            reading = _readAgain(move.Id);
        }

        Changed?.Invoke();
        Ended?.Invoke(move, answer.Result, now?.State);

        // Not a moment later: an app that is stopped now would say at its next start that this may have been sent.
        await Task.Run(_unsure.Flush);
        await (reading ?? Task.CompletedTask);
    }
}
