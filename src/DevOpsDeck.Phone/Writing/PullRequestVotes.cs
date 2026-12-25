using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// My vote on a pull request, while Vote and merge is on: asked first (<see cref="TapAsync"/>), then sent once
/// (<see cref="ConfirmAsync"/>). Both are for a tap and nothing else.
/// <para>What was shown is what is voted on: the pull request is read again before the send, and one that is at another commit, a
/// draft, closed, or that has another vote of mine gets none. Azure DevOps takes no version with a vote, so a push between that read
/// and the vote is not seen. No vote is ever sent again by itself, and none is offered while it is not known what became of the last one.</para>
/// </summary>
public sealed class PullRequestVotes
{
    internal const string NoScreenLock =
        "This phone has no screen lock, and the app asks who you are before an approval that can merge. Set one in Android's settings, or approve in the browser.";

    private readonly SendStep _send;
    private readonly UnsureChanges _unsure;
    private readonly Func<int, ChangeFor> _keyOf;
    private readonly ActiveConnection _connection;
    private readonly TimeProvider _time;
    private readonly Action _outdate;

    // The pull requests whose vote may have arrived, since which moment, and why the last vote on one did not happen.
    private readonly Dictionary<int, Unheard> _mayBe = [];
    private readonly Dictionary<int, string> _problems = [];

    // The one that is read for its question, and from the tap that confirms until the end the question itself.
    private int? _preparing;
    private VoteQuestion? _confirmed;
    private VotePermission? _permission;

    // How often the app was left or locked, or a question closed: what was begun before is not gone on with.
    private int _left;

    /// <param name="send">What sends.</param>
    /// <param name="unsure">Where it is stored that one may have been sent.</param>
    /// <param name="keyOf">Which pull request that is of.</param>
    /// <param name="connection">What reads.</param>
    /// <param name="time">The clock.</param>
    /// <param name="outdate">Tells the lists that a vote was given, or may have been.</param>
    internal PullRequestVotes(SendStep send, UnsureChanges unsure, Func<int, ChangeFor> keyOf, ActiveConnection connection, TimeProvider time, Action outdate) =>
        (_send, _unsure, _keyOf, _connection, _time, _outdate) = (send, unsure, keyOf, connection, time, outdate);

    public event Action? Changed;

    /// <summary>A vote is asked about (<see cref="Asking"/>).</summary>
    internal event Action<VoteQuestion>? Asks;

    /// <summary>One was stopped before it was sent, or asked about, as the pull request is another now.</summary>
    internal event Action<VoteStop>? Stopped;

    /// <summary>One has ended in any other way, whether its page is still shown or not.</summary>
    internal event Action<VoteQuestion, SendResult>? Ended;

    /// <summary>The switch in Settings is on: without it there is no button.</summary>
    public bool IsOn => _send.MayVote();

    /// <summary>What is asked now, until it is confirmed or closed; else null.</summary>
    public VoteQuestion? Asking { get; private set; }

    /// <summary>Whether the phone has a screen lock to ask for. Without a word from the phone it has none.</summary>
    public Func<bool> HasScreenLock { get; set; } = static () => false;

    /// <summary>How many votes have ended without being known. A read begun before the last one says nothing about it.</summary>
    internal int Moment { get; private set; }

    /// <summary>One is being read for, confirmed or sent.</summary>
    public bool IsBusy => _preparing is not null || _confirmed is not null;

    /// <summary>One on this pull request is being read for, or on its way.</summary>
    internal bool IsOnItsWay(int id) => _preparing == id || _confirmed?.PullRequest.Id == id;

    /// <summary>One was confirmed and has not ended yet.</summary>
    internal bool IsAnySending => _confirmed is not null && Asking is null;

    /// <summary>One has gone out and nothing was heard of it yet: it may be there.</summary>
    internal bool IsAnyOut => _permission is { WasUsed: true };

