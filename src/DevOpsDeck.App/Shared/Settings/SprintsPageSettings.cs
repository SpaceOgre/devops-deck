namespace DevOpsDeck.App.Shared.Settings;

/// <summary>Which list the Sprints page shows.</summary>
public enum SprintsPageView
{
    /// <summary>The team's work in the relevant sprints (the default).</summary>
    Sprints,

    /// <summary>The team's backlog: the stories in no sprint, and the current and coming sprints' stories, in backlog order.</summary>
    Backlog,

    /// <summary>Two sides to move stories between, sent after one review.</summary>
    Plan,
}

/// <summary>
/// What the Sprints page remembers per user in <c>settings.json</c> as <c>sprints</c> (never in a profile): the scope
/// and the view shown last. Its filters are not kept. An older file without it reads as <see cref="Default"/>: Everyone,
/// the Sprints view.
/// </summary>
/// <param name="Scope">Everyone or Mine.</param>
/// <param name="View">The Sprints, Backlog or Plan view; a value the app does not offer opens the Sprints view.</param>
/// <param name="Levels">The Backlog view's level, per team (<see cref="ChosenBacklogLevel"/>); null or absent: the requirement level.</param>
public sealed record SprintsPageSettings(
    SprintsScope Scope = SprintsScope.Everyone,
    SprintsPageView View = SprintsPageView.Sprints,
    IReadOnlyList<ChosenBacklogLevel>? Levels = null)
{
    public static SprintsPageSettings Default { get; } = new();

    /// <summary>The level chosen for <paramref name="team"/> (<see cref="ChosenBacklogLevel.KeyOf"/>), or null: the requirement level.</summary>
    public string? LevelOf(string team) => Valid().FirstOrDefault(l => string.Equals(l.Team, team, StringComparison.OrdinalIgnoreCase))?.Level;

    /// <summary>These settings with <paramref name="level"/> chosen for <paramref name="team"/>; null: the requirement level (its entry goes).</summary>
    public SprintsPageSettings WithLevel(string team, string? level)
    {
        ArgumentNullException.ThrowIfNull(team);
        var others = Valid().Where(l => !string.Equals(l.Team, team, StringComparison.OrdinalIgnoreCase));
        var all = level is null ? others.ToList() : [.. others, new ChosenBacklogLevel(team, level)];
        return this with { Levels = all.Count == 0 ? null : all };
    }

    // The file may say anything: an entry without its team or level is ignored.
    private IEnumerable<ChosenBacklogLevel> Valid() =>
        (Levels ?? []).Where(l => l is not null && !string.IsNullOrWhiteSpace(l.Team) && !string.IsNullOrWhiteSpace(l.Level));
}

/// <summary>The portfolio level the Backlog view shows for one team of an organisation.</summary>
/// <param name="Team">The team (<see cref="KeyOf"/>).</param>
/// <param name="Level">The level's id in the team's backlog configuration (its category), never its name.</param>
public sealed record ChosenBacklogLevel(string Team, string Level)
{
    /// <summary>The key of a team: its project's (<see cref="HiddenPipelines.KeyOf"/>) and its id.</summary>
    public static string KeyOf(string organisation, Guid projectId, Guid teamId) => $"{HiddenPipelines.KeyOf(organisation, projectId)}|{teamId:N}";
}
