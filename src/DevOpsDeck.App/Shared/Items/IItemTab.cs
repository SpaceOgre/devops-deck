using System.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>
/// One item shown beside the selection (a side pane tab): what its tab shows (name, label, icon, state), whether it
/// is loading or failed, and its content, the owning slice's own detail view model fed with this one item, so the
/// slice's detail view shows it. A slice makes one through its <c>ItemKindDefinition</c>; whoever holds the tab owns it
/// and disposes it. Holds no Avalonia types. Nothing in a tab polls: it reads when shown (<see cref="OnShown"/>) and when
/// refreshed.
/// </summary>
public interface IItemTab : INotifyPropertyChanged, IDisposable
{
    /// <summary>
    /// The item, with the kind's own spelling of the id (the tab set finds an open tab by it). It may change when the item is
    /// first read: the side pane then closes another tab of the same item.
    /// </summary>
    ItemRef Ref { get; }

    /// <summary>The project the item is read from; null for what is of none (the app's own help).</summary>
    ActiveConnection? Connection => null;

    /// <summary>The item as the slice names it everywhere (<c>Task 4102</c>, <c>!4821</c>); a placeholder until loaded.</summary>
    string Name { get; }

    /// <summary>The short form for a narrow tab: the id as people write it (<c>4102</c>, <c>!4821</c>, <c>9117</c>).</summary>
    string ShortLabel { get; }

    /// <summary>The item's title; null until it is loaded.</summary>
    string? Title { get; }

    /// <summary>The kind's icon in <c>Icons.axaml</c> (<c>Icon.Task</c>); the kind's general icon until the type is known.</summary>
    string IconKey { get; }

    /// <summary>The icon's colour from data (a work item type's), or null for the neutral icon.</summary>
    HexColour? IconColour { get; }

    /// <summary>The item's state as a status colour (checks, run result, work item state category).</summary>
    StatusKind Status { get; }

    /// <summary>The item is being read.</summary>
    bool IsLoading { get; }

    /// <summary>Why the last read failed (<c>Could not load !4821: …</c>, a safe message), or null.</summary>
    string? ErrorText { get; }

    /// <summary>What kind of failure <see cref="ErrorText"/> tells of; null without one, and for the app's own items.</summary>
    AdoErrorKind? FailureKind => null;

    /// <summary>When the item was last read; null before its first answer.</summary>
    DateTimeOffset? LoadedAt { get; }

    /// <summary>
    /// The slice's detail view model with this item selected (<c>PullRequestDetailViewModel</c>,
    /// <c>WorkItemDetailViewModel</c>, <c>PipelineRunDetailViewModel</c>, <c>ApprovalDetailViewModel</c>); its view is the
    /// one the list's detail pane uses. It has no selection until the first answer.
    /// </summary>
    object Content { get; }

    /// <summary>The read started last; completes when it ended in any way (tests and screenshots wait for it).</summary>
    Task Loaded { get; }

    /// <summary>Completes once the read started last and what the content loads for it (threads, a timeline) are in.</summary>
    Task WhenIdleAsync();

    /// <summary>
    /// The tab is shown: reads the item the first time, after a failure, and when the last answer is older than
    /// <see cref="ItemTabs.StaleAfter"/>; else nothing.
    /// </summary>
    void OnShown();

    /// <summary>
    /// The tab is no longer shown: another tab was shown, or the side pane was hidden or left the window (a page without
    /// it). Content that follows something live (a running job) stops until <see cref="OnShown"/>.
    /// </summary>
    void OnHidden()
    {
    }

    /// <summary>Reads the item again now (after an action on it): a list's row when one holds it, else by id.</summary>
    void Refresh();

    /// <summary>
    /// F5: reads the item from Azure DevOps again, never a row a list read earlier. When a list the page shows holds the
    /// item, the tab joins that list's refresh (the page's F5 asks for the same one, so it is read once) and shows its new
    /// row; otherwise it reads the item by id.
    /// </summary>
    void Reload() => Refresh();

    /// <summary>Reads just this tab's item directly, without refreshing the page's lists.</summary>
    void ReloadItem() => Refresh();

    /// <summary>
    /// The content's openable links now (what j/k walk and Enter opens while the side pane has the focus: a pull request's
    /// linked work items on its Overview), or null when it has none.
    /// </summary>
    IPaneLinks? Links { get; }

    /// <summary>
    /// Starts a named action of the kind on this item (the names the slice's keyboard map and palette use: <c>approve</c>,
    /// <c>next-state</c>, <c>tab:files</c>, <c>copy-id</c>), through the content's own actions; false when unknown or it
    /// does not apply (nothing loaded yet).
    /// </summary>
    bool StartAction(string name);

    /// <summary>
    /// The kind's keys the footer names while the side pane has the focus and this tab is shown (a run's <c>R</c>, and
    /// <c>F steps / log</c> while its job log is open), as the page footers name them for the selection; none by default.
    /// The tab raises a change of this property when they change.
    /// </summary>
    IReadOnlyList<FooterKey> FooterKeys => [];

    /// <summary>What Esc does first in this tab (<c>stages</c> while a run's job log is open), or null: back to the page.</summary>
    string? EscHint => null;

    /// <summary>Whether j/k walk links in this tab, so the footer names them (a help topic has none); true by default.</summary>
    bool HasLinkKeys => true;

    /// <summary>Whether there is a page O opens, so the footer names the key (the licences have none); true by default.</summary>
    bool HasBrowserPage => true;
}
