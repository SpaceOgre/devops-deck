using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>Opens the run's results page in the browser. Sends nothing to Azure DevOps, so it skips the confirmation. Shortcut: O (Enter focuses the detail pane).</summary>
public static class OpenPipelineRunInBrowser
{
    /// <summary>Opens run <paramref name="id"/> (named <paramref name="name"/>) in the browser.</summary>
    public static ActionRequest Create(ActiveConnection connection, int id, string name, IUrlLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        return ActionRequest.OpenInBrowser(name, "the run's results", PipelineRunAddress.Url(connection, id), launcher.OpenAsync);
    }

    public static ActionRequest Create(ActiveConnection connection, PipelineRunSnapshot run, IUrlLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        return ActionRequest.OpenInBrowser(run.Name, "the run's results", PipelineRunAddress.Url(connection, run), launcher.OpenAsync);
    }
}
