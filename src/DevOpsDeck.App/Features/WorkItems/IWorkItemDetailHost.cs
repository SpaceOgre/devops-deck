using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// What <see cref="WorkItemDetailViewModel"/> needs from whatever holds its rows: the shared lists
/// (<see cref="WorkItemLists"/>, for a page's selection) or one work item's tab (<see cref="WorkItemItemTab"/>).
/// </summary>
public interface IWorkItemDetailHost
{
    /// <summary>The connection the rows were read with.</summary>
    ActiveConnection Connection { get; }

    /// <summary>Reads the rows again after an action changed one.</summary>
    void RefreshNow();

    /// <summary>
    /// Awaited before a story is moved to another sprint, so a change the host still holds (a place in the backlog not yet
    /// sent) goes first. Nothing by default.
    /// </summary>
    Task BeforeMoveAsync() => Task.CompletedTask;

    /// <summary>
    /// Opens the items the pane links to beside the selection (the window's navigator, through the page that built the
    /// pane, or the tab's); null: the links open in the browser (a pane built alone, as some tests do).
    /// </summary>
    IItemOpener? Opener => null;

    /// <summary>
    /// The team's iterations the rows were read with (Move to sprint's targets); empty when the host does not know them
    /// (then the action has no target and says so).
    /// </summary>
    IReadOnlyList<Sprints.Sprint> TeamSprints => [];

    /// <summary>When the rows were last read, and whether the latest read failed (the pane's time stands out then).</summary>
    (DateTimeOffset? At, bool Failed) LastRead => (null, false);

    /// <summary>
    /// Told after a move which items are now where, at which revision, so the list can show it before a read that started
    /// after the move confirms it (and a second move tests the revision the answer gave). Nothing by default.
    /// </summary>
    void Moved(IReadOnlyList<MovedItem> items)
    {
    }
}

/// <summary>
/// A host (the shared lists) with the page's <see cref="IItemOpener"/>: what a panel gives its detail view model, so the
/// pane's links open beside on that page while the lists stay one per connection.
/// </summary>
/// <param name="lists">The lists the rows come from.</param>
/// <param name="opener">The page's opener (the window's navigator); null: links open in the browser.</param>
public sealed class WorkItemDetailHostWithOpener(IWorkItemDetailHost lists, IItemOpener? opener) : IWorkItemDetailHost
{
    public ActiveConnection Connection => lists.Connection;

    public IItemOpener? Opener => opener;

    public IReadOnlyList<Sprints.Sprint> TeamSprints => lists.TeamSprints;

    public (DateTimeOffset? At, bool Failed) LastRead => lists.LastRead;

    public void RefreshNow() => lists.RefreshNow();

    public void Moved(IReadOnlyList<MovedItem> items) => lists.Moved(items);
}

/// <summary>An item a move sent, as Azure DevOps answered: now in <paramref name="IterationPath"/> at revision <paramref name="Rev"/>.</summary>
public sealed record MovedItem(int Id, string IterationPath, int Rev);
