using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// The question before a deployment as a screen over the one it was chosen on, and where the person is when it has ended: at the run, or back
/// at the choice with the reason. A screen that is closed, or that something came over, is a question that is not asked any more.
/// </summary>
internal sealed class DeploySheets
{
    private readonly PhoneApp _app;

    internal DeploySheets(PhoneApp app)
    {
        _app = app;
        app.Navigation.Changed += Withdraw;
    }

    /// <summary>The app is connected anew.</summary>
    internal void Follow(PhoneSession session)
    {
        session.Starts.HasScreenLock = _app.Environment.HasScreenLock;
        session.Starts.Asks += question => Ask(session, question);
        session.Starts.Ended += (question, sent) => Ended(session, question, sent);
    }

    private void Ask(PhoneSession session, DeployQuestion question)
    {
        if (_app.Session == session && _app is { Front: PhoneFront.Screens, IsAway: false } && _app.Navigation.Top is DeployScreen { Kind: var kind, Target: var target }
            && session.Team?.Deploy(new DeployScreen(kind, target))?.Plan?.Target.Key == question.Plan.Target.Key)
        {
            _app.Navigation.Push(new DeployAskScreen(question));
        }
        else
        {
            session.Starts.Withdraw();
        }
    }

    private void Withdraw()
    {
        if (_app.Session?.Starts is { Asking: { } question } starts && _app.Navigation.Top != new DeployAskScreen(question))
        {
            starts.Withdraw();
        }
    }

    private void Ended(PhoneSession session, DeployQuestion question, RunSent sent)
    {
        var outcome = sent.Result.Outcome;
        var words = outcome switch
        {
            SendOutcome.Sent => $"Started {question.Subject}.",
            SendOutcome.MayHaveBeenSent => DeploymentStarts.NotKnown(question.Subject),
            SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.Refused or SendOutcome.TokenRefused =>
                $"{question.Subject}: {sent.Result.Text}",
        };
        if (_app.Session == session && _app.IsDisconnecting)
        {
            // It waited for this. What became of it is said where it connects again.
            _app.WaitedFor(outcome switch
            {
                SendOutcome.Sent => "Your last deployment was started.",
                SendOutcome.MayHaveBeenSent => PhoneApp.RunNotHeard,
                SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.Refused or SendOutcome.TokenRefused => "Your last deployment was not started.",
            });
            return;
        }

        if (_app.Session != session)
        {
            _app.Projects.Heard(session, outcome, words);
            return;
        }

        var isOnTop = _app.Navigation.Top is DeployAskScreen { Question: var shown } && shown == question;
        var isThere = isOnTop && _app.Navigation.Stack.Any(s => s is DeployScreen);
        if (isOnTop)
        {
            _app.Navigation.EndDeployment(question, sent.Started is { Run.Id: var run } ? new RunScreen(run) : null);
        }

        // Back at the choice the reason stands there; anywhere else it is a line over whatever is on the screen by now.
        if (outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent || !isThere)
        {
            _app.Say(words, outcome == SendOutcome.MayHaveBeenSent ? () => session.Starts.Said(question.Plan.Pipeline) : null);
        }

        _app.RaiseChanged();
    }
}
