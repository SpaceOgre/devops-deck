using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// Answering an approval that waits for the person: asked first (<see cref="Tap"/>), then who they are, then sent once
/// (<see cref="ConfirmAsync"/>). Both are for a tap and nothing else.
/// <para>Between Android's yes and the answer everything the person was told is read again and has to be the same. No answer is
/// ever sent again by itself, and none is offered again while it is not known what became of the last one.</para>
/// </summary>
public sealed class ApprovalAnswers
{
    internal const string NoScreenLock =
        "This phone has no screen lock, and the app asks who you are before each answer. Set one in Android's settings, or answer in the browser.";

    private readonly SendStep _send;
    private readonly UnsureChanges _unsure;
    private readonly KeptTexts _texts;
    private readonly Func<Guid, ChangeFor> _keyOf;
    private readonly Func<Guid, bool, KeptFor> _textOf;
    private readonly AnsweredApprovals _answered;
    private readonly TimeProvider _time;
    private readonly Action<ApprovalSnapshot, bool> _outdate;

    // The approvals whose answer may have arrived, since which moment, and why the last answer to one did not happen.
    private readonly Dictionary<Guid, (UnsureState Answer, int Since)> _mayBe = [];
    private readonly Dictionary<Guid, string> _problems = [];

    // Those whose last answer Azure DevOps refused, for as long as that is said.
    private readonly HashSet<Guid> _refused = [];

    // From the tap that confirms until the end: no second one goes beside it.
    private AnswerQuestion? _confirmed;
    private AnswerPermission? _permission;

    // How often the app was left or locked, or a question closed: what was begun before is not gone on with.
    private int _left;

    /// <param name="send">What sends.</param>
    /// <param name="unsure">Where it is stored that one may have been sent.</param>
    /// <param name="texts">Where a comment that is not sent is kept.</param>
    /// <param name="keyOf">Which approval that is of.</param>
    /// <param name="textOf">Which approval a kept comment is of, and whether it goes with a yes.</param>
    /// <param name="answered">What was answered since the app started.</param>
    /// <param name="time">The clock.</param>
    /// <param name="outdate">Tells every page that an approval was answered, or may have been.</param>
    internal ApprovalAnswers(
        SendStep send, UnsureChanges unsure, KeptTexts texts, Func<Guid, ChangeFor> keyOf, Func<Guid, bool, KeptFor> textOf, AnsweredApprovals answered, TimeProvider time, Action<ApprovalSnapshot, bool> outdate)
    {
        (_send, _unsure, _texts, _keyOf, _textOf, _answered, _time, _outdate) = (send, unsure, texts, keyOf, textOf, answered, time, outdate);
        _answered.Time = time;
    }

    public event Action? Changed;

    /// <summary>An answer is asked about (<see cref="Asking"/>).</summary>
    internal event Action<AnswerQuestion>? Asks;

    /// <summary>An answer has ended, whether its page is still shown or not.</summary>
    internal event Action<AnswerQuestion, SendResult>? Ended;

    /// <summary>What is asked now, until Android has said who it is, or the question is closed; else null.</summary>
    public AnswerQuestion? Asking { get; private set; }

    /// <summary>Whether the phone has a screen lock to ask for. Without a word from the phone it has none.</summary>
    public Func<bool> HasScreenLock { get; set; } = static () => false;

    /// <summary>How many answers have ended without being known. A read begun before the last one says nothing about it.</summary>
    internal int Moment { get; private set; }

    /// <summary>Android's question is there now, or an answer is on its way.</summary>
    public bool IsBusy => _confirmed is not null;

    /// <summary>The answer to this approval is on its way.</summary>
    public bool IsSending(Guid id) => _confirmed is { } confirmed && Asking is null && confirmed.Page.Id == id;

    /// <summary>An answer to any approval is on its way.</summary>
    internal bool IsAnySending => _confirmed is not null && Asking is null;

    /// <summary>The answer that has not ended, or null.</summary>
    internal OnItsWay? OnItsWay => !IsAnySending || _confirmed is not { Approval.StageOf: var stage } ? null
        : new(_confirmed, $"Your answer to {stage} is being sent.", IsAnyOut
            ? $"Your answer to {stage} may have been sent: the app did not hear from Azure DevOps. Look at it before you answer again."
            : $"Your answer to {stage} was not sent.");

