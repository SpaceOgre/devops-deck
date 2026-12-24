using System.Globalization;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>The web address of a run's results page. Builds text only.</summary>
public static class PipelineRunAddress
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
}
