using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>A version the Deploy dialog offers for a tag mode: the tag's name and, when it matches the pattern, its version.</summary>
/// <param name="Name">The tag's name (<c>v2.8.0</c>): what <c>refs/tags/…</c> is built from.</param>
/// <param name="Version">Its version, or null when it does not match <c>versioning.tag</c>.</param>
/// <param name="Commit">The commit the tag names, when it was read: the last look then reads it again. Null: the tag is not looked at again.</param>
public sealed record DeployVersion(string Name, VersionNumber? Version, string? Commit = null);

/// <summary>A run Redeploy can deploy again: the original deploy run of a target's history entry.</summary>
/// <param name="RunId">The source run's build id (a redeploy resolved to the run it deployed again).</param>
/// <param name="Deployment">The history entry it was found through (its label and version are the source's).</param>
public sealed record RedeploySource(int RunId, Deployment Deployment);

/// <summary>One line of the Deploy dialog: an environment the mode deploys and what it replaces there.</summary>
/// <param name="Environment">The environment's name.</param>
/// <param name="Target">The app's target on it, or null when the profile has none (nothing to compare).</param>
/// <param name="IsProduction">Whether the profile marks it production.</param>
public sealed record DeployEnvironment(string Environment, TargetDeployments? Target, bool IsProduction);

/// <summary>
/// The rules of Deploy, Redeploy and Roll back: when each applies, what each sends, and when the dialog warns,
/// takes the danger style, ignores Enter and asks for the environment's name. Pure functions over the profile and a target's
/// state, so the tests drive them without a page.
/// <para>
/// Production: every one of the three touching a production environment ignores Enter on Confirm. The name
/// is asked for by Roll back to production always, by Deploy or Redeploy when the version or run is older than what
/// production runs now, and by Deploy of a branch, or of a version over something without one, where that cannot be
/// told. Template parameters only ever come from the profile: a mode's fixed values, each part's
/// <c>true</c>/<c>false</c>, and Redeploy's environment and source run; nothing typed reaches a parameter.
/// </para>
/// </summary>
public static class DeploymentActionRules
{
    /// <summary>
    /// Whether Deploy applies to <paramref name="target"/>. For an app with its own pipeline on the target's environment
    /// (<see cref="DeploymentSettings.AppDeployOf"/>): that pipeline deploys the target. Otherwise: the profile has
    /// <c>deploy</c>, its pipeline deploys the target, and a mode deploys its environment.
    /// </summary>
    public static ActionAvailability DeployCheck(TargetDeployments target, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(profile);
        var key = DeploymentPresenter.KeyText(target.Key);
        if (profile.Deployments?.AppDeployOf(target.Target) is { } app)
        {
            return target.Target.Pipelines.Contains(app.Pipeline)
                ? ActionAvailability.Available
                : ActionAvailability.Unavailable(
                    $"The profile deploys {app.App} with its own pipeline ({Number(app.Pipeline)}, deployments.appDeploys), which is not one of {key}'s pipelines ({Numbers(target.Target.Pipelines)}), so Deploy does not deploy it.");
        }

        if (profile.Deployments?.Deploy is not { } deploy)
        {
            return OwnPipelineElsewhere(target, profile) is { } elsewhere
                ? ActionAvailability.Unavailable(elsewhere)
                : ActionAvailability.Unavailable("The profile has no deployments.deploy section, so the app does not know what to queue.");
        }

        if (!target.Target.Pipelines.Contains(deploy.Pipeline))
        {
            return ActionAvailability.Unavailable(
                $"The profile's deploy pipeline ({Number(deploy.Pipeline)}) is not one of {key}'s pipelines ({Numbers(target.Target.Pipelines)}), so Deploy does not deploy it.");
        }

        return Modes(deploy, target.Target.Environment).Count == 0
            ? ActionAvailability.Unavailable($"No deploy mode of the profile deploys to {target.Target.Environment}.")
            : ActionAvailability.Available;
    }

    // An app whose own pipeline deploys other environments only: said instead of "no deploy section".
    private static string? OwnPipelineElsewhere(TargetDeployments target, ConnectionProfile profile) =>
        profile.Deployments?.AppDeploys?.FirstOrDefault(a => string.Equals(a.App, target.Target.App, StringComparison.OrdinalIgnoreCase)) is { } app
            ? $"The profile deploys {app.App} with its own pipeline ({Number(app.Pipeline)}) on {string.Join(", ", app.Environments ?? [])} only (deployments.appDeploys), and has no deployments.deploy section for {target.Target.Environment}."
            : null;

