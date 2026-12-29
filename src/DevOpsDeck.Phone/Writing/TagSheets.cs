using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Requests;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// Where the person is when a tag has ended: back where the version was, or still at the question with the reason. A screen that is closed,
/// or that something came over, takes back what has not gone out.
/// </summary>
internal sealed class TagSheets
{
    private readonly PhoneApp _app;

    internal TagSheets(PhoneApp app)
    {
        _app = app;
        app.Navigation.Changed += Withdraw;
    }

    /// <summary>The app is connected anew.</summary>
    internal void Follow(PhoneSession session)
    {
        session.Tags.HasScreenLock = _app.Environment.HasScreenLock;
        session.Tags.WasRefused = () => _app.Settings.Shown?.AboutToken?.Writes.FirstOrDefault(w => w.Line == PhoneWrites.TagFor) is { Worked: false };
        session.Tags.Ended += (question, sent) => Ended(session, question, sent);
        session.Tags.Found += words =>
        {
            if (_app.Session == session && !_app.IsDisconnecting)
            {
                _app.Say(words);
                _app.RaiseChanged();
            }
        };
        session.TeamReplaced += () => Close(session);
    }

    // What was read with the profile before is not of this one, and its page is gone.
    private void Close(PhoneSession session)
    {
        if (_app.Session == session && _app.Navigation.CloseTag())
        {
            _app.Say("The team profile was replaced, so the tag you were looking at was closed.");
        }
    }

    private void Withdraw()
    {
        if (_app.Session is { Tags: { Open: { } question } tags } session && !IsShown(session, question))
        {
            tags.Withdraw();
        }
    }

    private bool IsShown(PhoneSession session, TagQuestion question) => _app.Navigation.Top is TagScreen screen && session.Team?.Tag(screen)?.Question == question;

    private void Ended(PhoneSession session, TagQuestion question, SendResult sent)
    {
        var words = sent.Outcome switch
        {
            SendOutcome.Sent => $"Created the tag {question.Name} on {question.Commit.ShortId}. A tag is removed in the browser.",
            SendOutcome.MayHaveBeenSent => VersionTags.NotKnown(question.Name),
            SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.Refused or SendOutcome.TokenRefused => $"{question.Name}: {sent.Text}",
        };
        if (_app.Session == session && _app.IsDisconnecting)
        {
            // It waited for this. What became of it is said where it connects again.
            _app.WaitedFor(sent.Outcome switch
            {
                SendOutcome.Sent => "Your last tag was created.",
                SendOutcome.MayHaveBeenSent => PhoneApp.TagNotHeard,
                SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.Refused or SendOutcome.TokenRefused => "Your last tag was not created.",
            });
            return;
        }

        if (_app.Session != session)
        {
            _app.Projects.Heard(session, sent.Outcome, words);
            return;
        }

        var isShown = IsShown(session, question);
        var isOver = sent.Outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent;
        if (isShown && isOver)
        {
            _app.Navigation.CloseTag();
        }
        else if (isShown && sent.Outcome is SendOutcome.ChangedMeanwhile && _app.Navigation.Top is TagScreen screen)
        {
            _ = session.Team!.Tag(screen)!.ReadAgainAsync(sent.Text);
        }

        if (isOver || !isShown)
        {
            _app.Say(words, sent.Outcome == SendOutcome.MayHaveBeenSent ? session.Tags.Said : null);
        }

        _app.RaiseChanged();
    }
}
