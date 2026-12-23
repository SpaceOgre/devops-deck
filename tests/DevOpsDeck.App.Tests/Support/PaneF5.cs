using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>
/// F5 on a page with a selection, in the order <c>MainWindowViewModel.Refresh</c> does it: the mark, the page's refresh,
/// the pane's own once the lists that refresh asked for are in; then <c>settled</c>.
/// </summary>
internal static class PaneF5
{
    /// <param name="meanwhile">Done right after the press, before the lists are in (a j/k, say).</param>
    public static async Task<bool> RunAsync(SyncEngine sync, Action pageRefresh, object pane, Func<Task> settled, Action? meanwhile = null)
    {
        var since = SelectionLoad.Mark();
        var lists = sync.RefreshedAsync(pageRefresh);
        meanwhile?.Invoke();
        await lists;
        var refreshed = ((IPaneRefresh)pane).RefreshInPane(since);
        await settled();
        return refreshed;
    }
}