    /// <summary>
    /// What Redeploy queues for <paramref name="target"/>: for an app with its own pipeline there, that entry's
    /// <c>redeploy</c> (none: Redeploy is off), else the profile's <c>redeploy</c>.
    /// </summary>
    public static RedeploySettings? RedeployOf(DeployTarget target, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Deployments?.AppDeployOf(target) is { } app ? app.Redeploy : profile.Deployments?.Redeploy;
    }

    /// <summary>Whether Redeploy applies: the profile says what Redeploy queues for the target (<see cref="RedeployOf"/>), its pipeline deploys the target, and the target has a history to deploy again.</summary>
    public static ActionAvailability RedeployCheck(TargetDeployments target, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(profile);
        var key = DeploymentPresenter.KeyText(target.Key);
        if (RedeployOf(target.Target, profile) is not { } redeploy)
        {
            return profile.Deployments?.AppDeployOf(target.Target) is { } app
                ? ActionAvailability.Unavailable($"The profile deploys {app.App} with its own pipeline and gives it no redeploy (its deployments.appDeploys entry has none), so the app does not know what to queue.")
                : ActionAvailability.Unavailable("The profile has no deployments.redeploy section, so the app does not know what to queue.");
        }

        if (!target.Target.Pipelines.Contains(redeploy.Pipeline))
        {
            return ActionAvailability.Unavailable(
                $"The profile's redeploy pipeline ({Number(redeploy.Pipeline)}) is not one of {key}'s pipelines ({Numbers(target.Target.Pipelines)}), so Redeploy does not deploy it.");
        }

        return Sources(target).Count == 0
            ? ActionAvailability.Unavailable($"No deployment to {key} in the runs read succeeded, so there is none to deploy again.")
            : ActionAvailability.Available;
    }

    /// <summary>Whether Roll back applies: the profile allows it on this target and there is an earlier successful deployment.</summary>
    public static ActionAvailability RollbackCheck(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var key = DeploymentPresenter.KeyText(target.Key);
        return target.Rollback switch
        {
            RollbackPolicy.RefusedByProfile => ActionAvailability.Unavailable($"The profile says rollback: false for {key}."),
            RollbackPolicy.RefusedSharedStage => ActionAvailability.Unavailable(
                $"{key} shares {(DeploymentPresenter.IsImplicitStage(target.Target.Stage) ? "the pipeline's jobs" : $"its stage {target.Target.Stage}")} with {string.Join(", ", target.SharesStageWith.Select(DeploymentPresenter.KeyText))}: "
                + "a rollback would take them back too, and the profile does not allow it (rollback: true on the target would)."),
            RollbackPolicy.Allowed when RollbackRuns(target).Count == 0 => ActionAvailability.Unavailable(
                $"No earlier successful deployment of {key} to go back to in the runs read."),
            RollbackPolicy.Allowed => ActionAvailability.Available,
        };
    }

    /// <summary>The same, and why none of those deployments can be gone back to now, when that is so.</summary>
    /// <param name="target">The target.</param>
    /// <param name="runs">Finds a run read.</param>
    public static ActionAvailability RollbackCheck(TargetDeployments target, Func<int, DeployRunSnapshot?> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var check = RollbackCheck(target);
        IReadOnlyList<string?> why = check.CanRun ? [.. RollbackRuns(target).Select(d => CannotRetry(d.RunId, runs(d.RunId), target.Target.Stage))] : [];
        return why is [{ } first, ..] && why.All(w => w is not null)
            ? ActionAvailability.Unavailable(why.Count == 1 ? first : $"None of the {Number(why.Count)} earlier deployments of {DeploymentPresenter.KeyText(target.Key)} can be gone back to now. {first}")
            : check;
    }

    /// <summary>The deploy modes that deploy to <paramref name="environment"/> (a mode without <c>environments</c> deploys everywhere), in profile order.</summary>
    public static IReadOnlyList<DeployMode> Modes(DeploySettings deploy, string environment) => DeploymentRules.Modes(deploy, environment);

    /// <summary>What a mode deploys and where, beside its name: <c>a version tag → Test, Prod</c>.</summary>
    public static string ModeNote(DeployMode mode)
    {
        ArgumentNullException.ThrowIfNull(mode);
        var refText = (mode.OffersVersions, mode.OffersBranches) switch
        {
            (true, false) => "a version tag",
            (true, true) => "a version tag or a branch",
            (false, true) => "a branch",
            _ => mode.Ref,
        };
        var environments = mode.Environments is { } names ? string.Join(", ", names) : "every environment";
        return $"{refText} → {environments}";
    }

