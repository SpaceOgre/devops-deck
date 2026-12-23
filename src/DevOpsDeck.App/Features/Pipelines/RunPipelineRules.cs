using System.Globalization;
using System.Net;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// What Run new decides without a view: which pipelines it refuses (the profile's deploy pipelines), the ref a typed branch
/// stands for, the branch it starts at, the branches it offers, and a refused run in words.
/// </summary>
public static class RunPipelineRules
{
    /// <summary>Why a deploy pipeline is refused: deploys go through the Deployments page's dialogs and their rules.</summary>
    public const string DeployPipelineReason = "Use Deploy on the Deployments page: this pipeline deploys, and Deploy, Redeploy and Roll back keep their own rules.";

    private const string Pull = "refs/pull/";

    /// <summary>
    /// The pipelines the profile names for deploying: <c>deploy.pipeline</c>, <c>redeploy.pipeline</c>, each
    /// <c>appDeploys</c> entry's pipeline and redeploy pipeline, and every target's <c>pipelines</c>.
    /// </summary>
    public static IReadOnlySet<int> DeployPipelines(DeploymentSettings? deployments)
    {
        var ids = new HashSet<int>();
        if (deployments is null)
        {
            return ids;
        }

        if (deployments.Deploy is { } deploy)
        {
            ids.Add(deploy.Pipeline);
        }

        if (deployments.Redeploy is { } redeploy)
        {
            ids.Add(redeploy.Pipeline);
        }

        foreach (var app in deployments.AppDeploys ?? [])
        {
            ids.Add(app.Pipeline);
            if (app.Redeploy is { } own)
            {
                ids.Add(own.Pipeline);
            }
        }

        foreach (var target in deployments.Targets ?? [])
        {
            ids.UnionWith(target.Pipelines);
        }

        return ids;
    }

    /// <summary>Whether Run new may queue <paramref name="pipelineId"/>: any pipeline but the profile's deploy pipelines.</summary>
    public static ActionAvailability Check(int pipelineId, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (pipelineId < 1)
        {
            return ActionAvailability.Unavailable($"There is no pipeline {pipelineId.ToString(CultureInfo.InvariantCulture)}: a pipeline's id is a whole number from 1.");
        }

        return DeployPipelines(profile.Deployments).Contains(pipelineId)
            ? ActionAvailability.Unavailable(DeployPipelineReason)
            : ActionAvailability.Available;
    }

    /// <summary>
    /// The full ref a typed branch or tag stands for: <c>main</c> is <c>refs/heads/main</c>, a full ref
    /// (<c>refs/tags/v2.8.0</c>) is kept; null for nothing typed or text no ref can be (spaces, <c>..</c>, a trailing slash).
    /// </summary>
    public static string? RefName(string? typed)
    {
        var text = typed?.Trim() ?? string.Empty;
        if (text.Length == 0 || text.Any(char.IsWhiteSpace) || text.Contains("..", StringComparison.Ordinal)
            || text.EndsWith('/') || text.StartsWith('/') || text.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        if (text.StartsWith("refs/", StringComparison.Ordinal))
        {
            return text.Length > "refs/".Length ? text : null;
        }

        return GitRefs.HeadsPrefix + text;
    }

    /// <summary>A ref as the field shows it: a branch by its name (<c>main</c>), anything else as the full ref.</summary>
    public static string ShortName(string refName)
    {
        ArgumentNullException.ThrowIfNull(refName);
        return refName.Length > GitRefs.HeadsPrefix.Length ? GitRefs.Branch(refName) : refName;
    }

    /// <summary>
    /// The branch the dialog starts at: the run's own (Run new from a run), except a pull request's merge ref (a validation
    /// run's, which only the pull request queues), else the pipeline's default branch; empty when neither is known.
    /// </summary>
    public static string StartBranch(string? runBranch, string? defaultBranch)
    {
        if (runBranch is { Length: > 0 } run && !run.StartsWith(Pull, StringComparison.Ordinal) && RefName(run) is { } own)
        {
            return ShortName(own);
        }

        return defaultBranch is { Length: > 0 } fallback && RefName(fallback) is { } known ? ShortName(known) : string.Empty;
    }

    /// <summary>
    /// The branches and tags offered: the pipeline's default branch, then the refs its runs the app holds ran at (newest
    /// first), then other pipelines' refs; each once, pull request merge refs left out.
    /// </summary>
    /// <param name="pipelineId">The pipeline to queue.</param>
    /// <param name="defaultBranch">Its default branch, when read.</param>
    /// <param name="runs">The runs the app holds now (my runs, the project's runs).</param>
    public static IReadOnlyList<string> KnownBranches(int pipelineId, string? defaultBranch, IEnumerable<PipelineRunSnapshot> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var all = runs.ToList();
        var ordered = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? branch)
        {
            if (branch is { Length: > 0 } && !branch.StartsWith(Pull, StringComparison.Ordinal) && RefName(branch) is { } full
                && seen.Add(full))
            {
                ordered.Add(ShortName(full));
            }
        }

        Add(defaultBranch);
        foreach (var run in all.Where(r => r.PipelineId == pipelineId).OrderByDescending(r => r.QueuedAt ?? r.StartedAt ?? DateTimeOffset.MinValue))
        {
            Add(run.SourceBranch);
        }

        foreach (var run in all.Where(r => r.PipelineId != pipelineId).OrderByDescending(r => r.QueuedAt ?? r.StartedAt ?? DateTimeOffset.MinValue))
        {
            Add(run.SourceBranch);
        }

        return ordered;
    }

