using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// What a stage that was run again leaves known. A run's timeline has a stage's latest attempt alone, so a run whose stage
/// runs again, waits, failed or was cancelled may still be what runs there, by an earlier attempt. The one rule for it, for
/// the targets, every guard and the Releases page's calendar: from the time that run was queued nothing is claimed, until the
/// rerun succeeds or a run queued later does. Earlier attempts whose results are known (<see cref="DeployStageSnapshot.Earlier"/>)
/// settle it.
/// </summary>
public static class RerunRules
{
    /// <summary>What runs on a target now.</summary>
    /// <param name="deployments">Every deployment to it, those run again that have not run included.</param>
    /// <param name="successes">The successful ones, newest first, those of earlier attempts included.</param>
    /// <param name="isMissed">Whether runs were missed since the newest success was read.</param>
    public static RunsNow NowOf(IEnumerable<Deployment> deployments, IReadOnlyList<Deployment> successes, bool isMissed)
    {
        ArgumentNullException.ThrowIfNull(deployments);
        ArgumentNullException.ThrowIfNull(successes);
        var last = successes.Count > 0 ? successes[0] : null;
        return Unsettled(deployments, successes) is { Count: > 0 } reruns ? new NotKnownSinceRerun(reruns, last)
            : last is null ? new NoSuccessRead()
            : isMissed ? new NotKnownRunsMissed(last)
            : new RunsThere(last);
    }

    private static List<Deployment> Unsettled(IEnumerable<Deployment> deployments, IReadOnlyList<Deployment> successes) =>
    [
        .. deployments
            .Where(d => d.IsRerun && d.State != DeployStageState.Succeeded && d.BeforeRerun is EarlierNotKnown && KnownAgainAt(d, successes) is null)
            .OrderByDescending(d => d.QueuedAt)
            .ThenByDescending(d => d.RunId),
    ];

    /// <summary>
    /// When what the target runs is known again after <paramref name="rerun"/>: at its own success, or at that of a run queued
    /// after it, whichever came first; null when neither has.
    /// </summary>
    public static DateTimeOffset? KnownAgainAt(Deployment rerun, IEnumerable<Deployment> successes)
    {
        ArgumentNullException.ThrowIfNull(rerun);
        ArgumentNullException.ThrowIfNull(successes);
        var later = successes.Where(d => d.RunId != rerun.RunId && d.QueuedAt > rerun.QueuedAt).Min(d => (DateTimeOffset?)d.Time);
        var own = rerun.State == DeployStageState.Succeeded ? rerun.Time : (DateTimeOffset?)null;
        return later is { } l && (own is not { } o || l < o) ? l : own;
    }

    /// <summary>
    /// What the attempts of <paramref name="stage"/> before its latest did: known when each one back to the newest success, or
    /// to the first, is.
    /// </summary>
    /// <param name="stage">The stage, run again.</param>
    /// <param name="rerun">Its latest attempt as a deployment.</param>
    public static BeforeRerun BeforeOf(DeployStageSnapshot stage, Deployment rerun)
    {
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(rerun);
        for (var attempt = stage.Attempt - 1; attempt >= 1; attempt--)
        {
            if (stage.Earlier?.FirstOrDefault(e => e.Attempt == attempt) is not { } earlier)
            {
                return new EarlierNotKnown();
            }

            if (earlier.State == DeployStageState.Succeeded)
            {
                return new EarlierDeployed(rerun with
                {
                    State = DeployStageState.Succeeded,
                    Time = earlier.FinishedAt ?? rerun.QueuedAt,
                    Attempt = attempt,
                    LatestAttempt = stage.Attempt,
                    ApprovalId = null,
                    OtherApprovals = null,
                    StoppedBy = null,
                    MayGoTo = null,
                    SentHere = false,
                });
            }
        }

        return new EarlierDeployedNothing();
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
            Before = before.Before is { IsUnreadable: true } gone && stage.Before == gone with { IsUnreadable = false } ? gone : stage.Before,
        };
    }

    /// <summary>
    /// The stages of <paramref name="run"/> whose attempt before is in timeline <paramref name="timelineId"/>, with how it
    /// ended there. One it does not hold, or that did not end there as far as this app can tell, is not asked for again.
    /// </summary>
    /// <param name="records">What that timeline holds; null when Azure DevOps has none by that id.</param>
    public static DeployRunSnapshot WithTimeline(DeployRunSnapshot run, Guid timelineId, IReadOnlyList<TimelineRecord>? records)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run with
        {
            Stages = run.Stages is null ? null :
            [
                .. run.Stages.Select(stage =>
                {
                    if (stage.Before is not { } before || before.TimelineId != timelineId)
                    {
                        return stage;
                    }

                    return records?.FirstOrDefault(r => r.Id == before.RecordId) is
                        { State: TimelineRecordState.Completed, Result: not TaskResult.Unknown } record && record.Attempt == before.Attempt
                            ? WithEarlier(stage, [new EarlierAttempt(before.Attempt, DeploymentRules.StateOf(new TimelineIndex(records), record, runCompleted: true), record.FinishTime)])
                            : stage with { Before = before with { IsUnreadable = true } };
                }),
            ],
        };
    }

    /// <summary>Where the attempt before a stage's latest is, as its timeline says; null for a first attempt, or when it does not.</summary>
    public static AttemptBefore? BeforeOf(TimelineRecord stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return stage.PreviousAttempts?.FirstOrDefault(p => p.Attempt > 0 && p.Attempt == stage.Attempt - 1) is { TimelineId: { } timeline, RecordId: { } record }
            ? new AttemptBefore(stage.Attempt - 1, timeline, record)
            : null;
    }

    private static DeployStageSnapshot WithEarlier(DeployStageSnapshot stage, IEnumerable<EarlierAttempt> known)
    {
        List<EarlierAttempt> earlier = [.. (stage.Earlier ?? []).Concat(known).Where(e => e.Attempt < stage.Attempt).DistinctBy(e => e.Attempt).OrderBy(e => e.Attempt)];
        return stage with { Earlier = earlier.Count > 0 ? earlier : null };
    }
}
