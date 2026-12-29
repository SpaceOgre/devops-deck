using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// What a stage that was run again leaves known. A run's timeline has a stage's latest attempt alone, so a run whose stage
/// runs again, waits, failed or was cancelled may still be what runs there, by an earlier attempt. The one rule for it, for
/// the targets, every guard and the Releases page's calendar: from the time that run was queued nothing is claimed, until the
/// rerun succeeds or another run does after the rerun began. Earlier attempts whose results are known
/// (<see cref="DeployStageSnapshot.Earlier"/>) settle it.
/// </summary>
public static class RerunRules
{
    /// <summary>What runs on a target now.</summary>
    /// <param name="read">Every deployment to it, and those <see cref="TargetDeployments.Unsure"/> has.</param>
    /// <param name="successes">The successful ones, newest first, those of earlier attempts included.</param>
    /// <param name="isMissed">Whether runs were missed since the newest success was read.</param>
    public static RunsNow NowOf(IReadOnlyList<Deployment> read, IReadOnlyList<Deployment> successes, bool isMissed)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(successes);
        var last = successes.Count > 0 ? successes[0] : null;
        return Unsettled(read, successes) is { Count: > 0 } reruns ? new NotKnownSinceRerun(reruns, last)
            : read.FirstOrDefault(d => LeavesNotKnown(d, successes)) is { } unread ? new NotKnownRunUnread(unread, last)
            : last is null ? new NoSuccessRead()
            : isMissed ? new NotKnownRunsMissed(last)
            : new RunsThere(last);
    }

    private static List<Deployment> Unsettled(IEnumerable<Deployment> read, IReadOnlyList<Deployment> successes) =>
    [
        .. read
            .Where(d => d.IsRerun && d.State != DeployStageState.Succeeded && d.BeforeRerun is EarlierNotKnown && KnownAgainAt(d, successes) is null)
            .OrderByDescending(d => d.QueuedAt)
            .ThenByDescending(d => d.RunId),
    ];

    /// <summary>
    /// Whether <paramref name="read"/>, whose run changed or had not finished and could not be read since, leaves it not known what
    /// runs there: it may have deployed meanwhile. A success of another run after the last change known of it settles that,
    /// as a run may never be read again.
    /// </summary>
    public static bool LeavesNotKnown(Deployment read, IReadOnlyList<Deployment> successes)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(successes);
        return read.IsUnread && !successes.Any(s => s.RunId != read.RunId && s.Time > read.ChangedAt);
    }

    /// <summary>
    /// When what the target runs is known again after <paramref name="rerun"/>: at its own success, or at that of another run
    /// that finished after the rerun began, whichever came first; null when neither has. A run that was only queued later
    /// settles nothing: an earlier attempt may have been approved, and have deployed, after it.
    /// </summary>
    public static DateTimeOffset? KnownAgainAt(Deployment rerun, IEnumerable<Deployment> successes)
    {
        ArgumentNullException.ThrowIfNull(rerun);
        ArgumentNullException.ThrowIfNull(successes);
        var other = successes.Where(d => d.RunId != rerun.RunId && d.Time > rerun.BeganBy).Min(d => (DateTimeOffset?)d.Time);
        var own = rerun.State == DeployStageState.Succeeded ? rerun.Time : (DateTimeOffset?)null;
        return other is { } o && (own is not { } mine || o < mine) ? o : own;
    }

    /// <summary>
    /// <paramref name="rerun"/>, the latest attempt of <paramref name="stage"/>, with what the attempts before it did. What
    /// they left there is known when each one back to the newest success, or to the first, is.
    /// </summary>
    public static Deployment WithEarlierOf(DeployStageSnapshot stage, Deployment rerun)
    {
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(rerun);
        var known = (stage.Earlier ?? []).ToDictionary(e => e.Attempt);
        List<Deployment> successes =
        [
            .. known.Values.Where(e => e.State == DeployStageState.Succeeded).OrderByDescending(e => e.Attempt).Select(e => rerun with
            {
                State = DeployStageState.Succeeded,
                Time = e.FinishedAt ?? rerun.QueuedAt,
                Attempt = e.Attempt,
                LatestAttempt = stage.Attempt,
                ApprovalId = null,
                OtherApprovals = null,
                StoppedBy = null,
                MayGoTo = null,
                SentHere = false,
            }),
        ];
        var newest = successes.Count > 0 ? successes[0].Attempt : 1;
        var isSettled = Enumerable.Range(newest, stage.Attempt - newest).All(known.ContainsKey);
        return rerun with
        {
            BeforeRerun = !isSettled ? new EarlierNotKnown() : successes.Count > 0 ? new EarlierDeployed(successes[0]) : new EarlierDeployedNothing(),
            EarlierSuccesses = successes,
            AreEarlierKnown = Enumerable.Range(1, stage.Attempt - 1).All(known.ContainsKey),
        };
    }

    /// <summary>
    /// <paramref name="stage"/> with what <paramref name="before"/>, the same stage as it was known earlier, tells of its
    /// earlier attempts: what that knew of them, and how the attempt it was then ended, if it had.
    /// </summary>
    public static DeployStageSnapshot Remember(DeployStageSnapshot stage, DeployStageSnapshot? before)
    {
        ArgumentNullException.ThrowIfNull(stage);
        if (before is null || stage.Attempt <= 1)
        {
            return stage;
        }

        IEnumerable<EarlierAttempt> known = before.Earlier ?? [];

        // One that did not run may only have a result this app does not know: it is read instead.
        if (before.State is DeployStageState.Succeeded or DeployStageState.Failed or DeployStageState.Canceled)
        {
            known = known.Append(new EarlierAttempt(before.Attempt, before.State, before.FinishedAt));
        }

        return WithEarlier(stage, known) with
        {
            Before = stage.Before is null ? null
                : [.. stage.Before.Select(b => before.Before?.FirstOrDefault(o => (o.Attempt, o.TimelineId, o.RecordId) == (b.Attempt, b.TimelineId, b.RecordId)) ?? b)],
        };
    }

    /// <summary>
    /// The earlier attempt of <paramref name="stage"/> to read next: the newest whose result is not known, unless a later
    /// success has settled what they left. Null for none, and when it is one that cannot be read: one before it would not
    /// settle it.
    /// </summary>
    public static AttemptBefore? NextToRead(DeployStageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        for (var attempt = stage.Attempt - 1; attempt >= 1; attempt--)
        {
            switch (stage.Earlier?.FirstOrDefault(e => e.Attempt == attempt))
            {
                case null:
                    return stage.Before?.FirstOrDefault(b => b.Attempt == attempt && !b.IsUnreadable);
                case { State: DeployStageState.Succeeded }:
                    return null;
            }
        }

        return null;
    }

    /// <summary>
    /// The stages of <paramref name="run"/> with how their attempts in timeline <paramref name="timelineId"/> ended there. One
    /// it does not hold, or that did not end there as far as this app can tell, is not asked for again.
    /// </summary>
    /// <param name="records">What that timeline holds; null when Azure DevOps has none by that id.</param>
    public static DeployRunSnapshot WithTimeline(DeployRunSnapshot run, Guid timelineId, IReadOnlyList<TimelineRecord>? records)
    {
        var index = new TimelineIndex(records);
        return WithBefore(run, timelineId, (stage, before) =>
            records?.FirstOrDefault(r => r.Id == before.RecordId) is { State: TimelineRecordState.Completed, Result: not TaskResult.Unknown } record && record.Attempt == before.Attempt
                ? WithEarlier(stage, [new EarlierAttempt(before.Attempt, DeploymentRules.StateOf(index, record, runCompleted: true), record.FinishTime)])
                : With(stage, before, before with { IsUnreadable = true }));
    }

    /// <summary><paramref name="run"/> after no answer came for timeline <paramref name="timelineId"/>: another one it needs goes first the next time.</summary>
    public static DeployRunSnapshot WithoutAnswer(DeployRunSnapshot run, Guid timelineId) =>
        WithBefore(run, timelineId, (stage, before) => With(stage, before, before with { Tries = before.Tries + 1 }));

    private static DeployRunSnapshot WithBefore(DeployRunSnapshot run, Guid timelineId, Func<DeployStageSnapshot, AttemptBefore, DeployStageSnapshot> change)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run with
        {
            Stages = run.Stages is null ? null : [.. run.Stages.Select(stage => (stage.Before ?? []).Where(b => b.TimelineId == timelineId).Aggregate(stage, change))],
        };
    }

    private static DeployStageSnapshot With(DeployStageSnapshot stage, AttemptBefore was, AttemptBefore now) =>
        stage with { Before = [.. (stage.Before ?? []).Select(b => b == was ? now : b)] };

    /// <summary>Where the attempts before a stage's latest are, as its timeline says, newest first; null for a first attempt, or when it does not.</summary>
    public static IReadOnlyList<AttemptBefore>? BeforeOf(TimelineRecord stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        List<AttemptBefore> before =
        [
            .. (stage.PreviousAttempts ?? [])
                .Where(p => p.Attempt > 0 && p.Attempt < stage.Attempt)
                .Select(p => p is { TimelineId: { } timeline, RecordId: { } record } ? new AttemptBefore(p.Attempt, timeline, record) : null)
                .OfType<AttemptBefore>()
                .OrderByDescending(b => b.Attempt),
        ];
        return before.Count > 0 ? before : null;
    }

    private static DeployStageSnapshot WithEarlier(DeployStageSnapshot stage, IEnumerable<EarlierAttempt> known)
    {
        List<EarlierAttempt> earlier = [.. (stage.Earlier ?? []).Concat(known).Where(e => e.Attempt < stage.Attempt).DistinctBy(e => e.Attempt).OrderBy(e => e.Attempt)];
        return stage with { Earlier = earlier.Count > 0 ? earlier : null };
    }
}
