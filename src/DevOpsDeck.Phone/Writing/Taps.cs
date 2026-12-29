using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// The line that what is sent with a tap waits in: one goes after another, whatever it is of, so that none finds the last one still on
/// its way.
/// </summary>
internal sealed class TapQueue
{
    // Those that wait or are on their way, the first of them the one that is: they take their turns in this order.
    private readonly Queue<OnItsWay> _line = [];
    private Task _turn = Task.CompletedTask;

    /// <summary>The one that is on its way now, or null.</summary>
    internal OnItsWay? OnItsWay => _line.TryPeek(out var first) ? first : null;

    internal async Task<SendResult> InTurnAsync(OnItsWay write, Func<Task<SendResult?>> send)
    {
        var before = _turn;
        var turn = new TaskCompletionSource();
        _turn = turn.Task;
        _line.Enqueue(write);
        try
        {
            await before;

            // Null: another kind of write is on its way.
            return await send() ?? new SendResult(SendOutcome.NotSent, "Something else was being sent. Tap again.");
        }
        finally
        {
            _ = _line.Dequeue();
            turn.SetResult();
        }
    }
}

/// <summary>One tap on something that is on or off: a like, a reaction.</summary>
/// <param name="Key">What was tapped.</param>
/// <param name="Page">The number of the pull request or work item it is on.</param>
/// <param name="Gives">What it is to be: given, or else taken back.</param>
/// <param name="Write">What to say of it while it is on its way.</param>
/// <param name="StillUnknown">What to say when it is not known whether an earlier one arrived, and the comments cannot be read.</param>
/// <param name="ReadMark">The number of the read that the page shows (<see cref="ReadMarks"/>), or null.</param>
/// <param name="ReadAgain">Reads the comments.</param>
/// <param name="Send">Sends it.</param>
internal sealed record Tap<TKey>(
    TKey Key,
    int Page,
    bool Gives,
    OnItsWay Write,
    string StillUnknown,
    Func<long?> ReadMark,
    Func<Task> ReadAgain,
    Func<Task<SendResult?>> Send)
    where TKey : notnull;

/// <summary>
/// What one kind of tap remembers. A tap sends with no question. What is shown changes when Azure DevOps has accepted it, and then the
/// comments are read again. Without an answer nothing is sent again until the comments were read after it.
/// </summary>
internal sealed class Taps<TKey>(TapQueue queue)
    where TKey : notnull
{
    // Waiting for their turn, or on their way.
    private readonly HashSet<TKey> _sending = [];

    // What Azure DevOps took, and since when: comments read before that do not have it, whichever page holds them.
    private readonly Dictionary<TKey, (bool Gives, long Since)> _accepted = [];

    // Those that may have arrived, and since when: a read begun after that says how it is.
    private readonly Dictionary<TKey, long> _unheard = [];

    // The pages whose comments are being read for a tap.
    private readonly HashSet<int> _reading = [];

    /// <summary>Azure DevOps took one, which no page was read again for yet.</summary>
    internal event Action? Accepted;

    /// <summary>One has ended, or it is still not known how one did.</summary>
    internal event Action<Tap<TKey>, SendResult>? Ended;

    /// <summary>What it was last made, where the read numbered <paramref name="mark"/> is from before that; else null: the read says it.</summary>
    internal bool? Taken(TKey key, long? mark) => _accepted.TryGetValue(key, out var taken) && !(mark > taken.Since) ? taken.Gives : null;

    /// <summary>
    /// It does nothing while one of the same waits or is on its way. After one without an answer it first reads the comments, and sends
    /// nothing.
    /// </summary>
    internal async Task RunAsync(Tap<TKey> tap)
    {
        if (_sending.Contains(tap.Key))
        {
            return;
        }

        if (_unheard.TryGetValue(tap.Key, out var since))
        {
            if (!(tap.ReadMark() >= since))
            {
                await LookAsync(tap, since);
                return;
            }

            _unheard.Remove(tap.Key);
        }

        _sending.Add(tap.Key);
        SendResult result;
        try
        {
            result = await queue.InTurnAsync(tap.Write, tap.Send);
            if (result.Outcome == SendOutcome.Sent)
            {
                _accepted[tap.Key] = (tap.Gives, ReadMarks.Take());
            }
            else if (result.Outcome == SendOutcome.MayHaveBeenSent)
            {
                _unheard[tap.Key] = ReadMarks.Take();
            }
        }
        finally
        {
            _sending.Remove(tap.Key);
        }

        Accepted?.Invoke();
        Ended?.Invoke(tap, result);
        if (result.Outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent or SendOutcome.ChangedMeanwhile)
        {
            _reading.Add(tap.Page);
            try
            {
                await tap.ReadAgain();
            }
            finally
            {
                _reading.Remove(tap.Page);
            }
        }
    }

    // One read at a time, and it is said when the answer is still not there.
    private async Task LookAsync(Tap<TKey> tap, long since)
    {
        if (!_reading.Add(tap.Page))
        {
            return;
        }

        try
        {
            await tap.ReadAgain();
        }
        finally
        {
            _reading.Remove(tap.Page);
        }

        if (!(tap.ReadMark() > since))
        {
            Ended?.Invoke(tap, new SendResult(SendOutcome.MayHaveBeenSent, tap.StillUnknown));
        }
    }
}
