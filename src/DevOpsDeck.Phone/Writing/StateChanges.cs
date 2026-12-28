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

    // The state an item may have, until it is read again; the one that may still come to an item that was read without it; and why
    // the last change of one did not happen.
    private readonly Dictionary<int, UnsureState> _mayBe = [];
    private readonly Dictionary<int, string> _mayCome = [];
    private readonly Dictionary<int, string> _problems = [];
    private StateMove? _sending;

    // Another one for each time that one is sent: the same change can be made again.
    private object _write = new();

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

    /// <summary>What is asked now, until it is confirmed, its question is closed or another change is tapped; else null.</summary>
    public StateMove? Asking { get; private set; }

    /// <summary>The way back from the last change, while it is offered; else null.</summary>
    public StateMove? Undo { get; private set; }

    /// <summary>The state an item is on its way to, or null.</summary>
    public string? GoingTo(int id) => _sending is { } move && move.Id == id ? move.Target.Name : null;

    /// <summary>The change that has not ended, or null.</summary>
    internal OnItsWay? OnItsWay => _sending is not { } move ? null
        : new(_write, $"{move.Id} is being changed to {move.Target.Name}.", $"{move.Id} may have been changed to {move.Target.Name}: the app did not hear from Azure DevOps.");

    /// <summary>What to say on an item's page of the last change, when it did not happen or nobody knows; else null.</summary>
    public string? WordsOf(int id) => GoingTo(id) is not null ? null
        : _mayBe.TryGetValue(id, out var change) ? $"The app did not hear whether Azure DevOps changed it to {change.State}. What is shown may be from before: it is known when the work item is read again."
        : _problems.GetValueOrDefault(id);

    /// <summary>
    /// The state of an item can be changed here: it is read, also since a change that may have arrived, its states are known and it is
    /// in this project. While another item's change is on its way too, though there is nothing to choose until that is done.
    /// </summary>
    public bool CanChange(WorkItemPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page is { OtherProject: null, Read.Value: { Item.Rev: > 0, Type.States.Count: > 0 } } && !_mayBe.ContainsKey(page.Id) && GoingTo(page.Id) is null;
    }

    /// <summary>
    /// The states an item can be moved to, in Azure DevOps' order, with the one it is in; empty when it cannot be changed, or not
    /// now (<see cref="WhyNone"/>).
    /// </summary>
    public IReadOnlyList<StateChoice> ChoicesOf(WorkItemPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (_sending is not null || !CanChange(page) || page.Read.Value is not { Item: var item, Type.States: { } states })
        {
            return [];
        }

        return
        [
            .. states.Select(s => new StateChoice(s, WorkItemRules.Status(s.Category), HexColour.Parse(s.Color)?.ToString(),
                WorkItemStateRules.Check(item, states, s.Name).CanRun ? new StateMove(item.Id, item.Title, item.Rev, item.State, s, states) : null)),
        ];
    }

    /// <summary>Why <see cref="ChoicesOf"/> has none.</summary>
    public string WhyNone(WorkItemPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return _sending is { } move ? move.Id == page.Id
                ? $"It is being changed to {move.Target.Name}. Choose when Azure DevOps has answered."
                : $"{move.Id} is being changed to {move.Target.Name}, and one change goes at a time. Choose when that is done."
            : _mayBe.TryGetValue(page.Id, out var change) ? $"It may have been changed to {change.State}. Choose when this work item is read again."
            : "The status cannot be changed until this work item is read.";
    }

    /// <summary>The person tapped a state, or Undo: it asks first, or is sent. While another is on its way nothing is; on another item that is said.</summary>
    public Task TapAsync(StateMove move)
    {
        ArgumentNullException.ThrowIfNull(move);
        if (_sending is { } sending)
        {
            if (sending.Id != move.Id)
            {
                _problems[move.Id] = $"It is not changed to {move.Target.Name}: {sending.Id} was still being changed, and one change goes at a time.";
                Changed?.Invoke();
            }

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

    /// <summary>The person tapped the button under a question: <paramref name="asked"/> is what it showed. A second tap does nothing, nor one on a question that is not asked any more.</summary>
    public Task ConfirmAsync(StateMove asked) => Asking is { } move && move == asked && _sending is null ? SendAsync(move) : Task.CompletedTask;

    /// <summary>A change is asked about or on its way, or the last one can still be undone.</summary>
    internal bool IsPending => _sending is not null || Asking is not null || Undo is not null;

    /// <summary>The question is closed.</summary>
    internal void Withdraw() => Asking = null;

    /// <summary>The way back is offered no longer: its toast is gone, or something else is said in its place.</summary>
    public void DropUndo()
    {
        if (Undo is not null)
        {
            Undo = null;

            // The line that offers it goes with it.
            Changed?.Invoke();
        }
    }

    /// <summary>The person read the item again by hand, or left it: why the last change did not happen is old.</summary>
    public void Forget(int id)
    {
        _mayCome.Remove(id);
        if (_problems.Remove(id))
        {
            Changed?.Invoke();
        }
    }

    /// <summary>An item was read after all that is known here, in <paramref name="state"/>: what its page shows is how it is.</summary>
    internal void Seen(int id, string state)
    {
        if (GoingTo(id) is not null)
        {
            return;
        }

        var wasUnsure = _mayBe.Remove(id, out var change);
        if ((change?.State ?? _mayCome.GetValueOrDefault(id)) is not { } wanted)
        {
            return;
        }

        if (string.Equals(state, wanted, StringComparison.OrdinalIgnoreCase))
        {
            _mayCome.Remove(id);
            _problems.Remove(id);
        }
        else
        {
            // A read right after a time-out can be before the change: more than what was read is not known.
            _mayCome[id] = wanted;
            _problems[id] = $"It was read again, and is {state}. The change to {wanted} may yet arrive.";
        }

        if (wasUnsure)
        {
            Known(id);
        }

        Changed?.Invoke();
    }

    /// <summary>Azure DevOps does not show the item any more: what became of the change will not be known, and its page says why.</summary>
    internal void Gone(int id)
    {
        if (GoingTo(id) is null && _mayBe.Remove(id))
        {
            Known(id);
            Changed?.Invoke();
        }
    }

    /// <summary>Takes what was stored before the app was stopped, of changes whose answer it did not hear.</summary>
    internal void Take(IReadOnlyList<(ChangeFor Item, UnsureState Change)> stored)
    {
        foreach (var (item, change) in stored)
        {
            _mayBe[item.Id] = change;
            _outdate(item.Id, null);
        }
    }

    /// <summary>What the person was not told yet of changes whose answer the app did not hear, in words, once; or null.</summary>
    internal string? TakeUnsaid()
    {
        var unsaid = _mayBe.Where(c => !c.Value.IsSaid).OrderBy(c => c.Key).ToList();
        unsaid.ForEach(c => Said(c.Key));
        return unsaid switch
        {
            [] => null,
            [var (id, change)] => $"The app did not hear whether {id} was changed to {change.State}. Open it to see its state.",
            _ => $"The app did not hear whether {string.Join(", ", unsaid.Select(c => c.Key))} were changed. Open them to see their states.",
        };
    }

    /// <summary>The person was told that the app did not hear what became of the change of an item: the next start does not say it again.</summary>
    internal void Said(int id)
    {
        if (_mayBe.TryGetValue(id, out var change))
        {
            _mayBe[id] = change with { IsSaid = true };
            _unsure.Said(_keyOf(id));
            _ = Task.Run(_unsure.Flush);
        }
    }

    private void Known(int id)
    {
        _unsure.Note(_keyOf(id), null);
        _ = Task.Run(_unsure.Flush);
    }

    private async Task SendAsync(StateMove move)
    {
        // At once: a second tap finds it here.
        (_sending, _write) = (move, new object());
        Asking = null;
        _problems.Remove(move.Id);
        _mayCome.Remove(move.Id);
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
            _mayBe[move.Id] = new UnsureState(move.Target.Name);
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
