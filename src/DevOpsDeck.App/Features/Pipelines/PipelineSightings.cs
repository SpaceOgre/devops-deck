using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>Tells <see cref="ListSightings"/> about the runs a run list has read.</summary>
internal static class PipelineSightings
{
    public static void Report(ActiveConnection connection, IReadOnlyList<PipelineRunSnapshot> runs, DateTimeOffset? at)
    {
        if (at is not { } fetched)
        {
            return;
        }

        var sightings = ListSightings.For(connection);
        sightings.Report(runs.Select(r => (PipelineRunItemTab.RefOf(r.Id, connection.ItemProject), (object)r)), fetched);
        sightings.ReportRuns(runs
            .Where(r => r.PullRequestId is not null)
            .Select(r => new SeenRun(r.Id, r.PullRequestId!.Value, r.PipelineId, $"{r.State}/{r.Result}", !r.IsActive, r.QueuedAt)), fetched);
    }
}
