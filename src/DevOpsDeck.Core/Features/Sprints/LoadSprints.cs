using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// Reads the team's iterations (all of them, never <c>$timeframe=current</c>) into the slice's <see cref="Sprint"/>
/// shape. Part of the public contract: the work items query starts with it.
/// </summary>
public static class LoadSprints
{
    public static async Task<IReadOnlyList<Sprint>> RunAsync(ActiveConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var iterations = await connection.Work.ListTeamIterationsAsync(connection.Project, connection.Team, cancellationToken);
        return [.. iterations.Select(i => new Sprint(i.Id, i.Name, i.Path ?? i.Name, i.Attributes?.StartDate, i.Attributes?.FinishDate))];
    }

    /// <summary>How many days a sprint stays releasing for this connection: the profile's <c>release.releasingDays</c>, else 3.</summary>
    public static int ReleasingDays(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Profile.Release?.ReleasingDays is { } days and >= 0 ? days : SprintPhaseRules.DefaultReleasingDays;
    }
}
