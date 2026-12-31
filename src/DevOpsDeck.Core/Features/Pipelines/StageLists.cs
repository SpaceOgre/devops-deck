using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// What runs' YAML says about their stages, read once per run and kept for the connection: names and dependencies only,
/// in memory, never the text. A run's YAML never changes.
/// </summary>
public sealed class StageLists
{
    /// <summary>How many runs are remembered.</summary>
    public const int Most = 200;

    private static readonly ConditionalWeakTable<ActiveConnection, StageLists> _shared = [];

    private readonly Dictionary<(string Project, int Run), DeclaredStages?> _known = [];
    private readonly Queue<(string Project, int Run)> _oldest = new();
    private readonly ActiveConnection _connection;

    private StageLists(ActiveConnection connection) => _connection = connection;

    public static StageLists For(ActiveConnection connection) => _shared.GetValue(connection, c => new StageLists(c));

    /// <summary>Whether the run was read already; <paramref name="stages"/> is null when it gave none.</summary>
    public bool IsKnown(int runId, out DeclaredStages? stages)
    {
        lock (_known)
        {
            return _known.TryGetValue((_connection.Project, runId), out stages);
        }
    }

    /// <summary>
    /// The run's stages (1 request, none when known), or null. A failure says nothing: it is asked again with the run's
    /// next refresh, except that a run that may not be read, or a finished one without the log, is not asked twice.
    /// </summary>
    public async Task<DeclaredStages?> ReadAsync(int runId, bool isFinished, CancellationToken cancellationToken)
    {
        if (IsKnown(runId, out var known))
        {
            return known;
        }

        try
        {
            var lines = await _connection.Builds.GetRunYamlAsync(_connection.Project, runId, cancellationToken);

            // An empty log is one that is not written yet.
            if (lines is { Count: 0 })
            {
                return null;
            }

            // Up to 2 MB of lines: read off the caller's thread, which is the UI's.
            var stages = lines is not null && await Task.Run(() => StageYamlReader.Read(lines), cancellationToken) is { Value: DeclaredStages declared } ? declared : null;
            Keep(runId, stages);
            return stages;
        }
        catch (AdoApiException e)
        {
            // The right to read it does not come back during a run; a log that is not there yet can.
            if (e.Kind == AdoErrorKind.Forbidden || isFinished && e.Kind == AdoErrorKind.NotFound)
            {
                Keep(runId, null);
            }

            return null;
        }
    }

    private void Keep(int runId, DeclaredStages? stages)
    {
        lock (_known)
        {
            var key = (_connection.Project, runId);
            if (!_known.ContainsKey(key))
            {
                _oldest.Enqueue(key);
                if (_oldest.Count > Most)
                {
                    _known.Remove(_oldest.Dequeue());
                }
            }

            _known[key] = stages;
        }
    }
}
