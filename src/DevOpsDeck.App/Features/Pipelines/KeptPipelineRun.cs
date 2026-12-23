using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>Reads a list's kept pipeline run (<c>RowSelection.Kept</c>) by id, for home and the Pipelines page.</summary>
internal static class KeptPipelineRun
{
    /// <summary>Whether the run as read has ended.</summary>
    public static bool IsFinal(PipelineRunRowViewModel row) => row.Snapshot is { IsActive: false };

    /// <summary>
    /// One request. What it returns shows the run and says how it ended, or null while it runs: the stages shown stay until
    /// then, and once it has ended the pane reads them again.
    /// </summary>
    public static async Task<Func<string?>> ReadAsync(
        ActiveConnection connection, PipelineRunRowViewModel row, Func<DateTimeOffset> now, CancellationToken cancellationToken)
    {
        var runs = await connection.Builds.ListRunsByIdAsync(connection.Project, [row.Id], cancellationToken);
        return () =>
        {
            if (runs.FirstOrDefault(r => r.Id == row.Id) is not { } read)
            {
                return null;
            }

            var run = LoadPipelineRuns.Map(read);
            row.Update(run.IsActive ? run with { Stages = row.Snapshot?.Stages } : run, now(), now());
            row.RecordFetch(now());
            return run.IsActive ? null : PipelineRunRules.StateText(run);
        };
    }
}
