using System.Globalization;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>Queuing a YAML pipeline's run, and its dry run (the <c>pipelines</c> area's runs).</summary>
public sealed class PipelinesClient(AdoHttp http)
{
    /// <summary>The name of the pipeline's own repository among a run's repository resources.</summary>
    public const string SelfRepository = "self";

    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>
    /// Queues a run of pipeline <paramref name="pipelineId"/> (Runs - Run Pipeline,
    /// <c>POST {project}/_apis/pipelines/{pipelineId}/runs</c>) with <paramref name="body"/> as
    /// <see cref="RunBody"/> built it: Deploy and Redeploy. Needs the Build (Read &amp; execute) scope. A
    /// parameter or ref Azure DevOps refuses comes back as an <see cref="AdoApiException"/> whose message is safe to show
    /// (Azure DevOps's own message, redacted and cut, after the status), never the raw body. Never sent twice: a 503 with
    /// <c>Retry-After</c> may have queued the run (<see cref="AdoHttp.PostOnceAsync"/>).
    /// </summary>
    public Task<PipelineRun> RunAsync(string project, int pipelineId, RunPipelineParameters body, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return _http.PostOnceAsync(
            RunsPath(project, pipelineId),
            body,
            AdoJsonContext.Default.RunPipelineParameters,
            AdoJsonContext.Default.PipelineRun,
            cancellationToken);
    }

    /// <summary>
    /// The dry run of <paramref name="body"/>: the same request with <c>"previewRun": true</c>, which creates no run and
    /// answers the final YAML (<see cref="PipelineRun.FinalYaml"/>), or fails where the real run would fail to start (a
    /// parameter the YAML does not declare, a value outside its list, a ref that does not exist). Sent before every
    /// Deploy and Redeploy's Confirm is enabled. It creates nothing, so it is retried as a read is.
    /// </summary>
    public Task<PipelineRun> PreviewRunAsync(string project, int pipelineId, RunPipelineParameters body, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return _http.PostAsync(
            RunsPath(project, pipelineId),
            PreviewBody(body),
            AdoJsonContext.Default.RunPipelineParameters,
            AdoJsonContext.Default.PipelineRun,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// The body of a run: the pipeline's own repository at <paramref name="refName"/>
    /// (<c>{ "resources": { "repositories": { "self": { "refName": … } } } }</c>) and <paramref name="templateParameters"/>
    /// as text, in the order given. <paramref name="refName"/> is a full ref: <c>refs/tags/v2.8.0</c> or
    /// <c>refs/heads/main</c>. What the confirm dialog shows, serialized with <see cref="AdoJsonContext"/>.
    /// </summary>
    /// <param name="refName">The full ref to run at.</param>
    /// <param name="templateParameters">The YAML parameters' values, as text, in the order given; null for none.</param>
    /// <param name="variables">Variables set at queue time, by name (only those changed); null or empty for none.</param>
    /// <param name="version">
    /// The commit to run at (40 hex digits), sent beside the ref as <c>version</c>; null leaves it out (the ref's latest). The
    /// field is documented without a word about it; Azure DevOps's own command line sends its <c>--commit-id</c> so.
    /// </param>
    public static RunPipelineParameters RunBody(
        string refName,
        IReadOnlyList<KeyValuePair<string, string>>? templateParameters = null,
        IReadOnlyList<KeyValuePair<string, string>>? variables = null,
        string? version = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refName);
        if (version is not null && !GitClient.IsObjectId(version))
        {
            throw new ArgumentException("A run's commit is named by its 40 hex digit SHA-1.", nameof(version));
        }

        if (!refName.StartsWith("refs/", StringComparison.Ordinal))
        {
            throw new ArgumentException("A run's ref is a full ref name: refs/tags/… or refs/heads/….", nameof(refName));
        }

        Dictionary<string, string>? parameters = null;
        if (templateParameters is { Count: > 0 })
        {
            parameters = new(StringComparer.Ordinal);
            foreach (var (name, value) in templateParameters)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(name);
                if (!parameters.TryAdd(name, value ?? string.Empty))
                {
                    throw new ArgumentException($"The parameter '{name}' is given twice.", nameof(templateParameters));
                }
            }
        }

        Dictionary<string, RunVariable>? values = null;
        if (variables is { Count: > 0 })
        {
            values = new(StringComparer.Ordinal);
            foreach (var (name, value) in variables)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(name);
                if (!values.TryAdd(name, new RunVariable(value ?? string.Empty)))
                {
                    throw new ArgumentException($"The variable '{name}' is given twice.", nameof(variables));
                }
            }
        }

        return new(
            null,
            new RunResourcesParameters(new Dictionary<string, RepositoryResourceParameters>(StringComparer.Ordinal)
            {
                [SelfRepository] = new(refName, version?.ToLowerInvariant()),
            }),
            parameters,
            values);
    }

    /// <summary>
    /// The body of a run queued as the pipeline is: no resources (Azure DevOps runs the pipeline's default branch) and no
    /// template parameters (each takes its default), so it serializes as <c>{}</c>, and its dry run as
    /// <c>{"previewRun":true}</c>. Deploy of an app with its own pipeline (the profile's <c>deployments.appDeploys</c>).
    /// </summary>
    public static RunPipelineParameters PlainRunBody() => new(null, null, null);

    /// <summary><paramref name="body"/> as a dry run: <c>"previewRun": true</c> first, the rest unchanged.</summary>
    public static RunPipelineParameters PreviewBody(RunPipelineParameters body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return body with { PreviewRun = true };
    }

    /// <summary>The path runs of a pipeline are queued at.</summary>
    public static string RunsPath(string project, int pipelineId)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pipelineId, 1);
        return $"{AdoPath.Segment(project)}/_apis/pipelines/{pipelineId.ToString(CultureInfo.InvariantCulture)}/runs";
    }
}
