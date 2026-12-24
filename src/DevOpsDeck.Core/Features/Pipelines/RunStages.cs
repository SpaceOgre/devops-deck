using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>The stages of a list's runs: kept from an earlier read where they cannot have changed, else read.</summary>
internal static class RunStages
{
    /// <summary>
    /// <paramref name="runs"/> with their stages. A finished run that <paramref name="earlier"/> holds with all its stages,
    /// finished at the same time, keeps those; any other that <paramref name="shouldRead"/> accepts has its timeline read
    /// through <paramref name="gate"/> (<see cref="LoadPipelineRuns.StagesAsync"/>).
    /// </summary>
    public static async Task<IReadOnlyList<PipelineRunSnapshot>> ReadAsync(
        ActiveConnection connection,
        IEnumerable<PipelineRunSnapshot> runs,
        IEnumerable<PipelineRunSnapshot> earlier,
        Func<PipelineRunSnapshot, bool> shouldRead,
        RequestGate gate,
        CancellationToken cancellationToken)
    {
        var kept = earlier
            .Where(r => !r.IsActive && r.HasCompleteStages)
            .DistinctBy(r => (r.Id, r.FinishedAt))
            .ToDictionary(r => (r.Id, r.FinishedAt));
        return await Task.WhenAll(runs.Select(async run =>
        {
            if (!run.IsActive && kept.TryGetValue((run.Id, run.FinishedAt), out var before))
            {
                return run with { Stages = before.Stages };
            }

            if (!shouldRead(run))
            {
                return run;
            }

            try
            {
                return run with { Stages = await gate.RunAsync(ct => LoadPipelineRuns.StagesAsync(connection, run.Id, ct), cancellationToken) };
            }
            catch (AdoApiException)
            {
                // The row shows without its stages; selecting it reads the timeline again and shows the error.
                return run;
            }
        }));
    }
}
