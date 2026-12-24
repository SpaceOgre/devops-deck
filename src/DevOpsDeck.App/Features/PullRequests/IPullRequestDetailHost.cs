using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// What <see cref="PullRequestDetailViewModel"/> needs from whatever holds its rows: the shared lists
/// (<see cref="PullRequestLists"/>, for a page's selection) or one pull request's tab (<see cref="PullRequestItemTab"/>).
/// </summary>
public interface IPullRequestDetailHost
{
    /// <summary>The connection the rows were read with.</summary>
    ActiveConnection Connection { get; }

    /// <summary>The time rows are aged against.</summary>
    DateTimeOffset Now { get; }

    /// <summary>The pull request <paramref name="id"/> when a list holds it (a mention then costs no request), else null.</summary>
    PullRequestSnapshot? Find(int id);

    /// <summary>Reads <paramref name="row"/> again after an action changed it.</summary>
    void RefreshFor(PullRequestRowViewModel row);

    /// <summary>
    /// <paramref name="row"/>'s pull request left the abandoned ones (reactivated here, or found no longer abandoned):
    /// reads it, the active lists and the abandoned ones again.
    /// </summary>
    void Reactivated(PullRequestRowViewModel row) => RefreshFor(row);

    /// <summary>When what holds <paramref name="row"/> was last read, and whether its latest read failed: the pane says when it shows something older.</summary>
    (DateTimeOffset? At, bool Failed) LastRead(PullRequestRowViewModel row);

    /// <summary><paramref name="pane"/> shows the pull request <paramref name="id"/> now (null: none), so its list reads all of it.</summary>
    void Shows(object pane, int? id)
    {
    }

    /// <summary>
    /// Opens the items the pane links to beside the selection (the window's navigator, through the page that built the
    /// pane, or the tab's); null: the links open in the browser (a pane built alone, as some tests do).
    /// </summary>
    IItemOpener? Opener => null;
}

/// <summary>
/// A host (the shared lists) with the page's <see cref="IItemOpener"/>: what a panel gives its detail view model, so the
/// pane's links open beside on that page while the lists stay one per connection.
/// </summary>
/// <param name="lists">The lists the rows come from.</param>
/// <param name="opener">The page's opener (the window's navigator); null: links open in the browser.</param>
public sealed class PullRequestDetailHostWithOpener(IPullRequestDetailHost lists, IItemOpener? opener) : IPullRequestDetailHost
{
    public ActiveConnection Connection => lists.Connection;

    public DateTimeOffset Now => lists.Now;

    public IItemOpener? Opener => opener;

    public PullRequestSnapshot? Find(int id) => lists.Find(id);

    public (DateTimeOffset? At, bool Failed) LastRead(PullRequestRowViewModel row) => lists.LastRead(row);

    public void RefreshFor(PullRequestRowViewModel row) => lists.RefreshFor(row);

    public void Reactivated(PullRequestRowViewModel row) => lists.Reactivated(row);

    public void Shows(object pane, int? id) => lists.Shows(pane, id);
}