    /// <summary>What to say on the page of the last vote, when it is on its way, did not happen or nobody knows; else null.</summary>
    public string? WordsOf(int id) => _preparing == id ? "Reading what it takes to approve"
        : _confirmed is { } confirmed && Asking is null && confirmed.PullRequest.Id == id ? "Your vote is being sent"
        : _mayBe.ContainsKey(id) ? "Your vote may have been sent: the app did not hear from Azure DevOps. Pull down to read the pull request again."
        : _problems.GetValueOrDefault(id);

    /// <summary>Whether I can give this vote now, or why not.</summary>
    public ActionAvailability Check(PullRequestPage page, PullRequestVote vote)
    {
        ArgumentNullException.ThrowIfNull(page);
        return !IsOn ? ActionAvailability.Unavailable($"{WriteScopes.VoteAndMerge} is off in Settings.")
            : page.Details.Value is not { Snapshot: var pr } || page.IsReadingComments ? ActionAvailability.Unavailable("It is being read.")
            : page.Details.Trouble is not null ? ActionAvailability.Unavailable("It could not be read again. Pull down to try again.")
            : _mayBe.ContainsKey(page.Id) ? ActionAvailability.Unavailable("Your last vote may have been sent. You can vote again when the pull request was read.")
            : IsBusy ? ActionAvailability.Unavailable("Another vote is on its way.")
            : VoteRules.Check(pr, vote) is { CanRun: false } no ? no
            : page.ShownCommit is null ? ActionAvailability.Unavailable("Azure DevOps does not say which commit it is at, so the app does not know what you would vote on. Pull down to read it again.")
            : ActionAvailability.Available;
    }

    /// <summary>
    /// The person chose a vote: it is asked about, and nothing is sent. For an approval the pull request, its policies and, when one of
    /// them asks it, who pushed are read first: two or three requests.
    /// </summary>
    public async Task TapAsync(PullRequestPage page, PullRequestVote vote)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (Asking is not null || IsBusy)
        {
            return;
        }

        if (!Check(page, vote).CanRun || page is not { Details.Value.Snapshot: { } shown, ShownCommit: { } commit })
        {
            Changed?.Invoke();
            return;
        }

        _problems.Remove(page.Id);
        if (!VoteRules.Approves(vote))
        {
            Ask(new VoteQuestion(page, commit, new VoteRead(shown, new ApprovalCount.NotRead()), vote, _connection.UserId));
            return;
        }

        _preparing = page.Id;
        var left = _left;
        VoteRead? read = null;
        VoteStop? stop = null;
        Changed?.Invoke();
        try
        {
            var now = await LoadApprovalCount.PullRequestNowAsync(_connection, page.Id, CancellationToken.None);
            stop = WhyNot(shown, commit, vote, now);
            read = stop is null ? await LoadApprovalCount.ReadAsync(_connection, now, CancellationToken.None) : null;
        }
        catch (AdoApiException ex)
        {
            _problems[page.Id] = $"The app reads the pull request before it asks, and could not. {Trouble.Of(ex, ReadSubject.PullRequest, _time).Text}";
        }
#pragma warning disable CA1031 // The session was closed meanwhile, or whatever else: nothing is asked.
        catch (Exception)
#pragma warning restore CA1031
        {
            _problems[page.Id] = "The app could not read what it takes to approve. Try again.";
        }
        finally
        {
            _preparing = null;
        }

