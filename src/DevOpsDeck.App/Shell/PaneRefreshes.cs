using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The panes that read again once what F5 asked for first is in. The window's <c>WhenIdleAsync</c> waits for them, or it
/// would answer before a pane has started its reads.
/// </summary>
internal sealed class PaneRefreshes
{
    /// <summary>The refreshes still waiting.</summary>
    public Task Waiting { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Has <paramref name="pane"/> read again after <paramref name="first"/> (a read that failed or stopped counts as in),
    /// if it is still the pane F5 was pressed for (<paramref name="stillFor"/>).
    /// </summary>
    public void Later(Task first, IPaneRefresh pane, long since, Func<bool> stillFor)
    {
        var refresh = AfterAsync(first, pane, since, stillFor);
        Waiting = Waiting.IsCompleted ? refresh : Task.WhenAll(Waiting, refresh);
    }

    private static async Task AfterAsync(Task first, IPaneRefresh pane, long since, Func<bool> stillFor)
    {
        try
        {
            await first;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A read that failed shows its own error; the pane still reads what it read.
        }

        if (stillFor())
        {
            pane.RefreshInPane(since);
        }
    }
}
