using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// The rules that are the same for every way to production (docs/agents/ways-to-deploy.md, "Every way to
/// production"): whether what would be deployed is older than what runs now, whether the profile allows it, what a rerun
/// deploys, and what an approval needs. Pure functions over the targets as <see cref="DeploymentRules"/> judges them.
/// </summary>
public static class DeployGuards
{
    /// <summary>
    /// The targets <paramref name="run"/> deploys when its failed stages run again, in profile order: those of its failed
    /// stages and of every stage after the first of them (Azure DevOps runs what depends on a stage again, and the timeline
    /// does not say what does), each with what runs there now.
    /// </summary>
    /// <param name="stages">The run's stages with how each ended.</param>
    public static IReadOnlyList<RunDeploy> RerunDeploys(
        DeployRunSnapshot run, IReadOnlyList<StageSnapshot> stages, IReadOnlyList<TargetDeployments> targets, DeploymentList list, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(stages);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(profile);
        var reached = PipelineRunRules.StagesThatRunAgain(stages).ToList();
        return
        [
            .. from target in targets
               // By the stage, not the ref: a pull request run that deploys does it again.
               where MayDeploy(target.Target, run, profile)
               let stage = reached.FirstOrDefault(s => string.Equals(s.RefName, target.Target.Stage, StringComparison.OrdinalIgnoreCase))
               where stage is not null
               select new RunDeploy(
                   DeploymentPresenter.KeyText(target.Key),
                   target.Target.Environment,
                   profile.IsProduction(target.Target.Environment),
                   DeploymentPresenter.NowText(target),
                   DeploymentRules.WhatItDeploys(run, list, profile).Label,
                   AgeOf(run, target, list, profile),
                   // One that only may go there is not there already.
                   target.Incoming.FirstOrDefault(d => d.RunId != run.Id && d.MayGoTo is null) is { } other ? DeploymentPresenter.InFlightRun(other) : null,
                   stage.Result == StageResult.Failed ? null : stage.Name,
                   NotAllowed(run, target.Target, list, profile)),
        ];
    }

    /// <summary>
    /// That the profile would not let <paramref name="run"/> be queued from here for <paramref name="target"/>: a run of the
    /// deploy pipeline (or a redeploy of one) at a ref that none of the modes for that environment deploys from
    /// (<see cref="DeploymentRules.DeploysFrom"/>), so it was started elsewhere. Null when one does, or when the profile
    /// does not say (another pipeline, no mode for that environment, a redeploy whose source is not known).
    /// </summary>
    public static string? NotAllowed(DeployRunSnapshot run, DeployTarget target, DeploymentList list, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(profile);
        (int? Pipeline, string Ref) source = (run.DefinitionId, run.SourceBranch);
        if (DeploymentRules.SourceRunOf(run, profile.Deployments?.RedeployFor(run.DefinitionId)) is { } id)
        {
            source = list.Runs.FirstOrDefault(r => r.Id == id) is { } held ? (held.DefinitionId, held.SourceBranch)
                : list.Sources?.FirstOrDefault(s => s.Id == id) is { } read ? (read.DefinitionId, read.SourceBranch)
                : (null, string.Empty);
        }

        if (profile.Deployments?.Deploy is not { } deploy || deploy.Pipeline != source.Pipeline
            || DeploymentRules.Modes(deploy, target.Environment) is not { Count: > 0 } modes
            || modes.Any(m => DeploymentRules.DeploysFrom(m, source.Ref)))
        {
            return null;
        }

        var what = VersionNames.TagOfRef(source.Ref) is not null ? "this tag"
            : source.Ref.StartsWith("refs/pull/", StringComparison.OrdinalIgnoreCase) ? "a pull request's code"
            : "this branch";
        return $"The profile does not allow {what} for {target.Environment}.";
    }

    /// <summary>The names of <paramref name="run"/>'s failed stages that deploy no target of the profile, in order.</summary>
    public static IReadOnlyList<string> UnmatchedStages(DeployRunSnapshot run, IReadOnlyList<StageSnapshot> stages, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(stages);
        ArgumentNullException.ThrowIfNull(profile);
        return
        [
            .. stages.OrderBy(s => s.Order)
                .Where(s => s.Result == StageResult.Failed
                    && !profile.Targets.Any(t => string.Equals(t.Stage, s.RefName, StringComparison.OrdinalIgnoreCase) && MayDeploy(t, run, profile)))
                .Select(s => s.Name),
        ];
    }

    /// <summary>Whether an environment is production, or is not known not to be: the profile does not have it, or marks none.</summary>
    public static bool MayBeProduction(string environment, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.IsProduction(environment) || profile.Environment(environment) is null || !profile.EnvironmentList.Any(e => e.Production);
    }

