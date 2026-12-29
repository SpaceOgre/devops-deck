using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone;

/// <summary>Removing everything from the phone, which waits for an answer to an approval that is on its way.</summary>
public sealed partial class PhoneApp
{
    internal const string NotHeard = "The app did not hear whether your last answer to an approval arrived. Look at the run in the browser.";

    internal const string VoteNotHeard = "The app did not hear whether your last vote arrived. Look at the pull request in the browser.";

    internal const string VoteNotSent = "Your last vote was not sent.";

    // What became of a vote, or another write to a pull request, that ended while it waited for the answer to an approval.
    private string? _writeWords;

    // How many times it began to wait: the limit of one that was called off does not end the next.
    private int _waits;

    /// <summary><see cref="Disconnect"/> waits until the answer to an approval that is on its way has ended.</summary>
    public bool IsDisconnecting { get; private set; }

    /// <summary>How long it waits at the most. The start of an answer is under the 60 seconds of a request; one that stops in its middle ends by itself never.</summary>
    internal TimeSpan WaitsAtMost { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Removes the token, the lists, the comments that are not sent, the team profile and the settings from the phone. The token itself still works in Azure DevOps: only
    /// the person can revoke it there. The token goes first, and what cannot be removed keeps nothing else from going: the
    /// screen says so.
    /// </summary>
    public void Disconnect()
    {
        if (IsDisconnecting)
        {
            return;
        }

        // A vote or another write to a pull request that has not gone out does not go any more either.
        _writeWords = null;
        LeavePullRequestWrites();
        if (Session?.Answers is { IsAnySending: true } answers)
        {
            // One that has not gone out yet does not go any more. Of one that has, nothing would be left that says that it may have been sent.
            answers.Leave();
            IsDisconnecting = true;
            _ = Try(() => Set(s => s with { LeftUnheard = true }));
            _ = EndLateAsync(answers);
            return;
        }

        // From the lock too, when Android stopped the app while it waited.
        EndDisconnect(Settings.LeftUnheard ? NotHeard : null);
    }

    /// <param name="answer">What became of the answer it waited for, or null when there was none.</param>
    internal void EndDisconnect(string? answer)
    {
        IsDisconnecting = false;
        var key = KeyOf(Settings.Connection?.Organisation);
        var write = Session?.PullRequestWrites.Select(w => w.LeftWords).FirstOrDefault(w => w is not null) ?? _writeWords;
        var isTokenGone = Try(() => Environment.Secrets.Delete(key));
        Session?.Dispose();
        Session = null;
        Links.Forget();
        ForgetImage();
        _pullChoices.Clear();

        // Android may stop the app before anybody has seen it.
        Settings = new PhoneSettings { LeftUnheard = answer == NotHeard };
        var isRestGone = Try(() => Write(Settings)) & Try(Lists.DeleteAll) & Try(Texts.DeleteAll) & Try(Unsure.DeleteAll) & Profiles.ForgetAll();
        Lists.Turn(Settings.RememberLists);
        _ = Try(() => Texts.Turn(Settings.RememberLists));
        _ = Try(() => Unsure.Turn(Settings.RememberLists));
        _words = null;
        Navigation.Go(Place.MyWork);

        // Also from the lock, on a phone without a screen lock any more: there is nothing left to lock.
        (IsLocked, _isStarted) = (false, true);
        Begin(ConnectFlow.New(this, Joined(Joined(LeftWords(isTokenGone, isRestGone), answer), write)));
    }

    /// <summary>A vote or another write to a pull request has ended while it waited: the screen that connects again says how.</summary>
    internal void PullRequestWriteEnded(string words) => _writeWords = IsDisconnecting ? words : null;

    // One of them that has not gone out does not go any more.
    private void LeavePullRequestWrites()
    {
        foreach (var write in Session?.PullRequestWrites ?? [])
        {
            write.Leave();
        }
    }

    private static string? Joined(string? first, string? second) => first is null ? second : second is null ? first : $"{first} {second}";

    private async Task EndLateAsync(Writing.ApprovalAnswers answers)
    {
        var wait = ++_waits;
        await Task.Delay(WaitsAtMost, Environment.Time);
        if (IsDisconnecting && wait == _waits)
        {
            EndDisconnect(answers.IsAnyOut ? NotHeard : "Your last answer to an approval was not sent.");
        }
    }

    // A token or a project that is chosen while it waits is what the person wants now: nothing is removed under it.
    private void StayConnected()
    {
        if (IsDisconnecting)
        {
            IsDisconnecting = false;
            _ = Try(() => Set(s => s with { LeftUnheard = false }));
        }
    }
}
