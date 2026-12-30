using System.Globalization;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Team;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// Starting a deployment: checked by Azure DevOps first (<see cref="CheckAsync"/>, which starts nothing), then asked about, then who the
/// person is, then sent once (<see cref="ConfirmAsync"/>). Each is for a tap and nothing else.
/// <para>Between Android's yes and the send everything the person was told is read again and has to be the same. No deployment is ever sent
/// again by itself, and none goes through the same pipeline before the deployments were read after one without an answer; what is said of that
/// one stays until its run is seen, or <see cref="MayTurnUpFor"/>.</para>
/// <para>A roll back goes the same way, but for the check, which Azure DevOps does not have for it (<see cref="Ask"/>). It makes no new run: it is
/// seen as a newer attempt of its stage.</para>
/// </summary>
public sealed class DeploymentStarts
{
    /// <summary>For how long a run without an answer may still turn up.</summary>
    internal static readonly TimeSpan MayTurnUpFor = TimeSpan.FromMinutes(15);

    // The phone's clock and that of Azure DevOps are not the same to the second.
    private static readonly TimeSpan _clocksDifferBy = TimeSpan.FromMinutes(1);

    internal static string Refusal(CannotAsk why) => why.Refusal("before each deployment", "use the desktop app");

    internal const string ClosedWords = "Nothing was started: it was closed before it was sent.";
    internal const string CheckAgain = "Azure DevOps answered the check, but the app was left or something else was open. Nothing was started. Check it again.";

    private const string NothingStarted = "Nothing was started";

    private readonly SendStep _send;
    private readonly UnsureChanges _unsure;
    private readonly Func<int, ChangeFor> _keyOf;
    private readonly Func<IDeploymentReads> _reads;
    private readonly TimeProvider _time;
    private readonly Action _outdate;

    // The pipelines through which some may have been started, the oldest first, and what to say after the last try.
    private readonly Dictionary<int, IReadOnlyList<Unheard>> _mayBe = [];
    private readonly Dictionary<int, string> _problems = [];

    // The runs there were in the last whole read, and those started here: none of them is the one without an answer.
    private readonly HashSet<int> _known = [];

    // From the tap that confirms until the end: no second one goes beside it.
    private DeployQuestion? _confirmed;
    private Permission? _permission;

    // Gives up the reads of the last look, while there are any.
    private Func<Task>? _giveUp;
    private Task _givingUp = Task.CompletedTask;
    private bool _isClosed;

    // Whose check is on its way; null when nobody waits for its answer any more.
    private object? _checker;

    // Noted before it is sent and until its answer, with its pipeline: whatever is stored meanwhile has it too.
    private (Unheard Sent, int Pipeline)? _out;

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

    /// <summary>A deployment was checked, and is asked about (<see cref="Asking"/>): by which page.</summary>
    internal event Action<DeployQuestion, object>? Asks;

    /// <summary>One has ended, whether its screen is still shown or not.</summary>
    internal event Action<DeployQuestion, RunSent>? Ended;

    /// <summary>What is asked now, until Android has said who it is, or the question is closed; else null.</summary>
    public DeployQuestion? Asking { get; private set; }

    /// <summary>Why the phone cannot ask who you are, or null. Without a word from the phone it cannot.</summary>
    public Func<CannotAsk?> WhyNotAsk { get; set; } = static () => new CannotAsk.NotBuilt();

    /// <summary>Start deployments is on, and this is the connection there is.</summary>
    public bool IsOn => _send.MayStartDeployments();

    /// <summary>Azure DevOps is asked whether the run can start.</summary>
    public bool IsChecking { get; private set; }

    /// <summary>The same, by this page, which waits for the answer.</summary>
    internal bool IsCheckingFor(object page) => IsChecking && _checker == page;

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
        : new(confirmed, confirmed.Again is null ? $"The deployment of {confirmed.Subject} is being started." : $"{confirmed.Named} is being started.",
            IsAnyOut ? NotKnown(confirmed) : $"{NothingStarted}: {confirmed.Subject} was not sent.");

    /// <summary>The question whose screen is to be open: asked now, or looked at once more, which closing it ends.</summary>
    internal DeployQuestion? Open => Asking ?? _confirmed;