        if (left != _left)
        {
            Changed?.Invoke();
        }
        else if (stop is not null)
        {
            Changed?.Invoke();
            Stopped?.Invoke(stop);
        }
        else if (read is not null)
        {
            Ask(new VoteQuestion(page, commit, read, vote, _connection.UserId));
        }
        else
        {
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// The person tapped the button of the question. An approval that can merge the pull request goes only when Android says who they
    /// are, while the app stays in front with this question open. A second tap does nothing, nor one on a question that is not asked any more.
    /// </summary>
    /// <param name="asked">The question whose button it was.</param>
    /// <param name="ask">Android's own question; false when nobody was known. Asked only where <see cref="VoteQuestion.AsksWho"/>.</param>
    public async Task ConfirmAsync(VoteQuestion asked, Func<VoteQuestion, Task<bool>> ask)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(ask);
        if (Asking != asked || IsBusy)
        {
            return;
        }

        if (asked.AsksWho && !HasScreenLock())
        {
            asked.Problem = NoScreenLock;
            Changed?.Invoke();
            return;
        }

        _confirmed = asked;
        asked.Problem = null;
        if (asked.AsksWho && !await IsKnownAsync(asked, ask))
        {
            _confirmed = null;
            Changed?.Invoke();
            return;
        }

        _permission = new VotePermission(asked.PullRequest.Id, asked.Vote, asked.Commit, _time);
        await VoteAsync(asked, _permission);
    }

    /// <summary>The question is closed.</summary>
    internal void Withdraw()
    {
        Asking = null;
        _left++;
    }

    /// <summary>The app was left, or is locked: who was there a moment ago may not be there now. What has gone out already goes on.</summary>
    internal void Leave()
    {
        _left++;
        _permission?.End();
    }

    /// <summary>Its page is closed: why the last vote did not happen is old.</summary>
    internal void Forget(int id) => _problems.Remove(id);

    /// <summary>A pull request was read, begun at <paramref name="moment"/>: what became of a vote without a word is known from that, when it was begun after it.</summary>
    internal void Seen(PullRequestSnapshot pr, int moment)
    {
        if (!_mayBe.TryGetValue(pr.Id, out var sent) || moment < sent.Since)
        {
            // Why the last one did not happen is of the pull request from before.
            _problems.Remove(pr.Id);
            return;
        }

        _mayBe.Remove(pr.Id);
        _unsure.Note(_keyOf(pr.Id), null);
        _ = Task.Run(_unsure.Flush);
        if ((pr.MyVote ?? PullRequestRules.NoVote) == (int)sent.Vote)
        {
            _problems.Remove(pr.Id);
        }
        else
        {
            // A read right after a time-out can be before the vote: more than what was read is not known.
            _problems[pr.Id] = "It was read again, and your last vote is not there. It may yet arrive.";
        }

        Changed?.Invoke();
    }

    /// <summary>Takes what is noted of votes without a word, by the session before this one or before the app was stopped.</summary>
    internal void Take(IReadOnlyList<(ChangeFor Item, UnsureState Vote)> stored)
    {
        foreach (var (item, state) in stored)
        {
            if (Enum.TryParse<PullRequestVote>(state.State, out var vote) && Enum.IsDefined(vote))
            {
                _mayBe[item.Id] = new Unheard(vote, state.IsSaid, Moment, IsOthers: true);
            }
        }
    }

    /// <summary>
    /// A vote of the session before this one has ended without a word. What was read here until now can be from before it, also
    /// when that said that it is known.
    /// </summary>
    internal void TakeLate(PullRequestVotes before, int id, PullRequestVote vote)
    {
        // Not for another person or project.
        if (before._keyOf(id) == _keyOf(id))
        {
            _mayBe[id] = new Unheard(vote, false, ++Moment, IsOthers: true);
            _unsure.Note(_keyOf(id), vote.ToString());
            _ = Task.Run(_unsure.Flush);
            _outdate();
            Changed?.Invoke();
        }
    }

    /// <summary>A vote of the session before this one, which was taken for one without a word, has ended and is known.</summary>
    internal void Heard(int id)
    {
        if (_mayBe.TryGetValue(id, out var sent) && sent.IsOthers)
        {
            _mayBe.Remove(id);
            _outdate();
            Changed?.Invoke();
        }
    }

    /// <summary>What the person was not told yet of votes without a word, once; or null.</summary>
    internal string? TakeUnsaid()
    {
        var unsaid = _mayBe.Where(v => !v.Value.IsSaid).Select(v => v.Key).Order().ToList();
        unsaid.ForEach(Said);
        return unsaid switch
        {
            [] => null,
            [var id] => $"The app did not hear whether your last vote on !{id} arrived. Open it to see your vote.",
            _ => $"The app did not hear whether your votes on {string.Join(", ", unsaid.Select(id => $"!{id}"))} arrived. Open them to see your votes.",
        };
    }

