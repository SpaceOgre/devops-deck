using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Team;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// Starting a deployment: checked by Azure DevOps first (<see cref="CheckAsync"/>, which starts nothing), then asked about, then who the
/// person is, then sent once (<see cref="ConfirmAsync"/>). Each is for a tap and nothing else.
/// <para>Between Android's yes and the send everything the person was told is read again and has to be the same. No deployment is ever sent
/// again by itself, and none goes through the same pipeline while it is not known what became of the last one.</para>
/// </summary>
public sealed class DeploymentStarts
{
    internal const string NoScreenLock =
        "This phone has no screen lock, and the app asks who you are before each deployment. Set one in Android's settings, or use the desktop app.";

    private const string NothingStarted = "Nothing was started";

    private readonly SendStep _send;
    private readonly UnsureChanges _unsure;
    private readonly Func<int, ChangeFor> _keyOf;
    private readonly Func<IDeploymentReads> _reads;
    private readonly TimeProvider _time;
    private readonly Action _outdate;

    // The pipelines through which one may have been started, since which moment, and what to say after the last try.
    private readonly Dictionary<int, (UnsureState Started, int Since)> _mayBe = [];
    private readonly Dictionary<int, string> _problems = [];

    // From the tap that confirms until the end: no second one goes beside it.
    private DeployQuestion? _confirmed;
    private RunPermission? _permission;

    // How often the app was left or locked, or a question closed: what was begun before is not gone on with.
    private int _left;

    /// <param name="send">What sends.</param>
    /// <param name="unsure">Where it is stored that one may have been started.</param>
    /// <param name="keyOf">Which pipeline that is of.</param>
    /// <param name="reads">What the last look reads.</param>
    /// <param name="time">The clock.</param>
    /// <param name="outdate">Tells every page that a run was started, or may have been.</param>
    internal DeploymentStarts(SendStep send, UnsureChanges unsure, Func<int, ChangeFor> keyOf, Func<IDeploymentReads> reads, TimeProvider time, Action outdate) =>
        (_send, _unsure, _keyOf, _reads, _time, _outdate) = (send, unsure, keyOf, reads, time, outdate);

    public event Action? Changed;

    /// <summary>A deployment was checked, and is asked about (<see cref="Asking"/>).</summary>
    internal event Action<DeployQuestion>? Asks;

    /// <summary>One has ended, whether its screen is still shown or not.</summary>
    internal event Action<DeployQuestion, RunSent>? Ended;

    /// <summary>What is asked now, until Android has said who it is, or the question is closed; else null.</summary>
    public DeployQuestion? Asking { get; private set; }

    /// <summary>Whether the phone has a screen lock to ask for. Without a word from the phone it has none.</summary>
    public Func<bool> HasScreenLock { get; set; } = static () => false;

    /// <summary>Start deployments is on, and this is the connection there is.</summary>
    public bool IsOn => _send.MayStartDeployments();

    /// <summary>Azure DevOps is asked whether the run can start.</summary>
    public bool IsChecking { get; private set; }

    /// <summary>Android's question is there now, or a deployment is on its way.</summary>
    public bool IsBusy => _confirmed is not null;

    /// <summary>How many have ended without being known. A read begun before the last one says nothing about it.</summary>
    internal int Moment { get; private set; }

    /// <summary>A deployment is on its way: looked at once more, or sent.</summary>
    internal bool IsAnySending => _confirmed is not null && Asking is null;

    /// <summary>One has gone out and nothing was heard of it yet: it may have started.</summary>
    internal bool IsAnyOut => _permission is { WasUsed: true };

    /// <summary>The deployment that has not ended, or null.</summary>
    internal OnItsWay? OnItsWay => !IsAnySending || _confirmed is not { } confirmed ? null
        : new(confirmed, $"The deployment of {confirmed.Subject} is being started.", IsAnyOut ? NotKnown(confirmed.Subject) : $"{NothingStarted}: {confirmed.Subject} was not sent.");

    /// <summary>This one is on its way.</summary>
    public bool IsSending(DeployQuestion question) => _confirmed == question && Asking is null;

    /// <summary>Whether a pipeline may have started a run that the app did not hear of.</summary>
    internal bool IsUnsure(int pipeline) => _mayBe.ContainsKey(pipeline);

    /// <summary>Why nothing goes through this pipeline now; null when it can.</summary>
    internal string? WhyNot(int pipeline) =>
        !IsOn ? $"{WriteScopes.StartDeployments} is off in Settings."
        : !HasScreenLock() ? NoScreenLock
        : _mayBe.TryGetValue(pipeline, out var last) ? $"{NotKnown(last.Started.State)} Nothing more can be started through this pipeline until the deployments were read again: pull down there."
        : IsChecking || _confirmed is not null ? "Another deployment is on its way."
        : null;

