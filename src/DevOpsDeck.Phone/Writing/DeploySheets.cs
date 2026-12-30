using DevOpsDeck.App.Features.Deployments;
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
        session.Starts.WhyNotAsk = _app.Environment.WhyNotAsk;
        session.Starts.Asks += (question, page) => Ask(session, question, page);
        session.Starts.Ended += (question, sent) => Ended(session, question, sent);
        session.TeamReplaced += () => Close(session);
    }

    // What was chosen with the profile before is not of this one, and its pages are gone.
    private void Close(PhoneSession session)
    {
        if (_app.Session == session && _app.Navigation.CloseDeployments())
        {
            _app.Say("The team profile was replaced, so the deployment you were choosing was closed.");
        }
    }

    private void Ask(PhoneSession session, DeployQuestion question, object page)
    {
        if (_app.Session == session && _app is { Front: PhoneFront.Screens, IsAway: false } && _app.Navigation.Top is DeployScreen screen && session.Team?.Deploy(screen) == page)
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
        if (_app.Session?.Starts is { Open: { } question } starts && _app.Navigation.Top != new DeployAskScreen(question))
        {
            starts.Withdraw();
        }
    }

    private void Ended(PhoneSession session, DeployQuestion question, RunSent sent)
    {
        var outcome = sent.Result.Outcome;

        // That it builds another commit than the one that was sent, or that this is not known: never passed over.
        var commit = question.Sends is QueuedRunPlan plan && sent.Started is { } started && plan.CommitNote(started) is { } note ? $" {note}" : null;
        var words = outcome switch
        {
            SendOutcome.Sent => $"Started {question.Subject}.{commit}",
            SendOutcome.MayHaveBeenSent => DeploymentStarts.NotKnown(question),
            SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.Refused or SendOutcome.TokenRefused =>
                $"{question.Named}: {sent.Result.Text}",
        };
        if (_app.Session == session && _app.IsDisconnecting)
        {
            // It waited for this. What became of it is said where it connects again.
            _app.WaitedFor(outcome switch
            {
                SendOutcome.Sent => $"Your last deployment was started.{commit}",
                SendOutcome.MayHaveBeenSent => question.Again is { Run: var run } ? PhoneApp.RollBackNotHeard(run) : PhoneApp.RunNotHeard,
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
            _app.Navigation.EndDeployment(question, sent.RunId is { } run ? new RunScreen(run) : null);
        }

        // Back at the choice the reason stands there, also when the question was closed; anywhere else it is a line over whatever is on the screen by now.
        var isSaid = isThere || _app.Navigation.Top is DeployScreen screen && session.Team?.Deploy(screen)?.Problem == sent.Result.Text;
        if (outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent || !isSaid)
        {
            _app.Say(words, outcome == SendOutcome.MayHaveBeenSent ? () => session.Starts.Said(question.Pipeline) : null);
        }

        _app.RaiseChanged();
    }
}
