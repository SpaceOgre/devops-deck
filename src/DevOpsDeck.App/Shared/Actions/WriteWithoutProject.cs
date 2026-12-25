namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// A write to Azure DevOps that does not say which project it is for (<see cref="ActionRequest.Connection"/>) while the app
/// works with several: sending it would be a guess, so it is refused. It is a fault of the app, never the user's.
/// </summary>
internal static class WriteWithoutProject
{
    /// <summary>What the notice says.</summary>
    public const string Message = "Nothing was sent: the app does not know which project this is for.";

    /// <summary>Refuses <paramref name="action"/> and says so when it is such a write.</summary>
    public static bool IsRefused(ActionPipeline actions, ActionRequest action)
    {
        if (action is not { IsWrite: true, Connection: null } || !actions.HasSeveralProjects())
        {
            return false;
        }

        actions.ReportFailure(Message);
        (action.Form as IDisposable)?.Dispose();
        return true;
    }
}