    /// <summary>This one is on its way.</summary>
    public bool IsSending(DeployQuestion question) => _confirmed == question && Asking is null;

    /// <summary>This one has gone out: closing its screen does not take it back.</summary>
    public bool IsOut(DeployQuestion question) => IsSending(question) && IsAnyOut;

    /// <summary>Whether a pipeline may have started a run that the app did not hear of, and the deployments were not read since.</summary>
    internal bool IsUnsure(int pipeline) => Of(pipeline).Any(u => !u.IsRead);

    /// <summary>
    /// What to know of each run without an answer once the deployments were read after it, until it is seen there or enough time has
    /// gone; else null. Nothing that is chosen, and no screen that is left, takes it away.
    /// </summary>
    internal string? MayTurnUp(int pipeline) =>
        Of(pipeline).Where(u => u.IsRead && !IsOld(u)).Select(u => MayTurnUp(u, pipeline)).ToList() is { Count: > 0 } lines ? string.Join('\n', lines) : null;

    private string MayTurnUp(Unheard last, int pipeline) =>
        $"It is not known whether {last.Subject ?? (last.Again is { Run: var of } ? $"a roll back to run {DeploymentPlan.Number(of)}" : $"a run of pipeline {DeploymentPlan.Number(pipeline)}")} was started at {Trouble.Clock(last.At, _time)}. The deployments were read again and do not show it. It may still turn up: look at {WhereToLook(last.Again)} before you start it again.";

    private IReadOnlyList<Unheard> Of(int pipeline) => _mayBe.GetValueOrDefault(pipeline) ?? [];

    /// <summary>Why nothing goes through this pipeline now; null when it can.</summary>
    internal string? WhyNot(int pipeline) =>
        !IsOn ? $"{WriteScopes.StartDeployments} is off in Settings."
        : WhyNotAsk() is { } why ? Refusal(why)
        : IsUnsure(pipeline) ? $"{string.Join(' ', Of(pipeline).Where(u => !u.IsRead).Select(u => NotKnown(u, pipeline)))} Nothing more can be started through this pipeline until the deployments were read again: pull down where you choose what to deploy."
        : _confirmed is { } confirmed ? IsAnyOut ? $"{confirmed.Named} is being started. Closing the screen did not stop it." : "Another deployment is on its way."
        : IsChecking ? "The check before this one is not answered yet."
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
    /// <param name="page">The page it was chosen on: once that is closed (<see cref="Drop"/>), nobody waits for the answer.</param>
    /// <param name="lookFirst">What is read again before Azure DevOps is asked: why it is not asked then, or null. Null for nothing to read.</param>
    internal async Task CheckAsync(
        QueuedRunPlan plan, IReadOnlyList<TargetDeployments> targets, string what, IReadOnlyList<DeployPartChoice> parts, object page, Func<Task<string?>>? lookFirst = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (Asking is not null || IsBusy || IsChecking || WhyNot(plan.Pipeline) is not null || plan.Problem is not null || plan.Body is null)
        {
            return;
        }

        _problems.Remove(plan.Pipeline);
        (IsChecking, _checker) = (true, page);
        Changed?.Invoke();
        var left = _left;
        string? problem;
        try
        {
            problem = lookFirst is null ? null : await lookFirst();

            // Closed, or something else chosen, while it was read: nobody waits for a check any more.
            if (problem is null && _checker == page)
            {
                problem = await _send.CheckRunAsync(plan) switch
                {
                    RunSent { Result: { Outcome: var outcome, Text: var text } } => outcome == SendOutcome.Sent ? null : text,
                    SendIsBusy => $"{NothingStarted}: a comment or a change is on its way. Try again when it is sent.",
                };
            }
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

        var isWaitedFor = _checker == page;
        _checker = null;
        if (isWaitedFor && problem is not null)
        {
            _problems[plan.Pipeline] = problem;
        }
        else if (isWaitedFor)
        {
            if (left == _left && IsOn && ReferenceEquals(_reads().Connection, plan.Connection))
            {
                Asking = new DeployQuestion(plan, targets, what, parts, _time.GetUtcNow(), MayTurnUp(plan.Pipeline));
                Asks?.Invoke(Asking, page);
            }

            if (Asking is null)
            {
                _problems[plan.Pipeline] = CheckAgain;
            }
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// The person tapped Go on: they are asked about the roll back. Nothing is sent, not even a check, as Azure DevOps has none for a stage
    /// that runs again.
    /// </summary>
    /// <param name="plan">What was chosen, with the targets as they are shown.</param>
    /// <param name="page">The page it was chosen on.</param>
    internal void Ask(RollBackPlan plan, object page)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (Asking is not null || plan.Run is not { PipelineId: var pipeline } || WhyNot(pipeline) is not null || plan.Problem is not null
            || !ReferenceEquals(_reads().Connection, plan.Connection))
        {
            return;
        }

        _problems.Remove(pipeline);
        Asking = new DeployQuestion(plan, MayTurnUp(pipeline));
        Asks?.Invoke(Asking, page);
        Changed?.Invoke();
    }

    /// <summary>The page is closed, or something else was chosen on it: nobody waits for its check any more.</summary>
    internal void Drop(object page) => _checker = _checker == page ? null : _checker;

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

        if (WhyNot(asked.Pipeline) is { } why)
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
            if (Asking != asked)
            {
                // Its screen is gone, so it is said where the person is.
                Changed?.Invoke();
                Ended?.Invoke(asked, NotSent(ClosedWords));
                return;
            }

            asked.Problem = !isKnown ? $"{NothingStarted}: the phone did not say who you are."
                : left != _left ? $"{NothingStarted}: the app was left while it asked who you are."
                : $"{NothingStarted}: the name was changed meanwhile.";
            Changed?.Invoke();
            return;
        }

        (_permission, var send) = Permitted(asked);
        await StartAsync(asked, _permission, send);
    }

