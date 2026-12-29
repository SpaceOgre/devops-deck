using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Pipelines;

/// <summary>An approval that was read just before it is answered.</summary>
/// <param name="Approval">It, with what its targets say.</param>
/// <param name="Me">Whom the token belongs to.</param>
/// <param name="Changed">What the desktop's rule says has changed on its targets since it was confirmed, or null.</param>
internal sealed record ApprovalNow(ApprovalSnapshot Approval, Guid Me, string? Changed);

/// <summary>Something of it could not be read.</summary>
/// <param name="Why">In words.</param>
internal sealed record ApprovalNotRead(string Why);

/// <summary>What came of reading an approval once more.</summary>
internal union ApprovalReadAgain(ApprovalNow, ApprovalNotRead);

/// <summary>
/// One approval: what it is of, what runs now where it deploys and what comes, and what is new in that. The approval, its run,
/// the later runs of its pipeline, their stages and its check are read as the desktop reads one that is open beside; then, when the
/// team profile covers its pipeline, the deployments; then what is new. It can be answered only on a read of now
/// (<see cref="WhyNotRead"/>). Kept in memory only.
/// </summary>
public sealed class ApprovalPage
{
    private readonly ActiveConnection _others;
    private readonly Func<TeamPages?> _teamOf;
    private readonly MyRuns _mine;
    private readonly AnsweredApprovals _answered;
    private readonly ISnapshotStore _store;
    private readonly TimeProvider _time;
    private readonly ReadTurn _turn;
    private TeamPages? _team;
    private LoadApprovalContents? _contents;
    private long _begun;
    private bool _isReading;
    private IReadOnlyList<ApprovalTarget> _targets = [];
    private IReadOnlyList<ApprovalTarget>? _replaced;
    private bool _isClosed;

    internal ApprovalPage(Guid id, ActiveConnection others, Func<TeamPages?> team, MyRuns mine, ApprovalAnswers answers, AnsweredApprovals answered, ISnapshotStore store, TimeProvider time)
    {
        Id = id;
        (_others, _teamOf, _mine, Answers, _answered, _store, _time) = (others, team, mine, answers, answered, store, time);
        _turn = new(ReadAsync);
        Read = new(ReadSubject.Approval, time);
        News = new(ReadSubject.VersionContents, time);
        Read.Changed += OnChanged;
        News.Changed += OnChanged;
        answers.Changed += OnChanged;
        Follow();
    }

    public event Action? Changed;

    public Guid Id { get; }

    /// <summary>The approval as it was read, without what its targets say.</summary>
    public Load<ApprovalSnapshot> Read { get; }

    /// <summary>What is new in what comes: one for each two versions.</summary>
    public Load<IReadOnlyList<ApprovalContents>> News { get; }

    /// <summary>Whether <see cref="News"/> is of what is known to run now: not while that is being read, nor when it could not be.</summary>
    public bool ShowsNews => KnowsTargets;

    /// <summary>Answering it.</summary>
    public ApprovalAnswers Answers { get; }

    /// <summary>The approval with what its targets say and what I answered; null until it is read.</summary>
    public ApprovalSnapshot? Shown => Read.Value is not { } read ? null
        : _answered.Apply(ApprovalRules.WithTargets(read, TargetsFor(read))) is var now && IsOver(now) ? now with { Targets = TargetsOnceOver(now) } : now;

    /// <summary>How it stands, in a line: how it ended before what I answered.</summary>
    public string State => ApprovalWords.State(Shown);

    /// <summary>The mark of <see cref="State"/>.</summary>
    public StatusKind Status => ApprovalWords.Status(Shown);

    /// <summary><c>orders-api to Prod</c>; before it is read as My work names it.</summary>
    public string Title => Shown is { } approval ? ApprovalWords.Title(approval) : Row?.Title ?? "Approval";

    public IReadOnlyList<ApprovalChangeCard> Cards => KnowsTargets && Shown is { } approval ? ApprovalWords.Cards(approval) : [];

    /// <summary>What there is to know before it is approved; none once it is answered.</summary>
    public IReadOnlyList<ApprovalWarning> Warnings => Shown switch
    {
        { } mine when IsForMe(mine) => new AnswerQuestion(this, mine, approves: true, Connection.Profile).Warnings,

        // Whoever answers it, a run that came after it is worth to know.
        { Status: ApproverStatus.Pending, Answer: null, MyAnswer: null } other => ApprovalWords.Newer(other),
        // Nothing read, another status or one already answered: no warning.
        _ => [],
    };

