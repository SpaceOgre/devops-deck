using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>One of the project's pipelines, as the hide picker and the <c>definitions</c> query know it.</summary>
/// <param name="Id">The definition id.</param>
/// <param name="Name">Its name.</param>
public sealed record PipelineDefinition(int Id, string Name);

/// <summary>The project's pipelines, as stored.</summary>
/// <param name="Pipelines">Each pipeline, by name.</param>
public sealed record PipelineDefinitionList(IReadOnlyList<PipelineDefinition> Pipelines);

/// <summary>
/// The project's pipelines (Definitions - List: id and name only), read only when the Pipelines page needs them: while
/// some pipeline is hidden (the runs call then names the others in <c>definitions</c>) and when the hide picker opens.
/// Kept as a <see cref="DailyList{TStored, TKnown, TKey}"/> (<c>build/definitions/{projectId}</c>): read once a day, and for
/// a run of a pipeline created since at most once an hour. One instance per connection (<see cref="For"/>).
/// </summary>
public sealed class PipelineDefinitions(ActiveConnection connection, ISnapshotStore store, TimeProvider time)
{
    private static readonly ConditionalWeakTable<ActiveConnection, PipelineDefinitions> _shared = [];

    private readonly DailyList<PipelineDefinitionList, IReadOnlyList<PipelineDefinition>, int> _list = new(
        connection,
        store,
        time,
        SourceKey(connection),
        PipelineDefinitionsJsonContext.Default.PipelineDefinitionList,
        () => ReadAsync(connection),
        stored => stored.Pipelines,
        (known, id) => known.Any(d => d.Id == id),
        []);

    /// <summary>The pipelines known now (stored or read), without reading; null before the first.</summary>
    public IReadOnlyList<PipelineDefinition>? Known => _list.Known;

    /// <summary>Why the last read failed, or null: the profile editor's pick list says it under the field.</summary>
    public string? LastFailure => _list.LastFailure;

    /// <summary>The instance of <paramref name="connection"/>, created on first use.</summary>
    public static PipelineDefinitions For(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.GetValue(connection, c => new PipelineDefinitions(c, sync.Store, sync.Time));
    }

    /// <summary>The source key of the project's pipelines in the snapshot store.</summary>
    public static string SourceKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return $"build/definitions/{connection.ProjectId:N}";
    }

    /// <summary>
    /// The project's pipelines: the known ones while fresh and holding every id of <paramref name="needed"/>, else read
    /// again. Empty when they could never be read.
    /// </summary>
    public Task<IReadOnlyList<PipelineDefinition>> GetAsync(IEnumerable<int> needed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(needed);
        return _list.GetAsync(needed.ToHashSet(), cancellationToken);
    }

    private static async Task<PipelineDefinitionList> ReadAsync(ActiveConnection connection)
    {
        var definitions = await connection.Builds.ListDefinitionsAsync(connection.Project);
        return new PipelineDefinitionList(
        [
            .. definitions
                .DistinctBy(d => d.Id)
                .Select(d => new PipelineDefinition(d.Id, string.IsNullOrWhiteSpace(d.Name) ? $"Pipeline {d.Id}" : d.Name))
                .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(d => d.Id),
        ]);
    }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(PipelineDefinitionList))]
internal sealed partial class PipelineDefinitionsJsonContext : JsonSerializerContext;
