using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// What the Deployments page says about a target and its deployments, in words and tones: the row's dot and badges and
/// the detail pane's lines. Pure functions of <see cref="TargetDeployments"/>; no Avalonia types.
/// </summary>
public static class DeploymentPresenter
{
    /// <summary>
    /// The row's dot: failed when the newest finished deployment failed (a rejection or a cancellation is someone's
    /// decision: neutral, and it does not hide the rest), else running or waiting while one is incoming, else succeeded
    /// with a current deployment, else neutral.
    /// </summary>
    public static StatusKind Status(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Failed is { } failed && FailedTone(failed) == BadgeTone.Failed)
        {
            return StatusKind.Failed;
        }

        return target.Incoming.Any(d => d.State == DeployStageState.Running) ? StatusKind.Running
            : target.Incoming.Any(d => d.State == DeployStageState.Waiting) ? StatusKind.Waiting
            : target.Current is not null ? StatusKind.Succeeded
            : StatusKind.Neutral;
    }

    /// <summary>
    /// What an in-flight deployment is doing: <c>waiting for approval</c>, <c>deploying</c>, <c>queued</c>, or <c>may go to
    /// Prod</c> when it is not sure that it goes there (<see cref="Deployment.MayGoTo"/>).
    /// </summary>
    public static string InFlightText(Deployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return deployment.State switch
        {
            DeployStageState.Waiting => "waiting for approval",
            DeployStageState.Running => "deploying",
            DeployStageState.Queued or DeployStageState.Succeeded or DeployStageState.Failed or DeployStageState.Canceled or DeployStageState.NotRun => deployment.MayGoTo is { } environment ? $"may go to {environment}" : "queued",
        };
    }

    /// <summary>A deployment's run as the app names it: <c>orders-api Deploy 20261209.1</c>.</summary>
    public static string RunName(Deployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return $"{deployment.PipelineName} {deployment.RunName}";
    }

    /// <summary>A deployment on its way: <c>v2.8.0 waiting for approval (run 9131)</c>.</summary>
    public static string InFlightRun(Deployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return $"{deployment.Label} {InFlightText(deployment)} (run {Number(deployment.RunId)})";
    }

    /// <summary>
    /// What an environment's target runs now: <c>v2.7.1 (run 9119)</c>, or <c>not known</c> (no success among the runs read),
    /// with what it ran before runs were missed, or <c>not known since v2.7.1 was run again</c>.
    /// </summary>
    public static string NowText(TargetDeployments? target) => target?.Now switch
    {
        RunsThere { Deployment: var current } => $"{current.Label} (run {Number(current.RunId)}{(current.IsRunDeleted ? $", {DeletedText}" : string.Empty)})",
        NotKnownRunsMissed { Last: var last } => $"not known ({last.Label} on {PipelineRunRules.At(last.Time)}, later runs not all read)",
        NotKnownSinceRerun or NotKnownRunUnread or NoSuccessRead or null => NotKnownText(target),
    };

    /// <summary>That what a target runs is not known, in the fewest words: <c>not known since v2.7.1 was run again</c>, else <c>not known</c>.</summary>
    public static string NotKnownText(TargetDeployments? target) => NotKnownSince(target) is { } since ? $"not known {since}" : "not known";

    /// <summary>From when it is not known: <c>since v2.7.1 was run again</c>, <c>since v2.7.1's run could not be read</c>; null when it is known, or not known for another reason.</summary>
    public static string? NotKnownSince(TargetDeployments? target) => target?.Now switch
    {
        NotKnownSinceRerun { Rerun: var rerun } => $"since {rerun.Label} was run again",
        NotKnownRunUnread { Unread: var unread } => $"since {unread.Label}'s run could not be read",
        NotKnownRunsMissed or NoSuccessRead or RunsThere or null => null,
    };

    /// <summary>
    /// <see cref="InFlightText"/> and <see cref="FailedWord"/> as the verb after a deployment's label on its card:
    /// <c>is deploying</c>, <c>waits for you</c>, <c>may go to Prod</c>, <c>was rejected</c>, <c>failed</c>.
    /// </summary>
    /// <param name="deployment">The deployment.</param>
    /// <param name="waitsFor">Who a waiting one waits for.</param>
    public static string CardWords(Deployment deployment, ApprovalWaitsFor waitsFor)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return deployment.State switch
        {
            DeployStageState.Waiting => waitsFor switch
            {
                ApprovalWaitsFor.Me => "waits for you",
                ApprovalWaitsFor.Others => "waits for others",
                ApprovalWaitsFor.NotKnown => "waits for approval",
            },
            DeployStageState.Running or DeployStageState.Queued =>
                deployment.MayGoTo is null ? $"is {InFlightText(deployment)}" : InFlightText(deployment),
            DeployStageState.Canceled => $"was {FailedWord(deployment)}",
            DeployStageState.Failed or DeployStageState.Succeeded or DeployStageState.NotRun =>
                deployment.StoppedBy == DeployStop.Rejected ? $"was {FailedWord(deployment)}" : FailedWord(deployment),
        };
    }

    /// <summary><see cref="InFlightText"/> set between commas after the deployment: <c>queued</c>, <c>which may go to Prod</c>.</summary>
    public static string InFlightAside(Deployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return deployment.MayGoTo is null ? InFlightText(deployment) : $"which {InFlightText(deployment)}";
    }

    /// <summary>
    /// The incoming badge: <c>↑ v2.8.0 waiting</c>, <c>↑ v2.7.2 deploying</c>, with the part note when it leaves a part out
    /// (<c>↑ v2.7.2 waiting · API only</c>), and <c>+1</c> with more; <c>↑ v2.8.0 may go to Prod</c> when that is not sure;
    /// empty without one.
    /// </summary>
    public static string IncomingBadge(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if ((target.Incoming.Count > 0 ? target.Incoming[0] : null) is not { } first)
        {
            return string.Empty;
        }

        var word = first.State == DeployStageState.Waiting ? "waiting" : InFlightText(first);
        var parts = first.PartsNote is { } note ? $" · {note}" : string.Empty;
        return $"↑ {first.Label} {word}{parts}{More(target.Incoming.Count)}";
    }

    /// <summary>The current deployment's part note on the row (<c>API only</c>); empty when it deployed every part.</summary>
    public static string CurrentParts(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Current?.PartsNote ?? string.Empty;
    }

    /// <summary>The incoming badge's compact form: <c>↑ v2.8.0</c> (and <c>+1</c>).</summary>
    public static string IncomingCompact(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return (target.Incoming.Count > 0 ? target.Incoming[0] : null) is { } first ? $"↑ {first.Label}{More(target.Incoming.Count)}" : string.Empty;
    }

    /// <summary>The incoming badge's tone: waiting for an approval, else running (deploying or queued).</summary>
    public static BadgeTone IncomingTone(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Incoming.Count > 0 ? InFlightTone(target.Incoming[0]) : BadgeTone.Running;
    }

    /// <summary>The tone of a deployment on its way: waiting for an approval, running, or neutral while queued.</summary>
    public static BadgeTone InFlightTone(Deployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return deployment.State switch
        {
            DeployStageState.Waiting => BadgeTone.Waiting,
            DeployStageState.Queued => BadgeTone.Neutral,
            DeployStageState.Running or DeployStageState.Succeeded or DeployStageState.Failed or DeployStageState.Canceled or DeployStageState.NotRun => BadgeTone.Running,
        };
    }

    /// <summary>
    /// What a finished deployment that did not succeed was, in one word: <c>rejected</c> (an approver's decision, as the
    /// Pipelines page says it), <c>approval timed out</c>, <c>check failed</c>, <c>cancelled</c> or <c>failed</c>.
    /// </summary>
    public static string FailedWord(Deployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return deployment.State == DeployStageState.Canceled ? "cancelled" : deployment.StoppedBy switch
        {
            DeployStop.Rejected => "rejected",
            DeployStop.TimedOut => "approval timed out",
            DeployStop.CheckFailed => "check failed",
            null => "failed",
        };
    }

    /// <summary>
    /// The tone of a deployment that did not succeed: a rejection and a cancellation are decisions (neutral), a timeout or
    /// a failed check waits on someone (waiting), anything else failed. As the Pipelines page tones a stopped stage.
    /// </summary>
    public static BadgeTone FailedTone(Deployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return deployment.State == DeployStageState.Canceled ? BadgeTone.Neutral : deployment.StoppedBy switch
        {
            DeployStop.Rejected => BadgeTone.Neutral,
            DeployStop.TimedOut or DeployStop.CheckFailed => BadgeTone.Waiting,
            null => BadgeTone.Failed,
        };
    }

    /// <summary><see cref="FailedTone"/> as a status, for a box about it.</summary>
    public static StatusKind FailedStatus(Deployment deployment) => FailedTone(deployment) switch
    {
        BadgeTone.Failed => StatusKind.Failed,
        BadgeTone.Waiting => StatusKind.Waiting,
        BadgeTone.Neutral or BadgeTone.Succeeded or BadgeTone.Running or BadgeTone.Orange or BadgeTone.Green or BadgeTone.Teal or BadgeTone.Slate or BadgeTone.Draft => StatusKind.Neutral,
    };

    /// <summary>The failed badge: <c>failed main @ 6d7e8f9</c>, <c>rejected 20261212.4</c>; empty without one.</summary>
    public static string FailedBadge(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Failed is { } failed ? $"{FailedWord(failed)} {failed.Label}" : string.Empty;
    }

    /// <summary>The failed badge's compact form: the word, capitalised (<c>Rejected</c>, <c>Failed</c>).</summary>
    public static string FailedCompact(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Failed is { } failed ? WordText.Capital(FailedWord(failed)) : string.Empty;
    }

    /// <summary>The superseded badge: <c>1 superseded</c>; empty without any.</summary>
    public static string SupersededBadge(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Superseded.Count > 0 ? $"{Number(target.Superseded.Count)} superseded" : string.Empty;
    }

    /// <summary>
    /// What a card says of one that still runs or waits after a newer one was deployed, in the pane's words: <c>older,
    /// superseded by v2.8.0</c>; without versions to compare not that it is older.
    /// </summary>
    /// <param name="superseded">The deployment and what supersedes it.</param>
    /// <param name="by">What supersedes it, as the card names it.</param>
    public static string OlderNote(SupersededDeployment superseded, string by)
    {
        ArgumentNullException.ThrowIfNull(superseded);
        return superseded.IsByVersion ? $"older, superseded by {by}" : $"superseded by {by}";
    }

    /// <summary>Why the superseded ones are: a newer version, or only a run queued later (which may have the older code).</summary>
    public static string SupersededReason(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Superseded.All(s => s.IsByVersion) ? "a newer deployment makes them pointless" : "a deployment queued later takes their place";
    }

    /// <summary>The current label, or <c>not known</c> (no success among the runs read: something may well run there).</summary>
    public static string CurrentLabel(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Current?.Label ?? "not known";
    }

    /// <summary>The row's age: since the current deployment, else since the newest one; empty without any.</summary>
    public static string Age(TargetDeployments target, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(target);
        return TimeText.Age((target.Current ?? (target.Deployments.Count > 0 ? target.Deployments[0] : null))?.Time, now);
    }

    /// <summary>
    /// The line in place of the deployments when none was found: <c>No run reached deploy_demo in the last 10 runs tagged
    /// Demo.</c> (<c>of pipeline 50</c> without a run tag).
    /// </summary>
    public static string EmptyLine(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var runs = target.RunsRead == 1 ? "the last run" : $"the last {Number(target.RunsRead)} runs";
        var which = target.Target.RunTag is { } tag
            ? $" tagged {tag}"
            : target.Target.Pipelines.Count == 1 ? $" of pipeline {Number(target.Target.Pipelines[0])}" : " of its pipelines";
        return IsImplicitStage(target.Target.Stage)
            ? $"No run ran the pipeline's jobs in {runs}{which}."
            : $"No run reached {target.Target.Stage} in {runs}{which}.";
    }

    /// <summary>
    /// Whether a target's stage is the implicit <c>__default</c> of a pipeline whose YAML has no stages
    /// (<see cref="PipelineRunRules.IsImplicitStage"/>): the app never names it, and says "the pipeline's jobs". Only the
    /// request itself (and its preview, which shows what is sent) still names it.
    /// </summary>
    public static bool IsImplicitStage(string stage) => PipelineRunRules.IsImplicitStage(stage);

    /// <summary>Said of a run that Azure DevOps' retention deleted.</summary>
    public const string DeletedText = "the run is no longer in Azure DevOps";

    /// <summary>The detail pane's line without a current deployment: that a stage was run again or what it ran before runs were missed, else the empty line when nothing was found, else that no deployment succeeded; what runs there is not known either way.</summary>
    public static string EmptyLineOrNone(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Now switch
        {
            NotKnownSinceRerun since =>
                $"What runs there now is {NotKnownText(target)} (run {Number(since.Rerun.RunId)}): it may have been deployed before that."
                + LastText(since.Last),
            NotKnownRunUnread unread =>
                $"What runs there now is {NotKnownText(target)} (run {Number(unread.Unread.RunId)}): it changed, and is read again with the next refresh." + LastText(unread.Last),
            NotKnownRunsMissed { Last: var last } =>
                $"What runs there now is not known: {last.Label} was deployed {PipelineRunRules.At(last.Time)}, and later runs were not all read.",
            NoSuccessRead or RunsThere =>
                $"{(target.IsEmpty ? EmptyLine(target) : "No deployment in the runs read succeeded.")} What runs there now is not known.",
        };
    }

    private static string LastText(Deployment? last) =>
        last is null ? string.Empty : $" Last known: {last.Label}, deployed {PipelineRunRules.At(last.Time)}.";

    /// <summary>
    /// Where the target's deployments come from: <c>Stage deploy_prod of pipeline 51 · runs found by the tag Prod</c>. The
    /// tag only finds runs: a run found otherwise counts too (<see cref="DeploymentRules.Counts"/>).
    /// </summary>
    public static string SourceLine(Shared.Profiles.DeployTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var pipelines = target.Pipelines.Count == 1
            ? $"pipeline {Number(target.Pipelines[0])}"
            : $"pipelines {string.Join(", ", target.Pipelines.Select(Number))}";
        var tag = target.RunTag is { } runTag ? $" · runs found by the tag {runTag}" : " · every run";
        return IsImplicitStage(target.Stage) ? $"The jobs of {pipelines} (no stages){tag}" : $"Stage {target.Stage} of {pipelines}{tag}";
    }

    /// <summary>The shared-stage note: <c>Shares its stage deploy_test with orders-api docs · Test: a rerun of it deploys both.</c>; null when none.</summary>
    public static string? SharedStageLine(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.SharesStageWith.Count == 0)
        {
            return null;
        }

        var others = string.Join(", ", target.SharesStageWith.Select(KeyText));
        var all = target.SharesStageWith.Count == 1 ? "both" : "all of them";
        return IsImplicitStage(target.Target.Stage)
            ? $"Shares the pipeline's jobs with {others}: a rerun of them deploys {all}."
            : $"Shares its stage {target.Target.Stage} with {others}: a rerun of it deploys {all}.";
    }

    /// <summary>Whether Roll back is offered, in words (the Roll back… button says why not when it is off).</summary>
    public static string RollbackLine(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var earlier = target.History.Count(d => d.RunId != target.Current?.RunId);
        return target.Rollback switch
        {
            RollbackPolicy.Allowed when earlier == 1 =>
                "Roll back: allowed, to the earlier successful deployment under History.",
            RollbackPolicy.Allowed when earlier > 1 =>
                $"Roll back: allowed, to any of the {Number(earlier)} earlier successful deployments under History.",
            RollbackPolicy.Allowed => "Roll back: allowed, but there is no earlier successful deployment to go back to.",
            RollbackPolicy.RefusedByProfile => "Roll back: not offered; the profile says rollback: false for this target.",
            RollbackPolicy.RefusedSharedStage => $"Roll back: not offered, because another target shares {(IsImplicitStage(target.Target.Stage) ? "the pipeline's jobs" : "the stage")} and the profile does not allow it (rollback: true would).",
        };
    }

    /// <summary>One deployment's line in the detail pane: <c>deployed 11 Dec 16:02 · Alex Example</c>, <c>rejected 12 Dec 10:12</c>.</summary>
    public static string DeploymentNote(Deployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        var what = deployment.State switch
        {
            DeployStageState.Succeeded => deployment.IsRerun ? "deployed again (a rerun)" : "deployed",
            DeployStageState.Waiting or DeployStageState.Running or DeployStageState.Queued =>
                deployment.MayGoTo is null ? InFlightText(deployment) : $"{InFlightText(deployment)} · queued",
            DeployStageState.Failed or DeployStageState.Canceled or DeployStageState.NotRun => FailedWord(deployment),
        };
        var redeploy = deployment.RedeployOf is { } source ? $" · redeploy of {Number(source)}" : string.Empty;
        var parts = deployment.PartsNote is { } note ? $" · {note}" : string.Empty;
        return $"{what} {PipelineRunRules.At(deployment.Time)} · {deployment.RequestedFor}{redeploy}{parts}{(deployment.IsRunDeleted ? $" · {DeletedText}" : string.Empty)}";
    }

    /// <summary>A target's key as the page names it: <c>orders-api · Prod</c>.</summary>
    public static string KeyText(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var slash = key.LastIndexOf('/');
        return slash < 0 ? key : $"{key[..slash]} · {key[(slash + 1)..]}";
    }

    private static string More(int count) => count > 1 ? $" +{Number(count - 1)}" : string.Empty;

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
}
