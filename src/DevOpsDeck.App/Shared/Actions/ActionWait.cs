namespace DevOpsDeck.App.Shared.Actions;

/// <summary>Waiting for the actions, for what must not cut one short.</summary>
internal static class ActionWait
{
    /// <summary>
    /// Ends when no dialog is open and nothing is being sent. It waits for the whole run: between the confirmation and the
    /// sending the pipeline is not busy for a moment.
    /// </summary>
    public static async Task WhenFreeAsync(this ActionPipeline actions)
    {
        while (!actions.LastRun.IsCompleted)
        {
            await ((Task)actions.LastRun).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }
    }
}
