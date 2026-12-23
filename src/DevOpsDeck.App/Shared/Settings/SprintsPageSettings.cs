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
public sealed record SprintsPageSettings(SprintsScope Scope = SprintsScope.Everyone, SprintsPageView View = SprintsPageView.Sprints)
{
    public static SprintsPageSettings Default { get; } = new();
}