    /// <summary>One has gone out and nothing was heard of it yet: it may be there.</summary>
    internal bool IsAnyOut => _permission is { WasUsed: true };

    /// <summary>Azure DevOps refused the last answer to this approval: the browser is the way that is left.</summary>
    public bool IsRefused(Guid id) => _refused.Contains(id);

    /// <summary>It is not known whether the last answer to this approval arrived.</summary>
    public bool IsUnsure(Guid id) => _mayBe.ContainsKey(id);

    /// <summary>What to say on its page of the last answer, when it did not happen or nobody knows; else null.</summary>
    public string? WordsOf(Guid id) => IsSending(id) ? null
        : _mayBe.TryGetValue(id, out var sent) ? $"It may have been sent: the app did not hear whether Azure DevOps has your answer ({sent.Answer.State}). Pull down to read the approval again."
        : _problems.GetValueOrDefault(id);

    /// <summary>Whether an approval can be answered now, or why not. For both answers alike.</summary>
    public ActionAvailability Check(ApprovalPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.Shown is not { } approval)
        {
            return ActionAvailability.Unavailable("It is not read yet.");
        }

        if (IsSending(page.Id))
        {
            return ActionAvailability.Unavailable("Your answer is being sent.");
        }

        if (_mayBe.ContainsKey(page.Id))
        {
            return ActionAvailability.Unavailable("Your last answer may have been sent. It can be answered again only when the approval was read and still waits for you.");
        }

        if (page is { HasButtons: true, WhyNotRead: { } notRead })
        {
            return ActionAvailability.Unavailable(notRead);
        }

