using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// What <see cref="PipelineRunDetailViewModel"/> and <see cref="ApprovalDetailViewModel"/> need from whatever holds their
/// rows: the shared lists (<see cref="PipelineRunLists"/>, <see cref="ApprovalLists"/>, for a page's selection) or one
/// item's tab (<see cref="PipelineRunItemTab"/>, <see cref="ApprovalItemTab"/>).
/// </summary>
public interface IPipelineDetailHost
{
    /// <summary>The connection the rows were read with.</summary>
    ActiveConnection Connection { get; }

    /// <summary>The time rows are aged against.</summary>
    DateTimeOffset Now { get; }

    /// <summary>Reads the rows again after an action changed one.</summary>
    void RefreshNow();

    /// <summary>
    /// Opens the items the pane links to beside the selection (the window's navigator, through the page that built the
    /// pane, or the tab's); null: the links open in the browser (a pane built alone, as some tests do).
    /// </summary>
    IItemOpener? Opener => null;

    /// <summary>When the list that holds the rows was last read, and whether its latest read failed; not known: neither.</summary>
    (DateTimeOffset? At, bool Failed) LastRead => (null, false);
}

/// <summary>
/// A host (the shared lists) with the page's <see cref="IItemOpener"/>: what a panel gives its detail view model, so the
/// pane's links open beside on that page while the lists stay one per connection.
/// </summary>
/// <param name="lists">The lists the rows come from.</param>
/// <param name="opener">The page's opener (the window's navigator); null: links open in the browser.</param>
public sealed class PipelineDetailHostWithOpener(IPipelineDetailHost lists, IItemOpener? opener) : IPipelineDetailHost
{
    public ActiveConnection Connection => lists.Connection;

    public DateTimeOffset Now => lists.Now;

    public IItemOpener? Opener => opener;

    public (DateTimeOffset? At, bool Failed) LastRead => lists.LastRead;

    public void RefreshNow() => lists.RefreshNow();
}
