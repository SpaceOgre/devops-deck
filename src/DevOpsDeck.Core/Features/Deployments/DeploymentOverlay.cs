using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// Adds to a read list what is known before the read says it (<see cref="StartedRuns"/>): a run the app started that no
/// list holds yet and a rerun stage that still reads as before; and takes out of it the stages an unfinished run has not
/// reached on an environment it is not known to be going to. Plain rules; the list read is never changed or cached.
/// </summary>
public static class DeploymentOverlay
{
    /// <summary>
    /// Each target's state from the last list read, in profile order: what every screen that shows a target goes through, on
    /// the desktop and on the phone. A list cached by an older version of the app holds stages that mean something else, so
    /// nothing is told from it.
    /// </summary>
    /// <param name="read">The last list read (or cached), as it was read.</param>
    /// <param name="profile">The profile that names the targets.</param>
    /// <param name="started">What the app sent; none for one that only reads.</param>
    /// <param name="answered">What the app answered an approval with, or null for one it did not answer.</param>
    public static IReadOnlyList<TargetDeployments> TargetsOf(
        DeploymentList read, ConnectionProfile profile, StartedRuns started, Func<Guid, ApprovalAnswer?> answered)
    {
        ArgumentNullException.ThrowIfNull(read);
        return DeploymentRules.StateOfAll(WithAnswers(Apply(read.IsCurrent ? read : DeploymentList.Empty, profile, started), answered), profile);
    }

    /// <summary>
    /// The list the targets are worked out from. <paramref name="read"/> is the last list read; a run the app started is
    /// dropped from <paramref name="started"/> once the list shows it finished.
    /// </summary>
    public static DeploymentList Apply(DeploymentList read, ConnectionProfile profile, StartedRuns started)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(started);
        var runs = read.Runs.ToDictionary(r => r.Id);

        foreach (var sent in started.Sent)
        {
            var id = sent.Run.Id;
            var held = runs.GetValueOrDefault(id);
            var shown = sent.IsRetry ? Retried(sent, held, started) : Queued(sent, held, profile);
            if (shown is null)
            {
                started.Remove(id);
            }
            else
            {
                var chosen = StagesOf(shown, sent.Environments, profile);
                runs[id] = OnlyReaching(shown, chosen) with { SentTo = sent.Environments };
            }
        }

        var sentIds = started.Sent.Select(s => s.Run.Id).ToHashSet();
        foreach (var run in read.Runs.Where(r => !r.IsCompleted && !sentIds.Contains(r.Id)))
        {
            runs[run.Id] = AsTold(run, profile);
        }

