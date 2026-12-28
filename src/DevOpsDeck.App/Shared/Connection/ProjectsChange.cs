namespace DevOpsDeck.App.Shared.Connection;

/// <summary>What changed about the projects the app works with (<see cref="ConnectionService.ProjectsChanged"/>). The connections of the projects it does not name are the same objects as before.</summary>
public closed record ProjectsChange
{
    /// <summary>A project was added beside the others.</summary>
    /// <param name="Project">Its connection.</param>
    public sealed record Added(ActiveConnection Project) : ProjectsChange;

    /// <summary>A project was removed.</summary>
    /// <param name="Project">Its connection, which is no longer used.</param>
    public sealed record Removed(ActiveConnection Project) : ProjectsChange;

    /// <summary>A project shows more or less than before, on the same connection.</summary>
    /// <param name="Project">Its connection.</param>
    public sealed record FollowChanged(ActiveConnection Project) : ProjectsChange;

    /// <summary>A project beside the first got another team profile, and with it another connection object: what was made with the one before is made again.</summary>
    /// <param name="Before">The connection until now.</param>
    /// <param name="Now">The one in its place.</param>
    public sealed record Replaced(ActiveConnection Before, ActiveConnection Now) : ProjectsChange;
}