    /// <summary>
    /// The refs offered for <paramref name="pipelineId"/> from the runs the app holds now for <paramref name="connection"/>,
    /// and <paramref name="read"/>, runs the caller read itself (the Pipelines view's recent runs).
    /// </summary>
    public static IReadOnlyList<string> KnownBranches(ActiveConnection connection, int pipelineId, string? defaultBranch, IEnumerable<PipelineRunSnapshot>? read = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var mine = PipelineRunLists.Peek(connection)?.Value?.Runs ?? [];
        var project = ProjectPipelineRunLists.Peek(connection)?.Value?.Runs ?? [];
        return KnownBranches(pipelineId, defaultBranch, (read ?? []).Concat(mine).Concat(project));
    }

    /// <summary>
    /// A refusal Azure DevOps stated (a 4xx answer), in words: a cause is named only from the status (no permission, not
    /// found, too many requests) or from what the app read itself (the pipeline's <paramref name="queueStatus"/>: disabled,
    /// paused), never guessed from the words of Azure DevOps's message, which follows as it is (<see cref="Exception.Message"/>,
    /// safe to show; it is never logged).
    /// </summary>
    public static string RefusalText(AdoApiException ex, string pipeline, string? refName, DefinitionQueueStatus? queueStatus)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var at = refName is null ? string.Empty : $" at {ShortName(refName)}";
        return ex.StatusCode switch
        {
            HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized =>
                $"You have no permission to queue {pipeline} (it needs \"Queue builds\" on the pipeline, and a token with the Build read and execute scope). {ex.Message}",
            HttpStatusCode.NotFound => $"Azure DevOps did not find {pipeline}: it may have been deleted, or you may not see it. {ex.Message}",
            HttpStatusCode.TooManyRequests => $"Azure DevOps asked the app to slow down; try again in a moment. {ex.Message}",
            _ when queueStatus == DefinitionQueueStatus.Disabled =>
                $"{pipeline} is disabled, so Azure DevOps queues no run of it; enable it in its settings first. {ex.Message}",
            _ when queueStatus == DefinitionQueueStatus.Paused =>
                $"Azure DevOps refused the run of {pipeline}{at}; the pipeline is paused. {ex.Message}",
            _ => $"Azure DevOps refused the run of {pipeline}{at}. {ex.Message}",
        };
    }

    /// <summary>
    /// Whether Azure DevOps stated a refusal (a 4xx, 429 included), which <see cref="RefusalText"/> puts in words: nothing was
    /// queued, and it is not the sign-in page, whose message says enough.
    /// </summary>
    public static bool IsStatedRefusal(AdoApiException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return !ex.WriteMayHaveArrived && ex.Kind != AdoErrorKind.SignInRequired;
    }

    /// <summary>Why it is not known whether a write was carried out, in words that follow a colon (<see cref="AdoApiException.WriteMayHaveArrived"/>).</summary>
    public static string WhyNotKnown(AdoApiException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return ex.StatusCode is not { } status ? "no answer came back"
            : ex.WriteWasAccepted ? "Azure DevOps accepted it, but its answer could not be read"
            : status == System.Net.HttpStatusCode.RequestTimeout ? "the request timed out"
            : $"Azure DevOps answered with an error of its own (HTTP {((int)status).ToString(CultureInfo.InvariantCulture)})";
    }

    /// <summary>
    /// The request that queues a run of a pipeline, as every dialog that queues one shows it; <paramref name="missing"/>
    /// stands for the body while a choice is missing.
    /// </summary>
    public static WriteRequest Request(ActiveConnection connection, int pipelineId, RunPipelineParameters? body, string missing)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var path = PipelinesClient.RunsPath(connection.Project, pipelineId);
        return body is null
            ? new WriteRequest("POST", connection.Http.BuildUri(path), missing)
            : WriteRequest.Json(connection.Http, "POST", path, body, AdoJsonContext.Default.RunPipelineParameters);
    }

    /// <summary>What the toast says when it is not known whether the run started: check its runs before sending again.</summary>
    public static string MayHaveStartedText(string pipeline, string why) =>
        $"It is not known whether {pipeline} started a run: {why}. Check the pipeline's runs before running it again; the dialog needs a new dry run first.";

    /// <summary>The pipeline's page in the browser, where its template parameters can be changed: <c>{org}/{project}/_build?definitionId=51</c>.</summary>
    public static Uri PipelinePage(ActiveConnection connection, int pipelineId)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return new Uri($"{connection.ProjectUrl}_build?definitionId={pipelineId.ToString(CultureInfo.InvariantCulture)}");
    }
}
