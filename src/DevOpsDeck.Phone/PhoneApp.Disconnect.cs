using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone;

/// <summary>Removing everything from the phone, which waits for an answer to an approval, a deployment or a new tag that is on its way.</summary>
public sealed partial class PhoneApp
{
    internal const string NotHeard = "The app did not hear whether your last answer to an approval arrived. Look at the run in the browser.";

    internal const string RunNotHeard = "The app did not hear whether your last deployment was started. Look at the pipeline's runs in the browser.";

    /// <summary>The same for a roll back, which makes no new run: where to look is the run it is of.</summary>
    internal static string RollBackNotHeard(int run) => $"The app did not hear whether your last roll back was started. Look at run {DeploymentPlan.Number(run)} in the browser.";

    internal const string TagNotHeard = "The app did not hear whether your last tag was created. Look at the repository's tags in the browser.";

    internal const string VoteNotHeard = "The app did not hear whether your last vote arrived. Look at the pull request in the browser.";

    internal const string VoteNotSent = "Your last vote was not sent.";

    // What became of a vote, or another write to a pull request, that ended while it waited for the answer to an approval.
    private string? _writeWords;

    // Of an answer, a deployment and a tag, what became of the one that ended first.
    private string? _firstWords;

    // What to say of a deployment that was not heard of, in the settings as it was when it began to wait.
    private string RunUnheard => Settings.LeftUnheardRollBack is { } run ? RollBackNotHeard(run) : RunNotHeard;

    // What to say after Android stopped the app while it waited.
    private string Unheard => Settings.LeftUnheardIsTag ? TagNotHeard : Settings.LeftUnheardIsRun ? RunUnheard : NotHeard;

    // How many times it began to wait: the limit of one that was called off does not end the next.
    private int _waits;

    /// <summary><see cref="Disconnect"/> waits until the answer to an approval, the deployment or the tag that is on its way has ended.</summary>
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
        (_writeWords, _firstWords) = (null, null);
        LeavePullRequestWrites();
        if (Session is { } session && IsAnySending(session))
        {
            // One that has not gone out yet does not go any more. Of one that has, nothing would be left that says that it may have been sent.
            session.Answers.Leave();
            session.Starts.Leave();
            session.Tags.Leave();
            IsDisconnecting = true;
            var isTag = session.Tags.IsAnyOut || (session.Tags.IsAnySending && !session.Starts.IsAnySending);
            var (isRun, rollBack) = (session.Starts.IsAnySending && !isTag, (session.Starts.OnItsWay?.Write as Writing.DeployQuestion)?.Again?.Run);
            _ = Try(() => Set(s => s with { LeftUnheard = true, LeftUnheardIsRun = isRun, LeftUnheardIsTag = isTag, LeftUnheardRollBack = rollBack }));
            _ = EndLateAsync(session);
            return;
        }

        // From the lock too, when Android stopped the app while it waited.
        EndDisconnect(Settings.LeftUnheard ? Unheard : null);
    }

    private static bool IsAnySending(PhoneSession session) => session.Answers.IsAnySending || session.Starts.IsAnySending || session.Tags.IsAnySending;

    /// <summary>An answer, a deployment or a tag that it waited for has ended. When another is still on its way, it goes on waiting for that one.</summary>
    internal void WaitedFor(string words)
    {
        if (Session is { } session && IsAnySending(session))
        {
            _firstWords = words;
            return;
        }

        EndDisconnect(words);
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
        var isRunUnheard = answer == RunUnheard || _firstWords == RunUnheard;
        var isTagUnheard = answer == TagNotHeard || _firstWords == TagNotHeard;
        Settings = new PhoneSettings
        {
            LeftUnheard = isRunUnheard || isTagUnheard || answer == NotHeard || _firstWords == NotHeard,
            LeftUnheardIsRun = isRunUnheard,
            LeftUnheardIsTag = isTagUnheard,
            LeftUnheardRollBack = isRunUnheard ? Settings.LeftUnheardRollBack : null,
        };
        var isRestGone = Try(() => Write(Settings)) & Try(Lists.DeleteAll) & Try(DeleteMarks) & Try(Texts.DeleteAll) & Try(Unsure.DeleteAll) & Profiles.ForgetAll();
        Lists.Turn(Settings.RememberLists);
        _ = Try(() => Marks.Turn(Settings.RememberLists));
        _ = Try(() => Texts.Turn(Settings.RememberLists));
        _ = Try(() => Unsure.Turn(Settings.RememberLists));
        _words = null;
        Navigation.Go(Place.MyWork);

        // Also from the lock, on a phone without a screen lock any more: there is nothing left to lock.
        (IsLocked, _isStarted) = (false, true);
        Begin(ConnectFlow.New(this, Joined(Joined(LeftWords(isTokenGone, isRestGone), Joined(_firstWords, answer)), write)));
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

    private async Task EndLateAsync(PhoneSession session)
    {
        var wait = ++_waits;
        await Task.Delay(WaitsAtMost, Environment.Time);
        if (IsDisconnecting && wait == _waits)
        {
            var answer = !session.Answers.IsAnySending ? null : session.Answers.IsAnyOut ? NotHeard : "Your last answer to an approval was not sent.";
            var run = !session.Starts.IsAnySending ? null : session.Starts.IsAnyOut ? RunUnheard : "Your last deployment was not started.";
            var tag = !session.Tags.IsAnySending ? null : session.Tags.IsAnyOut ? TagNotHeard : "Your last tag was not created.";

            // Only one has gone out: the one that is kept, for the next start.
            var ends = new[] { answer, run, tag }.OfType<string>().OrderBy(w => w == NotHeard || w == RunUnheard || w == TagNotHeard).ToList();
            _firstWords = ends[..^1].Aggregate(_firstWords, Joined);
            EndDisconnect(ends[^1]);
        }
    }

    // A token or a project that is chosen while it waits is what the person wants now: nothing is removed under it.
    private void StayConnected()
    {
        if (IsDisconnecting)
        {
            IsDisconnecting = false;
            _ = Try(() => Set(s => s with { LeftUnheard = false, LeftUnheardIsRun = false, LeftUnheardIsTag = false, LeftUnheardRollBack = null }));
        }
    }
}