        return read with
        {
            Runs = [.. runs.Values.OrderByDescending(r => r.QueuedAt).ThenByDescending(r => r.Id)],
        };
    }

    /// <summary>
    /// Whether <paramref name="run"/>, as read, runs, waits or is known to be going somewhere on the page: not a pull request's
    /// or CI run that only has a deploy stage it has not reached.
    /// </summary>
    public static bool IsOnItsWay(DeployRunSnapshot run, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(profile);
        var shown = new DeploymentList([AsTold(run, profile)]);
        return !run.IsCompleted && profile.Targets.Any(t => DeploymentRules.Deployments(t, shown, profile).Any(d => d.IsInFlight));
    }

    // An unfinished run the app did not start. The unfinished runs read without a tag are every run of the pipelines, CI runs
    // too: a stage a run has not reached says where it goes only when its parameters do. They are asked the same with and
    // without a run tag, so a run shows the same whenever it was first seen. Untagged targets list every run and are as before.
    private static DeployRunSnapshot AsTold(DeployRunSnapshot run, ConnectionProfile profile)
    {
        var told = CountsForTagged(run, profile) ? EnvironmentsOf(run, profile) : null;
        var tagged = HasRunTag(run, profile);
        var validation = DeploymentRules.IsPullRequestRun(run);
        if (told is null && tagged && !validation)
        {
            return run;
        }

        // A pull request run shows where it has deployed, never where it may still go.
        var untagged = profile.Targets
            .Where(t => !validation && string.IsNullOrWhiteSpace(t.RunTag) && DeploymentRules.Counts(t, run, profile.Deployments))
            .Select(t => t.Stage)
            .ToList();
        if (told is null)
        {
            var kept = OnlyReaching(run, untagged);
            return untagged.Count > 0 || tagged ? kept : kept with { TimelineError = null };
        }

        var going = StagesOf(run, told, profile);
        return OnlyReaching(WithQueued(run, going), [.. going, .. untagged]) with { MayGoTo = MayGoTo(run, profile) };
    }

    /// <summary>
    /// A stage that still reads as waiting for an approval I answered: failed as rejected, or running once the approval is
    /// granted. One that waits for more approvers stays waiting, and so does
    /// one that ended another way (timed out, cancelled), until the run is read again.
    /// </summary>
    public static DeploymentList WithAnswers(DeploymentList list, Func<Guid, ApprovalAnswer?> answered)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(answered);
        var changed = false;
        List<DeployRunSnapshot> runs = [];
        foreach (var run in list.Runs)
        {
            var stages = run.Stages?.Select(stage =>
            {
                if (stage.State != DeployStageState.Waiting || stage.ApprovalId is not { } first)
                {
                    return stage;
                }

                List<Guid> asked = [first, .. stage.OtherApprovals ?? []];
                var answers = asked.Select(answered).OfType<ApprovalAnswer>().Where(a => a.Overall is ApproverStatus.Approved or ApproverStatus.Rejected).ToList();
                if (answers.Count == 0)
                {
                    return stage;
                }

                changed = true;
                var answer = answers.FirstOrDefault(a => a.Overall == ApproverStatus.Rejected) ?? answers[0];
                var left = asked.Where(id => answered(id) is not { Overall: ApproverStatus.Approved }).ToList();
                if (answer.Overall != ApproverStatus.Rejected && left.Count > 0)
                {
                    return stage with { ApprovalId = left[0], OtherApprovals = left.Count > 1 ? left[1..] : null };
                }

                stage = stage with { OtherApprovals = null };
                return answer.Overall == ApproverStatus.Rejected
                    ? stage with { State = DeployStageState.Failed, ApprovalId = null, StoppedBy = DeployStop.Rejected, FinishedAt = answer.At }
                    : stage with { State = DeployStageState.Running, ApprovalId = null };
            }).ToList();
            runs.Add(stages is null ? run : run with { Stages = stages });
        }

        return changed ? list with { Runs = runs } : list;
    }

    /// <summary>
    /// Those of <see cref="EnvironmentsOf"/> it need not go to: several modes fit the run, and not all of them deploy these.
    /// Empty when every one is sure, or nothing can be told.
    /// </summary>
    public static IReadOnlyList<string> MayGoTo(DeployRunSnapshot run, ConnectionProfile profile) => Destinations(run, profile)?.Unsure ?? [];

    /// <summary>
    /// The environments <paramref name="run"/> deploys, as far as its parameters tell: an app's own pipeline by the
    /// profile's entry (only at a ref it deploys from: the main branch, a tag or, for the pipeline the deploy modes queue, a branch one of them allows), a redeploy by its environment parameter,
    /// the deploy pipeline by the modes whose parameters (other than parts) and ref it was queued with. When several modes
    /// fit, every environment one of them deploys: only what none of them deploys is ruled out (<see cref="MayGoTo"/> says
    /// which are not sure). Null when it cannot be told.
    /// A pull request run is never told (it counts for a target once a stage of it ran).
    /// </summary>
    public static IReadOnlyList<string>? EnvironmentsOf(DeployRunSnapshot run, ConnectionProfile profile) => Destinations(run, profile)?.All;

    // Every environment it goes or may go to, and those of them that not every fitting mode names.
    private static (IReadOnlyList<string> All, IReadOnlyList<string> Unsure)? Destinations(DeployRunSnapshot run, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Deployments is not { } settings || DeploymentRules.IsPullRequestRun(run))
        {
            return null;
        }

        var all = profile.EnvironmentList.Select(e => e.Name).ToList();
        var apps = (settings.AppDeploys ?? []).Where(a => a.Pipeline == run.DefinitionId).ToList();
        if (apps.Count > 0 && IsDeployRef(run, profile))
        {
            return (
                [
                    .. apps.SelectMany(app => app.Environments
                            ?? [.. profile.Targets.Where(t => string.Equals(t.App, app.App, StringComparison.OrdinalIgnoreCase)).Select(t => t.Environment)])
                        .Distinct(StringComparer.OrdinalIgnoreCase),
                ],
                []);
        }

        if (run.Parameters.Count == 0)
        {
            return null;
        }

        if (settings.RedeployFor(run.DefinitionId) is { } redeploy)
        {
            var value = run.Parameters.FirstOrDefault(p => string.Equals(p.Key, redeploy.EnvironmentParameter, StringComparison.OrdinalIgnoreCase)).Value;
            var named = all.FirstOrDefault(e => string.Equals(e, value?.Trim(), StringComparison.OrdinalIgnoreCase));
            return named is null ? null : ([named], []);
        }

        if (settings.Deploy is not { } deploy || deploy.Pipeline != run.DefinitionId)
        {
            return null;
        }

        var defaults = settings.DefaultsFor(run.DefinitionId);
        var fitting = (deploy.Modes ?? []).Where(mode => Fits(mode, deploy, run, defaults)).ToList();

        // A mode that sets no parameter fits every run at its ref: alone it tells nothing, beside others it may be the one.
        if (!fitting.Any(mode => OwnParameters(mode, deploy).Count > 0))
        {
            return null;
        }

        static bool Deploys(DeployMode mode, string environment) =>
            mode.Environments is null || mode.Environments.Contains(environment, StringComparer.OrdinalIgnoreCase);
        List<string> possible = [.. all.Where(e => fitting.Any(m => Deploys(m, e)))];
        return possible.Count == 0 ? null : (possible, [.. possible.Where(e => !fitting.All(m => Deploys(m, e)))]);
    }

    // An app's own pipeline is queued at its default branch: the main branch, as far as the profile says. A run of another
    // branch is somebody's CI or trial and does not say that it deploys, unless a deploy mode allows that branch: a mode
    // speaks only for the pipeline it queues.
    private static bool IsDeployRef(DeployRunSnapshot run, ConnectionProfile profile) =>
        VersionNames.TagOfRef(run.SourceBranch) is not null
        || (profile.Deployments?.Deploy is { } deploy && deploy.Pipeline == run.DefinitionId
            && (deploy.Modes ?? []).Any(m => m.OffersBranches && DeploymentRules.DeploysFrom(m, run.SourceBranch)))
        || string.Equals(
            run.SourceBranch,
            GitRefs.HeadsPrefix + (profile.Versioning?.MainBranchName ?? VersioningSettings.DefaultMainBranch),
            StringComparison.OrdinalIgnoreCase);

    // What a mode sets besides its parts, which the user ticks.
    private static Dictionary<string, string> OwnParameters(DeployMode mode, DeploySettings deploy)
    {
        var parts = deploy.PartsOf(mode).Select(p => p.Parameter).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (mode.Parameters ?? new Dictionary<string, string>())
            .Where(p => !parts.Contains(p.Key))
            .ToDictionary(p => p.Key, p => p.Value);
    }

    private static bool Fits(DeployMode mode, DeploySettings deploy, DeployRunSnapshot run, IReadOnlyDictionary<string, string>? defaults) =>
        DeploymentRules.MeetsAll(OwnParameters(mode, deploy), run.Parameters, defaults)
        && DeploymentRules.DeploysFrom(mode, run.SourceBranch);

    private static bool CountsForTagged(DeployRunSnapshot run, ConnectionProfile profile) =>
        profile.Targets.Any(t => !string.IsNullOrWhiteSpace(t.RunTag) && DeploymentRules.Counts(t, run, profile.Deployments));

    private static bool HasRunTag(DeployRunSnapshot run, ConnectionProfile profile) =>
        profile.Targets.Any(t => !string.IsNullOrWhiteSpace(t.RunTag) && run.Tags.Contains(t.RunTag, StringComparer.OrdinalIgnoreCase));

    // A run the app queued: shown from the answer until a list holds it, then from the list (an empty timeline: the chosen
    // environments' stages still queued). Null once the list shows it finished: the list says the rest.
    private static DeployRunSnapshot? Queued(StartedRun sent, DeployRunSnapshot? held, ConnectionProfile profile)
    {
        if (held is null)
        {
            return WithQueued(sent.Run, StagesOf(sent.Run, sent.Environments, profile));
        }

        if (held.IsCompleted)
        {
            return null;
        }

        // Azure DevOps may leave out what equals its default: what was sent stands where the read says nothing.
        var parameters = new Dictionary<string, string>(sent.Run.Parameters, StringComparer.Ordinal);
        foreach (var (name, value) in held.Parameters)
        {
            parameters[name] = value;
        }

        var run = held with { Parameters = parameters };
        return WithQueued(run, StagesOf(run, sent.Environments, profile));
    }

    // A rerun stage: queued until a read that started after the send shows its new attempt under way, then the read's
    // own; null once that attempt has finished, or, with stages that may follow it, once the run has.
    private static DeployRunSnapshot? Retried(StartedRun sent, DeployRunSnapshot? held, StartedRuns started)
    {
        var stage = held?.Stages?.FirstOrDefault(s => string.Equals(s.Identifier, sent.RetryStage, StringComparison.OrdinalIgnoreCase));
        if (stage is not null && started.Marks.Applied > sent.SentAfter && stage.Attempt > sent.AttemptBefore && stage.State != DeployStageState.NotRun)
        {
            var isUnderWay = stage.State is DeployStageState.Running or DeployStageState.Queued or DeployStageState.Waiting;
            return isUnderWay || (sent.MayFollow.Count > 0 && !held!.IsCompleted) ? WithFollowers(held!, sent, isReadSince: true) : null;
        }

        // The rerun never showed: stop saying it is queued.
        if (started.Time.GetUtcNow() - sent.SentAt > StartedRuns.FastFor && started.Marks.Applied > sent.SentAfter)
        {
            return null;
        }

        var run = held ?? sent.Run;

        // What was known of the stage before it was run again still is.
        var before = stage ?? (held?.StagesBefore ?? sent.Run.Stages)?.FirstOrDefault(s => string.Equals(s.Identifier, sent.RetryStage, StringComparison.OrdinalIgnoreCase));
        var queued = new DeployStageSnapshot(
            sent.RetryStage!,
            stage?.Name ?? sent.RetryStage!,
            DeployStageState.Queued,
            null,
            null,
            sent.AttemptBefore + 1);
        var retried = run with
        {
            Status = RunState.Running,
            Stages =
            [
                // The others stay as unread as the run is: an older version is not said to run where they had deployed.
                .. (run.Stages ?? run.StagesBefore?.Select(s => s with { IsUnread = true }) ?? []).Where(s => !string.Equals(s.Identifier, sent.RetryStage, StringComparison.OrdinalIgnoreCase)),
                RerunRules.Remember(queued, before),
            ],
        };
        return WithFollowers(retried, sent, started.Marks.Applied > sent.SentAfter);
    }

    // The stages that may follow the one sent to run again: queued, and only perhaps, until a read since the send shows that
    // one has begun. One that never ran is no rerun, so what its target runs stays known.
    private static DeployRunSnapshot WithFollowers(DeployRunSnapshot run, StartedRun sent, bool isReadSince)
    {
        if (sent.MayFollow.Count == 0 || run.Stages is not { } stages)
        {
            return run;
        }

        return run with { Stages = [.. stages.Select(s => sent.MayFollow.Contains(s.Identifier, StringComparer.OrdinalIgnoreCase) ? Follower(s) : s)] };

        DeployStageSnapshot Follower(DeployStageSnapshot stage)
        {
            var before = sent.Run.Stages?.FirstOrDefault(s => string.Equals(s.Identifier, stage.Identifier, StringComparison.OrdinalIgnoreCase));
            var hasBegun = stage.State is DeployStageState.Running or DeployStageState.Waiting
                || (isReadSince && before is not null
                    && (stage.Attempt > before.Attempt || (before.State == DeployStageState.NotRun && stage.State != DeployStageState.NotRun)));
            if (stage.State == DeployStageState.Queued)
            {
                return RerunRules.Remember(stage with { MayRun = true }, before);
            }

            if (hasBegun)
            {
                return stage;
            }

            var queued = new DeployStageSnapshot(
                stage.Identifier, stage.Name, DeployStageState.Queued, null, null, stage.State == DeployStageState.NotRun ? stage.Attempt : stage.Attempt + 1)
            {
                MayRun = true,
                IsUnread = stage.IsUnread,
                Earlier = stage.Earlier,
                Before = stage.State == DeployStageState.NotRun ? stage.Before : null,
            };
            return stage.State == DeployStageState.NotRun ? queued : RerunRules.Remember(queued, stage);
        }
    }

    // The stages of the targets a run counts for on the environments it deploys.
    private static IReadOnlyList<string> StagesOf(DeployRunSnapshot run, IReadOnlyList<string> environments, ConnectionProfile profile) =>
    [
        .. profile.Targets
            .Where(t => environments.Contains(t.Environment, StringComparer.OrdinalIgnoreCase) && DeploymentRules.Counts(t, run, profile.Deployments))
            .Select(t => t.Stage)
            .Distinct(StringComparer.OrdinalIgnoreCase),
    ];

    // A stage not reached yet (queued) that is not among those is taken as not run.
    private static DeployRunSnapshot OnlyReaching(DeployRunSnapshot run, IReadOnlyCollection<string> stages) =>
        run.Stages is not { } held
            ? run
            : run with
            {
                Stages =
                [
                    .. held.Select(s => s.State == DeployStageState.Queued && !stages.Contains(s.Identifier, StringComparer.OrdinalIgnoreCase)
                        ? s with { State = DeployStageState.NotRun }
                        : s),
                ],
            };

    // The stages as queued when the run's timeline is empty (it says nothing yet), or unread while the run itself has not
    // started. A timeline that lists stages says what each did, and one it does not list is not in the run's YAML. One that
    // could not be read for a run already under way keeps its error: what it did is not known, so not "queued".
    private static DeployRunSnapshot WithQueued(DeployRunSnapshot run, IReadOnlyList<string> stages)
    {
        var unknown = run.TimelineError is not null && run.Status is not (RunState.Queued or RunState.Postponed);
        return unknown || run.Stages is { Count: > 0 }
            ? run
            : run with
            {
                Stages = [.. stages.Select(s => new DeployStageSnapshot(s, s, DeployStageState.Queued, null, null))],
                TimelineError = null,
            };
    }
}