    /// <summary>The profile's targets that a run of <paramref name="run"/>'s pipeline, queued as it was, deploys.</summary>
    internal static IEnumerable<DeployTarget> TargetsOf(DeployRunSnapshot run, ConnectionProfile profile) =>
        profile.Targets.Where(t => MayDeploy(t, run, profile));

    /// <summary>
    /// The targets a new tag may be deployed to: those of the pipelines an earlier tag started (<paramref name="started"/>),
    /// and, when they do not tell all (<paramref name="isAll"/> false), every target the profile deploys tags to, when
    /// production is among them, or always with <paramref name="guessesAlways"/>. A parameter that nobody gave and the profile
    /// has no default for may have any value.
    /// </summary>
    public static IReadOnlyList<DeployTarget> TagTargets(IReadOnlyList<DeployRunSnapshot> started, bool isAll, ConnectionProfile profile, bool guessesAlways = false)
    {
        ArgumentNullException.ThrowIfNull(started);
        ArgumentNullException.ThrowIfNull(profile);
        bool May(DeployTarget target, int pipeline, IReadOnlyDictionary<string, string> parameters) =>
            target.Pipelines.Contains(pipeline) && DeploymentRules.MayMeetWhen(target.When, parameters, profile.Deployments?.DefaultsFor(pipeline));

        var none = new Dictionary<string, string>();
        var guessed = isAll ? [] : profile.Targets.Where(t => t.Source == DeploySource.Tag && t.Pipelines.Any(p => May(t, p, none))).ToList();
        return
        [
            .. started.SelectMany(r => profile.Targets.Where(t => May(t, r.DefinitionId, r.Parameters)))
                .Concat(guessesAlways || guessed.Any(t => profile.IsProduction(t.Environment)) ? guessed : [])
                .DistinctBy(t => t.Key, StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>
    /// What a new <paramref name="tag"/> deploys to <paramref name="deployed"/>, against what runs there now. A target that is
    /// not among <paramref name="targets"/> (they were not read) cannot be compared.
    /// </summary>
    public static IReadOnlyList<RunDeploy> TagDeploys(
        IReadOnlyList<DeployTarget> deployed, string tag, string commit, IReadOnlyList<TargetDeployments> targets, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(deployed);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(profile);
        var refName = GitRefs.TagsPrefix + tag;
        var source = new RunSource(tag, VersionNames.FromRef(refName, profile.Versioning), null, refName, commit);
        return
        [
            .. from target in deployed
               let now = targets.FirstOrDefault(t => t.Key == target.Key)
               select new RunDeploy(
                   DeploymentPresenter.KeyText(target.Key),
                   target.Environment,
                   profile.IsProduction(target.Environment),
                   DeploymentPresenter.NowText(now),
                   tag,
                   AgeOf(source, now),
                   now?.Incoming.FirstOrDefault(d => d.MayGoTo is null) is { } other ? DeploymentPresenter.InFlightRun(other) : null),
        ];
    }

    private static bool MayDeploy(DeployTarget target, DeployRunSnapshot run, ConnectionProfile profile) =>
        target.Pipelines.Contains(run.DefinitionId) && DeploymentRules.MeetsWhen(target.When, run.Parameters, profile.Deployments?.DefaultsFor(run.DefinitionId));

    /// <summary>Whether <paramref name="run"/> deploys something older than what <paramref name="target"/> runs now (<see cref="AgeOf(RunSource, TargetDeployments, int?)"/>).</summary>
    public static RunDeployAge AgeOf(DeployRunSnapshot run, TargetDeployments target, DeploymentList list, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(target);
        return AgeOf(DeploymentRules.WhatItDeploys(run, list, profile), target, run.Id);
    }

    /// <summary>
    /// The one rule for "older" and "cannot be compared", whichever button deploys: by version when both have one; else the
    /// same commit of the same ref is not older. Anything else cannot be compared and is never called newer: nothing deployed
    /// in the runs read, a version over a branch, another branch, and another commit of the same branch, since a run can be
    /// queued at any commit, so when it was queued does not say how old its code is.
    /// </summary>
    /// <param name="source">What would be deployed.</param>
    /// <param name="target">The target it goes to; null when the profile has none there.</param>
    /// <param name="runId">The run that deploys it, when there is one: over itself nothing is older.</param>
    public static RunDeployAge AgeOf(RunSource source, TargetDeployments? target, int? runId = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (target?.Current is not { } current)
        {
            return RunDeployAge.Unknown;
        }

        var age = AgeOver(source, runId, current);

        // A run whose stages could not be read, also one that has finished, may have deployed something newer since.
        return age == RunDeployAge.NotOlder && target.UnknownRuns.Count > 0 ? RunDeployAge.Unknown : age;
    }

    /// <summary>
    /// What <paramref name="waiting"/> does to its target, for reading: older and not comparable by the same rule as every
    /// guard, and the same when the version, or the ref and commit, is what runs there now.
    /// </summary>
    internal static ApprovalChange ChangeOf(Deployment waiting, TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        ArgumentNullException.ThrowIfNull(target);
        return AgeOf(new RunSource(waiting.Label, waiting.Version, waiting.RedeployOf, waiting.SourceRef, waiting.Commit), target, waiting.RunId) switch
        {
            RunDeployAge.Older => ApprovalChange.Older,
            RunDeployAge.Unknown => ApprovalChange.Unknown,
            RunDeployAge.NotOlder => waiting.Version is { } comes && target.Current?.Version is { } now && comes > now ? ApprovalChange.Newer : ApprovalChange.Same,
        };
    }

    private static RunDeployAge AgeOver(RunSource source, int? runId, Deployment current)
    {
        if ((source.RedeployOf ?? runId) == (current.RedeployOf ?? current.RunId))
        {
            return RunDeployAge.NotOlder;
        }

        if (source.Version is { } version && current.Version is { } now)
        {
            return version < now ? RunDeployAge.Older : RunDeployAge.NotOlder;
        }

        return !string.IsNullOrWhiteSpace(source.Ref) && !string.IsNullOrWhiteSpace(source.Commit)
            && string.Equals(source.Ref, current.SourceRef, StringComparison.Ordinal)
            && string.Equals(source.Commit, current.Commit, StringComparison.OrdinalIgnoreCase)
                ? RunDeployAge.NotOlder
                : RunDeployAge.Unknown;
    }

    /// <summary>
    /// What approving <paramref name="approvalId"/> needs, by every production target that waits for it: the environment's
    /// name (every one's, for several) when it puts an older version over what runs (or is being deployed) there, or one that cannot be compared with
    /// it (<see cref="AgeOf(DeployRunSnapshot, TargetDeployments, DeploymentList, ConnectionProfile)"/>, the rule of every way), which the warning then says.
    /// For any target, production or not, it says when the profile does not allow what the run deploys (<see cref="NotAllowed"/>), which needs no name. Null when there is nothing to say.
    /// </summary>
    public static ApprovalGuard? ApprovalGuardOf(IEnumerable<TargetDeployments> targets, Guid approvalId, DeploymentList list, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(list);
        var environments = new List<string>();
        var warnings = new List<string>();
        var notAllowed = new List<string>();
        foreach (var target in targets)
        {
            if (target.Deployments.FirstOrDefault(d => d.WaitsFor(approvalId)) is not { } waiting)
            {
                continue;
            }

            var run = list.Runs.FirstOrDefault(r => r.Id == waiting.RunId);
            if (run is not null && NotAllowed(run, target.Target, list, profile) is { } refused)
            {
                notAllowed.Add(refused);
            }

            if (target.Environment?.Production != true)
            {
                continue;
            }

            if (target.Superseded.Any(s => s.Deployment.HasApproval(approvalId) && PutsOlderOver(s)))
            {
                environments.Add(target.Target.Environment);
                continue;
            }

            var age = run is null ? RunDeployAge.Unknown : AgeOf(run, target, list, profile);
            if (age != RunDeployAge.NotOlder)
            {
                environments.Add(target.Target.Environment);
                var where = $"what {DeploymentPresenter.KeyText(target.Key)} runs now, {DeploymentPresenter.NowText(target)}";
                warnings.Add(age == RunDeployAge.Older
                    ? $"{waiting.Label} is older than {where}."
                    : $"{waiting.Label} could not be compared with {where}: it may be older.");
            }
        }

        warnings.AddRange(notAllowed.Distinct(StringComparer.Ordinal));
        var warning = warnings.Count == 0 ? null : string.Join('\n', warnings);
        return TypedNames.For(environments) is { } names ? new ApprovalGuard(names.Text, warning, names.Of)
            : warning is null ? null : new ApprovalGuard(null, warning);
    }

    // Over what runs there, or will once it is done; one that only waits or is queued comes after it anyway.
    private static bool PutsOlderOver(SupersededDeployment superseded) =>
        superseded.By.State is DeployStageState.Succeeded or DeployStageState.Running
        && !string.Equals(superseded.Deployment.Label, superseded.By.Label, StringComparison.Ordinal);
}
