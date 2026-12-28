using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// The question before a write to a pull request, and why one was not sent, as sheets over it, and the line that says how one ended.
/// A sheet that is closed, however it was closed, is a question that is not asked any more; and the other way round.
/// </summary>
/// <typeparam name="TQuestion">How it is asked about.</typeparam>
/// <typeparam name="TChange">What is written.</typeparam>
internal sealed class PullRequestSheets<TQuestion, TChange>
    where TQuestion : PullRequestQuestion<TChange>
    where TChange : struct, Enum
{
    private readonly PhoneApp _app;
    private readonly Func<PhoneSession, PullRequestWrite<TQuestion, TChange>> _of;
    private readonly Func<TQuestion, Screen> _sheet;
    private readonly Func<Screen, TQuestion?> _shown;

    /// <param name="app">The app.</param>
    /// <param name="of">The kind of write it is for.</param>
    /// <param name="sheet">The sheet of a question.</param>
    /// <param name="shown">The question of a sheet; null for any other screen.</param>
    internal PullRequestSheets(PhoneApp app, Func<PhoneSession, PullRequestWrite<TQuestion, TChange>> of, Func<TQuestion, Screen> sheet, Func<Screen, TQuestion?> shown)
    {
        (_app, _of, _sheet, _shown) = (app, of, sheet, shown);
        app.Navigation.Changed += Withdraw;
    }

    /// <summary>The app is connected anew.</summary>
    internal void Follow(PhoneSession session)
    {
        var write = _of(session);
        write.HasScreenLock = _app.Environment.HasScreenLock;
        write.Asks += question => Ask(session, question);
        write.Changed += () => Close(session);
        write.Stopped += (change, stop) => Stopped(session, change, stop);
        write.Found += words => Found(session, words);
        write.Ended += (question, result) => Ended(session, question, result);
    }

    private bool IsOnTop(PhoneSession session, int id) =>
        _app.Session == session && _app is { Front: PhoneFront.Screens, IsAway: false } && _app.Navigation.Top is PullRequestScreen { Id: var shown } && shown == id;

    private void Ask(PhoneSession session, TQuestion question)
    {
        if (IsOnTop(session, question.PullRequest.Id))
        {
            _app.Navigation.Push(_sheet(question));
        }
        else
        {
            _of(session).Withdraw();
        }
    }

    private void Withdraw()
    {
        if (_app.Session is { } session && _of(session) is { Asking: { } question } write && !_app.Navigation.Stack.Contains(_sheet(question)))
        {
            write.Withdraw();
        }
    }

    private void Close(PhoneSession session)
    {
        if (_app.Session == session && _shown(_app.Navigation.Top) is { } shown && shown != _of(session).Asking)
        {
            _ = _app.Navigation.Back();
        }
    }

    private void Stopped(PhoneSession session, TChange change, StoppedWrite stop)
    {
        if (IsOnTop(session, stop.Id))
        {
            _app.Navigation.Push(new StoppedWriteSheet(stop));
        }
        else if (_app.Projects.IsOfOther(session))
        {
            _app.Projects.Heard(session, SendOutcome.NotSent, $"{_of(session).NotSentWordsOf(change, stop.Id)} {stop.Text}");
        }
        else if (_app.Session is not null)
        {
            _app.Say($"{_of(session).NotSentWordsOf(change, stop.Id)} {stop.Text}");
        }

        _app.PullRequestWriteEnded(_of(session).NotSentWords);
        _app.RaiseChanged();
    }

    private void Found(PhoneSession session, string words)
    {
        if (_app.Session == session)
        {
            _app.Say(words);
            _app.RaiseChanged();
        }
    }

    // The page says why too; this is over whatever is on the screen by now.
    private void Ended(PhoneSession session, TQuestion question, SendResult result)
    {
        var (id, write) = (question.PullRequest.Id, _of(session));
        if (_app.Session is not { } current)
        {
            // Disconnected, which said it by itself.
            return;
        }

        var isOfOther = _app.Projects.IsOfOther(session);
        if (current != session && !isOfOther)
        {
            // Another token was chosen meanwhile, and that session may have taken it for one without an answer.
            if (result.Outcome == SendOutcome.MayHaveBeenSent)
            {
                _of(current).TakeLate(write, id, question.Change);
            }
            else
            {
                _of(current).Heard(id);
            }
        }

        var isOnTop = IsOnTop(session, id);
        var done = result.Text.Length > 0 ? result.Text : write.DoneWords(question);
        var words = result.Outcome switch
        {
            SendOutcome.Sent => done,
            SendOutcome.MayHaveBeenSent => $"{write.MayBeWords(question.Change, id)}: the app did not hear from Azure DevOps. {(isOnTop ? "It is read again." : $"Open it to see {write.SeenIn}.")}",
            SendOutcome.Refused when isOnTop => null,
            SendOutcome.Refused => write.RefusedWords(question.Change, id),
            SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.TokenRefused =>
                isOnTop ? null : $"{write.NotSentWordsOf(question.Change, id)} {result.Text}",
        };
        if (isOfOther)
        {
            // Never told to the session of now: the same number is another pull request there.
            _app.Projects.Heard(session, result.Outcome, words ?? string.Empty);
            return;
        }

        if (words is not null)
        {
            _app.Say(words, result.Outcome != SendOutcome.MayHaveBeenSent ? null : () =>
            {
                write.Said(id);
                if (_app.Session is { } now && !_app.Projects.IsOfOther(session))
                {
                    _of(now).Said(id);
                }
            });
        }

        _app.PullRequestWriteEnded(result.Outcome switch
        {
            SendOutcome.Sent => done,
            SendOutcome.MayHaveBeenSent => write.NotHeardWords,
            SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.Refused or SendOutcome.TokenRefused => write.NotSentWords,
        });

        if (isOnTop && result.Outcome == SendOutcome.Refused)
        {
            _app.Navigation.Push(new WriteRefusedSheet(NeedsCode: true));
        }

        _app.RaiseChanged();
    }
}