    /// <summary>The person was told that it is not known what became of the vote.</summary>
    internal void Said(int id)
    {
        if (_mayBe.TryGetValue(id, out var sent))
        {
            _mayBe[id] = sent with { IsSaid = true };
            _unsure.Said(_keyOf(id));
            _ = Task.Run(_unsure.Flush);
        }
    }

    private void Ask(VoteQuestion question)
    {
        Asking = question;
        Asks?.Invoke(question);
        Changed?.Invoke();
    }

    private async Task<bool> IsKnownAsync(VoteQuestion asked, Func<VoteQuestion, Task<bool>> ask)
    {
        var left = _left;
        var isKnown = false;
        try
        {
            isKnown = await ask(asked);
        }
#pragma warning disable CA1031 // Whatever goes wrong with the question, it was not answered with yes.
        catch (Exception)
#pragma warning restore CA1031
        {
        }

        if (isKnown && left == _left && Asking == asked)
        {
            return true;
        }

        asked.Problem = isKnown ? "The app was left while it asked who you are, so nothing was sent." : "Nothing was sent: the phone did not say who you are.";
        return false;
    }

    private async Task VoteAsync(VoteQuestion question, VotePermission permission)
    {
        var id = question.PullRequest.Id;
        Asking = null;
        Changed?.Invoke();
        var result = new SendResult(SendOutcome.NotSent, "The app could not make it ready to send.");
        VoteStop? stop = null;
        try
        {
            (result, stop) = await SendAsync(question, permission);
        }
#pragma warning disable CA1031 // The send step tells whatever happens once it has begun. Should it not, the vote may be there.
        catch (Exception)
#pragma warning restore CA1031
        {
            result = permission.WasUsed ? new SendResult(SendOutcome.MayHaveBeenSent) : result;
        }
        finally
        {
            permission.End();
            (_permission, _confirmed) = (null, null);
        }

        if (stop is not null)
        {
            // Not read again by itself: the person is told first, and what is shown stays what they saw.
            Changed?.Invoke();
            Stopped?.Invoke(stop);
            return;
        }

        if (result.Outcome == SendOutcome.MayHaveBeenSent)
        {
            _mayBe[id] = new Unheard(question.Vote, false, ++Moment, IsOthers: false);
        }
        else
        {
            _unsure.Note(_keyOf(id), null);
            if (result.Outcome != SendOutcome.Sent)
            {
                _problems[id] = result.Text;
            }
        }

        var isOther = result.Outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent or SendOutcome.ChangedMeanwhile;
        if (isOther)
        {
            _outdate();
        }

        // Its read is begun before anybody is told, so no button is on in between.
        var reading = isOther ? question.Page.ReadCommentsAsync() : Task.CompletedTask;
        Changed?.Invoke();
        Ended?.Invoke(question, result);

        // Not a moment later: an app that is stopped now would say at its next start that this may have been sent.
        await Task.Run(_unsure.Flush);
        await reading;
        if (result.Outcome == SendOutcome.ChangedMeanwhile && !IsBusy)
        {
            // Why it was not taken stays beside what was read since.
            _problems[id] = result.Text;
            Changed?.Invoke();
        }
    }

