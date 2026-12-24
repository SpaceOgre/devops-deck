namespace DevOpsDeck.App.Shared.Panes;

/// <summary>
/// A pane's content (a page's selection, a side pane tab's) with something of its own that F5 reads again: what it read on
/// demand for its item (<see cref="Lists.SelectionLoad"/>: a pull request's threads, commits and files, a work item's
/// texts and discussion, a version's contents) and a pipeline run's open job. The window asks the page's selection right
/// after refreshing the page, and a side pane tab's once the tab's own read is in. The rule is the same for every pane:
/// read again what was read or failed for the item and is shown or kept (never a tab not yet opened), unless that load
/// already started since F5 was pressed (<paramref name="since"/>): whichever path starts it first (this, or a list's
/// refresh that reloads the selected row's data), the other does not, so each thing is read once per F5. What is shown
/// stays until the new answer replaces it.
/// </summary>
public interface IPaneRefresh
{
    /// <summary>
    /// Reads its own part again and returns true, or returns false and does nothing (nothing selected or read).
    /// </summary>
    /// <param name="since">
    /// <see cref="Lists.SelectionLoad.Mark"/> taken as F5 was pressed: a load started after it is not started again.
    /// </param>
    bool RefreshInPane(long since);

    /// <summary>Refreshes the pane directly, without a list refresh to supply its data.</summary>
    bool RefreshFocused(long since) => RefreshInPane(since);

    /// <summary>
    /// Reads at once what the pane reads only after the selection has rested, and completes when it is in (a screenshot
    /// waits for it).
    /// </summary>
    Task WhenReadAsync() => Task.CompletedTask;
}
