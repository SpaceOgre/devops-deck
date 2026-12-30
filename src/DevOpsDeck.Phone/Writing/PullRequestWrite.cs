using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// A write of mine to a pull request, while Change pull requests is on: asked first, then sent once (<see cref="ConfirmAsync"/>). Both are for a
/// tap and nothing else.
/// <para>What was shown is what is written: the pull request is read again before the send, and one that is another now gets nothing.
/// Azure DevOps takes no version with it, so a push between that read and the write is not seen. Nothing is ever sent again by itself, and
/// nothing is offered while it is not known what became of the last one.</para>
/// </summary>
/// <typeparam name="TQuestion">How the person is asked about it.</typeparam>
/// <typeparam name="TChange">What is written.</typeparam>
public abstract class PullRequestWrite<TQuestion, TChange> : IPullRequestWrite
    where TQuestion : PullRequestQuestion<TChange>
    where TChange : struct, Enum
{
    private readonly UnsureChanges _unsure;
    private readonly Func<int, ChangeFor> _keyOf;
    private readonly Action _outdate;
    private readonly PullRequestTurn _turn;

    // The pull requests whose write may have arrived, since which moment, and why the last one on one did not happen.
    private readonly Dictionary<int, Unheard> _mayBe = [];
    private readonly Dictionary<int, string> _problems = [];

    // The one that is read for its question, and from the tap that confirms until the end the question itself.
    private int? _preparing;
    private TQuestion? _confirmed;
    private Permission? _permission;

    // How often the app was left or locked, or a question closed: what was begun before is not gone on with.
    private int _left;

    /// <param name="send">What sends.</param>
    /// <param name="unsure">Where it is stored that one may have been sent.</param>
    /// <param name="keyOf">Which pull request that is of, and that it is of this kind of write.</param>
    /// <param name="connection">What reads.</param>
    /// <param name="time">The clock.</param>
    /// <param name="outdate">Tells the lists that something was written, or may have been.</param>
    /// <param name="turn">What it shares with the other kinds.</param>
    private protected PullRequestWrite(
        SendStep send, UnsureChanges unsure, Func<int, ChangeFor> keyOf, ActiveConnection connection, TimeProvider time, Action outdate, PullRequestTurn turn)
    {
        (Send, _unsure, _keyOf, Connection, Time, _outdate, _turn) = (send, unsure, keyOf, connection, time, outdate, turn);
        turn.Add(this);
    }

    public event Action? Changed;

    /// <summary>One is asked about (<see cref="Asking"/>).</summary>
    internal event Action<TQuestion>? Asks;

    /// <summary>One was stopped before it was sent, or asked about, as the pull request is another now.</summary>
    internal event Action<TChange, StoppedWrite>? Stopped;

    /// <summary>The read after one that is there says more of it.</summary>
    internal event Action<string>? Found;

    /// <summary>One has ended in any other way, whether its page is still shown or not.</summary>
    internal event Action<TQuestion, SendResult>? Ended;

    /// <summary>The switch in Settings is on: without it there is no button.</summary>
    public bool IsOn => Send.MayChangePullRequests();

    /// <summary>What is asked now, until it is confirmed or closed; else null.</summary>
    public TQuestion? Asking { get; private set; }

    /// <summary>Why the phone cannot ask who you are, or null. Without a word from the phone it cannot.</summary>
    public Func<CannotAsk?> WhyNotAsk { get; set; } = static () => new CannotAsk.NotBuilt();

    /// <summary>How many writes to pull requests have ended without being known. A read begun before the last one says nothing about it.</summary>
    internal int Moment => _turn.Moment;

    /// <summary>One is being read for, confirmed or sent.</summary>
    public bool IsBusy => _preparing is not null || _confirmed is not null;

    bool IPullRequestWrite.IsWriting => Asking is not null || IsBusy;

    string? IPullRequestWrite.LeftWords => _permission is { WasUsed: true } ? NotHeardWords : _confirmed is not null && Asking is null ? NotSentWords : null;

    OnItsWay? IPullRequestWrite.OnItsWay => _confirmed is not { PullRequest.Id: var id, Change: var change } || Asking is not null ? null
        : new(_confirmed, $"{SendingWords(change, id)}.", _permission is { WasUsed: true } ? $"{MayBeWords(change, id)}: the app did not hear from Azure DevOps." : NotSentWordsOf(change, id));

    /// <inheritdoc/>
    public bool IsOnItsWay(int id) => _preparing == id || _confirmed?.PullRequest.Id == id;

    /// <inheritdoc/>
    public bool IsUnheard(int id) => _mayBe.ContainsKey(id);

    /// <summary>What to say on the page of the last one, when it is on its way, did not happen or nobody knows; else null.</summary>
    public string? WordsOf(int id) => _preparing == id ? "Reading it before the app asks"
        : _confirmed is { } confirmed && Asking is null && confirmed.PullRequest.Id == id ? SendingWords(confirmed.Change)
        : _mayBe.TryGetValue(id, out var sent) ? $"{MayBeWords(sent.Change)}: the app did not hear from Azure DevOps. Pull down to read the pull request again."
        : _problems.GetValueOrDefault(id);

    /// <summary>What Disconnect says of one that is out.</summary>
    internal abstract string NotHeardWords { get; }

    /// <summary>What it says of one that did not go.</summary>
    internal abstract string NotSentWords { get; }

    /// <summary>What is said once it is there.</summary>
    internal abstract string DoneWords(TQuestion question);

    /// <summary><c>Your vote on !4830 may have been sent</c>; without a number where the pull request itself is shown.</summary>
    internal abstract string MayBeWords(TChange change, int? id = null);

    /// <summary><c>Your vote on !4830 was not sent.</c></summary>
    internal abstract string NotSentWordsOf(TChange change, int id);

    /// <summary>That Azure DevOps refused it, and what that can mean.</summary>
    internal abstract string RefusedWords(TChange change, int id);

    /// <summary>What there is to see when it is opened: <c>your vote</c>.</summary>
    internal abstract string SeenIn { get; }

    private protected SendStep Send { get; }

    private protected ActiveConnection Connection { get; }

    private protected TimeProvider Time { get; }

    /// <summary>Why it is not asked about on a phone without a screen lock.</summary>
    private protected abstract string NoLockWords(CannotAsk why);

    /// <summary>That it is on its way; without a number where the pull request itself is shown.</summary>
    private protected abstract string SendingWords(TChange change, int? id = null);

    /// <summary>It was read again and is not there.</summary>
    private protected abstract string NotThereWords(PullRequestSnapshot pr, TChange change);

    /// <summary>What more there is to say of one that is there, once its page was read after it; else null.</summary>
    private protected virtual string? WordsOnceRead(TQuestion question) => null;

    /// <summary>What the person was not told yet, of these pull requests.</summary>
    private protected abstract string UnsaidWords(IReadOnlyList<int> ids);

    /// <summary>Whether a pull request that was read has what may have been sent.</summary>
    private protected abstract bool IsThere(PullRequestSnapshot pr, TChange change);

    /// <summary>A new permission, for this question and nothing else.</summary>
    private protected abstract Permission PermissionFor(TQuestion question);

    /// <summary>The pull request as it is now, and what is new since it was shown that the write must not go past, or null.</summary>
    private protected abstract Task<(PullRequestSnapshot Now, StoppedWrite? Stop)> ReadAgainAsync(TQuestion question);

    private protected abstract Task<PullRequestAnswered> SendAsync(TQuestion question, Permission permission, PullRequestSnapshot now, Guid me);

    /// <summary>What keeps any write to this pull request back now, or null.</summary>
    private protected string? HeldBack(PullRequestPage page) =>
        !IsOn ? $"{WriteScopes.ChangePullRequests} is off in Settings."
        : page.Details.Value is null || page.IsReadingComments ? "It is being read."
        : page.Details.Trouble is not null ? "It could not be read again. Pull down to try again."
        : _mayBe.ContainsKey(page.Id) || _turn.IsUnheardBeside(this, page.Id) ? "What you did last may have been sent. You can go on when the pull request was read."
        : IsBusy || _turn.IsOnItsWayBeside(this) ? "Something else is on its way to a pull request."
        : null;

    /// <summary>A question is open or something is on its way, of this kind or another: a tap asks nothing.</summary>
    private protected bool IsTaken => Asking is not null || IsBusy || _turn.IsTakenBeside(this);

    /// <summary>
    /// The person tapped: what the question rests on is read by <paramref name="read"/> first, and nothing is sent. Null for a question that
    /// rests on what is shown.
    /// </summary>
    private protected async Task PrepareAsync(PullRequestPage page, TChange change, Func<Task<(TQuestion? Question, StoppedWrite? Stop)>> read)
    {
        _problems.Remove(page.Id);
        _preparing = page.Id;
        var left = _left;
        TQuestion? question = null;
        StoppedWrite? stop = null;
        Changed?.Invoke();
        try
        {
            (question, stop) = await read();
        }
        catch (AdoApiException ex)
        {
            _problems[page.Id] = $"The app reads the pull request before it asks, and could not. {Trouble.Of(ex, ReadSubject.PullRequest, Time).Text}";
        }
#pragma warning disable CA1031 // The session was closed meanwhile, or whatever else: nothing is asked.
        catch (Exception)
#pragma warning restore CA1031
        {
            _problems[page.Id] = "The app could not read what it must know before it asks. Try again.";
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
            Stopped?.Invoke(change, stop);
        }
        else if (question is not null)
        {
            Ask(question);
        }
        else
        {
            Changed?.Invoke();
        }
    }

    /// <summary>Asks at once: the question rests on what is shown.</summary>
    private protected void AskNow(TQuestion question)
    {
        _problems.Remove(question.PullRequest.Id);
        Ask(question);
    }

    private protected void RaiseChanged() => Changed?.Invoke();

    /// <summary>
    /// The person tapped the button of the question. One that asks who it is (<see cref="PullRequestQuestion{TChange}.AsksWho"/>) goes only when
    /// Android says who they are, while the app stays in front with this question open. A second tap does nothing, nor one on a question
    /// that is not asked any more.
    /// </summary>
    /// <param name="asked">The question whose button it was.</param>
    /// <param name="ask">Android's own question; false when nobody was known.</param>
    public async Task ConfirmAsync(TQuestion asked, Func<TQuestion, Task<bool>> ask)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(ask);
        if (Asking != asked || !asked.IsReady || IsBusy)
        {
            return;
        }

        if (_mayBe.ContainsKey(asked.PullRequest.Id) || _turn.IsUnheardBeside(this, asked.PullRequest.Id))
        {
            // One that a session before this one sent has ended without a word since it was asked: the question does not know of it.
            asked.Problem = "Nothing was sent: what you did before may have been sent meanwhile. Close this, and pull down to read the pull request.";
            Changed?.Invoke();
            return;
        }

        if (asked.AsksWho && WhyNotAsk() is { } why)
        {
            asked.Problem = NoLockWords(why);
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

        _permission = PermissionFor(asked);
        await WriteAsync(asked, _permission);
    }

    /// <summary>The question is closed.</summary>
    internal void Withdraw()
    {
        Asking = null;
        _left++;
    }

    /// <summary>The app was left, or is locked: who was there a moment ago may not be there now. What has gone out already goes on.</summary>
    public void Leave()
    {
        _left++;
        _permission?.End();
    }

    /// <summary>Its page is closed: why the last one did not happen is old.</summary>
    public void Forget(int id) => _problems.Remove(id);

    /// <summary>A pull request was read, begun at <paramref name="moment"/>: what became of one without a word is known from that, when it was begun after it.</summary>
    public void Seen(PullRequestSnapshot pr, int moment)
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
        if (IsThere(pr, sent.Change))
        {
            _problems.Remove(pr.Id);
        }
        else
        {
            // A read right after a time-out can be before the write: more than what was read is not known.
            _problems[pr.Id] = NotThereWords(pr, sent.Change);
        }

        Changed?.Invoke();
    }

    /// <summary>Takes what is noted of those without a word, by the session before this one or before the app was stopped.</summary>
    internal void Take(IReadOnlyList<(ChangeFor Item, UnsureState Change)> stored)
    {
        foreach (var (item, state) in stored)
        {
            if (Enum.TryParse<TChange>(state.State, out var change) && Enum.IsDefined(change))
            {
                _mayBe[item.Id] = new Unheard(change, state.IsSaid, Moment, IsOthers: true);
            }
        }
    }

    /// <summary>
    /// One of the session before this one has ended without a word. What was read here until now can be from before it, also
    /// when that said that it is known.
    /// </summary>
    internal void TakeLate(PullRequestWrite<TQuestion, TChange> before, int id, TChange change)
    {
        // Not for another person or project.
        if (before._keyOf(id) == _keyOf(id))
        {
            _mayBe[id] = new Unheard(change, false, ++_turn.Moment, IsOthers: true);
            _unsure.Note(_keyOf(id), change.ToString());
            _ = Task.Run(_unsure.Flush);
            _outdate();
            Changed?.Invoke();
        }
    }

    /// <summary>One of the session before this one, which was taken for one without a word, has ended and is known.</summary>
    internal void Heard(int id)
    {
        if (_mayBe.TryGetValue(id, out var sent) && sent.IsOthers)
        {
            _mayBe.Remove(id);
            _outdate();
            Changed?.Invoke();
        }
    }

    /// <inheritdoc/>
    public string? TakeUnsaid()
    {
        var unsaid = _mayBe.Where(v => !v.Value.IsSaid).Select(v => v.Key).Order().ToList();
        unsaid.ForEach(Said);
        return unsaid.Count == 0 ? null : UnsaidWords(unsaid);
    }

    /// <summary>The person was told that it is not known what became of it.</summary>
    internal void Said(int id)
    {
        if (_mayBe.TryGetValue(id, out var sent))
        {
            _mayBe[id] = sent with { IsSaid = true };
            _unsure.Said(_keyOf(id));
            _ = Task.Run(_unsure.Flush);
        }
    }

    private void Ask(TQuestion question)
    {
        Asking = question;
        Asks?.Invoke(question);
        Changed?.Invoke();
    }

    private async Task<bool> IsKnownAsync(TQuestion asked, Func<TQuestion, Task<bool>> ask)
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

    private async Task WriteAsync(TQuestion question, Permission permission)
    {
        var id = question.PullRequest.Id;
        Asking = null;
        Changed?.Invoke();
        var result = new SendResult(SendOutcome.NotSent, "The app could not make it ready to send.");
        StoppedWrite? stop = null;
        try
        {
            (result, stop) = await ReadAndSendAsync(question, permission);
        }
#pragma warning disable CA1031 // The send step tells whatever happens once it has begun. Should it not, it may be there.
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
            Stopped?.Invoke(question.Change, stop);
            return;
        }

        if (result.Outcome == SendOutcome.MayHaveBeenSent)
        {
            _mayBe[id] = new Unheard(question.Change, false, ++_turn.Moment, IsOthers: false);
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
        if (result is { Outcome: SendOutcome.Sent, Text.Length: 0 } && WordsOnceRead(question) is { } more)
        {
            Found?.Invoke(more);
        }

        if (result.Outcome == SendOutcome.ChangedMeanwhile && !IsBusy)
        {
            // Why it was not taken stays beside what was read since.
            _problems[id] = result.Text;
            Changed?.Invoke();
        }
    }

    private async Task<(SendResult Result, StoppedWrite? Stop)> ReadAndSendAsync(TQuestion question, Permission permission)
    {
        PullRequestSnapshot now;
        StoppedWrite? stop;
        Guid me;
        try
        {
            (now, stop) = await ReadAgainAsync(question);
            me = await Connection.GetUserIdAsync(CancellationToken.None);
        }
        catch (AdoApiException ex)
        {
            return (new SendResult(SendOutcome.NotSent, $"Nothing was sent: it could not be read again just before. {Trouble.Of(ex, ReadSubject.PullRequest, Time).Text}"), null);
        }

        if (stop is not null)
        {
            return (new SendResult(SendOutcome.ChangedMeanwhile, stop.Text), stop);
        }

        if (permission.IsOver)
        {
            // Left, or disconnected: nothing is stored of one that does not go.
            return (new SendResult(SendOutcome.NotSent, PullRequestTurn.GoneWords), null);
        }

        // First on the phone: when Android stops the app before the answer, the next start says that it may have been sent.
        _unsure.Note(_keyOf(now.Id), question.Change.ToString());
        if (!await Task.Run(_unsure.Flush))
        {
            return (new SendResult(SendOutcome.NotSent, "Nothing was sent: the phone could not store that it may be, and it does that before it sends. Try again."), null);
        }

        return await SendAsync(question, permission, now, me) switch
        {
            SendResult sent => (sent, null),
            SendIsBusy => (new SendResult(SendOutcome.NotSent, "Nothing was sent: a comment or a change is on its way. Try again when it is sent."), null),
        };
    }

    /// <summary>One that may have arrived.</summary>
    /// <param name="Change">What was sent.</param>
    /// <param name="IsSaid">The person was told.</param>
    /// <param name="Since">The moment from which on a read says what became of it.</param>
    /// <param name="IsOthers">The session before this one sent it, or the app before Android stopped it.</param>
    private readonly record struct Unheard(TChange Change, bool IsSaid, int Since, bool IsOthers);
}
