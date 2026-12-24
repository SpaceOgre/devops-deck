using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>A repository's page in the browser, at a tag or a branch.</summary>
public static class TagAddress
{
    /// <summary>The page of the tag named <paramref name="tag"/>.</summary>
    public static Uri Url(ActiveConnection connection, string repository, string tag) =>
        Page(connection, repository, "GT" + (tag ?? throw new ArgumentNullException(nameof(tag))));

    /// <summary>The page at <paramref name="version"/>, as the address writes one (<c>GTv2.8.0</c>, <c>GBmain</c>); the repository's own for null.</summary>
    public static Uri Page(ActiveConnection connection, string repository, string? version)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(repository);
        return new Uri($"{connection.ProjectUrl}_git/{AdoPath.Segment(repository)}{(version is null ? null : $"?version={Uri.EscapeDataString(version)}")}");
    }
}
