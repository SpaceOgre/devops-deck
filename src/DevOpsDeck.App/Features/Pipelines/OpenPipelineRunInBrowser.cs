using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>Opens the run's results page in the browser. Sends nothing to Azure DevOps, so it skips the confirmation. Shortcut: O (Enter focuses the detail pane).</summary>
public static class OpenPipelineRunInBrowser
{
    /// <summary>
    /// The run's results page: the link Azure DevOps gives (<c>_links.web.href</c>), else
    /// <c>{organisation}/{project}/_build/results?buildId={id}</c>.
    /// </summary>
    public static Uri Url(ActiveConnection connection, PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return Url(connection, run.WebUrl, run.Id);
    }

    /// <summary>The same for a run of which only the link Azure DevOps gave and the id are kept (a deployment's).</summary>
    public static Uri Url(ActiveConnection connection, string? webUrl, int id)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return Uri.TryCreate(webUrl, UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps ? link : Url(connection, id);
    }

    /// <summary>Run <paramref name="id"/>'s results page, for a run known by id only (an approval's newer run).</summary>
    public static Uri Url(ActiveConnection connection, int id)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return new Uri($"{connection.ProjectUrl}_build/results?buildId={id.ToString(CultureInfo.InvariantCulture)}");
    }

    /// <summary>Opens run <paramref name="id"/> (named <paramref name="name"/>) in the browser.</summary>
    public static ActionRequest Create(ActiveConnection connection, int id, string name, IUrlLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        return ActionRequest.OpenInBrowser(name, "the run's results", Url(connection, id), launcher.OpenAsync);
    }

    public static ActionRequest Create(ActiveConnection connection, PipelineRunSnapshot run, IUrlLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        return ActionRequest.OpenInBrowser(run.Name, "the run's results", Url(connection, run), launcher.OpenAsync);
    }
}