    /// <summary>How many must approve, or have; null once it ended without being approved.</summary>
    public string? Approvals => Shown is { Status: ApproverStatus.Pending or ApproverStatus.NotYet or ApproverStatus.Approved } approval ? ApprovalWords.Approvals(approval) : null;

    /// <summary>
    /// It waits for my answer, so its two buttons are there: on, or off with a reason (<see cref="ApprovalAnswers.Check"/>). None
    /// for one that waits for others, or that Azure DevOps does not let me answer: that stays in the browser.
    /// </summary>
    public bool HasButtons => Shown is { } approval && IsForMe(approval);

    /// <summary>It, or what runs where it deploys, is being read: the buttons come on when that is done.</summary>
    public bool IsBeingRead => _isReading || Read.IsReading || Shown is { Status: ApproverStatus.Pending, Details: ApprovalReadState.Reading };

    /// <summary>Its run's page in the browser, where it is answered too; null while its run is not known.</summary>
    public Uri? Address => (Read.Value?.RunId ?? Row?.RunId) is { } run ? PipelineRunAddress.Url(_others, run) : null;

    /// <summary>
    /// Why what is shown is no ground for an answer: it is being read, a part of it could not be read, or it is old. Null when all of
    /// it is from a successful read of now.
    /// </summary>
    internal string? WhyNotRead => Shown is not { } approval || _isReading || Read.IsReading ? "It is being read."
        : Read.Trouble is { } trouble ? $"It could not be read again. {trouble.Text} Pull down to try again."
        : Read.IsDue ? "It was read a while ago. It is read again before you can answer."
        : approval.Details switch
        {
            ApprovalReadState.Read => null,
            ApprovalReadState.Reading => "What runs now where it deploys is being read.",
            ApprovalReadState.Failed when approval.TargetsRefused => ApprovalRules.NotReadReason(approval),
            ApprovalReadState.Failed when approval.TargetsNotRead =>
                $"What runs now where it deploys could not be read, so the app does not know what this would replace. {(Deployments?.Runs.Trouble is { Kind: TroubleKind.AskedToWait } wait ? wait.Text : "Pull down to try again.")}",
            ApprovalReadState.Failed => "Its run and stage could not be read in full. Pull down to try again.",
        };

    internal ActiveConnection Connection => _team?.Connection ?? _others;

    // One that waits is not shown as read until its targets are. Any other has only the read of now to go by, and what was approved
    // elsewhere replaced something that nobody here saw.
    private bool KnowsTargets => Shown is { } approval && (approval.Status == ApproverStatus.Pending
        ? ApprovalWords.KnowsTargets(approval)
        : TargetsFor(approval) is { State: ApprovalReadState.Read } && (approval.Status != ApproverStatus.Approved || _replaced is not null));

    private ApprovalRow? Row => (_mine.Approvals.Value ?? []).FirstOrDefault(a => a.Id == Id);

    private DeploymentsPage? Deployments => _team?.Deployments;

    // Null when the profile has no targets. Read only when that was begun after the read of the approval was: one that ends after it
    // may be from before. Being read only while something is: else nothing would ever say more.
    private TargetsNow? TargetsFor(ApprovalSnapshot approval) => Deployments is not { } page ? null
        : new TargetsNow(page.Targets, page.Runs.Value?.List, Connection.Profile,
            page.Runs switch
            {
                { IsReading: true } => ApprovalReadState.Reading,
                _ when _isReading => ApprovalReadState.Reading,
                { Trouble: null, IsStored: false, IsOutdated: false, Value.List: { } list, Begun: { } begun } when begun >= _begun => TargetsNow.StateOf(approval, page.Targets, list),
                _ => ApprovalReadState.Failed,
            },
            page.Runs.Trouble is { Kind: TroubleKind.MissingScope });

    /// <summary>It was opened, or the app came back to it: read again unless that was just now.</summary>
    public Task OpenAsync() => _turn.Start(pulled: false);

    public Task RefreshAsync() => _turn.Start(pulled: true);

