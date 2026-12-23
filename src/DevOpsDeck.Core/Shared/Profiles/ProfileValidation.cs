using System.Text.RegularExpressions;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// What a profile must hold beyond its JSON being readable: one sentence for the first problem, naming the file, the
/// line and the property's path (<c>p.json, line 14: "deployments.targets[2]" (orders-api · Demo) names the environment
/// "Demo", which "environments" does not list.</c>). <see cref="Problems"/> gives every problem, at most one per entry
/// (an environment, a target, a mode, a section), each with the path it is about, so the profile editor can put each by
/// its field; an import says the first.
/// </summary>
internal static partial class ProfileValidation
{
    private static readonly string[] _weekdays = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"];

    /// <summary>The first problem's sentence, or null when the profile holds together.</summary>
    public static string? Validate(Profile profile, string source, ProfileLines lines) =>
        Problems(profile, source, lines) is [var first, ..] ? first.Message : null;

    /// <summary>Every problem, in the order of the file's sections, at most one per entry.</summary>
    public static IReadOnlyList<ProfileProblem> Problems(Profile profile, string source, ProfileLines lines)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var at = new Where(source, lines);
        if (string.IsNullOrWhiteSpace(profile.OrganizationUrl))
        {
            return [new("organizationUrl", $"{source} has no \"organizationUrl\": add your organisation, for example \"https://dev.azure.com/your-org\".")];
        }

        if (!AdoOrganization.TryParse(profile.OrganizationUrl, out _, out var urlError))
        {
            return [new("organizationUrl", $"{at["organizationUrl"]}: {urlError}")];
        }

