using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// Work the user planned and has not sent, kept by a slice while the app runs (the Plan view's draft, a work item's edits). The window asks
/// before the app closes, and Connect asks before a change of project drops it; neither ever sends it.
/// </summary>
public interface IUnsentDraft
{
    /// <summary>What is not sent, in words (<c>4 stories moved, nothing sent yet</c>), or null when there is nothing.</summary>
    string? Unsent { get; }

    /// <summary>What a question calls it, without "your" or "the": <c>plan</c>, <c>work item edits</c>.</summary>
    string Noun { get; }

    /// <summary>The page that shows it; null when it is on no page of its own.</summary>
    string? PageKey { get; }

    /// <summary>The <c>StartAction</c> name that shows it on its page.</summary>
    string? ShowAction { get; }

    /// <summary>The project whose page shows it; null when it is on no page, or of no project alone.</summary>
    Guid? ProjectId => null;

    /// <summary>Whether it belongs to this organisation, project and team.</summary>
    bool BelongsTo(Uri organization, Guid projectId, Guid teamId);

    /// <summary>Whether all of it belongs to one of <paramref name="places"/>, the projects and teams the app works with after a change of connection.</summary>
    bool BelongsToAny(Uri organization, IReadOnlyCollection<(Guid ProjectId, Guid TeamId)> places) =>
        places.Any(p => BelongsTo(organization, p.ProjectId, p.TeamId));

    /// <summary>Whether it is what one person typed, so it goes when another person signs in to the same project.</summary>
    bool IsPersonal => false;

    /// <summary>What of it is of the project, in words, or null: it is lost when the app stops working with that project.</summary>
    string? UnsentIn(Uri organization, Guid projectId) => null;

    /// <summary>Drops what is of one project, without sending anything.</summary>
    void DiscardIn(Uri organization, Guid projectId)
    {
    }

    /// <summary>Drops it, without sending anything.</summary>
    void Discard();

    /// <summary>
    /// What it has planned for a work item of <paramref name="project"/> (<c>moved to Sprint 25</c>), or null when it does not
    /// hold it. Another project can have an item with the same number.
    /// </summary>
    string? PlannedFor(ActiveConnection project, int workItemId);

    /// <summary>Takes one work item of <paramref name="project"/> out of it: it was moved on its own instead.</summary>
    void Remove(ActiveConnection project, int workItemId);
}