    /// <summary>
    /// The environments a run of <paramref name="mode"/> deploys, in the profile's promotion order, each with the target of
    /// <paramref name="app"/> on it (from <paramref name="targets"/>): a mode without <c>environments</c> deploys every one
    /// the profile lists.
    /// </summary>
    public static IReadOnlyList<DeployEnvironment> EnvironmentsOf(DeployMode mode, string app, IReadOnlyList<TargetDeployments> targets, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(mode);
        return EnvironmentsOf(mode.Environments, app, targets, profile);
    }

    /// <summary>
    /// The environments a run of an app's own pipeline (<paramref name="entry"/>) deploys, as a mode's are: its
    /// <c>environments</c> in promotion order, or (left out) every environment the app has a target on.
    /// </summary>
    public static IReadOnlyList<DeployEnvironment> EnvironmentsOf(AppDeploySettings entry, IReadOnlyList<TargetDeployments> targets, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(profile);
        IReadOnlyList<string> listed = entry.Environments
            ?? [.. profile.Targets.Where(t => string.Equals(t.App, entry.App, StringComparison.OrdinalIgnoreCase)).Select(t => t.Environment)];
        return EnvironmentsOf(listed, entry.App, targets, profile);
    }

    private static IReadOnlyList<DeployEnvironment> EnvironmentsOf(IReadOnlyList<string>? listed, string app, IReadOnlyList<TargetDeployments> targets, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(profile);
        var names = listed ?? [.. profile.EnvironmentList.Select(e => e.Name)];
        var ordered = profile.EnvironmentList.Select(e => e.Name)
            .Where(n => names.Any(m => string.Equals(m, n, StringComparison.OrdinalIgnoreCase)))
            .Concat(names.Where(n => profile.Environment(n) is null))
            .ToList();
        return [.. ordered.Select(name => new DeployEnvironment(
            profile.Environment(name)?.Name ?? name,
            targets.FirstOrDefault(t => string.Equals(t.Target.App, app, StringComparison.OrdinalIgnoreCase)
                && string.Equals(t.Target.Environment, name, StringComparison.OrdinalIgnoreCase)),
            profile.IsProduction(name)))];
    }

    /// <summary>
    /// Whether a part starts ticked in the Deploy dialog: the value the target's <c>when</c> wants for its parameter (a docs
    /// target ticks Docs site), else the part's <c>default</c>, else ticked. Every part reads one and the same group of the
    /// <c>when</c> (<see cref="GroupFor"/>), so the ticks together describe a run that meets it; picking per part from
    /// different alternatives could tick a set that meets none.
    /// </summary>
    /// <param name="part">The part.</param>
    /// <param name="target">The target the dialog was opened on, or null.</param>
    /// <param name="mode">The mode chosen, whose own parameters decide which alternative fits; null: the first.</param>
    public static bool PartDefault(DeployPart part, DeployTarget? target, DeployMode? mode = null)
    {
        ArgumentNullException.ThrowIfNull(part);
        var group = GroupFor(target, mode);
        return group?.FirstOrDefault(p => string.Equals(p.Key, part.Parameter, StringComparison.OrdinalIgnoreCase)) is { Key: not null } wanted
            && bool.TryParse(wanted.Value?.Trim(), out var value)
                ? value
                : part.Default ?? true;
    }

