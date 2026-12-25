using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// The question before a vote, and why one was not sent, as sheets over the pull request, and the line that says how a vote ended.
/// A sheet that is closed, however it was closed, is a question that is not asked any more; and the other way round.
/// </summary>
internal sealed class VoteSheets
{
    private readonly PhoneApp _app;

    internal VoteSheets(PhoneApp app)
    {
        _app = app;
        app.Navigation.Changed += Withdraw;
    }

    /// <summary>The app is connected anew.</summary>
    internal void Follow(PhoneSession session)
    {
        session.Votes.HasScreenLock = _app.Environment.HasScreenLock;
        session.Votes.Asks += question => Ask(session, question);
        session.Votes.Changed += () => Close(session);
        session.Votes.Stopped += stop => Stopped(session, stop);
        session.Votes.Ended += (question, result) => Ended(session, question, result);
    }

    private bool IsOnTop(PhoneSession session, int id) =>
        _app.Session == session && _app is { Front: PhoneFront.Screens, IsAway: false } && _app.Navigation.Top is PullRequestScreen { Id: var shown } && shown == id;

    private void Ask(PhoneSession session, VoteQuestion question)
    {
        if (IsOnTop(session, question.PullRequest.Id))
        {
            _app.Navigation.Push(new VoteAskSheet(question));
        }
        else
        {
            session.Votes.Withdraw();
        }
    }

    private void Withdraw()
    {
        if (_app.Session?.Votes is { Asking: { } question } votes && !_app.Navigation.Stack.Contains(new VoteAskSheet(question)))
        {
            votes.Withdraw();
        }
    }

    private void Close(PhoneSession session)
    {
        if (_app.Session == session && _app.Navigation.Top is VoteAskSheet { Question: var shown } && shown != session.Votes.Asking)
        {
            _ = _app.Navigation.Back();
        }
    }

    private void Stopped(PhoneSession session, VoteStop stop)
    {
        if (IsOnTop(session, stop.Id))
        {
            _app.Navigation.Push(new VoteStoppedSheet(stop));
        }
        else if (_app.Session is not null)
        {
            _app.Say($"Your vote on !{stop.Id} was not sent. {stop.Text}");
        }

        _app.VoteEnded(PhoneApp.VoteNotSent);
        _app.RaiseChanged();
    }

    // The page says why too; this is over whatever is on the screen by now.
    private void Ended(PhoneSession session, VoteQuestion question, SendResult result)
    {
        var id = question.PullRequest.Id;
        if (_app.Session is not { } current)
        {
            // Disconnected, which said it by itself.
            return;
        }

        if (current != session)
        {
            // Another token or project was chosen meanwhile, and that session may have taken it for one without an answer.
            if (result.Outcome == SendOutcome.MayHaveBeenSent)
            {
                current.Votes.TakeLate(session.Votes, id, question.Vote);
            }
            else
            {
                current.Votes.Heard(id);
            }
        }

        var isOnTop = IsOnTop(session, id);
        var words = result.Outcome switch
        {
            SendOutcome.Sent => VoteRules.Done(id, question.Vote),
            SendOutcome.MayHaveBeenSent => $"Your vote on !{id} may have been sent: the app did not hear from Azure DevOps. {(isOnTop ? "It is read again." : "Open it to see your vote.")}",
            SendOutcome.Refused when isOnTop => null,
            SendOutcome.Refused => $"Azure DevOps refused your vote on !{id}: the token may not vote, or you may not.",
            SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.TokenRefused =>
                isOnTop ? null : $"Your vote on !{id} was not sent. {result.Text}",
        };
        if (words is not null)
        {
            _app.Say(words, result.Outcome != SendOutcome.MayHaveBeenSent ? null : () =>
            {
                session.Votes.Said(id);
                _app.Session?.Votes.Said(id);
            });
        }

        _app.VoteEnded(result.Outcome switch
        {
            SendOutcome.Sent => VoteRules.Done(id, question.Vote),
            SendOutcome.MayHaveBeenSent => PhoneApp.VoteNotHeard,
            SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.Refused or SendOutcome.TokenRefused => PhoneApp.VoteNotSent,
        });

        if (isOnTop && result.Outcome == SendOutcome.Refused)
        {
            _app.Navigation.Push(new WriteRefusedSheet(IsVote: true));
        }

        _app.RaiseChanged();
    }
}