        return ApprovalAnswerRules.Check(approval) is { CanRun: false } no
                ? no.Reason == ApprovalRules.NotReadReason(approval) && page.WhyNotRead is { } unread ? ActionAvailability.Unavailable(unread) : no
            : !page.HasButtons ? ActionAvailability.Unavailable("It waits for others. Answer for them in the browser.")
            : !HasScreenLock() ? ActionAvailability.Unavailable(NoScreenLock)
            : _confirmed is not null ? ActionAvailability.Unavailable("Another answer is on its way.")
            : ActionAvailability.Available;
    }

    /// <summary>The person tapped Approve or Reject: it is asked about, and nothing is sent. What is not as fresh as it has to be is read again instead.</summary>
    public void Tap(ApprovalPage page, bool approves)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (Asking is not null || IsBusy)
        {
            return;
        }

        if (!Check(page).CanRun || page.Shown is not { } approval)
        {
            _ = page.OpenAsync();
            Changed?.Invoke();
            return;
        }

        Forget(page.Id);
        Asking = new AnswerQuestion(page, approval, approves, page.Connection.Profile) { Comment = _texts.Find(_textOf(page.Id, approves))?.Text ?? string.Empty };
        Asks?.Invoke(Asking);
        Changed?.Invoke();
    }

    /// <summary>The comment in the box is this now. It is kept until it is sent.</summary>
    public void Write(AnswerQuestion question, string text)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(text);
        if (question == Asking && !IsBusy)
        {
            question.Comment = text;
            _texts.Keep(_textOf(question.Page.Id, question.Approves), new KeptText(text));
        }
    }

    /// <summary>
    /// The person tapped the button of the question. Android asks who they are, and only its yes, while the app stays in front with
    /// this question open, lets this one answer go. A second tap does nothing, nor one on a question that is not asked any more.
    /// </summary>
    /// <param name="asked">The question whose button it was.</param>
    /// <param name="ask">Android's own question; false when nobody was known.</param>
    public async Task ConfirmAsync(AnswerQuestion asked, Func<AnswerQuestion, Task<bool>> ask)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(ask);
        if (Asking != asked || IsBusy || !asked.IsReady)
        {
            return;
        }

        if (!HasScreenLock())
        {
            asked.Problem = NoScreenLock;
            Changed?.Invoke();
            return;
        }

        _confirmed = asked;
        asked.Problem = null;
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

        if (!isKnown || left != _left || Asking != asked)
        {
            _confirmed = null;
            asked.Problem = isKnown ? "The app was left while it asked who you are, so nothing was sent." : "Nothing was sent: the phone did not say who you are.";
            Changed?.Invoke();
            return;
        }

        _permission = new AnswerPermission(asked.Page.Id, asked.Status, _time);
        await AnswerAsync(asked, _permission);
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

    /// <summary>The person read it again by hand, or left it: why the last answer did not happen is old.</summary>
    public void Forget(Guid id)
    {
        _problems.Remove(id);
        _refused.Remove(id);
    }

    /// <summary>An approval was read, begun at <paramref name="moment"/>: what became of an answer without a word is known from that, when it was begun after it.</summary>
    internal void Seen(ApprovalSnapshot approval, int moment)
    {
        if (!_mayBe.TryGetValue(approval.Id, out var sent) || moment < sent.Since)
        {
            return;
        }

        _mayBe.Remove(approval.Id);
        _unsure.Note(_keyOf(approval.Id), null);
        if (approval is { Status: ApproverStatus.Pending, MyAnswer: null, ForOthers: false })
        {
            // A read right after a time-out can be before the answer: more than what was read is not known.
            _problems[approval.Id] = $"It was read again and still waits for you. The answer from before ({sent.Answer.State}) may yet arrive.";
            KeepText(approval.Id, approves: true, mayHaveBeenSent: false);
            KeepText(approval.Id, approves: false, mayHaveBeenSent: false);
        }
        else
        {
            _problems.Remove(approval.Id);
            if (approval.MyAnswer is not null)
            {
                DropTexts(approval.Id);
            }
        }

        _ = Task.Run(Flush);
        _outdate(approval, false);
        Changed?.Invoke();
    }

    /// <summary>Takes what was stored before the app was stopped, of answers without a word.</summary>
    internal void Take(IReadOnlyList<(ChangeFor Item, UnsureState Answer)> stored)
    {
        foreach (var (item, answer) in stored)
        {
            _mayBe[item.Approval!.Value] = (answer, 0);
        }
    }

    /// <summary>What the person was not told yet of answers without a word, once; or null.</summary>
    internal string? TakeUnsaid()
    {
        var unsaid = _mayBe.Where(a => !a.Value.Answer.IsSaid).Select(a => a.Key).ToList();
        unsaid.ForEach(Said);
        return unsaid.Count == 0 ? null : "The app did not hear whether your last answer to an approval arrived. Look at the run before you answer again.";
    }

    /// <summary>The person was told that it is not known what became of the answer.</summary>
    internal void Said(Guid id)
    {
        if (_mayBe.TryGetValue(id, out var sent))
        {
            _mayBe[id] = sent with { Answer = sent.Answer with { IsSaid = true } };
            _unsure.Said(_keyOf(id));
            _ = Task.Run(_unsure.Flush);
        }
    }

    private bool Flush() => _unsure.Flush() & _texts.Flush();

    // It is answered, so neither text has an answer to go with any more.
    private void DropTexts(Guid id)
    {
        _texts.Keep(_textOf(id, true), null);
        _texts.Keep(_textOf(id, false), null);
    }

    private void KeepText(Guid id, bool approves, bool mayHaveBeenSent)
    {
        if (_texts.Find(_textOf(id, approves)) is { } text)
        {
            _texts.Keep(_textOf(id, approves), text with { MayHaveBeenSent = mayHaveBeenSent });
        }
    }

    private async Task AnswerAsync(AnswerQuestion question, AnswerPermission permission)
    {
        var id = question.Page.Id;
        Asking = null;
        _problems.Remove(id);
        if (!_answered.TryStart(id))
        {
            _confirmed = null;
            Changed?.Invoke();
            return;
        }

        Changed?.Invoke();
        var sent = new ApprovalSent(new SendResult(SendOutcome.NotSent, "The app could not make it ready to send."));
        try
        {
            sent = await SendAsync(question, permission);
        }
#pragma warning disable CA1031 // The send step tells whatever happens once it has begun. Should it not, the answer may be there.
        catch (Exception)
#pragma warning restore CA1031
        {
            sent = permission.WasUsed ? new ApprovalSent(new SendResult(SendOutcome.MayHaveBeenSent)) : sent;
        }
        finally
        {
            permission.End();
            (_permission, _confirmed) = (null, null);
        }

        // First what keeps the buttons off, then that it is not on its way any more.
        var outcome = sent.Result.Outcome;
        if (outcome == SendOutcome.MayHaveBeenSent)
        {
            _mayBe[id] = (new UnsureState(WordOf(question)), ++Moment);
            KeepText(id, question.Approves, mayHaveBeenSent: true);
        }
        else
        {
            _unsure.Note(_keyOf(id), null);
        }

        if (outcome == SendOutcome.Sent)
        {
            var approval = question.Approval;
            DropTexts(id);
            var answer = AnsweredApprovals.From(sent.Updated, question.Status, _time.GetUtcNow());
            if (answer.Overall == ApproverStatus.Approved)
            {
                question.Page.Completed(approval.Targets);
            }

            _answered.Accepted(id, answer with
            {
                IsJudged = approval.IsJudged,
                OwnNewer = approval.OwnNewer,
                Newer = approval.Newer,
                Guard = approval.Guard,
            });
        }
        else
        {
            _answered.Failed(id);
            if (outcome != SendOutcome.MayHaveBeenSent)
            {
                _problems[id] = sent.Result.Text;
                if (outcome == SendOutcome.Refused)
                {
                    _refused.Add(id);
                }
            }
        }

        if (outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent or SendOutcome.ChangedMeanwhile)
        {
            _outdate(question.Approval, outcome == SendOutcome.Sent);
        }

        Changed?.Invoke();
        Ended?.Invoke(question, sent.Result);

        // Not a moment later: an app that is stopped now would say at its next start that this may have been sent.
        await Task.Run(Flush);
        if (outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent or SendOutcome.ChangedMeanwhile)
        {
            await question.Page.FollowAnswerAsync();
        }
    }

    private static string WordOf(AnswerQuestion question) => question.Approves ? "approved" : "rejected";

    private async Task<ApprovalSent> SendAsync(AnswerQuestion question, AnswerPermission permission)
    {
        var id = question.Page.Id;
        return await question.Page.ReadNowAsync(question.Approval, question.Approves) switch
        {
            ApprovalNotRead missing => new ApprovalSent(new SendResult(SendOutcome.NotSent, $"Nothing was sent: it could not be read again just before. {missing.Why}")),
            ApprovalNow now => WhyNot(question, now) is { } why ? new ApprovalSent(new SendResult(SendOutcome.ChangedMeanwhile, why)) : await SendAsync(id, question, permission, now.Me),
        };
    }

    private async Task<ApprovalSent> SendAsync(Guid id, AnswerQuestion question, AnswerPermission permission, Guid me)
    {
        if (permission.IsOver)
        {
            // Left, or disconnected: nothing is stored of one that does not go.
            return new ApprovalSent(new SendResult(SendOutcome.NotSent, AnswerPermission.GoneWords));
        }

        // First on the phone: when Android stops the app before the answer, the next start says that it may have been sent.
        _unsure.Note(_keyOf(id), WordOf(question));
        KeepText(id, question.Approves, mayHaveBeenSent: true);
        var isStored = await Task.Run(Flush);
        var sent = isStored
            ? await _send.AnswerApprovalAsync(permission, id, question.Status, question.Comment, me) switch
            {
                ApprovalSent answered => answered,
                SendIsBusy => new ApprovalSent(new SendResult(SendOutcome.NotSent, "Nothing was sent: a comment or a change is on its way. Try again when it is sent.")),
            }
            : new ApprovalSent(new SendResult(SendOutcome.NotSent, "Nothing was sent: the phone could not store that it may be answered, and it does that before it sends an answer. Try again."));
        if (sent.Result.Outcome != SendOutcome.MayHaveBeenSent)
        {
            KeepText(id, question.Approves, mayHaveBeenSent: false);
        }

        return sent;
    }

    // Everything that was true when the person said yes still is. Null when it is.
    private static string? WhyNot(AnswerQuestion question, ApprovalNow now)
    {
        var approval = now.Approval;
        if (approval.Details != ApprovalReadState.Read)
        {
            // One that is over has no stage that waits any more: that is said, not that it could not be read.
            return approval.Status == ApproverStatus.Pending && approval.MyAnswer is null
                ? "Nothing was sent: its run, its stage or its targets could not be read again in full. Try again."
                : $"Nothing was sent. {ApprovalAnswerRules.Check(approval).Reason}";
        }

        return ApprovalAnswerRules.Check(approval) is { CanRun: false } no ? $"Nothing was sent. {no.Reason}"
            : approval.ForOthers ? "Nothing was sent: it does not wait for you any more."
            : now.Changed is { } changed ? changed
            : !question.SaysTheSame(new AnswerQuestion(question.Page, approval, question.Approves, question.Page.Connection.Profile))
                ? "Nothing was sent: what you were told has changed since. It is read again. Look at it before you answer."
            : null;
    }
}