    /// <summary>An answer to it has ended: it is read again, by a read that is begun from now. Nobody asked for that, so it waits as opening it does.</summary>
    internal async Task FollowAnswerAsync()
    {
        Read.Outdate(null);
        await OpenAsync();
        if (Read is { IsOutdated: true, Trouble: null })
        {
            // That was one that was under way already.
            await OpenAsync();
        }
    }

    /// <summary>My answer was the last that was needed, and these are its targets as they were read just before it.</summary>
    internal void Completed(IReadOnlyList<ApprovalTarget> targets) => _replaced = targets;

    /// <summary>The team profile is another one, or none any more.</summary>
    internal void Follow()
    {
        if (ReferenceEquals(_team, _teamOf()))
        {
            return;
        }

        Leave();
        _team = _teamOf();
        _team?.Deployments?.Changed += OnChanged;
        _contents = _team?.Releases is null ? null : new LoadApprovalContents(_team.Connection, _store, _time);
        News.Clear();
        Read.Clear();
        (_targets, _replaced) = ([], null);
    }

    /// <summary>
    /// Reads the approval, and what runs where it deploys, once more, for the answer that is about to be sent: from now, whatever
    /// this page has read or is reading, and also when the page is closed.
    /// </summary>
    /// <param name="confirmed">The approval as it was confirmed.</param>
    /// <param name="approves">It is to be approved.</param>
    internal async Task<ApprovalReadAgain> ReadNowAsync(ApprovalSnapshot confirmed, bool approves)
    {
        var connection = Connection;
        var profile = connection.Profile;
        try
        {
            var read = await LoadApprovals.ByIdAsync(connection, Id, CancellationToken.None);
            var me = await connection.GetUserIdAsync(CancellationToken.None);
            if (Deployments is not { } page || read.Run is not { } run || !ApprovalTargetRules.Covers(profile, run.PipelineId))
            {
                return new ApprovalNow(read, me, confirmed.Targets.Count == 0 ? null : "Nothing was sent: what its deploy targets say is not known any more.");
            }

            var round = new ApprovalRound(connection, _time);
            var list = await LoadDeployments.RunAsync(connection, page.Runs.Value?.List, null, CancellationToken.None, () => round);
            var targets = DeploymentOverlay.TargetsOf(list, profile, StartedRuns.For(connection), _answered.Answer);
            return new ApprovalNow(
                ApprovalRules.WithTargets(read, new TargetsNow(targets, list, profile, TargetsNow.StateOf(read, targets, list), isRefused: false)),
                me,
                approves && confirmed.Targets.Count > 0 ? ApprovalTargetRules.WhyNotSame(confirmed, targets, list, profile) : null);
        }
        catch (AdoApiException ex)
        {
            return new ApprovalNotRead(Trouble.Of(ex, ReadSubject.Approval, _time).Text);
        }
    }

    internal void Close()
    {
        _isClosed = true;
        Read.Stop();
        News.Stop();
        Answers.Changed -= OnChanged;
        Leave();
    }

    private static bool IsOver(ApprovalSnapshot approval) => approval.Status is not (ApproverStatus.Pending or ApproverStatus.NotYet);

    private static bool IsForMe(ApprovalSnapshot approval) =>
        approval is { ForOthers: false, Status: ApproverStatus.Pending, Answer: null, MyAnswer: null, IAmBlocked: false, CanAnswer: true };

    private void Leave()
    {
        _team?.Deployments?.Changed -= OnChanged;
        _team = null;
    }

    private void OnChanged()
    {
        // Nothing says it any more once it is over, and the page still tells what the answer was about.
        if (Shown is { Status: ApproverStatus.Pending, Details: ApprovalReadState.Read, Targets: { Count: > 0 } targets })
        {
            _targets = targets;
        }

        Changed?.Invoke();
    }

    // Once it is over no target waits for it: from before is only where it was to go and with what. What was approved replaced what ran
    // just before my answer; else nothing was deployed, and what runs there is from a read of now, or not known.
    private IReadOnlyList<ApprovalTarget> TargetsOnceOver(ApprovalSnapshot approval)
    {
        if (approval.Status == ApproverStatus.Approved && _replaced is { } replaced)
        {
            return replaced;
        }

        var now = approval.Status != ApproverStatus.Approved && TargetsFor(approval) is { State: ApprovalReadState.Read } ? Deployments?.Targets : null;
        return
        [
            .. from shown in _targets
               let target = now?.FirstOrDefault(t => t.Target.App == shown.App && t.Target.Environment == shown.Environment)
               select target is null ? new ApprovalTarget(shown.App, shown.Environment) { Comes = shown.Comes, Change = shown.Change, PartsNote = shown.PartsNote, HasContents = shown.HasContents, NotAllowed = shown.NotAllowed } : ApprovalTargetRules.WithNow(shown, target),
        ];
    }