    // For this one from now on, and what sends it with that.
    private (Permission Permission, Func<Task<RunAnswered>> Send) Permitted(DeployQuestion asked)
    {
        return asked.Sends switch
        {
            QueuedRunPlan run => ToStart(new RunPermission(asked.Pipeline, asked.Body!, _time), run),
            RollBackPlan back => ToRollBack(new RollBackPermission(asked.Again!.Run, back.Target.Target.Stage, _time), back),
        };

        (Permission, Func<Task<RunAnswered>>) ToStart(RunPermission permission, QueuedRunPlan plan) => (permission, () => _send.StartRunAsync(permission, plan));
        (Permission, Func<Task<RunAnswered>>) ToRollBack(RollBackPermission permission, RollBackPlan plan) => (permission, () => _send.RollBackAsync(permission, plan));
    }

    /// <summary>The question is closed: Cancel, back, a link. One that is only looked at once more does not go; one that has gone out is not taken back.</summary>
    internal void Withdraw()
    {
        Asking = null;
        _left++;
        if (_permission is { IsOver: false })
        {
            _isClosed = true;
            End();
        }
    }

    /// <summary>The app was left, or is locked, or the switch is off: who was there a moment ago may not be there now. What has gone out already goes on.</summary>
    internal void Leave()
    {
        _left++;
        End();
    }

    private void End()
    {
        _permission?.End();
        if (_giveUp is { } giveUp)
        {
            // Not from here: whatever waits for the reads would go on inside the tap that closed the screen.
            _giveUp = null;
            _givingUp = giveUp();
        }
    }

    /// <summary>The screen was left: why the last one did not start is old.</summary>
    internal void Forget() => _problems.Clear();

    /// <summary>
    /// The deployments were read whole, begun at <paramref name="moment"/>. A run without an answer from before that holds nothing up any more.
    /// It is over with when it is among them, or has had the time to be. What is seen is one of them and not two.
    /// </summary>
    /// <param name="moment">The <see cref="Moment"/> when the read began.</param>
    /// <param name="runs">The runs that were read.</param>
    internal void Seen(int moment, IReadOnlyList<DeployRunSnapshot> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var before = _mayBe.Where(m => m.Value.All(u => moment >= u.Since)).ToList();
        foreach (var (pipeline, all) in before)
        {
            Keep(pipeline, Left(pipeline, all, runs));
            Store(pipeline);
        }

        if (_mayBe.Count == 0)
        {
            _known.Clear();
            _known.UnionWith(runs.Select(r => r.Id));
        }

        if (before.Count > 0)
        {
            _unsure.FlushLater();
            Changed?.Invoke();
        }
    }