    /// <summary>
    /// The one group of the target's <c>when</c> the Deploy dialog's ticks follow: the first whose values the mode's own
    /// parameters do not contradict (a mode that sends <c>environment: Docs</c> fits the Docs alternative), else the first;
    /// null without a <c>when</c>.
    /// </summary>
    public static IReadOnlyDictionary<string, string>? GroupFor(DeployTarget? target, DeployMode? mode)
    {
        if (target?.When is not { Count: > 0 } groups)
        {
            return null;
        }

        var sent = mode?.Parameters ?? new Dictionary<string, string>();
        return groups.FirstOrDefault(group => group.All(p =>
                !sent.Any(s => string.Equals(s.Key, p.Key, StringComparison.OrdinalIgnoreCase))
                || sent.Any(s => string.Equals(s.Key, p.Key, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(s.Value?.Trim(), p.Value?.Trim(), StringComparison.OrdinalIgnoreCase))))
            ?? groups[0];
    }

    /// <summary>
    /// The parts of <paramref name="mode"/> (its own, else the deploy's; the deploy's before a mode is chosen), each as the user
    /// set it, else as it starts (<see cref="PartDefault"/>).
    /// </summary>
    /// <param name="deploy">The profile's deploy.</param>
    /// <param name="mode">The mode chosen, or null.</param>
    /// <param name="target">The target Deploy was started on.</param>
    /// <param name="ticks">What the user set, by parameter, in any mode.</param>
    public static IReadOnlyList<(DeployPart Part, bool IsOn)> PartsOf(
        DeploySettings deploy, DeployMode? mode, DeployTarget target, IReadOnlyDictionary<string, bool> ticks)
    {
        ArgumentNullException.ThrowIfNull(deploy);
        ArgumentNullException.ThrowIfNull(ticks);
        var parts = mode is null ? deploy.Parts ?? [] : deploy.PartsOf(mode);
        return [.. parts.Select(p => (p, ticks.TryGetValue(p.Parameter, out var ticked) ? ticked : PartDefault(p, target, mode)))];
    }

    /// <summary>
    /// The run Deploy queues: the mode's ref (<c>refs/tags/{version}</c> for the version chosen, <c>refs/heads/{branch}</c>
    /// for the branch chosen, which the mode must allow), then the mode's parameters in
    /// profile order, then each part as <c>true</c> or <c>false</c> (a part the mode already sets is left to the mode).
    /// A version or branch the mode does not offer is a problem, never passed over for the mode's own ref.
    /// </summary>
    /// <param name="mode">The mode chosen.</param>
    /// <param name="version">The version chosen, for a mode that offers versions.</param>
    /// <param name="parts">The parts, ticked or not.</param>
    /// <param name="branch">The branch chosen (its short name), for a mode that offers branches.</param>
    /// <returns>The ref and the template parameters, or null and why when they cannot be built (nothing picked, a version or branch the mode does not offer or allow, a ref that is not a full ref).</returns>
    public static (string? RefName, IReadOnlyList<KeyValuePair<string, string>> Parameters, string? Problem) DeployRun(
        DeployMode mode,
        DeployVersion? version,
        IReadOnlyList<(DeployPart Part, bool IsOn)> parts,
        string? branch = null)
    {
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentNullException.ThrowIfNull(parts);
        var parameters = new List<KeyValuePair<string, string>>();
        foreach (var (name, value) in mode.Parameters ?? new Dictionary<string, string>())
        {
            parameters.Add(new(name, value ?? string.Empty));
        }

        foreach (var (part, isOn) in parts)
        {
            if (!parameters.Any(p => string.Equals(p.Key, part.Parameter, StringComparison.Ordinal)))
            {
                parameters.Add(new(part.Parameter, isOn ? "true" : "false"));
            }
        }

        if (version is not null && !mode.OffersVersions)
        {
            return (null, parameters, $"The mode {mode.Name} does not deploy a version you pick, so {version.Name} cannot be deployed with it.");
        }

        if (branch is not null && !mode.OffersBranches)
        {
            return (null, parameters, $"The mode {mode.Name} does not deploy a branch you pick, so {branch} cannot be deployed with it.");
        }

        if (branch is not null)
        {
            return mode.AllowsBranch(branch)
                ? (GitRefs.HeadsPrefix + branch, parameters, null)
                : (null, parameters, NotAllowed(mode, branch));
        }

        if (version is not null)
        {
            return (GitRefs.TagsPrefix + version.Name, parameters, null);
        }

        if (mode.OffersVersions || mode.OffersBranches)
        {
            return (null, parameters, $"Pick the {Offered(mode)} to deploy.");
        }

        return mode.Ref.StartsWith("refs/", StringComparison.Ordinal)
            ? (mode.Ref, parameters, null)
            : (null, parameters, $"The mode {mode.Name}'s ref '{mode.Ref}' is neither tag nor a full ref (refs/heads/…), so nothing can be queued.");
    }

    /// <summary>What the dialog lets the user pick in <paramref name="mode"/>: <c>version</c>, <c>branch</c> or <c>version or branch</c>.</summary>
    public static string Offered(DeployMode mode)
    {
        ArgumentNullException.ThrowIfNull(mode);
        return mode.OffersVersions ? mode.OffersBranches ? "version or branch" : "version" : "branch";
    }

    /// <summary>Why <paramref name="mode"/> does not deploy the branch <paramref name="branch"/>, and which it does.</summary>
    public static string NotAllowed(DeployMode mode, string branch)
    {
        ArgumentNullException.ThrowIfNull(mode);
        return $"The mode {mode.Name} does not deploy the branch {branch}. It allows {WordText.Join(mode.Branches ?? [])}.";
    }

    /// <summary>
    /// The versions a tag mode offers, newest first: the version tags read (<paramref name="tags"/>) and every version the
    /// targets' deployments carry, once each; names without a version after them, by name.
    /// </summary>
    public static IReadOnlyList<DeployVersion> Versions(IEnumerable<DeployVersion> tags, IEnumerable<TargetDeployments> targets)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(targets);
        var seen = targets.SelectMany(t => t.Deployments)
            .Where(d => d.Version is not null && d.RedeployOf is null)
            .Select(d => new DeployVersion(d.Label, d.Version));
        return [.. tags.Concat(seen)
            .GroupBy(v => v.Name, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderByDescending(v => v.Version.HasValue)
            .ThenByDescending(v => v.Version)
            .ThenBy(v => v.Name, StringComparer.Ordinal)];
    }

    /// <summary>Where <paramref name="app"/> runs <paramref name="version"/> now: <c>now on Test, Prod</c>; null for nowhere.</summary>
    public static string? VersionNote(DeployVersion version, string app, IEnumerable<TargetDeployments> targets)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(targets);
        var on = targets.Where(t => string.Equals(t.Target.App, app, StringComparison.OrdinalIgnoreCase)
                && string.Equals(t.Current?.Label, version.Name, StringComparison.Ordinal))
            .Select(t => t.Target.Environment)
            .ToList();
        return on.Count > 0 ? $"now on {string.Join(", ", on)}" : null;
    }

