using System.Globalization;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Which deploy approvals wait for me, what they require in words, and whether a newer run of the same pipeline makes
/// approving one risky (<see cref="Newer"/>).
/// </summary>
public static class ApprovalRules
{
    /// <summary>How many of the project's pending approvals are read (one call).</summary>
    public const int ListTop = 100;

    /// <summary>The most approvals shown (the ones waiting longest).</summary>
    public const int MaxApprovals = 25;

    /// <summary>The most approvals waiting for others that are shown (the ones waiting longest).</summary>
    public const int MaxOtherApprovals = 25;

    /// <summary>How many runs of a pipeline are read to find newer ones (one call per pipeline).</summary>
    public const int PipelineRunsTop = 10;

    /// <summary>How many newer runs per pipeline have their timeline read, newest first.</summary>
    public const int NewerRunsPerPipeline = 3;

    /// <summary>
    /// Whether an approval waits for me: pending; a step still pending is assigned to me, or to a group and Azure DevOps
    /// lets me answer it (its permissions for me, on the step or the approval, include update: I am a member, or I
    /// administer the resource); I am not among those who may not approve; and I have not answered it already.
    /// </summary>
    public static bool IsMine(Approval approval, Guid me)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.Status != ApprovalStatus.Pending || IsBlocked(approval, me) || MyAnswer(approval, me) is not null)
        {
            return false;
        }

        return (approval.Steps ?? []).Any(step => step.Status == ApprovalStatus.Pending
            && step.AssignedApprover is { } assigned
            && (PersonKey.IsSame(assigned.Id, me)
                || (assigned.IsContainer == true && ((step.Permissions | approval.Permissions) & ApprovalPermissions.Update) != 0)));
    }

    /// <summary>Whether an approval waits for others: pending, and not <see cref="IsMine"/>.</summary>
    public static bool IsForOthers(Approval approval, Guid me)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return approval.Status == ApprovalStatus.Pending && !IsMine(approval, me);
    }

    /// <summary>
    /// Whether I may answer an approval that waits for others: it is pending, I am not among those who may not approve, I
    /// have not answered it, and the permissions Azure DevOps returned for me (on the approval, or on a step still pending)
    /// include update. A step of my own that is not yet actionable (approvers in sequence) means it is not my turn.
    /// Never worked out from a name, a group or <c>resourceAdmin</c>: unknown permissions are no permission.
    /// </summary>
    public static bool CanApproveForOthers(Approval approval, Guid me)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.Status != ApprovalStatus.Pending || IsBlocked(approval, me) || MyAnswer(approval, me) is not null)
        {
            return false;
        }

        var steps = approval.Steps ?? [];
        if (steps.Any(s => s.Status == ApprovalStatus.Uninitiated && PersonKey.IsSame(s.AssignedApprover?.Id, me)))
        {
            return false;
        }

        var permissions = steps
            .Where(s => s.Status == ApprovalStatus.Pending)
            .Aggregate(approval.Permissions, (all, step) => all | step.Permissions);
        return (permissions & ApprovalPermissions.Update) != 0;
    }

    /// <summary>A name without a group's project prefix: <c>[Sample Project]\Release approvers</c> is <c>Release approvers</c>.</summary>
    public static string ShortName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var end = name.IndexOf("]\\", StringComparison.Ordinal);
        return name.StartsWith('[') && end > 0 ? name[(end + 2)..] : name;
    }

    /// <summary>Names in words: <c>A</c>, <c>A and B</c>, <c>A, B and C</c>; <c>someone</c> without any.</summary>
    public static string Names(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.Count == 0 ? "someone" : WordText.Join(names);
    }

    /// <summary>
    /// Who is asked now: the approvers whose turn it is (with approvers in order, not those still to come). With none
    /// pending, those still to come; with every one answered, all.
    /// </summary>
    public static string Asked(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var now = approval.Approvers.Where(a => a.Status == ApproverStatus.Pending).ToList();
        var waiting = now.Count > 0 ? now : [.. approval.Approvers.Where(a => a.Status == ApproverStatus.NotYet)];
        return Names([.. (waiting.Count > 0 ? waiting : approval.Approvers).Select(a => ShortName(a.Name))]);
    }

    /// <summary><see cref="Asked"/>, then who comes after: <c>Noor Sample, then Ivo Sample</c>.</summary>
    public static string AskedInOrder(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var later = approval.Approvers.Where(a => a.Status == ApproverStatus.NotYet).Select(a => ShortName(a.Name)).ToList();
        return later.Count > 0 && approval.Approvers.Any(a => a.Status == ApproverStatus.Pending)
            ? $"{Asked(approval)}, then {Names(later)}"
            : Asked(approval);
    }

    /// <summary>Why an approval cannot be answered until its details, and its deploy targets, are read; null once they are.</summary>
    public static string? NotReadReason(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return approval.Details switch
        {
            ApprovalReadState.Read => null,
            ApprovalReadState.Failed when approval.TargetsRefused => "Azure DevOps refused to show the runs, so what runs now where it deploys is not known. It could not be compared and cannot be answered here. Open it in the browser.",
            ApprovalReadState.Failed when approval.TargetsNotRead => "What runs now where it deploys could not be read, so it could not be compared and cannot be answered here now. It is tried again within a minute, or open it in the browser.",
            ApprovalReadState.Reading when approval.TargetsNotRead => "What runs now where it deploys is still being read.",
            ApprovalReadState.Failed => "Its run and stage could not be read, so it cannot be answered here now. It is tried again within a minute, or open it in the browser.",
            ApprovalReadState.Reading => "Its run and stage are still being read.",
        };
    }

    /// <summary>
    /// The second line of a two-line row: who requested it (mine) or whom it waits for (others), and how long; once someone
    /// approved, how many of how many and who is still waited for. An approval I answered says so, and one that is over how it ended.
    /// </summary>
    public static string WaitingForLine(ApprovalSnapshot approval, string age)
    {
        ArgumentNullException.ThrowIfNull(approval);
        ArgumentNullException.ThrowIfNull(age);
        var since = age.Length == 0 ? string.Empty : age == "now" ? ", just now" : $", {age} ago";
        var mine = approval.MyAnswer is { } answer ? $"You {PipelineRunRules.StatusText(answer)}. " : string.Empty;
        var approved = approval.Approvers.Where(a => a.Status == ApproverStatus.Approved).ToList();
        if (approved.Count > 0)
        {
            var who = Names([.. approved.Select(a => ShortName(a.AnsweredBy ?? a.Name))]);
            var count = $"{ApprovedOf(approval)} approved: {who}.";
            if (approval.Status is ApproverStatus.Pending or ApproverStatus.NotYet)
            {
                return $"{mine}{count} Waiting for {AskedInOrder(approval)}";
            }

            return approval.Status == ApproverStatus.Approved ? mine + count : Ended();
        }

        if (approval.Status is not (ApproverStatus.Pending or ApproverStatus.NotYet))
        {
            return Ended();
        }

        if (approval.ForOthers || mine.Length > 0)
        {
            return $"{mine}Waiting for {AskedInOrder(approval)}{since}";
        }

        return approval.Run?.RequestedFor is { } requester ? $"Requested by {requester}{since}" : $"Waiting{since}";

        // My rejection is how it ended.
        string Ended() => approval.MyAnswer == ApproverStatus.Rejected ? mine.TrimEnd()
            : $"{mine}{EndedText(approval.Status, approval.Approvers) ?? "It was approved."}";
    }

    /// <summary>How many approved, of how many are needed: <c>1 of 2</c>.</summary>
    public static string ApprovedOf(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var min = approval.MinRequiredApprovers;
        var required = min <= 0 ? approval.Approvers.Count : Math.Min(min, approval.Approvers.Count);
        return $"{Number(approval.Approvers.Count(a => a.Status == ApproverStatus.Approved))} of {Number(required)}";
    }

    /// <summary>
    /// The first line of a two-line row: the app (else the pipeline), the environment, and the version tag the run was built
    /// from (else its name): <c>orders-api to Prod, v2.8.0</c>, <c>orders-api and 1 more to Test, v2.8.0</c> for a stage that
    /// deploys several targets.
    /// </summary>
    public static string TargetLine(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var targets = approval.Targets;
        var environments = targets.Select(t => t.Environment).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var more = targets.Count > 1 ? $" and {Number(targets.Count - 1)} more" : string.Empty;
        var app = targets.Count == 0 ? approval.Pipeline : environments > 1 ? targets[0].App : $"{targets[0].App}{more}";
        var environment = targets.Count > 0 ? environments > 1 ? $"{targets[0].Environment}{more}" : targets[0].Environment
            : (string.Equals(approval.ResourceType, "environment", StringComparison.OrdinalIgnoreCase) ? approval.Resource : null);
        var version = approval.Run?.SourceBranch is { } branch && branch.StartsWith(GitRefs.TagsPrefix, StringComparison.Ordinal)
            ? GitRefs.Tag(branch)
            : approval.RunName;
        return environment is null ? $"{app}, {version}" : $"{app} to {environment}, {version}";
    }

    /// <summary>Every target the stage deploys, for the dialogs; null when no target is known to wait for it.</summary>
    public static string? DeploysSentence(ApprovalSnapshot approval) => Places(approval) is { } places ? $"The stage deploys {places}." : null;

    /// <summary>
    /// Every target the stage deploys: <c>orders-api and orders-api docs to Test</c>; null when no target is known to wait
    /// for it.
    /// </summary>
    public static string? Places(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var places = approval.Targets
            .GroupBy(t => t.Environment, StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{WordText.Join([.. g.Select(t => t.App)])} to {g.Key}")
            .ToList();
        return places.Count == 0 ? null : WordText.Join(places);
    }

    /// <summary>The detail pane's line for an approval that waits for others: who was asked and whether I may answer.</summary>
    public static string AskedSentence(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var rest = approval.MyAnswer is { } answer ? $"You already answered it: {PipelineRunRules.StatusText(answer)}."
            : approval.IAmBlocked ? "You can see this, but the run's requester may not answer it."
            : !approval.CanAnswer ? "You can see this, but Azure DevOps does not let you answer it."
            : NotReadReason(approval) is null ? "You are allowed to approve for them."
            // The reason stands above it.
            : null;
        return rest is null ? $"Asked: {AskedInOrder(approval)}." : $"Asked: {AskedInOrder(approval)}. {rest}";
    }

    /// <summary>Whether I am among those who may not approve (the requester, when the check forbids it).</summary>
    public static bool IsBlocked(Approval approval, Guid me)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return (approval.BlockedApprovers ?? []).Any(b => PersonKey.IsSame(b.Id, me));
    }

    /// <summary>My answer when I already gave one (a step I answered, for myself or for a group), else null.</summary>
    public static ApproverStatus? MyAnswer(Approval approval, Guid me)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return (approval.Steps ?? [])
            .Where(s => s.Status is not (ApprovalStatus.Pending or ApprovalStatus.Uninitiated) && PersonKey.IsSame(s.ActualApprover?.Id, me))
            .Select(s => (ApproverStatus?)PipelineRunRules.Map(s.Status))
            .FirstOrDefault();
    }

    /// <summary>Whether Azure DevOps lets me answer: its permissions for me include update.</summary>
    public static bool CanAnswer(Approval approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var permissions = (approval.Steps ?? []).Aggregate(approval.Permissions, (all, step) => all | step.Permissions);
        return (permissions & ApprovalPermissions.Update) != 0;
    }

    /// <summary>
    /// The newer run that makes approving <paramref name="run"/> at the stage <paramref name="stageRefName"/> risky: a run
    /// of the same pipeline queued after it (on any branch) whose same stage (by reference name, else by name) has
    /// deployed, is running, waits for approval, or ran and did not succeed. A stage a check stopped (rejected) or that
    /// was skipped deployed nothing and does not count. The furthest one wins (deployed, running, waiting, ran), then the
    /// newest. Null when there is none, or when the stage is not known.
    /// </summary>
    public static NewerRunSnapshot? Newer(PipelineRunSnapshot run, string? stageRefName, string? stageName, IEnumerable<PipelineRunSnapshot> runs)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(runs);
        if (stageRefName is null && stageName is null)
        {
            return null;
        }

        return runs
            .Where(r => r.Id != run.Id && r.PipelineId == run.PipelineId && PipelineRunRules.IsLater(r, run))
            .Select(r => (Run: r, Stage: (r.Stages ?? []).FirstOrDefault(s => Same(s, stageRefName, stageName))))
            .Select(x => (x.Run, x.Stage, Progress: x.Stage is null ? null : Progress(x.Stage)))
            .Where(x => x.Progress is not null)
            .OrderBy(x => x.Progress switch
            {
                NewerRunProgress.Deployed => 0,
                NewerRunProgress.Running => 1,
                NewerRunProgress.Waiting => 2,
                NewerRunProgress.Ran or NewerRunProgress.Queued or null => 3,
            })
            .ThenByDescending(x => x.Run.QueuedAt)
            .ThenByDescending(x => x.Run.Id)
            .Select(x => new NewerRunSnapshot(
                x.Run.Id,
                x.Run.Name,
                x.Progress!.Value,
                x.Progress == NewerRunProgress.Ran ? PipelineRunRules.StateText(x.Stage!) : null))
            .FirstOrDefault();
    }

    /// <summary>
    /// The approval as the page shows it: with the deploy targets' verdict on its newer run when
    /// <paramref name="targets"/> judge it (the profile describes deployments and a target waits for it), else as read,
    /// with <see cref="Newer"/>'s. The one place for it, wherever the approval is shown (a list's row, a tab beside): until
    /// the targets of a pipeline they cover are read, the approval does not count as read either, so it cannot be answered
    /// without that verdict.
    /// </summary>
    public static ApprovalSnapshot WithTargets(ApprovalSnapshot approval, IApprovalTargets? targets)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (targets is null)
        {
            return approval;
        }

        approval = approval with { Targets = targets.TargetsOf(approval.Id), Guard = targets.GuardOf(approval) };
        // Only what still waits for an answer waits for the targets: a finished one says how it ended.
        if (approval.Status == ApproverStatus.Pending && approval.Details == ApprovalReadState.Read
            && targets.StateOf(approval) is var state and not ApprovalReadState.Read
            && (approval.Run is not { } run || targets.Covers(run.PipelineId)))
        {
            approval = approval with { Details = state, TargetsNotRead = true, TargetsRefused = targets.IsLeftOut };
        }

        // Once answered the targets may be read no more, while others can still approve: what they judged then stands, also
        // that nothing supersedes it. An approval judged before still knows what its own rule said.
        var own = approval.IsJudged ? approval.OwnNewer : approval.Newer;
        var isRead = targets.StateOf(approval) == ApprovalReadState.Read;
        if (!isRead && approval is { Status: ApproverStatus.Pending, Answer: { IsJudged: true } answer })
        {
            return approval with { IsJudged = true, OwnNewer = own, Newer = NewerSince(approval, answer, own), Guard = answer.Guard };
        }

        var isJudged = isRead && (approval.Run is not { } its || targets.Covers(its.PipelineId));
        approval = approval with { IsJudged = isJudged, OwnNewer = isJudged ? own : null, Newer = own };
        return targets.TryNewer(approval.Id, out var newer) ? approval with { Newer = newer } : approval;
    }

    // A run that came after my answer was not judged: it is said as its own rule does. Beside one that was judged newer, that
    // one stays (its version is known to be higher) and the later one is said under it.
    private static NewerRunSnapshot? NewerSince(ApprovalSnapshot approval, ApprovalAnswer answer, NewerRunSnapshot? own)
    {
        if (own is null || own.Id == answer.OwnNewer?.Id || own.Id == answer.Newer?.Id)
        {
            return answer.Newer;
        }

        return answer.Newer is not { } judged ? own
            : judged with { Warning = $"{NewerWarning(approval with { Newer = judged })}\n{NewerWarning(approval with { Newer = own })}" };
    }

    /// <summary>
    /// How an approval ended when it was not approved: <c>It was rejected by Alex Example.</c>, <c>It timed out.</c>; null
    /// while it waits and once it is approved. Without a name when it is not known who rejected it.
    /// </summary>
    public static string? EndedText(ApproverStatus status, IReadOnlyList<ApproverSnapshot> approvers)
    {
        ArgumentNullException.ThrowIfNull(approvers);
        var rejecter = approvers.FirstOrDefault(a => a.Status == ApproverStatus.Rejected);
        return status switch
        {
            ApproverStatus.Pending or ApproverStatus.NotYet or ApproverStatus.Approved => null,
            ApproverStatus.Rejected => (rejecter?.AnsweredBy ?? (rejecter is { IsGroup: false, Id: not null } ? rejecter.Name : null)) is { } name
                ? $"It was rejected by {name}."
                : "It was rejected.",
            ApproverStatus.TimedOut => "It timed out.",
            ApproverStatus.Canceled => "It was cancelled.",
            ApproverStatus.Skipped => "It was skipped.",
            ApproverStatus.Unknown => "It is no longer pending.",
        };
    }

    /// <summary>
    /// The warning when a newer run exists, with why it matters: <c>A run queued later, web Deploy release-20261214.3, is also
    /// waiting at Deploy to Prod. …</c>; null without one. This rule goes by when the runs were queued, which does not say
    /// whose code is newer, so it says no more than that.
    /// </summary>
    public static string? NewerWarning(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.Newer is not { } newer)
        {
            return null;
        }

        if (newer.Warning is { } targets)
        {
            return targets;
        }

        var stage = approval.GatesRunsJobs ? "its jobs" : approval.StageText;
        return newer.Progress switch
        {
            NewerRunProgress.Waiting =>
                $"A run queued later, {newer.Name}, is also waiting at {stage}. Approving this one may deploy older code: approve the one you mean.",
            NewerRunProgress.Running =>
                $"A run queued later, {newer.Name}, is already running {stage}. Approving this one may deploy older code after it.",
            NewerRunProgress.Deployed =>
                $"A run queued later, {newer.Name}, has already deployed to {approval.Resource ?? stage}. Approving this one may deploy older code over it.",
            NewerRunProgress.Queued =>
                $"A run queued later, {newer.Name}, is on its way to {stage}: it has not reached it yet. Approving this one may deploy older code until it does.",
            NewerRunProgress.Ran =>
                $"A run queued later, {newer.Name}, has already run {stage} ({newer.StageResult}). Approving this one may deploy older code than it did.",
        };
    }

    /// <summary>
    /// The requirement in words: <c>At least 1 approver must approve.</c>, <c>All 3 approvers must approve, in order.</c>,
    /// then who may not approve: <c>Robin Sample requested the run and may not approve it.</c>
    /// </summary>
    public static string Requirement(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var count = approval.Approvers.Count;
        var min = approval.MinRequiredApprovers;
        var who = min <= 0 || (count > 0 && min >= count)
            ? count == 1 ? "The approver must approve" : $"All {Number(count)} approvers must approve"
            : min == 1 ? "At least 1 approver must approve" : $"At least {Number(min)} approvers must approve";
        var order = approval.InSequence ? ", in order" : string.Empty;
        var requester = approval.Run?.RequestedFor;
        var blocked = approval.RequesterBlocked && requester is not null
            ? $" {requester} requested the run and may not approve it."
            : approval.Blocked.Count > 0
                ? $" May not approve: {string.Join(", ", approval.Blocked)}."
                : requester is not null ? $" {requester} requested the run; the requester may approve too." : string.Empty;
        return $"{who}{order}.{blocked}";
    }

    /// <summary>
    /// The timeout in words: <c>Times out after 3 days (17 Dec 08:00) unless approved.</c>; null when not given.
    /// </summary>
    public static string? TimeoutText(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.TimeoutMinutes is not { } minutes || minutes <= 0)
        {
            return null;
        }

        var span = TimeSpan.FromMinutes(minutes);
        var length = span.TotalDays >= 1 && span.TotalDays == Math.Floor(span.TotalDays) ? WordText.Count((int)span.TotalDays, "day")
            : span.TotalHours >= 1 && span.TotalHours == Math.Floor(span.TotalHours) ? WordText.Count((int)span.TotalHours, "hour")
            : WordText.Count(minutes, "minute");
        var at = approval.WaitingSince is { } since ? $" ({PipelineRunRules.At(since + span)})" : string.Empty;
        return $"Times out after {length}{at} unless approved.";
    }

    private static NewerRunProgress? Progress(StageSnapshot stage) => stage switch
    {
        { AwaitingApproval: true } => NewerRunProgress.Waiting,
        { State: StageState.Running } => NewerRunProgress.Running,
        { State: StageState.Completed, Result: StageResult.Succeeded or StageResult.SucceededWithIssues } => NewerRunProgress.Deployed,
        { State: StageState.Completed, Result: StageResult.Failed, StoppedBy: null, CheckUnread: false } => NewerRunProgress.Ran,
        // Not reached, or ended in a way that says nothing of what it deployed.
        { State: StageState.Unknown or StageState.Pending }
            or { State: StageState.Completed, Result: StageResult.None or StageResult.Failed or StageResult.Canceled or StageResult.Skipped or StageResult.Abandoned or StageResult.Unknown } => null,
    };

    private static bool Same(StageSnapshot stage, string? refName, string? name) =>
        refName is not null
            ? string.Equals(stage.RefName, refName, StringComparison.OrdinalIgnoreCase)
            : string.Equals(stage.Name, name, StringComparison.OrdinalIgnoreCase);

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
}
