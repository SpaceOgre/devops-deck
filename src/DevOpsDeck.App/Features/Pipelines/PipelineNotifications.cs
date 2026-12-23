using System.Globalization;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The slice's two kinds of notification, part of its public contract: pure rules over a fresh list (no request of their
/// own), and the feeds the shell's notification service subscribes to while a kind is on. A summary opens home, where
/// my runs and my approvals are.
/// </summary>
/// <remarks>
/// <para><b>My run failed</b> (my runs, as home reads them): home's rules decide which runs are there
/// (<see cref="PipelineRunRules.Select"/>: my runs of the last 3 days, without a failure that a later successful run of
/// the same pipeline and branch replaced) and which are failures (<see cref="PipelineRunSnapshot.IsRejected"/> keeps a
/// run that approvers rejected out: a decision, not a failure). Of those, a run whose result is failed notifies
/// (partially succeeded and cancelled do not; a run a check stopped is failed and does). The key is
/// <c>run:{build id}:{finish time}</c>: a stage retried that fails again finishes again, so it notifies again. A run that
/// finished more than <see cref="NotificationContext.MaxAge"/> ago is recorded without a word.</para>
/// <para><b>An approval waits for me</b> (home's Waiting for my approval, <see cref="ApprovalRules.IsMine"/>): an approval
/// whose key <c>approval:{id}</c> was not seen and that has not waited more than a day.</para>
/// </remarks>
public static class PipelineNotifications
{
    /// <summary>
    /// Runs of mine newly failed. One hidden from My work (<paramref name="isHidden"/>) is recorded without a word.
    /// </summary>
    public static NotificationResult RunFailed(
        PipelineRunList runs, NotificationContext context, Func<PipelineRunSnapshot, bool>? isHidden = null)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(context);
        var present = new List<string>();
        var events = new List<NotificationEvent>();
        // Full page reads can publish an incomplete run for display. Wait until it can be classified before
        // alerting or recording its failure key as seen.
        foreach (var run in runs.Runs.Where(r => !r.IsActive && r.Result == RunResult.Failed && r.HasCompleteStages && !r.IsRejected))
        {
            var key = RunKey(run);
            present.Add(key);
            if (context.IsSeen(key) || !context.IsRecent(run.FinishedAt) || isHidden?.Invoke(run) == true)
            {
                continue;
            }

            // The failed stage, or the failed job for a run whose only stage is the implicit one.
            var stage = PipelineRunRules.FailedName(run);
            var id = run.Id.ToString(CultureInfo.InvariantCulture);
            events.Add(new NotificationEvent(
                NotificationKind.MyRunFailed,
                key,
                new ItemRef(PipelinesFeature.RunItemKind, id),
                new NotificationText("Your pipeline run failed", stage is null ? run.Name : $"{run.Name} · {stage}"),
                new NotificationText("Your pipeline run failed", $"Run {id}"),
                run.FinishedAt ?? context.Now));
        }

        return new NotificationResult(present, events);
    }

    /// <summary>Deploy approvals newly waiting for me.</summary>
    public static NotificationResult ApprovalWaiting(ApprovalList approvals, NotificationContext context)
    {
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(context);
        var present = new List<string>();
        var events = new List<NotificationEvent>();
        foreach (var approval in approvals.Approvals)
        {
            var key = $"approval:{approval.Id:D}";
            present.Add(key);
            if (context.IsSeen(key) || !context.IsRecent(approval.WaitingSince))
            {
                continue;
            }

            var run = approval.Run is { } known ? $"Run {known.Id.ToString(CultureInfo.InvariantCulture)}" : "A run";
            events.Add(new NotificationEvent(
                NotificationKind.ApprovalWaiting,
                key,
                new ItemRef(PipelinesFeature.ApprovalItemKind, approval.Id.ToString("D")),
                new NotificationText("A deploy approval waits for you", $"{approval.Name}: {approval.Waiting}"),
                new NotificationText("A deploy approval waits for you", $"{run} · {approval.StageLabel}"),
                approval.WaitingSince ?? context.Now));
        }

        return new NotificationResult(present, events);
    }

    /// <summary>The two feeds, registered by <see cref="PipelinesFeature"/>.</summary>
    public static IEnumerable<NotificationFeed> Feeds()
    {
        yield return new NotificationFeed(
            NotificationKind.MyRunFailed,
            MainWindowViewModel.HomePage,
            (connection, sync, settings) =>
            {
                var lease = PipelineRunLists.Acquire(connection, sync, settings);
                return NotificationFeed.FromSource(
                    lease, lease.Value.Source, (runs, context) => RunFailed(runs, context, lease.Value.IsHidden));
            })
        {
            OtherPages = [PipelinesFeature.PageKey, DeploymentsFeature.PageKey],
            HomeBlock = HomeBlocks.Runs,
            Area = AccessArea.Runs,
        };
        yield return new NotificationFeed(
            NotificationKind.ApprovalWaiting,
            MainWindowViewModel.HomePage,
            (connection, sync, _) =>
            {
                var lease = ApprovalLists.Acquire(connection, sync);
                return NotificationFeed.FromSource(lease, lease.Value.Source, ApprovalWaiting);
            })
        {
            OtherPages = [PipelinesFeature.PageKey, DeploymentsFeature.PageKey],
            HomeBlock = HomeBlocks.Approvals,
            Area = AccessArea.Approvals,
        };
    }

    internal static string RunKey(PipelineRunSnapshot run) =>
        string.Create(CultureInfo.InvariantCulture, $"run:{run.Id}:{run.FinishedAt?.ToUnixTimeMilliseconds() ?? 0}");
}
