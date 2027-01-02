using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// The deploy target rules, pure functions over what <see cref="LoadDeployments"/>
/// read: which runs count for a target, what its stage did on each, and from those deployments what is current, incoming,
/// failed, superseded and in the history. Names of apps, environments, stages and parameters come only from the profile.
/// </summary>
public static class DeploymentRules
{
    /// <summary>How many recent runs a target reads when the profile does not say (<c>runs</c>).</summary>
    public const int DefaultRuns = 10;

    /// <summary>How many characters of a commit id a branch label shows (<c>main @ 1a2b3c4</c>).</summary>
    public const int ShortCommitLength = 7;

    /// <summary>The runs a target's query asks for: its <c>runs</c>, else <see cref="DefaultRuns"/>.</summary>
    public static int RunsOf(DeployTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Runs is > 0 and var runs ? runs : DefaultRuns;
    }

    /// <summary>
    /// What a stage did (matching the Pipelines slice's reading of a timeline): completed and succeeded (with
    /// or without issues) is succeeded; failed is failed; cancelled or abandoned is canceled; any other completed result
    /// (skipped) is not run; a stage not completed in a completed run is not run; otherwise an in-progress approval check
    /// of the stage makes it waiting, an in-progress stage running, and anything else queued.
    /// </summary>
    public static DeployStageState StateOf(TimelineIndex index, TimelineRecord stage, bool runCompleted)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(stage);
        if (stage.State == TimelineRecordState.Completed)
        {
            return stage.Result switch
            {
                TaskResult.Succeeded or TaskResult.SucceededWithIssues => DeployStageState.Succeeded,
                TaskResult.Failed => DeployStageState.Failed,
                TaskResult.Canceled or TaskResult.Abandoned => DeployStageState.Canceled,
                _ => DeployStageState.NotRun,
            };
        }

        if (runCompleted)
        {
            return DeployStageState.NotRun;
        }

        if (WaitingApprovals(index, stage).Any())
        {
            return DeployStageState.Waiting;
        }

