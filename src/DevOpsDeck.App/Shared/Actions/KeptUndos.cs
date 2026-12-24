namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// The Undos of what is gone from this computer once its Undo is (a discarded draft): each stays in the notice, whatever
/// replaces that, until it worked or the notice is dismissed. Unlike a direct write's they send nothing, so a change of
/// connection or profile does not refuse them.
/// </summary>
public sealed class KeptUndos
{
    private readonly List<ActionFollowUp> _undos = [];

    /// <summary>Keeps an Undo; gives the button for the notice that says it was done.</summary>
    /// <param name="done">What the notice says: <c>Draft discarded.</c></param>
    /// <param name="name">What sets it apart from the others: <c>discard “Can we split…”</c>.</param>
    /// <param name="isNeeded">Whether there is still something to bring back; asked again at every notice.</param>
    /// <param name="undo">Brings it back; reports a failure itself, and the Undo is then still offered.</param>
    public ActionFollowUp Add(string done, string name, Func<bool> isNeeded, Action undo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(done);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(isNeeded);
        ArgumentNullException.ThrowIfNull(undo);
        void Run()
        {
            if (isNeeded())
            {
                undo();
            }
        }

        var kept = new ActionFollowUp($"Undo {name}", Run) { IsUndo = true, Done = name, Kept = new KeptUndo(done, isNeeded) };
        _undos.Insert(0, kept);
        return kept with { Label = "Undo" };
    }

    /// <summary>The user dismissed the notice, which showed them all.</summary>
    public void Clear() => _undos.Clear();

    /// <summary>A notice of only what can still be undone, or null: after something that says nothing itself (cancelled).</summary>
    public ActionResult? Notice() => Needed() is [var last, ..] needed ? new ActionResult(true, last.Kept!.Done) { MoreUndos = needed, IsOnlyKept = true } : null;

    /// <summary>
    /// The notice after <paramref name="undo"/> brought its own back, when that says nothing itself (a draft, a run shown
    /// again): the Undos that do not stay by themselves and were beside it, under what those did. Null when there are none.
    /// </summary>
    public static ActionResult? After(ActionFollowUp undo, IReadOnlyList<ActionFollowUp> others)
    {
        ArgumentNullException.ThrowIfNull(undo);
        List<ActionFollowUp> writes = [.. others.Where(u => u.Kept is null)];
        return writes.Count == 0
            ? null
            : new ActionResult(true, string.Join("\n", writes.Select(u => u.Done).OfType<string>())) { FollowUp = writes[0], MoreUndos = [.. writes.Skip(1)] };
    }

    /// <summary>
    /// <paramref name="result"/> after a change of connection or profile: without the direct writes' Undos, which are
    /// refused now, and null when it had such and nothing else is offered. Its message stays as it was.
    /// </summary>
    public ActionResult? WithoutRefused(ActionResult? result)
    {
        static bool IsRefused(ActionFollowUp? undo) => undo is { IsUndo: true, Kept: null };
        if (result is null || !result.MoreUndos.Prepend(result.FollowUp).Any(IsRefused))
        {
            return On(result);
        }

        return Needed().Count == 0
            ? null
            : On(result with { FollowUp = IsRefused(result.FollowUp) ? null : result.FollowUp, MoreUndos = [.. result.MoreUndos.Where(u => !IsRefused(u))] });
    }

    /// <summary>
    /// <paramref name="result"/> with every Undo still needed, after its own; the same object when it has them. One that is
    /// its first button keeps that place and label.
    /// </summary>
    public ActionResult? On(ActionResult? result)
    {
        if (result is null)
        {
            return null;
        }

        var needed = Needed();
        List<KeptUndo?> has = [.. result.MoreUndos.Prepend(result.FollowUp).Select(u => u?.Kept).Where(k => k is not null)];
        if (has.Count == needed.Count && needed.TrueForAll(n => has.Contains(n.Kept)))
        {
            return result;
        }

        var first = result.FollowUp is { Kept: { } own } && !needed.Exists(n => n.Kept == own) ? null : result.FollowUp;
        return result with
        {
            FollowUp = first,
            MoreUndos = [.. result.MoreUndos.Where(u => u.Kept is null), .. needed.Where(n => first?.Kept is null || n.Kept != first.Kept)],
        };
    }

    private List<ActionFollowUp> Needed()
    {
        _undos.RemoveAll(u => !u.Kept!.IsNeeded());
        return [.. _undos];
    }
}

/// <summary>What an Undo that stays is known by.</summary>
/// <param name="Done">What the notice said when it was done.</param>
/// <param name="IsNeeded">Whether there is still something to bring back.</param>
public sealed record KeptUndo(string Done, Func<bool> IsNeeded);
