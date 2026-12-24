namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// An action on a project the app has stopped working with (<see cref="ActionRequest.Connection"/>): it sends nothing any
/// more, and what was typed for it is not lost.
/// </summary>
internal static class RemovedProject
{
    /// <summary>Why nothing of <paramref name="action"/> may be sent; null while its project is one the app works with.</summary>
    public static string? Of(ActionRequest? action) =>
        action?.Connection is { IsRemoved: true } gone ? $"{gone.Project} is no longer one of the projects the app works with." : null;

    /// <summary>What a dialog left open for its text says.</summary>
    public static string? Warning(ActionRequest? action) => Of(action) is { } why ? why + " Nothing can be sent: copy your text first." : null;

    /// <summary>
    /// A project was removed. A dialog of an action on it closes, its text saved as a draft where it can be; one whose text
    /// cannot be saved stays open with it, to copy.
    /// </summary>
    public static void Leave(ActionPipeline actions)
    {
        if (Of(actions.Pending) is not { } why)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(actions.Comment))
        {
            actions.Cancel();
            actions.ReportFailure(why + " Nothing was sent.");
        }
        else if (!actions.Drafting.TrySave())
        {
            actions.WarningChanged();
        }
    }
}
