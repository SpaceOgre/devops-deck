using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>Whether a pipeline's runs can be queued (Definitions - List's <c>queueStatus</c>).</summary>
public enum PipelineQueueState
{
    /// <summary>Not said, or a value the app does not know.</summary>
    Unknown,

    Enabled,

    /// <summary>Runs are queued but do not start until the pipeline is resumed.</summary>
    Paused,

    /// <summary>No run can be queued.</summary>
    Disabled,
}

/// <summary>One of the project's pipelines with its latest runs: a row of the Pipelines view.</summary>
/// <param name="Id">The pipeline (definition) id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Folder">Its folder without the leading backslash: <c>Services</c>, <c>Deploy\Prod</c>; empty for the root.</param>
/// <param name="QueueState">Whether runs can be queued.</param>
/// <param name="Latest">Its latest run (queued, running or completed), without stages; null when it has none.</param>
/// <param name="LatestCompleted">Its latest completed run, without stages; null when it has none.</param>
public sealed record PipelineSummary(
    int Id,
    string Name,
    string Folder,
    PipelineQueueState QueueState,
    PipelineRunSnapshot? Latest,
    PipelineRunSnapshot? LatestCompleted);

/// <summary>The project's pipelines, as stored: by folder, then name.</summary>
/// <param name="Pipelines">Each pipeline once, at most <see cref="LoadPipelineSummaries.MaxPipelines"/>.</param>
/// <param name="Truncated">Whether the project has more pipelines than were kept (the view says "showing the first 5,000").</param>
public sealed record PipelineSummaryList(IReadOnlyList<PipelineSummary> Pipelines, bool Truncated = false);

/// <summary>
/// Reads the project's pipelines with their latest runs: one Definitions - List with <c>includeLatestBuilds=true</c> per
/// refresh (one call per page of a thousand pipelines, never a call per pipeline).
/// </summary>
public static class LoadPipelineSummaries
{
    /// <summary>The source key in the snapshot store: <c>build/definitions/latest/{projectId}</c>.</summary>
    public static string SourceKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return $"build/definitions/latest/{connection.ProjectId:N}";
    }

    /// <summary>How many pipelines the view keeps: one more is asked for, to know that there are more.</summary>
    public const int MaxPipelines = 5000;

    public static async Task<PipelineSummaryList> RunAsync(ActiveConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var definitions = await connection.Builds.ListDefinitionsWithLatestRunsAsync(connection.Project, MaxPipelines + 1, cancellationToken);
        return Map(definitions);
    }

    /// <summary>
    /// The answer as the page keeps it: each pipeline once, at most <paramref name="max"/> (the first in Azure DevOps's
    /// order, by name), by folder (root first; folders compared ignoring case, as Azure DevOps does), then name.
    /// </summary>
    public static PipelineSummaryList Map(IReadOnlyList<BuildDefinitionSummary> definitions, int max = MaxPipelines)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var distinct = definitions.Where(d => d.Id > 0).DistinctBy(d => d.Id).ToList();
        return new PipelineSummaryList(
        [
            .. distinct
                .Take(max)
                .Select(Map)
                .OrderBy(p => p.Folder.Length == 0 ? 0 : 1)
                .ThenBy(p => p.Folder, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(p => p.Id),
        ],
        distinct.Count > max);
    }

    private static PipelineSummary Map(BuildDefinitionSummary definition)
    {
        var name = string.IsNullOrWhiteSpace(definition.Name) ? $"Pipeline {definition.Id}" : definition.Name;
        return new PipelineSummary(
            definition.Id,
            name,
            FolderOf(definition.Path),
            definition.QueueStatus switch
            {
                DefinitionQueueStatus.Enabled => PipelineQueueState.Enabled,
                DefinitionQueueStatus.Paused => PipelineQueueState.Paused,
                DefinitionQueueStatus.Disabled => PipelineQueueState.Disabled,
                _ => PipelineQueueState.Unknown,
            },
            Run(definition.LatestBuild, definition.Id, name),
            Run(definition.LatestCompletedBuild, definition.Id, name));
    }

    // A latest run as a run snapshot; the answer may leave out its definition, so it is named after the pipeline.
    private static PipelineRunSnapshot? Run(Build? build, int id, string name) =>
        build is null || build.Id < 1
            ? null
            : LoadPipelineRuns.Map(build with { Definition = new DefinitionReference(id, name, null) });

    /// <summary>A pipeline's folder as shown: <c>\Services</c> is <c>Services</c>, <c>\</c> or none is the root (empty).</summary>
    public static string FolderOf(string? path) => (path ?? string.Empty).Trim().Trim('\\');
}

// Enums as names, as in every cache context.
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(PipelineSummaryList))]
internal sealed partial class PipelineSummaryJsonContext : JsonSerializerContext;
