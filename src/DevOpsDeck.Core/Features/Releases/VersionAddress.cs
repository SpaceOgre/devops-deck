using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>A version's page in the browser: the repository's files at its tag, or at its branch while it is not tagged.</summary>
public static class VersionAddress
{
    /// <summary>The page of <paramref name="tag"/>, or of <paramref name="next"/>'s branch without one.</summary>
    public static Uri Url(ActiveConnection connection, VersionTag? tag, NextVersion? next)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return Page(connection, tag is not null ? "GT" + tag.Name : "GB" + next!.Branch);
    }

    /// <summary>The page of the tag named <paramref name="tag"/>; the repository's own for null.</summary>
    public static Uri Url(ActiveConnection connection, string? tag)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return Page(connection, tag is null ? null : "GT" + tag);
    }

    private static Uri Page(ActiveConnection connection, string? version)
    {
        var repository = connection.Profile.Versioning?.Repository
            ?? throw new InvalidOperationException("The connection's profile has no versioning section.");
        return new Uri($"{connection.ProjectUrl}_git/{AdoPath.Segment(repository)}{(version is null ? null : $"?version={Uri.EscapeDataString(version)}")}");
    }
}