        return stage.State == TimelineRecordState.InProgress ? DeployStageState.Running : DeployStageState.Queued;
    }

    /// <summary>
    /// The stages of a run's timeline, in order, each with what it did (<see cref="StateOf"/>), and for a failed stage what
    /// stopped it when a check did (<see cref="StoppedBy"/>, from <paramref name="approvals"/>: the approvals of its
    /// checks that did not pass, read by <see cref="LoadDeployments"/>).
    /// </summary>
    public static IReadOnlyList<DeployStageSnapshot> Stages(
        IReadOnlyList<TimelineRecord>? records,
        bool runCompleted,
        IReadOnlyDictionary<Guid, Approval>? approvals = null)
    {
        var index = new TimelineIndex(records);
        approvals ??= new Dictionary<Guid, Approval>();
        return
        [
            .. index.Stages
                .OrderBy(s => s.Order ?? int.MaxValue)
                .Select(stage =>
                {
                    var state = StateOf(index, stage, runCompleted);
                    var waiting = state == DeployStageState.Waiting ? WaitingApprovals(index, stage).Select(c => c.Id).ToList() : [];
                    var checks = state == DeployStageState.Failed ? PipelineRunRules.FailedChecks(index.ChecksOf(stage)) : [];
                    return new DeployStageSnapshot(
                        string.IsNullOrWhiteSpace(stage.Identifier) ? stage.Name ?? string.Empty : stage.Identifier,
                        stage.Name ?? stage.Identifier ?? string.Empty,
                        state,
                        stage.StartTime,
                        stage.FinishTime,
                        Math.Max(stage.Attempt, 1),
                        waiting.Count > 0 ? waiting[0] : null,
                        StoppedBy(checks, approvals),
                        checks.Any(c => TimelineIndex.IsApprovalCheck(c) && !approvals.ContainsKey(c.Id)))
                    {
                        OtherApprovals = waiting.Count > 1 ? waiting[1..] : null,
                        Before = RerunRules.BeforeOf(stage),
                    };
                }),
        ];
    }

    /// <summary>
    /// The approvals to read for a run's timeline: the approval checks that did not pass of its failed stages whose
    /// identifier is one of <paramref name="stages"/> (the profile's deploy stages, ignoring case). Reading them tells a
    /// rejection (a decision) from a timeout; other stages are not read.
    /// </summary>
    public static IReadOnlyList<Guid> ApprovalChecksToRead(IReadOnlyList<TimelineRecord>? records, IReadOnlyCollection<string> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        return PipelineRunRules.ApprovalChecksToRead(
            records,
            s => stages.Contains(string.IsNullOrWhiteSpace(s.Identifier) ? s.Name ?? string.Empty : s.Identifier, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// What stopped a failed stage, from its checks that did not pass (the Pipelines slice decides what each means:
    /// <see cref="PipelineRunRules.StoppedBy"/>): a rejected approval first, then a timed-out one, then another check;
    /// null when none says (a job failed, or an approval could not be read).
    /// </summary>
    public static DeployStop? StoppedBy(IReadOnlyList<TimelineRecord> checks, IReadOnlyDictionary<Guid, Approval> approvals)
    {
        ArgumentNullException.ThrowIfNull(checks);
        ArgumentNullException.ThrowIfNull(approvals);
        return checks
            .Select(c => PipelineRunRules.StoppedBy(c, approvals.GetValueOrDefault(c.Id)))
            .OfType<StageCheckSnapshot>()
            .OrderBy(c => c.Outcome)
            .Select(c => (DeployStop?)(c.Outcome switch
            {
                StageCheckOutcome.ApprovalRejected => DeployStop.Rejected,
                StageCheckOutcome.ApprovalTimedOut => DeployStop.TimedOut,
                StageCheckOutcome.CheckFailed => DeployStop.CheckFailed,
            }))
            .FirstOrDefault();
    }

    /// <summary>
    /// Whether <paramref name="run"/> can have deployed <paramref name="target"/>, before its timeline is read: it is a run
    /// of one of the target's pipelines and it meets the target's <c>when</c> condition (<see cref="MeetsWhen"/>). The
    /// target's run tag is not a condition: it only finds runs (<see cref="LoadDeployments.Queries"/>), because a
    /// pipeline tags a run with an environment from a job inside that environment's stage, so a run waiting at (or
    /// rejected at, or queued for) an environment does not carry its tag yet. The target's stage in the run's timeline
    /// then decides what the run did there. A parameter the run left out takes its default for the run's pipeline
    /// (<see cref="DeploymentSettings.DefaultsFor"/>: the pipeline's own entry, then the shared defaults). A pull request
    /// run counts too: one that ran a deploy stage did deploy (<see cref="DeploymentOverlay"/> hides what it has not reached).
    /// Not for a target of a pipeline without stages (its stage is <c>__default</c>): every run has that stage, so a
    /// validation that ran its jobs says nothing about a deployment.
    /// </summary>
    public static bool Counts(DeployTarget target, DeployRunSnapshot run, DeploymentSettings? settings)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(run);
        return target.Pipelines.Contains(run.DefinitionId)
            && !(IsPullRequestRun(run) && string.Equals(target.Stage, PipelineRunRules.ImplicitStageName, StringComparison.OrdinalIgnoreCase))
            && MeetsWhen(target.When, run.Parameters, settings?.DefaultsFor(run.DefinitionId));
    }

    /// <summary>Whether it validates a pull request (<c>refs/pull/…</c>): such a run does not say where it will deploy.</summary>
    public static bool IsPullRequestRun(DeployRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.SourceBranch.StartsWith("refs/pull/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether a run queued with <paramref name="parameters"/> meets <paramref name="when"/>: any one of its groups is met
    /// ("or"), a group when each parameter it names has the value given (ignoring case, so <c>True</c> is <c>true</c>), a
    /// parameter the run left out taking its <paramref name="defaults"/> value. A parameter with neither a value nor a
    /// default does not meet it (the pipeline's own default is not known). No condition: met.
    /// </summary>
    public static bool MeetsWhen(
        IReadOnlyList<IReadOnlyDictionary<string, string>>? when,
        IReadOnlyDictionary<string, string> parameters,
        IReadOnlyDictionary<string, string>? defaults)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        return when is null || when.Any(group => MeetsAll(group, parameters, defaults));
    }

    /// <summary>Whether a run queued with <paramref name="parameters"/> has every value of <paramref name="group"/> (one group of a <c>when</c>, or a mode's parameters).</summary>
    public static bool MeetsAll(
        IReadOnlyDictionary<string, string> group,
        IReadOnlyDictionary<string, string> parameters,
        IReadOnlyDictionary<string, string>? defaults)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(parameters);
        foreach (var (name, wanted) in group)
        {
            var value = Find(parameters, name) ?? (defaults is null ? null : Find(defaults, name));
            if (value is null || !string.Equals(value.Trim(), wanted.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether a run may meet <paramref name="when"/>, as far as is known: as <see cref="MeetsWhen"/>, but a parameter with
    /// neither a value nor a default counts as met, as it may have any.
    /// </summary>
    public static bool MayMeetWhen(
        IReadOnlyList<IReadOnlyDictionary<string, string>>? when,
        IReadOnlyDictionary<string, string> parameters,
        IReadOnlyDictionary<string, string>? defaults)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        return when is null || when.Any(group => group.All(wanted =>
            (Find(parameters, wanted.Key) ?? (defaults is null ? null : Find(defaults, wanted.Key))) is not { } value
            || string.Equals(value.Trim(), wanted.Value.Trim(), StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// The run a redeploy run deployed again: for a run of the profile's redeploy pipeline, its source run parameter as a
    /// build id; null for any other run, or a value that is not a positive id.
    /// </summary>
    public static int? SourceRunOf(DeployRunSnapshot run, RedeploySettings? redeploy)
    {
        ArgumentNullException.ThrowIfNull(run);
        return redeploy is not null
            && run.DefinitionId == redeploy.Pipeline
            && Find(run.Parameters, redeploy.SourceRunParameter) is { } text
            && int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && id > 0
                ? id
                : null;
    }

    /// <summary>
    /// A run's label: the tag's name when it ran from a tag (<c>v2.8.0</c>), else its branch and short commit
    /// (<c>main @ 1a2b3c4</c>), the branch alone without a commit.
    /// </summary>
    public static string Label(string? sourceBranch, string? commit)
    {
        if (VersionNames.TagOfRef(sourceBranch) is { } tag)
        {
            return tag;
        }

        var branch = GitRefs.Branch(sourceBranch, StringComparison.OrdinalIgnoreCase) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(commit))
        {
            return string.IsNullOrEmpty(branch) ? "unknown source" : branch;
        }

        var shortCommit = commit.Length > ShortCommitLength ? commit[..ShortCommitLength] : commit;
        return string.IsNullOrEmpty(branch) ? shortCommit : $"{branch} @ {shortCommit}";
    }

    /// <summary>
    /// The target's deployments: each run that <see cref="Counts"/> for it whose timeline has a stage with the target's
    /// identifier (ignoring case) that ran (anything but not run), newest first; a pull request run cancelled before that
    /// stage started did nothing there. A redeploy is labelled, and versioned, as
    /// the run it deployed again (from <paramref name="list"/>'s runs or its sources); an unknown source labels it
    /// "redeploy of 9071". Runs whose timeline was not read give no deployment.
    /// </summary>
    public static IReadOnlyList<Deployment> Deployments(DeployTarget target, DeploymentList list, ConnectionProfile profile) =>
        [.. WithReruns(target, list, profile).Where(IsDeployment)];

    private static bool IsStageOf(DeployStageSnapshot stage, DeployTarget target) =>
        string.Equals(stage.Identifier, target.Stage, StringComparison.OrdinalIgnoreCase);

    private static bool IsDeployment(Deployment read) => read.State != DeployStageState.NotRun && !read.IsUnread;

    // The deployments, and what else bears on what runs there (TargetDeployments.Unsure): the stages asked to run again that
    // have not run (skipped, or cancelled before they started), whose earlier attempts still count, and the
    // stage of a run that changed, or had not finished, and could not be read since: it may have deployed meanwhile.
    private static List<Deployment> WithReruns(DeployTarget target, DeploymentList list, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(profile);
        var deployments = new List<Deployment>();
        foreach (var run in list.Runs)
        {
            if ((run.Stages ?? run.StagesBefore) is not { } stages || !Counts(target, run, profile.Deployments))
            {
                continue;
            }

            var stage = stages.FirstOrDefault(s => IsStageOf(s, target));
            if (stage is null)
            {
                continue;
            }

            var didNothing = stage.State == DeployStageState.NotRun
                || (stage is { State: DeployStageState.Canceled, StartedAt: null } && IsPullRequestRun(run));
            var isUnread = run.Stages is null || stage.IsUnread;
            if (stage.Attempt <= 1 && didNothing && !isUnread)
            {
                continue;
            }

            var source = WhatItDeploys(run, list, profile);
            var queued = run.QueuedAt ?? DateTimeOffset.MinValue;
            var deployment = new Deployment(
                run.Id,
                run.Name,
                run.DefinitionId,
                run.PipelineName,
                didNothing ? DeployStageState.NotRun : stage.State,
                stage.FinishedAt ?? stage.StartedAt ?? queued,
                queued,
                source.Label,
                source.Version,
                source.RedeployOf,
                stage.Attempt,
                stage.ApprovalId,
                run.RequestedFor,
                run.RequestedForId,
                run.RequestedForDescriptor,
                stage.Name,
                run.WebUrl,
                stage.State == DeployStageState.Failed ? stage.StoppedBy : null,
                OnlyParts(run, profile),
                run.SentTo?.Contains(target.Environment, StringComparer.OrdinalIgnoreCase) == true,
                !run.IsCompleted)
            {
                OtherApprovals = stage.OtherApprovals,
                IsOutsideTheLists = run.IsOutsideTheLists,
                IsRunDeleted = run.IsDeleted,
                IsUnread = isUnread,

                // One without times of its own had been asked for when its finished run last changed.
                BeganBy = stage.StartedAt ?? stage.FinishedAt ?? (run.IsCompleted || isUnread ? run.LastChangedAt : null),
                ChangedAt = run.LastChangedAt,
                MayGoTo = stage.State == DeployStageState.Queued && (stage.MayRun || run.MayGoTo?.Contains(target.Environment, StringComparer.OrdinalIgnoreCase) == true)
                    ? target.Environment
                    : null,
                SourceRef = source.Ref,
                Commit = source.Commit,
                BuiltAt = source.BuiltAt,
                RunStages = stages.Count,
                RunStagesDone = stages.Count(s => s.State is not (DeployStageState.Queued or DeployStageState.Waiting or DeployStageState.Running)),
            };
            deployments.Add(deployment.IsRerun ? RerunRules.WithEarlierOf(stage, deployment) : deployment);
        }

        return [.. deployments.OrderByDescending(d => d.Time).ThenByDescending(d => d.RunId)];
    }

    /// <summary>
    /// What <paramref name="run"/> deploys: itself, or for a redeploy the run it deploys again (from
    /// <paramref name="list"/>'s runs or its sources; an unknown one is "redeploy of 9071", without a version or branch).
    /// </summary>
    public static RunSource WhatItDeploys(DeployRunSnapshot run, DeploymentList list, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(profile);
        var sourceId = SourceRunOf(run, profile.Deployments?.RedeployFor(run.DefinitionId));
        var (branch, commit, builtAt) = (run.SourceBranch, run.Commit, run.QueuedAt);
        if (sourceId is { } id)
        {
            if (list.Runs.FirstOrDefault(r => r.Id == id) is { } held)
            {
                (branch, commit, builtAt) = (held.SourceBranch, held.Commit, held.QueuedAt);
            }
            else if (list.Sources?.FirstOrDefault(s => s.Id == id) is { } read)
            {
                (branch, commit, builtAt) = (read.SourceBranch, read.Commit, null);
            }
            else
            {
                return new RunSource(string.Create(CultureInfo.InvariantCulture, $"redeploy of {sourceId}"), null, sourceId);
            }
        }

        return new RunSource(Label(branch, commit), VersionNames.FromRef(branch, profile.Versioning), sourceId, branch, commit) { BuiltAt = builtAt };
    }

    /// <summary>
    /// Whether <paramref name="a"/> comes after <paramref name="b"/>: a higher version; with equal
    /// versions, or when either has none, the run queued later (the higher id on equal queue times). Queued later does not say
    /// that its code is newer (<see cref="DeployGuards.AgeOf(RunSource, TargetDeployments, int?)"/>), so only one that comes after by its
    /// version is called newer (<see cref="SupersededDeployment.IsByVersion"/>).
    /// </summary>
    public static bool IsNewer(Deployment a, Deployment b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Version is { } va && b.Version is { } vb && va != vb)
        {
            return va > vb;
        }

        return a.QueuedAt != b.QueuedAt ? a.QueuedAt > b.QueuedAt : a.RunId > b.RunId;
    }

    /// <summary>The state of every target of <paramref name="profile"/>, in profile order.</summary>
    public static IReadOnlyList<TargetDeployments> StateOfAll(DeploymentList list, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(profile);
        return [.. profile.Targets.Select(t => StateOf(t, list, profile))];
    }

    /// <summary>
    /// The state of one target: current is the newest successful deployment by time (a rollback, being a
    /// rerun that finishes last, counts), but not known while runs were missed since (<see cref="DeploymentList.Missed"/>) or
    /// since a stage was run again, or while its run cannot be read (<see cref="RerunRules"/>); incoming are the in-flight deployments no successful one is newer than
    /// (<see cref="IsNewer"/>), newest queued first, those that only may go there (<see cref="Deployment.MayGoTo"/>) after
    /// the rest, so that none of them stands before what is sure; failed is the newest finished deployment when it failed or was
    /// cancelled; the history is the successful deployments, newest first, one per run; superseded are the in-flight
    /// deployments a newer success supersedes (left out of incoming), and the waiting ones a newer running, waiting or
    /// queued deployment supersedes (<see cref="SupersededBy"/>; still incoming, but approving them is pointless).
    /// </summary>
    public static TargetDeployments StateOf(DeployTarget target, DeploymentList list, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(profile);
        var withReruns = WithReruns(target, list, profile);
        List<Deployment> all = [.. withReruns.Where(IsDeployment)];

        // A rerun that has not succeeded leaves its earlier attempts' successes, those that are known, where they were.
        List<Deployment> successes =
        [
            .. withReruns
                .SelectMany(d => d.State == DeployStageState.Succeeded ? [d] : d.EarlierSuccesses)
                .OrderByDescending(d => d.Time)
                .ThenByDescending(d => d.RunId),
        ];
        var inFlight = all.Where(d => d.IsInFlight).OrderByDescending(d => d.QueuedAt).ThenByDescending(d => d.RunId).ToList();
        var superseded = new List<SupersededDeployment>();
        var incoming = new List<Deployment>();
        foreach (var deployment in inFlight)
        {
            if (successes.FirstOrDefault(s => IsNewer(s, deployment)) is { } success)
            {
                // One asked for on purpose (a rollback, a run sent from here) is on its way however new what runs now
                // is: it stays incoming. One that waits for approval keeps the warning that approving puts the older
                // one back.
                if (!deployment.IsOnPurpose || deployment.State == DeployStageState.Waiting)
                {
                    superseded.Add(new SupersededDeployment(deployment, success));
                }

                if (!deployment.IsOnPurpose)
                {
                    continue;
                }
            }

            incoming.Add(deployment);
        }

        foreach (var waiting in incoming.Where(d => d.State == DeployStageState.Waiting))
        {
            if (superseded.All(s => s.Deployment.RunId != waiting.RunId) && SupersededBy(waiting, incoming) is { } newer)
            {
                superseded.Add(new SupersededDeployment(waiting, newer));
            }
        }

        var lastFinished = all.FirstOrDefault(d => !d.IsInFlight);
        var failed = lastFinished is { State: DeployStageState.Failed or DeployStageState.Canceled } ? lastFinished : null;
        var unknown = list.Runs
            .Where(r => r.TimelineError is not null && (r.Stages is null || r.Stages.Any(s => s.IsUnread && IsStageOf(s, target))) && Counts(target, r, profile.Deployments))
            .Select(r => new UnknownRun(r.Id, r.TimelineError!, r.IsCompleted))
            .ToList();
        return new TargetDeployments(
            target,
            profile.Environment(target.Environment),
            all,
            RerunRules.NowOf(withReruns, successes, list.Missed?.Contains(target.Key) == true),
            [.. incoming.OrderBy(d => d.MayGoTo is not null)],
            failed,
            [.. successes.DistinctBy(d => d.RunId)],
            [.. superseded.OrderByDescending(s => s.Deployment.QueuedAt).ThenByDescending(s => s.Deployment.RunId)],
            SharesStageWith(target, profile.Targets),
            RollbackOf(target, profile.Targets),
            RunsOf(target),
            unknown)
        {
            Unsure = [.. withReruns.Where(d => !IsDeployment(d))],
            ReachedSince = list.ReachedSince?.TryGetValue(target.Key, out var reached) == true ? reached : null,
        };
    }

    /// <summary>
    /// The in-flight deployment of the same target that makes approving <paramref name="waiting"/> pointless, among
    /// <paramref name="incoming"/> (none of which a success supersedes): one newer (<see cref="IsNewer"/>) that is running,
    /// else waiting, else queued (as the Pipelines slice's own rule ranks how far a newer run got), the newest of those;
    /// null when none is newer. One that only may go there (<see cref="Deployment.MayGoTo"/>) supersedes nothing.
    /// </summary>
    public static Deployment? SupersededBy(Deployment waiting, IEnumerable<Deployment> incoming)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        ArgumentNullException.ThrowIfNull(incoming);
        return incoming
            .Where(d => d.RunId != waiting.RunId && d.IsInFlight && d.MayGoTo is null && IsNewer(d, waiting))
            .OrderBy(d => d.State switch
            {
                DeployStageState.Running => 0,
                DeployStageState.Waiting => 1,
                DeployStageState.Queued or DeployStageState.Succeeded or DeployStageState.Failed or DeployStageState.Canceled or DeployStageState.NotRun => 2,
            })
            .ThenByDescending(d => d.Version)
            .ThenByDescending(d => d.QueuedAt)
            .ThenByDescending(d => d.RunId)
            .FirstOrDefault();
    }

    /// <summary>
    /// The parts a run deployed when it left out a part that is on by default, by label (<c>["API"]</c> for a run with
    /// <c>deployWeb: false</c>); null when it deployed every such part, or its pipeline has no parts. The parts are the
    /// profile's: for a run of the deploy pipeline, the parts of its mode (<see cref="ModeOf"/>: a mode's own
    /// <c>parts</c>, else <c>deploy.parts</c>), for one of a redeploy pipeline (the root's or an app's) its <c>parts</c>. A
    /// part's value is the run's parameter as queued, else the defaults for the run's pipeline
    /// (<see cref="DeploymentSettings.DefaultsFor"/>), else the part's <c>default</c>, else on; "on by default" is the
    /// part's <c>default</c> (left out: on). A part whose value is not <c>true</c> or <c>false</c> is not known and counts
    /// as neither.
    /// </summary>
    public static IReadOnlyList<string>? OnlyParts(DeployRunSnapshot run, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(profile);
        var settings = profile.Deployments;
        var defaults = settings?.DefaultsFor(run.DefinitionId);
        var parts = settings?.Deploy is { } deploy && deploy.Pipeline == run.DefinitionId
                ? (ModeOf(run, deploy, defaults) is { } mode ? deploy.PartsOf(mode) : deploy.Parts)
            : settings?.RedeployFor(run.DefinitionId)?.Parts;
        if (parts is not { Count: > 0 })
        {
            return null;
        }

        var on = new List<string>();
        var leftOut = false;
        foreach (var part in parts)
        {
            var text = Find(run.Parameters, part.Parameter)
                ?? (defaults is null ? null : Find(defaults, part.Parameter));
            bool? value = text is null ? part.Default ?? true : bool.TryParse(text.Trim(), out var parsed) ? parsed : null;
            if (value == true)
            {
                on.Add(part.Label ?? part.Parameter);
            }
            else if (value == false && (part.Default ?? true))
            {
                leftOut = true;
            }
        }

        return leftOut && on.Count > 0 ? on : null;
    }

    /// <summary>The deploy modes that deploy to <paramref name="environment"/> (a mode without <c>environments</c> deploys everywhere), in profile order.</summary>
    public static IReadOnlyList<DeployMode> Modes(DeploySettings deploy, string environment)
    {
        ArgumentNullException.ThrowIfNull(deploy);
        return [.. (deploy.Modes ?? []).Where(m => m.Environments is null
            || m.Environments.Any(e => string.Equals(e, environment, StringComparison.OrdinalIgnoreCase)))];
    }

    /// <summary>
    /// Whether a run at <paramref name="sourceBranch"/> can be one of <paramref name="mode"/>: a tag when it offers versions, a
    /// branch it allows when it offers branches, else the mode's own ref (ignoring case, as the runs are compared).
    /// </summary>
    public static bool DeploysFrom(DeployMode mode, string? sourceBranch)
    {
        ArgumentNullException.ThrowIfNull(mode);
        return VersionNames.TagOfRef(sourceBranch) is not null && mode.OffersVersions
            || (mode.OffersBranches
                ? sourceBranch?.StartsWith(GitRefs.HeadsPrefix, StringComparison.Ordinal) == true && mode.AllowsBranch(GitRefs.Branch(sourceBranch))
                : !mode.OffersVersions && string.Equals(
                    GitRefs.Branch(mode.Ref, StringComparison.OrdinalIgnoreCase),
                    GitRefs.Branch(sourceBranch, StringComparison.OrdinalIgnoreCase),
                    StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The deploy mode a run of the deploy pipeline was queued in: the first mode (in profile order) that sets parameters,
    /// all of which the run had (with <paramref name="defaults"/>), and which deploys from the run's ref
    /// (<see cref="DeploysFrom"/>); null when none says (a mode without parameters cannot be told from another by the run).
    /// </summary>
    public static DeployMode? ModeOf(DeployRunSnapshot run, DeploySettings deploy, IReadOnlyDictionary<string, string>? defaults)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(deploy);
        return (deploy.Modes ?? []).FirstOrDefault(m => m.Parameters is { Count: > 0 } parameters
            && MeetsAll(parameters, run.Parameters, defaults)
            && DeploysFrom(m, run.SourceBranch));
    }

    /// <summary>
    /// The keys of the other targets that deploy with the same stage (by identifier, ignoring case) of a same pipeline: a
    /// rerun of that stage on a run deploys them all (an app and its docs site).
    /// </summary>
    public static IReadOnlyList<string> SharesStageWith(DeployTarget target, IReadOnlyList<DeployTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(targets);
        return
        [
            .. targets
                .Where(other => !string.Equals(other.Key, target.Key, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(other.Stage, target.Stage, StringComparison.OrdinalIgnoreCase)
                    && other.Pipelines.Intersect(target.Pipelines).Any())
                .Select(other => other.Key),
        ];
    }

    /// <summary>
    /// Whether Roll back may be offered on <paramref name="target"/>: never with <c>rollback: false</c>; with
    /// <c>rollback: true</c> always; left out, only when no other target shares its stage.
    /// </summary>
    public static RollbackPolicy RollbackOf(DeployTarget target, IReadOnlyList<DeployTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Rollback switch
        {
            false => RollbackPolicy.RefusedByProfile,
            true => RollbackPolicy.Allowed,
            null => SharesStageWith(target, targets).Count > 0 ? RollbackPolicy.RefusedSharedStage : RollbackPolicy.Allowed,
        };
    }

    /// <summary>
    /// The approval <paramref name="approvalId"/> seen through the targets (the target-aware "newer run"): the
    /// first target whose waiting deployment waits for it and is superseded, with what supersedes it; null when no target
    /// knows the approval or it is not superseded. <see cref="ApprovalVerdict"/> hands it to the approvals (home's and the
    /// Deployments page's).
    /// </summary>
    public static SupersededDeployment? SupersededApproval(IEnumerable<TargetDeployments> targets, Guid approvalId)
    {
        ArgumentNullException.ThrowIfNull(targets);
        return targets
            .SelectMany(t => t.Superseded)
            .FirstOrDefault(s => s.Deployment.HasApproval(approvalId));
    }

    /// <summary>
    /// Decision 10, the deploy targets' verdict on approval <paramref name="approvalId"/>: null when no target has a
    /// deployment waiting for it (the approvals' own rule then stands); else what supersedes it (a newer success at the
    /// same target, else a newer running, waiting or queued deployment there: see <see cref="StateOf(DeployTarget, DeploymentList, ConnectionProfile)"/>),
    /// as the approvals name a newer run (<see cref="NewerRunSnapshot"/>, with the warning in the targets' words:
    /// <see cref="SupersededWarning"/>), or a verdict with none.
    /// </summary>
    public static ApprovalVerdict? ApprovalVerdictOf(IEnumerable<TargetDeployments> targets, Guid approvalId)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var all = targets.ToList();
        if (!all.Any(t => t.Deployments.Any(d => d.WaitsFor(approvalId))))
        {
            return null;
        }

        // One stage can deploy several targets: every one it takes back is named, production's first.
        var superseded = all
            .SelectMany(t => t.Superseded.Where(s => s.Deployment.HasApproval(approvalId)).Select(s => (Target: t, Superseded: s)))
            .OrderByDescending(x => x.Target.Environment?.Production == true)
            .ToList();
        if (superseded.Count == 0)
        {
            return new ApprovalVerdict(null);
        }

        var by = superseded[0].Superseded.By;
        return new ApprovalVerdict(new NewerRunSnapshot(
            by.RunId,
            $"{by.PipelineName} {by.RunName}",
            by.State switch
            {
                DeployStageState.Succeeded => NewerRunProgress.Deployed,
                DeployStageState.Running => NewerRunProgress.Running,
                DeployStageState.Waiting => NewerRunProgress.Waiting,
                DeployStageState.Queued or DeployStageState.Failed or DeployStageState.Canceled or DeployStageState.NotRun => NewerRunProgress.Queued,
            },
            null,
            string.Join("\n", superseded.Select(x => SupersededWarning(x.Target, x.Superseded)).Distinct()),
            superseded[0].Superseded.IsByVersion));
    }

    /// <summary>
    /// Why approving a superseded deployment is pointless, in the target's words: <c>orders-api · Prod runs v2.8.0
    /// (deployed 13 Dec 10:00, run 9128). Approving deploys v2.7.1 over it.</c>, <c>v2.7.2 also waits for approval at
    /// orders-api · Prod (run 9129). Approve that one instead, unless this one must go first.</c> (without versions to compare: that
    /// it was queued later), and for a newer one
    /// deploying or queued, that it replaces what approving would deploy.
    /// </summary>
    public static string SupersededWarning(TargetDeployments target, SupersededDeployment superseded)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(superseded);
        var where = DeploymentPresenter.KeyText(target.Key);
        var (older, by) = (superseded.Deployment.Label, superseded.By);
        var run = by.RunId.ToString(CultureInfo.InvariantCulture);
        if (string.Equals(older, by.Label, StringComparison.Ordinal))
        {
            var doing = by.State switch
            {
                DeployStageState.Succeeded => $"was deployed to {where}",
                DeployStageState.Waiting => $"waits for approval at {where}",
                DeployStageState.Running => $"is deploying to {where}",
                DeployStageState.Queued or DeployStageState.Failed or DeployStageState.Canceled or DeployStageState.NotRun when by.SentHere => $"is queued for {where}",
                DeployStageState.Queued or DeployStageState.Failed or DeployStageState.Canceled or DeployStageState.NotRun => $"is on its way to {where}",
            };
            return $"Another run of {older} (run {run}) {doing}: approving this one deploys the same version.";
        }

        return by.State switch
        {
            // Deployed, but whether it still runs there is not known.
            DeployStageState.Succeeded when target.Current is null =>
                $"{by.Label} was deployed to {where} {PipelineRunRules.At(by.Time)} (run {run}). What runs there now is {DeploymentPresenter.NotKnownText(target)}. Approving deploys {older} over it.",
            DeployStageState.Succeeded =>
                $"{where} runs {by.Label} (deployed {PipelineRunRules.At(by.Time)}, run {run}). Approving deploys {older} over it.",
            DeployStageState.Waiting when !superseded.IsByVersion =>
                $"{by.Label} also waits for approval at {where} (run {run}) and was queued later, which does not say that its code is newer. Approve the one you mean.",
            DeployStageState.Waiting =>
                $"{by.Label} also waits for approval at {where} (run {run}). Approve that one instead, unless this one must go first.",
            DeployStageState.Running =>
                $"{by.Label} is deploying to {where} now (run {run}). Approving deploys {older} over it once it is done.",
            // Just sent from here: the run may not have reached any stage yet.
            DeployStageState.Queued or DeployStageState.Failed or DeployStageState.Canceled or DeployStageState.NotRun when by.SentHere =>
                $"{by.Label} is queued for {where} (run {run}). Approving deploys {older} until {by.Label} replaces it.",
            DeployStageState.Queued or DeployStageState.Failed or DeployStageState.Canceled or DeployStageState.NotRun =>
                $"{by.Label} is on its way to {where} (run {run}, at an earlier stage). Approving deploys {older} until {by.Label} replaces it.",
        };
    }

    // The approval checks of the stage that are still in progress: the stage waits for them all.
    private static IEnumerable<TimelineRecord> WaitingApprovals(TimelineIndex index, TimelineRecord stage) =>
        index.ChecksOf(stage).Where(c => TimelineIndex.IsApprovalCheck(c) && c.State == TimelineRecordState.InProgress);

    private static string? Find(IReadOnlyDictionary<string, string> values, string name) =>
        values.TryGetValue(name, out var exact)
            ? exact
            : values.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
}