    // Those that are still not known. The newest takes the run or the attempt first: one from before it cannot be it.
    private List<Unheard> Left(int pipeline, IReadOnlyList<Unheard> all, IReadOnlyList<DeployRunSnapshot> runs)
    {
        List<Unheard> left = [];
        Dictionary<(int Run, int At), int> taken = [];
        foreach (var one in all.Reverse().Where(u => !IsOld(u)))
        {
            if (one.Again is { } again)
            {
                var stage = (again.Run, again.At);
                var from = again.Before + taken.GetValueOrDefault(stage);
                if (runs.FirstOrDefault(r => r.Id == again.Run)?.Stages is { } stages && again.At < stages.Count && stages[again.At].Attempt > from)
                {
                    taken[stage] = taken.GetValueOrDefault(stage) + 1;
                }
                else
                {
                    left.Insert(0, one with { IsRead = true, Again = again with { Before = from } });
                }
            }
            else if (runs.Where(r => IsIt(r, pipeline, one)).OrderBy(r => r.QueuedAt).FirstOrDefault() is { } run)
            {
                _known.Add(run.Id);
            }
            else
            {
                left.Insert(0, one with { IsRead = true });
            }
        }

        return left;
    }

    private void Keep(int pipeline, IReadOnlyList<Unheard> all)
    {
        if (all.Count == 0)
        {
            _mayBe.Remove(pipeline);
        }
        else
        {
            _mayBe[pipeline] = all;
        }
    }

    // As they are now, with the one that is out, and whether the person was told of all of them.
    private void Store(int pipeline)
    {
        var all = _out is ({ } sent, var through) && through == pipeline ? [.. Of(pipeline), sent] : Of(pipeline);
        _unsure.Note(_keyOf(pipeline), all.Count == 0 ? null : Stored(all));
        if (all.All(u => u.IsSaid))
        {
            _unsure.Said(_keyOf(pipeline));
        }
    }

