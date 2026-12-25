using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// The question before an approval is answered as a sheet over the app's screens, and the line that says how an answer ended. A
/// sheet that is closed, however it was closed, is a question that is not asked any more; and the other way round.
/// </summary>
internal sealed class AnswerSheets
{
    private readonly PhoneApp _app;

    internal AnswerSheets(PhoneApp app)
    {
        _app = app;
        app.Navigation.Changed += Withdraw;
    }

    /// <summary>The app is connected anew.</summary>
    internal void Follow(PhoneSession session)
    {
        session.Answers.HasScreenLock = _app.Environment.HasScreenLock;
        session.Answers.Asks += question => Ask(session, question);
        session.Answers.Changed += () => Close(session);
        session.Answers.Ended += (question, result) => Ended(session, question, result);
    }

    private void Ask(PhoneSession session, AnswerQuestion question)
    {
        if (_app.Session != session || _app.Front != PhoneFront.Screens || _app.Navigation.Top is not ApprovalScreen { Id: var id } || id != question.Page.Id)
        {
            session.Answers.Withdraw();
        }
        else
        {
            _app.Navigation.Push(new ApprovalAskSheet(question));
        }
    }

    private void Withdraw()
    {
        if (_app.Session?.Answers is { Asking: { } question } answers && !_app.Navigation.Stack.Contains(new ApprovalAskSheet(question)))
        {
            answers.Withdraw();
        }
    }

    private void Close(PhoneSession session)
    {
        if (_app.Session == session && _app.Navigation.Top is ApprovalAskSheet { Question: var shown } && shown != session.Answers.Asking)
        {
            _ = _app.Navigation.Back();
        }
    }

    // The page says why too; this is over whatever is on the screen by now.
    private void Ended(PhoneSession session, AnswerQuestion question, SendResult result)
    {
        if (_app.Session != session)
        {
            return;
        }

        if (_app.IsDisconnecting)
        {
            // It waited for this. What became of it is said where it connects again.
            var answer = question.Approves ? "approval" : "rejection";
#pragma warning disable CS8524 // As below.
            _app.EndDisconnect(result.Outcome switch
            {
                SendOutcome.Sent => question.Approves ? "Your approval was sent: a deployment may start." : "Your rejection was sent.",
                SendOutcome.MayHaveBeenSent => PhoneApp.NotHeard,
                SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.Refused or SendOutcome.TokenRefused => $"Your {answer} was not sent.",
            });
#pragma warning restore CS8524
            return;
        }

        var isOnTop = _app.Navigation.Top is ApprovalScreen { Id: var id } && id == question.Page.Id;
        var stage = question.Approval.StageOf;
#pragma warning disable CS8524 // A new way to end is to be named here; a number without a name is none.
        var words = result.Outcome switch
        {
            SendOutcome.Sent => question.Approves ? $"Approved {stage}." : $"Rejected {stage}.",
            SendOutcome.MayHaveBeenSent => $"Your answer to {stage} may have been sent: the app did not hear from Azure DevOps. Look at it before you answer again.",
            SendOutcome.Refused when isOnTop => null,
            SendOutcome.Refused => $"Azure DevOps refused your answer to {stage}: the token may not answer approvals, or you may not.",
            SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.TokenRefused =>
                isOnTop ? null : $"{stage} was not answered. {result.Text}",
        };
#pragma warning restore CS8524
        if (words is not null)
        {
            _app.Say(words, result.Outcome == SendOutcome.MayHaveBeenSent ? () => session.Answers.Said(question.Page.Id) : null);
        }

        if (isOnTop && result.Outcome == SendOutcome.Refused)
        {
            _app.Navigation.Push(new ApprovalRefusedSheet(question.Page.Id));
        }

        _app.RaiseChanged();
    }
}