    /// <summary>What to say of the last try through this pipeline, when nothing came of it; else null.</summary>
    internal string? ProblemOf(int pipeline) => _problems.GetValueOrDefault(pipeline);

    /// <summary>
    /// The person tapped Check it: Azure DevOps says whether the run could start, and then the person is asked. It starts nothing. One whose
    /// answer comes after the app was left, or the screen closed, is not asked about.
    /// </summary>
    /// <param name="plan">What was chosen, with the targets as they are shown.</param>
    /// <param name="targets">Every target, as they are shown.</param>
    /// <param name="what">What is deployed.</param>
    /// <param name="parts">Its parts, on or off.</param>
    internal async Task CheckAsync(QueuedRunPlan plan, IReadOnlyList<TargetDeployments> targets, string what, IReadOnlyList<DeployPartChoice> parts)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (Asking is not null || IsBusy || IsChecking || WhyNot(plan.Pipeline) is not null || plan.Problem is not null || plan.Body is null)
        {
            return;
        }

        _problems.Remove(plan.Pipeline);
        IsChecking = true;
        Changed?.Invoke();
        var left = _left;
        string? problem;
        try
        {
            problem = await _send.CheckRunAsync(plan) switch
            {
                RunSent { Result: { Outcome: var outcome, Text: var text } } => outcome == SendOutcome.Sent ? null : text,
                SendIsBusy => $"{NothingStarted}: a comment or a change is on its way. Try again when it is sent.",
            };
        }
#pragma warning disable CA1031 // The check starts nothing, so whatever happens to it is a line on the screen.
        catch (Exception)
#pragma warning restore CA1031
        {
            problem = $"{NothingStarted}: the app could not ask Azure DevOps to check the run.";
        }
        finally
        {
            IsChecking = false;
        }

        if (problem is not null)
        {
            _problems[plan.Pipeline] = problem;
        }
        else if (left == _left && IsOn && ReferenceEquals(_reads().Connection, plan.Connection))
        {
            Asking = new DeployQuestion(plan, targets, what, parts);
            Asks?.Invoke(Asking);
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// The person tapped the button of the question. Every name has to be typed, and then Android asks who they are: only its yes, while the
    /// app stays in front with this question open, lets this one run go. A second tap does nothing, nor one on a question that is not asked
    /// any more.
    /// </summary>
    /// <param name="asked">The question whose button it was.</param>
    /// <param name="ask">Android's own question; false when nobody was known.</param>
    public async Task ConfirmAsync(DeployQuestion asked, Func<DeployQuestion, Task<bool>> ask)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(ask);
        if (Asking != asked || IsBusy || !asked.IsReady)
        {
            return;
        }

        if (WhyNot(asked.Plan.Pipeline) is { } why)
        {
            asked.Problem = why;
            Changed?.Invoke();
            return;
        }

        _confirmed = asked;
        asked.Problem = null;
        Changed?.Invoke();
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

        // The box may have been written in while Android asked.
        if (!isKnown || left != _left || Asking != asked || !asked.IsReady)
        {
            _confirmed = null;
            asked.Problem = !isKnown ? $"{NothingStarted}: the phone did not say who you are."
                : left != _left ? $"{NothingStarted}: the app was left while it asked who you are."
                : $"{NothingStarted}: the name was changed meanwhile.";
            Changed?.Invoke();
            return;
        }

        _permission = new RunPermission(asked.Plan.Pipeline, asked.Body, _time);
        await StartAsync(asked, _permission);
    }

    /// <summary>The question is closed.</summary>
    internal void Withdraw()
    {
        Asking = null;
        _left++;
    }

    /// <summary>The app was left, or is locked, or the switch is off: who was there a moment ago may not be there now. What has gone out already goes on.</summary>
    internal void Leave()
    {
        _left++;
        _permission?.End();
    }

    /// <summary>The screen was left: why the last one did not start is old.</summary>
    internal void Forget() => _problems.Clear();

    /// <summary>The deployments were read whole, begun at <paramref name="moment"/>: what became of a run without a word is among them, when that was after it.</summary>
    internal void Seen(int moment)
    {
        var known = _mayBe.Where(m => moment >= m.Value.Since).ToList();
        if (known.Count == 0)
        {
            return;
        }

        foreach (var (pipeline, last) in known)
        {
            _mayBe.Remove(pipeline);
            _unsure.Note(_keyOf(pipeline), null);

            // A read right after a time-out can be before the run: more than what was read is not known.
            _problems[pipeline] = $"The deployments were read again. If {last.Started.State} is not on its way there, it may still turn up: look at the pipeline's runs before you start it again.";
        }

        _ = Task.Run(_unsure.Flush);
        Changed?.Invoke();
    }

