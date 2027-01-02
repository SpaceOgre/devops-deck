using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The deploy rules of a rerun (docs/agents/ways-to-deploy.md), the same for every failed stage (<see cref="RerunFailedJobs"/>)
/// and for one chosen stage, however it ended (<see cref="RerunStage"/>): what each target runs now and gets; on production
/// Enter never confirms, and an older version, or one that cannot be compared, takes the environment's name.
/// </summary>
internal static class RerunGuards
{
    /// <summary>
    /// Whether a rerun of <paramref name="stages"/> of <paramref name="run"/> can deploy, so it has the rules: a run of one of
    /// the profile's deploy pipelines. One that validates a pull request only when a stage it reaches deploys a target of the
    /// profile: its other stages build and test (as do the jobs of a pipeline without stages).
    /// </summary>
    public static bool Deploys(ActiveConnection connection, PipelineRunSnapshot run, StagesRunAgain stages)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(stages);
        return DeployPipelines.Of(connection.Profile.Deployments).Contains(run.PipelineId)
            && (!run.SourceBranch.StartsWith("refs/pull/", StringComparison.OrdinalIgnoreCase)
                || stages.Reached.Any(s => !s.IsImplicit
                    && connection.Profile.Targets.Any(t => t.Pipelines.Contains(run.PipelineId)
                        && string.Equals(t.Stage, s.RefName, StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary><paramref name="request"/> with the warnings and the name to type that <paramref name="deploys"/> asks for.</summary>
    /// <param name="request">The request without them.</param>
    /// <param name="deploys">What the rerun deploys.</param>
    /// <param name="name">What is typed when nothing could be compared.</param>
    /// <param name="nameOf">What that names: <c>stage</c>, <c>pipeline</c>.</param>
    public static ActionRequest Of(ActionRequest request, RunDeploys deploys, string name, string nameOf) => deploys switch
    {
        RunDeploys.NotRead n => NotCompared(
            request, name, nameOf, $"What runs now where this run deploys could not be read, so it could not be compared: {n.Problem} It may put an older version back."),
        RunDeploys.Read { Targets.Count: 0 } => NotCompared(
            request, name, nameOf, "None of the profile's deploy targets matches the stages that run again, so what they replace is not known. It may put an older version back."),
        RunDeploys.Read read => Compared(request, read),
    };

    /// <summary>A target by name: <c>Prod (production)</c>.</summary>
    public static string Where(RunDeploy target) => $"{target.Target}{(target.IsProduction ? " (production)" : string.Empty)}";

    /// <summary>What a target has and gets: <c>v2.7.1 → v2.8.0, if Deploy to Prod runs after it</c>.</summary>
    public static string Change(RunDeploy target) =>
        $"{target.Now} → {target.Deploys}{(target.After is { } stage ? $", if {stage} runs after it" : string.Empty)}";

    /// <summary>What runs now is what the dialog said: else nothing is sent.</summary>
    public static void RequireSame(RunDeploys.Read shown, RunDeploys now)
    {
        var read = now switch
        {
            RunDeploys.Read r => r,
            RunDeploys.NotRead n => throw new ActionNotSentException($"Nothing was sent: what runs now where this run deploys could not be read again: {n.Problem}"),
        };

        var changed = read.Targets
            .Where(t => shown.Targets.FirstOrDefault(s => s.Target == t.Target) is not { } before || before.Now != t.Now || before.Age != t.Age)
            .Select(t => $"{t.Target} runs {t.Now} now")
            .ToList();
        if (changed.Count > 0)
        {
            throw new ActionNotSentException(
                $"Nothing was sent: what this run would replace changed since the dialog opened ({string.Join("; ", changed)}). Start the rerun again to see it compared.");
        }
    }

    // Nothing to compare with: said, never confirmed by Enter, and a name is typed.
    private static ActionRequest NotCompared(ActionRequest request, string name, string nameOf, string why) => request with
    {
        Warning = why,
        IsDestructive = true,
        ConfirmsOnEnter = false,
        RequiredName = name,
        RequiredNameOf = nameOf,
    };

    private static ActionRequest Compared(ActionRequest request, RunDeploys.Read deploys)
    {
        var warnings = deploys.Targets
            .Select(t => t.Age switch
            {
                RunDeployAge.Older => $"{t.Deploys} is older than what {t.Target} runs now, {t.Now}: {(t.After is null ? $"this takes {t.Environment} back" : $"this may take {t.Environment} back")}.",
                RunDeployAge.Unknown => $"{t.Deploys} could not be compared with what {t.Target} runs now, {t.Now}: it may be older.",
                RunDeployAge.NotOlder => null,
            })
            .Concat(deploys.Targets.Select(t => t.NotAllowed).Distinct(StringComparer.Ordinal))
            .Concat(deploys.Targets.Select(t => t.InFlight is { } other ? $"{t.Target} has {other} already: this run {(t.After is null ? "deploys" : "may deploy")} there as well." : null))
            .Concat((deploys.Unmatched ?? []).Select(s => $"{s} fits none of the profile's deploy targets, so what it replaces is not known. It may put an older version back."))
            .Append(deploys.UnmatchedAfter is { Count: > 0 } after
                ? $"{WordText.Join(after)} may run after it and {(after.Count == 1 ? "fits" : "fit")} none of the profile's deploy targets, so what {(after.Count == 1 ? "it replaces" : "they replace")} is not known."
                : null)
            .OfType<string>()
            .ToList();

        // A stage that fits no target beside one that does (a build, the tests) is only said: a name asked for too often is
        // typed without reading.
        var takesBack = deploys.Targets.Where(t => t.Age != RunDeployAge.NotOlder).ToList();
        var production = TypedNames.For(takesBack.Where(t => t.IsProduction).Select(t => t.Environment));
        return request with
        {
            Warning = warnings.Count == 0 ? request.Warning : string.Join('\n', warnings),
            IsDestructive = request.IsDestructive || takesBack.Count > 0,
            ConfirmsOnEnter = deploys.UnmatchedAfter.Count == 0 && !deploys.Targets.Any(t => t.IsProduction),
            RequiredName = production?.Text,
            RequiredNameOf = production?.Of ?? "environment",
        };
    }
}