        List<ProfileProblem> problems = [.. Environments(profile, at), .. MergeQueue(profile.MergeQueue, at), .. Others(profile, at)];
        problems.AddIfAny(Release(profile.Release, at));
        problems.AddRange(Deployments(profile, at));
        problems.AddIfAny(Versioning(profile.Versioning, at));
        return problems;
    }

    private static IEnumerable<ProfileProblem> Environments(Profile profile, Where at)
    {
        var environments = profile.Environments ?? [];
        for (var i = 0; i < environments.Count; i++)
        {
            if (Environment(environments, i, at) is { } problem)
            {
                yield return problem;
            }
        }
    }

    private static ProfileProblem? Environment(IReadOnlyList<ProfileEnvironment> environments, int i, Where at)
    {
        var environment = environments[i];
        var path = $"environments[{i}]";
        if (string.IsNullOrWhiteSpace(environment.Name))
        {
            return new($"{path}.name", $"{at[path]} has no \"name\".");
        }

        var named = $"{at[path]} ({environment.Name})";
        var first = environments.Take(i).ToList().FindIndex(e => Same(e.Name, environment.Name));
        if (first >= 0)
        {
            return new($"{path}.name", $"{named} repeats \"environments[{first}]\": each environment is listed once.");
        }

        if (environment.Colour is { } colour && !HexColour().IsMatch(colour))
        {
            return new($"{path}.colour", $"{at[$"{path}.colour"]} ({environment.Name}) must look like \"#E07B39\", not \"{colour}\".");
        }

        if (environment.WorkItemField is { } field && string.IsNullOrWhiteSpace(field))
        {
            return new($"{path}.workItemField", $"{at[$"{path}.workItemField"]} ({environment.Name}) is empty: name a field such as \"Custom.OnTest\", or leave it out.");
        }

        // The older form: the environment names its deploy pipeline and stage.
        if (environment.PipelineId is { } pipeline && pipeline <= 0)
        {
            return new($"{path}.pipelineId", $"{at[$"{path}.pipelineId"]} ({environment.Name}) needs a \"pipelineId\" above 0.");
        }

        if (environment.PipelineId is not null && string.IsNullOrWhiteSpace(environment.StageIdentifier))
        {
            return new($"{path}.stageIdentifier", $"{named} has no \"stageIdentifier\", such as \"deploy_test\".");
        }

        if (environment.StageIdentifier is not null && environment.PipelineId is null)
        {
            return new($"{path}.pipelineId", $"{named} names the stage \"{environment.StageIdentifier}\" without a pipeline: add its \"pipelineId\", or move it to \"deployments.targets\".");
        }

        return null;
    }

    private static IEnumerable<ProfileProblem> MergeQueue(MergeQueueSettings? queue, Where at)
    {
        if (queue is null)
        {
            yield break;
        }

        if (string.IsNullOrWhiteSpace(queue.StatusContext))
        {
            yield return new("mergeQueue.statusContext", $"{at["mergeQueue"]} has no \"statusContext\", such as \"release-train/position\".");
        }

        if (queue.JoinedBy is not null && !queue.IsJoinedByAutoComplete)
        {
            yield return new("mergeQueue.joinedBy", $"{at["mergeQueue.joinedBy"]} must be \"{MergeQueueSettings.AutoComplete}\", or be left out.");
        }

        if (queue.WaitingActivity is { } waiting && ExpressionProblem(waiting, []) is { } wrong)
        {
            yield return new("mergeQueue.waitingActivity", $"{at["mergeQueue.waitingActivity"]}: {wrong}.");
        }

        if (queue.Statuses is { Count: > MergeQueueExpression.MaxEntries } many)
        {
            yield return new("mergeQueue.statuses", $"{at["mergeQueue.statuses"]} has {many.Count} entries; at most {MergeQueueExpression.MaxEntries} are read.");
            yield break;
        }

        for (var i = 0; i < (queue.Statuses?.Count ?? 0); i++)
        {
            if (StatusEntry(queue.Statuses![i], $"mergeQueue.statuses[{i}]", at) is { } problem)
            {
                yield return problem;
            }
        }
    }

    private static ProfileProblem? StatusEntry(MergeQueueStatusEntry? entry, string path, Where at)
    {
        if (!Listed(MergeQueueExpression.Meanings, entry?.Means))
        {
            return new($"{path}.means", $"{at[path]} needs \"means\": {Quoted(MergeQueueExpression.Meanings)}.");
        }

        if (entry!.State is not null && !Listed(MergeQueueExpression.States, entry.State))
        {
            return new($"{path}.state", $"{at[$"{path}.state"]} must be {Quoted(MergeQueueExpression.States)}.");
        }

        if (entry.Text is { } text)
        {
            if (ExpressionProblem(text, MergeQueueExpression.Parts) is { } wrong)
            {
                return new($"{path}.text", $"{at[$"{path}.text"]}: {wrong}.");
            }
        }
        else if (entry.State is null)
        {
            return new(path, $"{at[path]} has no \"text\" and no \"state\": say which statuses it is about.");
        }

        return string.Equals(entry.Means!.Trim(), MergeQueueExpression.Placed, StringComparison.OrdinalIgnoreCase)
            && (entry.Text is null || !MergeQueueExpression.Read(entry.Text, out _)!.GetGroupNames().Contains(MergeQueueExpression.PlacePart))
            ? new($"{path}.text", $"{at[path]} means \"placed\", so its \"text\" needs the part (?<place>\\\\d+), written so in JSON.")
            : null;
    }

    // Why an expression cannot be used, in words that follow a colon; null when it can.
    private static string? ExpressionProblem(string pattern, IReadOnlyList<string> parts)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return "it is empty";
        }

        if (pattern.Length > MergeQueueExpression.MaxLength)
        {
            return $"it has {pattern.Length} characters; at most {MergeQueueExpression.MaxLength} are allowed";
        }

        if (MergeQueueExpression.Read(pattern, out var error) is not { } expression)
        {
            return error;
        }

        var unknown = expression.GetGroupNames().FirstOrDefault(n => !char.IsAsciiDigit(n[0]) && !parts.Contains(n));
        return unknown is null ? null
            : parts.Count == 0 ? $"it has no use for the named part \"{unknown}\""
            : $"the named part \"{unknown}\" is not one of {Quoted(parts)}";
    }

    private static bool Listed(IReadOnlyList<string> values, string? value) => values.Contains(value?.Trim(), StringComparer.OrdinalIgnoreCase);

    // "a", "b" or "c".
    private static string Quoted(IReadOnlyList<string> values) =>
        $"{string.Join(", ", values.SkipLast(1).Select(v => $"\"{v}\""))} or \"{values[^1]}\"";

    private static IEnumerable<ProfileProblem> Others(Profile profile, Where at)
    {
        if (profile.PullRequests?.DefaultMergeStrategy is PullRequestMergeStrategy.Unknown)
        {
            yield return new("pullRequests.defaultMergeStrategy", $"{at["pullRequests.defaultMergeStrategy"]} must be \"squash\", \"noFastForward\", \"rebase\" or \"rebaseMerge\".");
        }

        var pipelines = profile.Pipelines ?? [];
        for (var i = 0; i < pipelines.Count; i++)
        {
            if (pipelines[i].Id <= 0)
            {
                yield return new($"pipelines[{i}].id", $"{at[$"pipelines[{i}]"]} needs an \"id\" above 0.");
            }
        }
    }

    private static ProfileProblem? Release(ReleaseRhythm? release, Where at)
    {
        if (release is null)
        {
            return null;
        }

        if (release.ReleasingDays is < 0)
        {
            return new("release.releasingDays", $"{at["release.releasingDays"]} must be 0 or more.");
        }

        if (release.FreezeFallback is { } fallback
            && !(fallback.EndsWith("-of-last-week", StringComparison.OrdinalIgnoreCase)
                && IsWeekday(fallback[..^"-of-last-week".Length])))
        {
            return new("release.freezeFallback", $"{at["release.freezeFallback"]} must be a weekday of the sprint's last week, such as \"monday-of-last-week\", not \"{fallback}\".");
        }

        if (release.ProdDay is { } day && !IsWeekday(day))
        {
            return new("release.prodDay", $"{at["release.prodDay"]} must be a weekday, such as \"monday\", not \"{day}\".");
        }

        return null;
    }

    private static IEnumerable<ProfileProblem> Deployments(Profile profile, Where at)
    {
        if (profile.Deployments is not { } deployments)
        {
            yield break;
        }

        var environments = (profile.Environments ?? []).Select(e => e.Name).OfType<string>().ToList();
        var targets = deployments.Targets ?? [];
        if (targets.Count == 0)
        {
            yield return new("deployments.targets", $"{at["deployments"]} has no \"targets\": list at least one, such as {{ \"app\": \"orders-api\", \"environment\": \"Test\", \"pipelines\": [51], \"stage\": \"deploy_test\" }}.");
        }

        for (var i = 0; i < targets.Count; i++)
        {
            if (Target(targets, i, environments, at) is { } problem)
            {
                yield return problem;
            }
        }

        foreach (var problem in Deploy(deployments.Deploy, environments, at))
        {
            yield return problem;
        }

        foreach (var problem in Redeploy(deployments.Redeploy, "deployments.redeploy", at))
        {
            yield return problem;
        }

        var defaults = deployments.PipelineParameterDefaults ?? [];
        for (var i = 0; i < defaults.Count; i++)
        {
            if (PipelineDefaults(defaults, i, at) is { } problem)
            {
                yield return problem;
            }
        }

        var apps = deployments.AppDeploys ?? [];
        for (var i = 0; i < apps.Count; i++)
        {
            if (AppDeploy(deployments, i, environments, at) is { } problem)
            {
                yield return problem;
            }
        }
    }

    private static ProfileProblem? PipelineDefaults(IReadOnlyList<PipelineParameterDefaults> defaults, int i, Where at)
    {
        var entry = defaults[i];
        var path = $"deployments.pipelineParameterDefaults[{i}]";
        if (entry.Pipeline <= 0)
        {
            return new($"{path}.pipeline", $"{at[path]} needs a \"pipeline\" above 0: the id of the pipeline whose defaults these are.");
        }

        var first = defaults.Take(i).ToList().FindIndex(d => d.Pipeline == entry.Pipeline);
        if (first >= 0)
        {
            return new($"{path}.pipeline", $"{at[path]} repeats pipeline {entry.Pipeline.ToString(System.Globalization.CultureInfo.InvariantCulture)} (\"deployments.pipelineParameterDefaults[{first}]\" has it): give each pipeline one entry.");
        }

        return entry.Parameters is { } parameters && parameters.Keys.Any(string.IsNullOrWhiteSpace)
            ? new($"{path}.parameters", $"{at[$"{path}.parameters"]} has a parameter without a name.")
            : null;
    }

    private static ProfileProblem? AppDeploy(DeploymentSettings deployments, int i, List<string> environments, Where at)
    {
        var apps = deployments.AppDeploys ?? [];
        var targets = deployments.Targets ?? [];
        var entry = apps[i];
        var path = $"deployments.appDeploys[{i}]";
        if (string.IsNullOrWhiteSpace(entry.App))
        {
            return new($"{path}.app", $"{at[path]} has no \"app\": the app whose own pipeline Deploy queues, as its targets name it.");
        }

        var named = $"{at[path]} ({entry.App})";
        if (!targets.Any(t => Same(t.App, entry.App)))
        {
            return new($"{path}.app", $"{named} names the app \"{entry.App}\", which no target in \"deployments.targets\" has.");
        }

        if (entry.Pipeline <= 0)
        {
            return new($"{path}.pipeline", $"{named} needs a \"pipeline\" above 0: the id of the app's own pipeline.");
        }

        if ((entry.Environments ?? []).FirstOrDefault(e => !environments.Any(known => Same(known, e))) is { } unknown)
        {
            return new($"{path}.environments", $"{at[$"{path}.environments"]} ({entry.App}) names the environment \"{unknown}\", which \"environments\" does not list.");
        }

        // Two entries for one app may split its environments, never share one: Deploy would not know which to queue.
        for (var j = 0; j < i; j++)
        {
            var other = apps[j];
            if (!Same(other.App, entry.App))
            {
                continue;
            }

            // Left out, a list means every environment: the first environment both cover is named.
            var shared = (entry.Environments, other.Environments) switch
            {
                (null, null) => "every environment",
                (null, { Count: > 0 } theirs) => theirs[0],
                ({ Count: > 0 } mine, null) => mine[0],
                ({ } mine, { } theirs) => mine.FirstOrDefault(e => theirs.Any(o => Same(o, e))),
                _ => null,
            };
            if (shared is not null)
            {
                return new($"{path}.environments", $"{named} deploys {entry.App} on {shared} as \"deployments.appDeploys[{j}]\" does: give each environment of an app one entry.");
            }
        }

        if (ModeCrossing(deployments, entry, environments) is { } crossing)
        {
            return new($"{path}.environments", $"{named} {crossing}");
        }

        if (entry.Redeploy is { } redeploy)
        {
            if (Redeploy(redeploy, $"{path}.redeploy", at).FirstOrDefault() is { } problem)
            {
                return problem;
            }

            // A redeploy run is read by its pipeline (DeploymentSettings.RedeployFor): one pipeline, one set of names.
            var same = deployments.Redeploy is { } root && root.Pipeline == redeploy.Pipeline ? ("\"deployments.redeploy\"", root)
                : apps.Take(i).Select((a, j) => (Name: $"\"deployments.appDeploys[{j}].redeploy\"", a.Redeploy)).FirstOrDefault(x => x.Redeploy?.Pipeline == redeploy.Pipeline);
            if (same.Item2 is { } other
                && (!Same(other.EnvironmentParameter, redeploy.EnvironmentParameter) || !Same(other.SourceRunParameter, redeploy.SourceRunParameter)))
            {
                return new($"{path}.redeploy.pipeline",
                    $"{at[$"{path}.redeploy"]} ({entry.App}) uses pipeline {redeploy.Pipeline.ToString(System.Globalization.CultureInfo.InvariantCulture)} as {same.Item1} does, with other parameter names: a redeploy run is read by its pipeline, so give them the same environmentParameter and sourceRunParameter, or another pipeline.");
            }
        }

        return null;
    }

    // The rule for an app whose own pipeline covers some of its environments: the own pipeline wins there. A deploy mode
    // offered on another of its environments must not deploy one of those too (one run, stage by stage, with the shared
    // pipeline), or Deploy would deploy the app there past its own pipeline. Null when no mode does.
    private static string? ModeCrossing(DeploymentSettings deployments, AppDeploySettings entry, List<string> environments)
    {
        if (entry.Environments is null || deployments.Deploy is not { Modes: { } modes } deploy)
        {
            return null;
        }

        var own = (deployments.AppDeploys ?? [])
            .Where(a => Same(a.App, entry.App))
            .SelectMany(a => a.Environments ?? environments)
            .ToList();
        var shared = (deployments.Targets ?? [])
            .Where(t => Same(t.App, entry.App) && !own.Any(e => Same(e, t.Environment)) && t.Pipelines.Contains(deploy.Pipeline))
            .Select(t => t.Environment)
            .ToList();
        foreach (var mode in modes)
        {
            var reaches = mode.Environments ?? environments;
            var from = shared.FirstOrDefault(e => reaches.Any(r => Same(r, e)));
            var past = entry.Environments.FirstOrDefault(e => reaches.Any(r => Same(r, e)));
            if (from is not null && past is not null)
            {
                return $"deploys {entry.App} on {past} with its own pipeline, but the deploy mode \"{mode.Name}\" deploys {from} and {past} in one run of the shared pipeline: Deploy on {entry.App}'s {from} target would deploy {past} too. Give the own pipeline {from} as well, or leave {past} out of \"{mode.Name}\".";
            }
        }

        return null;
    }

    private static ProfileProblem? Target(IReadOnlyList<DeployTarget> targets, int i, List<string> environments, Where at)
    {
        var target = targets[i];
        var path = $"deployments.targets[{i}]";
        if (string.IsNullOrWhiteSpace(target.App))
        {
            return new($"{path}.app", $"{at[path]} has no \"app\", such as \"orders-api\".");
        }

        if (string.IsNullOrWhiteSpace(target.Environment))
        {
            return new($"{path}.environment", $"{at[path]} ({target.App}) has no \"environment\", such as \"Test\".");
        }

        var named = $"{at[path]} ({target.App} · {target.Environment})";
        if (!environments.Any(e => Same(e, target.Environment)))
        {
            var known = environments.Count == 0 ? "lists none" : $"lists {string.Join(", ", environments)}";
            return new($"{path}.environment", $"{named} names the environment \"{target.Environment}\", which \"environments\" does not list (it {known}).");
        }

        var first = targets.Take(i).ToList().FindIndex(t => Same(t.App, target.App) && Same(t.Environment, target.Environment));
        if (first >= 0)
        {
            return new($"{path}.app", $"{named} is a second target for {target.App} on {target.Environment} (the first is \"deployments.targets[{first}]\"): give the second another \"app\".");
        }

        if (string.IsNullOrWhiteSpace(target.Stage))
        {
            return new($"{path}.stage", $"{named} has no \"stage\": the stage's identifier in the pipeline, such as \"deploy_test\".");
        }

        if (target.Pipelines is null or { Count: 0 })
        {
            return new($"{path}.pipelines", $"{named} names the stage \"{target.Stage}\" without a pipeline: add \"pipelines\", such as [51].");
        }

        if (target.Pipelines.Any(p => p <= 0))
        {
            return new($"{path}.pipelines", $"{at[$"{path}.pipelines"]} ({target.App} · {target.Environment}) needs pipeline ids above 0.");
        }

        if (target.RunTag is { } tag && string.IsNullOrWhiteSpace(tag))
        {
            return new($"{path}.runTag", $"{at[$"{path}.runTag"]} ({target.App} · {target.Environment}) is empty: name the tag, or leave it out to read the latest runs.");
        }

        if (target.Runs is <= 0)
        {
            return new($"{path}.runs", $"{at[$"{path}.runs"]} ({target.App} · {target.Environment}) must be above 0.");
        }

        return target.When is { } when ? When(when, $"{path}.when", $"({target.App} · {target.Environment})", at) : null;
    }

    // One map (one group, path "….when") or a list of groups ("….when[1]"), any of which counts a run.
    private static ProfileProblem? When(IReadOnlyList<IReadOnlyDictionary<string, string>> when, string path, string named, Where at)
    {
        if (when.Count == 0)
        {
            return new(path, $"{at[path]} {named} is an empty list: list at least one group of parameters, or leave \"when\" out to count every run.");
        }

        for (var i = 0; i < when.Count; i++)
        {
            var group = when.Count == 1 ? path : $"{path}[{i}]";
            if (when[i].Keys.Any(string.IsNullOrWhiteSpace))
            {
                return new(group, $"{at[group]} {named} has a parameter without a name.");
            }

            if (when.Count > 1 && when[i].Count == 0)
            {
                return new(group, $"{at[group]} {named} is an empty group: it would count every run, so the other groups would mean nothing. Remove it, or name its parameters.");
            }
        }

        return null;
    }

    private static IEnumerable<ProfileProblem> Deploy(DeploySettings? deploy, List<string> environments, Where at)
    {
        if (deploy is null)
        {
            yield break;
        }

        if (deploy.Pipeline <= 0)
        {
            yield return new("deployments.deploy.pipeline", $"{at["deployments.deploy"]} needs a \"pipeline\" above 0: the deploy pipeline's id.");
            yield break;
        }

        var modes = deploy.Modes ?? [];
        for (var i = 0; i < modes.Count; i++)
        {
            if (Mode(modes, i, environments, at) is { } problem)
            {
                yield return problem;
            }
        }

        if (Parts(deploy.Parts, "deployments.deploy.parts", at) is { } parts)
        {
            yield return parts;
        }
    }

    private static ProfileProblem? Mode(IReadOnlyList<DeployMode> modes, int i, List<string> environments, Where at)
    {
        var mode = modes[i];
        var path = $"deployments.deploy.modes[{i}]";
        if (string.IsNullOrWhiteSpace(mode.Name))
        {
            return new($"{path}.name", $"{at[path]} has no \"name\", such as \"Release\".");
        }

        if (modes.Take(i).Any(m => Same(m.Name, mode.Name)))
        {
            return new($"{path}.name", $"{at[path]} ({mode.Name}) repeats a mode's name.");
        }

        if (string.IsNullOrWhiteSpace(mode.Ref)
            || !(mode.OffersVersions || mode.OffersBranches || mode.Ref.StartsWith("refs/", StringComparison.Ordinal)))
        {
            return new($"{path}.ref", $"{at[path]} ({mode.Name}) needs a \"ref\": \"tag\" (the version chosen), \"branch\" (a branch chosen), \"any\" (either) or a full ref such as \"refs/heads/main\".");
        }

        if (mode.OffersBranches && Branches(mode, path, at) is { } branches)
        {
            return branches;
        }

        if ((mode.Environments ?? []).FirstOrDefault(e => !environments.Any(known => Same(known, e))) is { } unknown)
        {
            return new($"{path}.environments", $"{at[$"{path}.environments"]} ({mode.Name}) names the environment \"{unknown}\", which \"environments\" does not list.");
        }

        return Parts(mode.Parts, $"{path}.parts", at);
    }

    // Only for a mode that offers branches: in any other, the two properties mean nothing and are left alone.
    private static ProfileProblem? Branches(DeployMode mode, string path, Where at)
    {
        var allowed = mode.Branches ?? [];
        if (allowed.Count == 0)
        {
            return new($"{path}.branches", $"{at[path]} ({mode.Name}) offers branches, so it needs \"branches\": those it allows, such as [\"main\", \"feature/*\"].");
        }

        for (var i = 0; i < allowed.Count; i++)
        {
            if (BranchPatterns.Problem(allowed[i]) is { } problem)
            {
                return new($"{path}.branches[{i}]", $"{at[$"{path}.branches"]} ({mode.Name}): \"{allowed[i]}\" {problem}.");
            }
        }

        return mode.DefaultBranch is null || BranchPatterns.Allows(allowed, mode.DefaultBranch)
            ? null
            : new($"{path}.defaultBranch", $"{at[$"{path}.defaultBranch"]} ({mode.Name}) starts at \"{mode.DefaultBranch}\", which its \"branches\" do not allow.");
    }

    private static IEnumerable<ProfileProblem> Redeploy(RedeploySettings? redeploy, string path, Where at)
    {
        if (redeploy is null)
        {
            yield break;
        }

        if (redeploy.Pipeline <= 0)
        {
            yield return new($"{path}.pipeline", $"{at[path]} needs a \"pipeline\" above 0: the redeploy pipeline's id.");
        }
        else if (string.IsNullOrWhiteSpace(redeploy.EnvironmentParameter))
        {
            yield return new($"{path}.environmentParameter", $"{at[path]} has no \"environmentParameter\": the parameter that names the environment.");
        }
        else if (string.IsNullOrWhiteSpace(redeploy.SourceRunParameter))
        {
            yield return new($"{path}.sourceRunParameter", $"{at[path]} has no \"sourceRunParameter\": the parameter that names the run to deploy again.");
        }
        else if (Parts(redeploy.Parts, $"{path}.parts", at) is { } parts)
        {
            yield return parts;
        }
    }

    private static ProfileProblem? Parts(IReadOnlyList<DeployPart>? parts, string path, Where at)
    {
        var list = parts ?? [];
        for (var i = 0; i < list.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(list[i].Parameter))
            {
                return new($"{path}[{i}].parameter", $"{at[$"{path}[{i}]"]} has no \"parameter\", such as \"deployApi\".");
            }
        }

        return null;
    }

    private static ProfileProblem? Versioning(VersioningSettings? versioning, Where at)
    {
        if (versioning is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(versioning.Repository))
        {
            return new("versioning.repository", $"{at["versioning"]} has no \"repository\": the repository whose tags are the versions.");
        }

        if (string.IsNullOrWhiteSpace(versioning.Tag))
        {
            return new("versioning.tag", $"{at["versioning"]} has no \"tag\", such as \"v{{major}}.{{minor}}.{{patch}}\".");
        }

        if (VersionPattern.Problem(versioning.Tag, ["major", "minor", "patch"]) is { } tagProblem)
        {
            return new("versioning.tag", $"{at["versioning.tag"]} \"{versioning.Tag}\" cannot be read: {tagProblem}.");
        }

        if (versioning.ReleaseBranch is { } branch && VersionPattern.Problem(branch, ["major", "minor"]) is { } branchProblem)
        {
            return new("versioning.releaseBranch", $"{at["versioning.releaseBranch"]} \"{branch}\" cannot be read: {branchProblem}.");
        }

        if (versioning.FreezeWindowDays is { } window && (window.Count != 2 || window[0] > window[1]))
        {
            return new("versioning.freezeWindowDays", $"{at["versioning.freezeWindowDays"]} must be two numbers of days around the freeze, the first not above the second, such as [-3, 7].");
        }

        return null;
    }

    private static void AddIfAny(this List<ProfileProblem> problems, ProfileProblem? problem)
    {
        if (problem is not null)
        {
            problems.Add(problem);
        }
    }

    private static bool IsWeekday(string day) => _weekdays.Contains(day, StringComparer.OrdinalIgnoreCase);

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColour();

    /// <summary>Writes where a path is: <c>p.json, line 14: "deployments.targets[2]"</c> (without the line when unknown).</summary>
    private readonly struct Where(string source, ProfileLines lines)
    {
        public string this[string path] => lines.LineOf(path) is { } line
            ? $"{source}, line {line}: \"{path}\""
            : $"{source}, \"{path}\"";
    }
}

/// <summary>One thing wrong with a profile: the path it is about (<c>environments[1].colour</c>) and the sentence saying it.</summary>
/// <param name="Path">The property's path as the file writes it; an entry's (<c>deployments.targets[2]</c>) when no one property is at fault.</param>
/// <param name="Message">The sentence, naming the source, the line (when known) and the path.</param>
internal sealed record ProfileProblem(string Path, string Message);