    /// <summary>Takes what was stored before the app was stopped, of runs without a word.</summary>
    internal void Take(IReadOnlyList<(ChangeFor Item, UnsureState Started)> stored)
    {
        foreach (var (item, started) in stored)
        {
            _mayBe[item.Id] = (started, 0);
        }
    }

    /// <summary>What the person was not told yet of runs without a word, once; or null.</summary>
    internal string? TakeUnsaid()
    {
        var unsaid = _mayBe.Where(m => !m.Value.Started.IsSaid).ToList();
        unsaid.ForEach(m => Said(m.Key));
        return unsaid is [var (_, first), ..] ? NotKnown(first.Started.State) : null;
    }

    /// <summary>The person was told that it is not known whether a run was started.</summary>
    internal void Said(int pipeline)
    {
        if (_mayBe.TryGetValue(pipeline, out var last))
        {
            _mayBe[pipeline] = last with { Started = last.Started with { IsSaid = true } };
            _unsure.Said(_keyOf(pipeline));
            _ = Task.Run(_unsure.Flush);
        }
    }

    /// <summary>The words for a run whose answer did not come.</summary>
    internal static string NotKnown(string subject) => $"It is not known whether the run was started ({subject}): the app did not hear from Azure DevOps. Look at the pipeline's runs.";

    private async Task StartAsync(DeployQuestion question, RunPermission permission)
    {
        var pipeline = question.Plan.Pipeline;
        Asking = null;
        _problems.Remove(pipeline);
        Changed?.Invoke();
        var sent = new RunSent(new SendResult(SendOutcome.NotSent, $"{NothingStarted}: the app could not make it ready to send."));
        try
        {
            sent = await SendAsync(question, permission);
        }
#pragma warning disable CA1031 // The send step tells whatever happens once it has begun. Should it not, the run may be there.
        catch (Exception)
#pragma warning restore CA1031
        {
            sent = permission.WasUsed ? new RunSent(new SendResult(SendOutcome.MayHaveBeenSent)) : sent;
        }
        finally
        {
            permission.End();
            (_permission, _confirmed) = (null, null);
        }

        // First what keeps the button off, then that it is not on its way any more.
        var outcome = sent.Result.Outcome;
        if (outcome == SendOutcome.MayHaveBeenSent)
        {
            _mayBe[pipeline] = (new UnsureState(question.Subject), ++Moment);
        }
        else
        {
            _unsure.Note(_keyOf(pipeline), null);
            if (sent.Started is { } started)
            {
                question.Plan.Announce(started);
            }
            else
            {
                _problems[pipeline] = sent.Result.Text;
            }
        }

        if (outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent or SendOutcome.ChangedMeanwhile)
        {
            _outdate();
        }

        Changed?.Invoke();
        Ended?.Invoke(question, sent);

        // Not a moment later: an app that is stopped now would say at its next start that this may have been started.
        await Task.Run(_unsure.Flush);
    }

    private async Task<RunSent> SendAsync(DeployQuestion question, RunPermission permission)
    {
        var plan = question.Plan;
        var reads = _reads();
        if (await DeployLastLook.RunAsync(plan, reads, CancellationToken.None, question.Others) is SomethingChanged { Message: var changed })
        {
            return new RunSent(new SendResult(SendOutcome.ChangedMeanwhile, changed));
        }

        if (permission.IsOver)
        {
            // Left, or disconnected: nothing is stored of one that does not go.
            return NotSent(RunPermission.GoneWords);
        }

        // First on the phone: when Android stops the app before the answer, the next start says that it may have been started.
        _unsure.Note(_keyOf(plan.Pipeline), question.Subject);
        if (!await Task.Run(_unsure.Flush))
        {
            return NotSent($"{NothingStarted}: the phone could not store that a run may be started, and it does that before it sends one. Try again.");
        }

        // Another project or profile meanwhile: this plan is not of it.
        return !ReferenceEquals(reads.Connection, plan.Connection) ? NotSent($"{NothingStarted}: the connection or its team profile changed.")
            : await _send.StartRunAsync(permission, plan) switch
            {
                RunSent sent => sent,
                SendIsBusy => NotSent($"{NothingStarted}: a comment or a change is on its way. Try again when it is sent."),
            };
    }

    private static RunSent NotSent(string why) => new(new SendResult(SendOutcome.NotSent, why));
}