    /// <summary>
    /// Whether Redeploy's <paramref name="chosen"/> source is older (the warning, the danger style and, on production, the
    /// environment's name to type): any source but the newest of <see cref="Sources"/>, whatever the versions say (a
    /// branch-deployed target has none, and an older run of the same version is older too). False with nothing chosen.
    /// </summary>
    public static bool IsOlderSource(RedeploySource? chosen, TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return chosen is not null && Sources(target) is [var newest, ..] && newest.RunId != chosen.RunId;
    }

    /// <summary>
    /// Whether <paramref name="parts"/> are the parts <paramref name="offered"/>, each once. Parts left out are not sent, and
    /// the pipeline's own defaults would then decide what is deployed, unseen.
    /// </summary>
    public static bool AreTheParts(IReadOnlyList<DeployPart> offered, IReadOnlyList<(DeployPart Part, bool IsOn)> parts)
    {
        ArgumentNullException.ThrowIfNull(offered);
        ArgumentNullException.ThrowIfNull(parts);
        return offered.Count == parts.Count && offered.All(o => parts.Any(p => string.Equals(p.Part.Parameter, o.Parameter, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Whether the Deploy dialog's parts deploy nothing: the profile names parts, and none is on once the mode's own
    /// parameters are applied (a part the mode sets takes the mode's value, ticked or not). A real run would then deploy
    /// nothing but still tag itself and may write work item fields.
    /// </summary>
    public static bool DeploysNoPart(DeployMode mode, IReadOnlyList<(DeployPart Part, bool IsOn)> parts)
    {
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count == 0)
        {
            return false;
        }

        return !parts.Any(p => (mode.Parameters ?? new Dictionary<string, string>())
            .FirstOrDefault(m => string.Equals(m.Key, p.Part.Parameter, StringComparison.Ordinal)) is { Key: not null } set
                ? bool.TryParse(set.Value?.Trim(), out var on) && on
                : p.IsOn);
    }

    /// <summary>The runs Redeploy can deploy again: the target's history resolved to original deploy runs, once each, newest first.</summary>
    public static IReadOnlyList<RedeploySource> Sources(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return [.. target.History
            .GroupBy(d => d.RedeployOf ?? d.RunId)
            .Select(g => new RedeploySource(g.Key, g.First()))];
    }

    /// <summary>Whether <paramref name="source"/> is what the target runs now.</summary>
    public static bool RunsNow(RedeploySource source, TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        return target.Current is { } now && source.RunId == (now.RedeployOf ?? now.RunId);
    }

    /// <summary>What to know of a source beside its name: <c>now on Test</c>, else when it was deployed.</summary>
    public static string SourceNote(RedeploySource source, TargetDeployments target) =>
        RunsNow(source, target) ? $"now on {target.Target.Environment}" : DeploymentPresenter.DeploymentNote(source.Deployment);

    /// <summary>The source chosen at first: what runs there now, else the newest. None while what runs there is not known: any may be older.</summary>
    public static RedeploySource? FirstSource(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var sources = Sources(target);
        return target.Current is null ? null : sources.FirstOrDefault(s => RunsNow(s, target)) ?? (sources is [var newest, ..] ? newest : null);
    }

    /// <summary>
    /// The run Redeploy queues: the redeploy pipeline at <paramref name="refName"/> with the environment, the source run, then
    /// each part as <c>true</c> or <c>false</c>.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> RedeployParameters(
        RedeploySettings redeploy,
        string environment,
        int sourceRun,
        IReadOnlyList<(DeployPart Part, bool IsOn)> parts)
    {
        ArgumentNullException.ThrowIfNull(redeploy);
        ArgumentNullException.ThrowIfNull(parts);
        var parameters = new List<KeyValuePair<string, string>>
        {
            new(redeploy.EnvironmentParameter, environment),
            new(redeploy.SourceRunParameter, Number(sourceRun)),
        };
        foreach (var (part, isOn) in parts)
        {
            if (!parameters.Any(p => string.Equals(p.Key, part.Parameter, StringComparison.Ordinal)))
            {
                parameters.Add(new(part.Parameter, isOn ? "true" : "false"));
            }
        }

        return parameters;
    }

    /// <summary>
    /// The ref the redeploy pipeline is queued at: the main branch (<c>versioning.mainBranch</c>, else <c>main</c>). The
    /// profile has no field for it; a redeploy takes its artifacts from the source run, not from this ref.
    /// </summary>
    public static string RedeployRef(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return GitRefs.HeadsPrefix + (profile.Versioning?.MainBranchName ?? VersioningSettings.DefaultMainBranch);
    }

    /// <summary>
    /// Why a part ticked for a redeploy of <paramref name="source"/> cannot be: the source run left it off (its parameter, or
    /// the profile's default, is <c>false</c>), so it built no artifacts for it. Null when the part is fine or the source
    /// run's parameters are not known.
    /// </summary>
    public static string? PartOffInSource(DeployPart part, DeployRunSnapshot? source, IReadOnlyDictionary<string, string>? defaults)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (source is null)
        {
            return null;
        }

        var value = source.Parameters.FirstOrDefault(p => string.Equals(p.Key, part.Parameter, StringComparison.OrdinalIgnoreCase)).Value
            ?? defaults?.FirstOrDefault(p => string.Equals(p.Key, part.Parameter, StringComparison.OrdinalIgnoreCase)).Value;
        return bool.TryParse(value?.Trim(), out var on) && !on
            ? $"{part.Label ?? part.Parameter} was off in run {Number(source.Id)} ({part.Parameter}: false), so it built nothing to deploy again. Leave it out."
            : null;
    }

    /// <summary>The runs Roll back can go back to: the target's successful history except the current deployment's run, newest first.</summary>
    public static IReadOnlyList<Deployment> RollbackRuns(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return [.. target.History.Where(d => d.RunId != target.Current?.RunId)];
    }

    /// <summary>
    /// Why the deploy stage of the run <paramref name="id"/> cannot be retried now, or null: a run that has not finished cannot
    /// have a stage retried (assumed; see "Quirks found"), and one that was not read may not have. Of one whose stages are not known it could not
    /// be said afterwards that it is still the same.
    /// </summary>
    /// <param name="id">The run.</param>
    /// <param name="read">The run as it was read, or null when it was not.</param>
    /// <param name="stage">The deploy stage.</param>
    public static string? CannotRetry(int id, DeployRunSnapshot? read, string stage) => read switch
    {
        null => $"Whether run {Number(id)} has finished is not known: it could not be read. A stage of it can be retried once it has.",
        { IsDeleted: true } => $"Azure DevOps does not have run {Number(id)} any more.",
        { IsCompleted: false } => $"Run {Number(id)} has not finished; a stage of it can be retried once it has.",
        { Stages: null } => $"The stages of run {Number(id)} could not be read, so what it would run again is not known.",
        { Stages: var stages } when !stages.Any(s => string.Equals(s.Identifier, stage, StringComparison.OrdinalIgnoreCase)) => $"Run {Number(id)} shows no stage {stage}.",
        _ => null,
    };

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Numbers(IEnumerable<int> ids) => string.Join(", ", ids.Select(Number));
}