    private async Task<(SendResult Result, VoteStop? Stop)> SendAsync(VoteQuestion question, VotePermission permission)
    {
        PullRequestSnapshot now;
        Guid me;
        try
        {
            now = await LoadApprovalCount.PullRequestNowAsync(_connection, question.PullRequest.Id, CancellationToken.None);
            me = await _connection.GetUserIdAsync(CancellationToken.None);
        }
        catch (AdoApiException ex)
        {
            return (new SendResult(SendOutcome.NotSent, $"Nothing was sent: it could not be read again just before. {Trouble.Of(ex, ReadSubject.PullRequest, _time).Text}"), null);
        }

        if (WhyNot(question.PullRequest, question.Commit, question.Vote, now) is { } stop)
        {
            return (new SendResult(SendOutcome.ChangedMeanwhile, stop.Text), stop);
        }

        if (now.AutoCompleteSetBy is { } by && question.Merges is null && VoteQuestion.CanMerge(now, question.Vote))
        {
            stop = Stop(question.PullRequest.Id, $"{by} has set auto-complete meanwhile, so your vote can merge it now.");
            return (new SendResult(SendOutcome.ChangedMeanwhile, stop.Text), stop);
        }

        if (permission.IsOver)
        {
            // Left, or disconnected: nothing is stored of one that does not go.
            return (new SendResult(SendOutcome.NotSent, VotePermission.GoneWords), null);
        }

        // First on the phone: when Android stops the app before the answer, the next start says that it may have been sent.
        _unsure.Note(_keyOf(now.Id), question.Vote.ToString());
        if (!await Task.Run(_unsure.Flush))
        {
            return (new SendResult(SendOutcome.NotSent, "Nothing was sent: the phone could not store that it may be, and it does that before it sends a vote. Try again."), null);
        }

        return await _send.VoteAsync(permission, now.RepositoryId, now.Id, question.Vote, question.Commit, me) switch
        {
            SendResult sent => (sent, null),
            SendIsBusy => (new SendResult(SendOutcome.NotSent, "Nothing was sent: a comment or a change is on its way. Try again when it is sent."), null),
        };
    }

    // What is new since it was shown that a vote must not go past, or null.
    private static VoteStop? WhyNot(PullRequestSnapshot shown, string commit, PullRequestVote vote, PullRequestSnapshot now)
    {
        if (PullRequestRules.Closed(now) is { Reason: { } closed })
        {
            return Stop(now.Id, closed);
        }

        var before = shown.MyVote ?? PullRequestRules.NoVote;
        var mine = now.MyVote ?? PullRequestRules.NoVote;
        return now.IsDraft ? Stop(now.Id, $"It is a draft now. {VoteRules.Check(now, vote).Reason}")
            : now.SourceCommit is null ? Stop(now.Id, "Azure DevOps does not say which commit it is at now, so the app does not know what your vote would be for.")
            : !string.Equals(now.SourceCommit, commit, StringComparison.OrdinalIgnoreCase) ? new VoteStop(now.Id, VoteRules.Approves(vote) && mine <= PullRequestRules.NoVote ? "Not approved yet" : NotSentTitle,
                $"New changes were pushed after you opened this. Your {(VoteRules.Approves(vote) ? "approval" : "vote")} would count for them too.", HasNewChanges: true)
            : mine != before ? Stop(now.Id, mine == PullRequestRules.NoVote ? "Your vote was reset meanwhile." : $"Your vote is another one now: {PullRequestRules.DescribeVote(mine).ToLowerInvariant()}.")
            : !string.Equals(now.TargetBranch, shown.TargetBranch, StringComparison.Ordinal) ? Stop(now.Id, $"It goes into {now.TargetBranch} now, not into {shown.TargetBranch}.")
            : null;
    }

    private static VoteStop Stop(int id, string text) => new(id, NotSentTitle, text, HasNewChanges: false);

    // True for each reason: also when I approved it in the browser, or it is completed.
    private const string NotSentTitle = "Your vote was not sent";

    /// <summary>A vote that may have arrived.</summary>
    /// <param name="Vote">What was sent.</param>
    /// <param name="IsSaid">The person was told.</param>
    /// <param name="Since">The moment from which on a read says what became of it.</param>
    /// <param name="IsOthers">The session before this one sent it, or the app before Android stopped it.</param>
    private readonly record struct Unheard(PullRequestVote Vote, bool IsSaid, int Since, bool IsOthers);
}
