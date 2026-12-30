using DevOpsDeck.App.Features.PullRequests;

namespace DevOpsDeck.Phone.Writing;

/// <summary>One kind of write to a pull request, as the session and the app see it.</summary>
internal interface IPullRequestWrite
{
    /// <summary>One is being read for, asked about, confirmed or sent.</summary>
    bool IsWriting { get; }

    /// <summary>What to say when the app is disconnected now, of one that is out or was confirmed; else null.</summary>
    string? LeftWords { get; }

    /// <summary>The one that was confirmed and has not ended, or null.</summary>
    OnItsWay? OnItsWay { get; }

    Func<CannotAsk?> WhyNotAsk { get; set; }

    /// <summary>One is being read for, confirmed or sent.</summary>
    bool IsBusy { get; }

    /// <summary>One on this pull request is being read for, or on its way.</summary>
    bool IsOnItsWay(int id);

    /// <summary>One on this pull request may have arrived, and nothing was read since.</summary>
    bool IsUnheard(int id);

    /// <summary>What to say on its page of the last one on it, or null.</summary>
    string? WordsOf(int id);

    /// <summary>The app was left, or is locked.</summary>
    void Leave();

    /// <summary>Its page is closed.</summary>
    void Forget(int id);

    /// <summary>A pull request was read, begun at that <see cref="PullRequestTurn.Moment"/>.</summary>
    void Seen(PullRequestSnapshot pr, int moment);

    /// <summary>What the person was not told yet, once; or null.</summary>
    string? TakeUnsaid();
}

/// <summary>
/// What the kinds of writes to pull requests share. One at a time, and none while it is not known what became of another on the same pull
/// request: a vote can merge one that has auto-complete, so the question before either is only right when the other is known.
/// </summary>
internal sealed class PullRequestTurn
{
    /// <summary>What is said when the yes was worth nothing any more.</summary>
    internal const string GoneWords = "Nothing was sent: the app was left, the connection was changed, or it took too long. Try again.";

    private readonly List<IPullRequestWrite> _all = [];

    /// <summary>How many writes have ended without being known. A read begun before the last one says nothing about it.</summary>
    internal int Moment { get; set; }

    internal void Add(IPullRequestWrite write) => _all.Add(write);

    /// <summary>Another kind than <paramref name="mine"/> is being asked about or sent, on any pull request.</summary>
    internal bool IsTakenBeside(IPullRequestWrite mine) => _all.Exists(w => w != mine && w.IsWriting);

    /// <summary>Another kind than <paramref name="mine"/> is being sent, or read for, on any pull request.</summary>
    internal bool IsOnItsWayBeside(IPullRequestWrite mine) => _all.Exists(w => w != mine && w.IsBusy);

    /// <summary>Another kind than <paramref name="mine"/> may have arrived on this pull request.</summary>
    internal bool IsUnheardBeside(IPullRequestWrite mine, int id) => _all.Exists(w => w != mine && w.IsUnheard(id));
}