    /// <summary>Takes what was stored before the app was stopped, of runs without a word.</summary>
    internal void Take(IReadOnlyList<(ChangeFor Item, UnsureState Started)> stored)
    {
        var now = _time.GetUtcNow();
        foreach (var (item, started) in stored)
        {
            _mayBe[item.Id] = [.. started.State.Split(';').Select(one => Read(one) with { IsSaid = started.IsSaid })];
        }

        Unheard Read(string one)
        {
            var parts = one.Split(' ');
            var again = parts is [_, var of, var place, var before] && Number(of) is { } run && Number(place) is { } stage && Number(before) is { } attempt
                ? new StageAgain(run, stage, attempt) : null;

            // A time that is still to come is of a clock that was set back since.
            var at = DateTimeOffset.TryParseExact(parts[0], "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var then) && then < now ? then : now;
            return new Unheard(at, 0, null, null, again);
        }

        static int? Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    /// <summary>What the person was not told yet of runs without a word, once; or null.</summary>
    internal string? TakeUnsaid()
    {
        List<string> unsaid = [.. _mayBe.SelectMany(m => m.Value.Where(u => !u.IsSaid).Select(u => NotKnown(u, m.Key)))];
        _mayBe.Keys.ToList().ForEach(Said);
        return unsaid.Count == 0 ? null : string.Join(' ', unsaid);
    }

    /// <summary>The person was told that it is not known whether a run was started.</summary>
    internal void Said(int pipeline)
    {
        if (Of(pipeline) is { Count: > 0 } all)
        {
            _mayBe[pipeline] = [.. all.Select(u => u with { IsSaid = true })];
            Store(pipeline);
            _unsure.FlushLater();
        }
    }

    /// <summary>The words for a run whose answer did not come.</summary>
    internal static string NotKnown(string subject) => $"It is not known whether the run was started ({subject}): the app did not hear from Azure DevOps. Look at the pipeline's runs.";

    /// <summary>The same for what was asked about, a roll back too.</summary>
    internal static string NotKnown(DeployQuestion question) => question.Again is { } again ? NotKnown(question.Subject, again) : NotKnown(question.Subject);

    private static string NotKnown(string rollBack, StageAgain again) =>
        $"It is not known whether {rollBack} was started: the app did not hear from Azure DevOps. Look at {WhereToLook(again)}.";

    private static string WhereToLook(StageAgain? again) => again is null ? "the pipeline's runs" : $"run {DeploymentPlan.Number(again.Run)}";

    private string NotKnown(Unheard last, int pipeline) => last.Again is { } again
        ? NotKnown(last.Subject ?? $"a roll back to run {DeploymentPlan.Number(again.Run)}, {Trouble.Clock(last.At, _time)},", again)
        : NotKnown(last.Subject ?? $"pipeline {DeploymentPlan.Number(pipeline)}, {Trouble.Clock(last.At, _time)}");

    private bool IsOld(Unheard last) => _time.GetUtcNow() - last.At >= MayTurnUpFor;

    // Of this person, through this pipeline, no older than it, and not one that is known to be another. What it was started with is known until
    // the app is stopped.
    private bool IsIt(DeployRunSnapshot run, int pipeline, Unheard last) =>
        run.DefinitionId == pipeline
        && !_known.Contains(run.Id)
        && run.QueuedAt >= last.At - _clocksDifferBy
        && _keyOf(pipeline).User is { } me && string.Equals(run.RequestedForId, me.ToString("D"), StringComparison.OrdinalIgnoreCase)
        && (last.Body is not { } body || IsOf(run, body));

    // A branch's run also by its commit: one of another commit is not taken for it.
    private static bool IsOf(DeployRunSnapshot run, RunPipelineParameters body) =>
        body.Resources?.Repositories?.GetValueOrDefault(PipelinesClient.SelfRepository) is var self
        && string.Equals(run.SourceBranch, self?.RefName, StringComparison.Ordinal)
        && (self?.Version is not { } commit || string.Equals(run.Commit, commit, StringComparison.OrdinalIgnoreCase))
        && (body.TemplateParameters ?? new Dictionary<string, string>()).All(p =>
            !run.Parameters.TryGetValue(p.Key, out var value) || string.Equals(value, p.Value, StringComparison.OrdinalIgnoreCase));

    private async Task StartAsync(DeployQuestion question, Permission permission, Func<Task<RunAnswered>> send)
    {
        var pipeline = question.Pipeline;
        Asking = null;
        _problems.Remove(pipeline);
        Changed?.Invoke();
        var sent = new RunSent(new SendResult(SendOutcome.NotSent, $"{NothingStarted}: the app could not make it ready to send."));
        var sentAt = _time.GetUtcNow();
        using var look = new CancellationTokenSource();
        _giveUp = look.CancelAsync;
        try
        {
            var change = await LookAsync(question, permission, look.Token);
            sentAt = _time.GetUtcNow();
            sent = change ?? await SendAsync(question, permission, send, sentAt);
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
            (_permission, _confirmed, _out, _isClosed) = (null, null, null, false);
            _giveUp = null;
            await _givingUp;
        }

        // First what keeps the button off, then that it is not on its way any more.
        var outcome = sent.Result.Outcome;
        if (outcome == SendOutcome.MayHaveBeenSent)
        {
            // Beside those before it, which may still turn up too.
            _mayBe[pipeline] = [.. Of(pipeline), new Unheard(sentAt, ++Moment, question.Subject, (question.Plan as QueuedRunPlan)?.Body, question.Again)];
        }
        else
        {
            if (sent.RunId is not null)
            {
                Announce(question, sent);
            }
            else
            {
                _problems[pipeline] = sent.Result.Text;
            }
        }

        Store(pipeline);
        if (outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent or SendOutcome.ChangedMeanwhile)
        {
            _outdate();
        }

        Changed?.Invoke();
        Ended?.Invoke(question, sent);

        // Not a moment later: an app that is stopped now would say at its next start that this may have been started.
        await Task.Run(_unsure.Flush);
    }

    // Its rows show it at once.
    private void Announce(DeployQuestion question, RunSent sent)
    {
        switch (question.Sends)
        {
            case QueuedRunPlan run when sent.Started is { } started:
                _known.Add(started.Run.Id);
                run.Announce(started);
                break;
            case QueuedRunPlan:
                break;
            case RollBackPlan back:
                back.Announce(back.RunRead!);
                break;
        }
    }

    // Whether all that was shown still holds. Null: it does, and the person is still there.
    private async Task<RunSent?> LookAsync(DeployQuestion question, Permission permission, CancellationToken cancellationToken)
    {
        LastLook found;
        try
        {
            found = await DeployLastLook.RunAsync(question.Plan, _reads(), cancellationToken, question.Others);
        }
        catch (OperationCanceledException) when (permission.IsOver)
        {
            return Gone(question);
        }

        // Left or closed: that is the reason, whatever the reads that were given up say.
        return permission.IsOver ? Gone(question)
            : found is SomethingChanged { MovedBranch: { } branch }
                ? new RunSent(new SendResult(SendOutcome.ChangedMeanwhile, $"{NothingStarted}. {branch} has moved since you checked it: there is a newer commit. Look at it and check again."))
            : found is SomethingChanged { Message: var changed } ? new RunSent(new SendResult(SendOutcome.ChangedMeanwhile, changed))
            : null;
    }

    private async Task<RunSent> SendAsync(DeployQuestion question, Permission permission, Func<Task<RunAnswered>> send, DateTimeOffset at)
    {
        // First on the phone: when Android stops the app before the answer, the next start says that it may have been started.
        _out = (new Unheard(at, 0, null, null, question.Again), question.Pipeline);
        Store(question.Pipeline);
        if (!await Task.Run(_unsure.Flush))
        {
            return NotSent($"{NothingStarted}: the phone could not store that a run may be started, and it does that before it sends one. Try again.");
        }

        if (permission.IsOver)
        {
            return Gone(question);
        }

        // Another project or profile meanwhile: this plan is not of it.
        if (!ReferenceEquals(_reads().Connection, question.Plan.Connection))
        {
            return NotSent($"{NothingStarted}: the connection or its team profile changed.");
        }

        // From here on it is out, and the screen says that closing it takes nothing back.
        var sending = send();
        Changed?.Invoke();
        return await sending switch
        {
            RunSent sent => sent,
            SendIsBusy => NotSent($"{NothingStarted}: a comment or a change is on its way. Try again when it is sent."),
        };
    }

    private RunSent Gone(DeployQuestion question) => NotSent(_isClosed ? ClosedWords : question.Again is null ? RunPermission.GoneWords : RollBackPermission.GoneWords);

    // Numbers only: of each the time, and for a roll back its run, which of its stages, and that one's attempt before.
    private static string Stored(IReadOnlyList<Unheard> all) => string.Join(';', all.Select(u => string.Create(CultureInfo.InvariantCulture,
        $"{u.At:O}{(u.Again is { } again ? string.Create(CultureInfo.InvariantCulture, $" {again.Run} {again.At} {again.Before}") : null)}")));

    private static RunSent NotSent(string why) => new(new SendResult(SendOutcome.NotSent, why));

    /// <summary>A run that was sent and not heard of.</summary>
    /// <param name="At">When it was sent.</param>
    /// <param name="Since">A read of the deployments begun at this moment or later is from after it.</param>
    /// <param name="Subject">What it is; null after a restart, as the phone stores no name.</param>
    /// <param name="Body">What it was sent with; null after a restart, and for a roll back.</param>
    /// <param name="Again">The stage that a roll back started again; null for a run of its own.</param>
    private sealed record Unheard(DateTimeOffset At, int Since, string? Subject, RunPipelineParameters? Body, StageAgain? Again)
    {
        /// <summary>The deployments were read since.</summary>
        public bool IsRead { get; init; }

        /// <summary>The person was told.</summary>
        public bool IsSaid { get; init; }
    }
}
