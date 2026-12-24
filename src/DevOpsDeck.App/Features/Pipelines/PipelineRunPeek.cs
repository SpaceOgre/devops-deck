using System.Globalization;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// A pipeline run as the command palette's result row shows it (<see cref="ItemPeek"/>): from my runs when they hold it
/// (no request), else one read by id (<c>GET {project}/_apis/build/builds?buildIds={id}</c>, the tab's own read).
/// </summary>
public static class PipelineRunPeek
{
    /// <summary>Reads the run with build id <paramref name="id"/>; throws <see cref="AdoApiException"/> when it cannot be read.</summary>
    public static async Task<ItemPeek> ReadAsync(FeatureContext context, int id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var connection = context.RequireConnection();
        var snapshot = PipelineRunLists.Peek(connection)?.Find(id)
            ?? ((await connection.Builds.ListRunsByIdAsync(connection.Project, [id], cancellationToken)).FirstOrDefault(r => r.Id == id) is { } run
                ? LoadPipelineRuns.Map(run)
                : throw new AdoApiException(AdoErrorKind.NotFound, $"Azure DevOps returned no run {id}."));
        var row = new PipelineRunRowViewModel(id, connection.ItemProject);
        row.Update(snapshot, context.Services.Time.GetUtcNow());
        return new ItemPeek(
            "Run " + id.ToString(CultureInfo.InvariantCulture),
            row.Name == row.IdText ? row.Title : $"{row.Title} {row.Name}",
            KindIcons.PipelineRun,
            null,
            row.StateText.Length > 0 ? row.StateText : null,
            row.Status,
            PipelineRunAddress.Url(connection, snapshot));
    }
}