    // Whether opening the page reads it. What the deployments could not say is asked again as they are due, and not at every return:
    // that is all of their requests. Only the person's own pull goes past that.
    private bool IsDue()
    {
        if (Read.Trouble?.StopsReading(_time) == true)
        {
            return false;
        }

        return Read.IsDue || Answers.IsUnsure(Id) || Shown switch
        {
            null => true,
            { Details: ApprovalReadState.Read } => false,
            { TargetsNotRead: true } => AreTargetsDue(),
            { Details: ApprovalReadState.Reading or ApprovalReadState.Failed } => true,
        };
    }

    // One that no failure stands against is read again when it says nothing for this approval; one that left something out, once it is old.
    private bool AreTargetsDue() => Deployments?.Runs is { } runs && (runs.IsDue || runs is { Trouble: null } && !(runs.Begun >= _begun));

    private async Task ReadAsync(bool pulled)
    {
        if (_isClosed || !pulled && !IsDue())
        {
            return;
        }

        _isReading = true;
        try
        {
            Follow();
            _begun = _time.GetTimestamp();
            var moment = Answers.Moment;
            if (!await Read.RunAsync(ct => LoadApprovals.ByIdAsync(Connection, Id, ct)) || Read.Value is not { } read)
            {
                return;
            }

            Answers.Seen(read, moment);
            if (Deployments is { } deployments && read.Run is { } run && ApprovalTargetRules.Covers(Connection.Profile, run.PipelineId)
                && (pulled || AreTargetsDue()))
            {
                await deployments.RefreshAsync();
                if (deployments.Runs is { Trouble: null } runs && !(runs.Begun >= _begun))
                {
                    // That was one that was under way already.
                    await deployments.RefreshAsync();
                }
            }
        }
        finally
        {
            _isReading = false;
            OnChanged();
        }

        await ReadNewsAsync(pulled);
    }

    // Nothing of it is needed for an answer: a failure is a line of its own.
    private async Task ReadNewsAsync(bool pulled)
    {
        if (_isClosed || _contents is not { } contents || _team?.Releases is not { } releases || Shown is not { } approval
            || !KnowsTargets || !pulled && News.Trouble is not null && !News.IsDue)
        {
            return;
        }

        var pairs = ApprovalContentsRules.PairsOf(approval);
        if (pairs.Count == 0)
        {
            News.Clear();
            return;
        }

        if (!pulled && News.Trouble is null && !News.IsDue && News.Value is { } shown && shown.Select(c => (c.Running, c.Coming)).SequenceEqual(pairs))
        {
            return;
        }

        if (News.Value is { } old && !old.Select(c => (c.Running, c.Coming)).SequenceEqual(pairs))
        {
            News.Clear();
        }

        await News.RunAsync(async ct =>
        {
            var before = releases.Versions.Value;
            if (pairs.Any(p => !contents.Holds(p.Running, p.Coming)))
            {
                await releases.OpenAsync();
                foreach (var version in pairs.SelectMany(p => new[] { p.Running, p.Coming }).Distinct())
                {
                    await releases.LookForAsync(version, before);
                }
            }

            ct.ThrowIfCancellationRequested();
            await releases.KnowLevelsAsync(ct);
            List<ApprovalContents> all = [];
            foreach (var (running, coming) in pairs)
            {
                all.Add(await ContentsAsync(contents, releases.Versions.Value, running, coming, pulled, ct));
            }

            return all;
        });
    }
    // A token or a person without the work items still has the commits, and it says that the items are left out.
    private static async Task<ApprovalContents> ContentsAsync(LoadApprovalContents contents, ReleaseData? versions, string running, string coming, bool again, CancellationToken cancellationToken)
    {
        try
        {
            return await contents.RunAsync(versions, running, coming, again, readsWorkItems: true, cancellationToken);
        }
        catch (AdoApiException ex) when (ex.Kind is AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized)
        {
            return await contents.RunAsync(versions, running, coming, again, readsWorkItems: false, cancellationToken);
        }
    }
}
