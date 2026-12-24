using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>Where a wiki's files are in its repository, and the addresses of those that are no page.</summary>
public static class WikiFiles
{
    /// <summary>The folder Azure DevOps puts pictures and other files of a wiki in.</summary>
    public const string Attachments = "/.attachments/";

    /// <summary>The path of a wiki's file from the repository's root; one given from the wiki's folder gets that folder first.</summary>
    public static string InRepository(WikiSource wiki, string file)
    {
        ArgumentNullException.ThrowIfNull(wiki);
        ArgumentNullException.ThrowIfNull(file);
        var path = "/" + file.TrimStart('/');
        var root = "/" + wiki.MappedPath.Trim('/');
        return root.Length == 1 || path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase) ? path : root + path;
    }

    /// <summary>
    /// <paramref name="path"/> from the folder <paramref name="folder"/>, with <c>.</c> and <c>..</c> worked out; null when it
    /// leads above the root.
    /// </summary>
    public static string? Join(string folder, string path)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(path);
        var parts = new List<string>();
        foreach (var part in (path.StartsWith('/') ? path : $"{folder}/{path}").Split('/'))
        {
            switch (part)
            {
                case "" or ".":
                    break;
                case ".." when parts.Count == 0:
                    return null;
                case "..":
                    parts.RemoveAt(parts.Count - 1);
                    break;
                default:
                    parts.Add(part);
                    break;
            }
        }

        return "/" + string.Join('/', parts);
    }

    /// <summary>
    /// A picture's address: its file in the wiki's repository (Items - Get), on the organisation's own host. Read by
    /// <see cref="WikiPictures"/> only.
    /// </summary>
    public static string Picture(ActiveConnection connection, WikiPlace place, string path)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(place);
        return $"{PicturesOf(connection, place)}{Uri.EscapeDataString(path)}";
    }

    /// <summary>What every <see cref="Picture"/> of <paramref name="place"/> starts with.</summary>
    internal static string PicturesOf(ActiveConnection connection, WikiPlace place) =>
        $"{connection.ProjectUrl}_apis/git/repositories/{place.Wiki.RepositoryId:D}/items?versionDescriptor.versionType=branch"
        + $"&versionDescriptor.version={Uri.EscapeDataString(place.Branch ?? string.Empty)}&path=";

    /// <summary>The web page of a file that is no page (a document in the attachments), opened in the browser.</summary>
    public static string Web(ActiveConnection connection, WikiPlace place, string path)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(place);
        var version = place.Branch is { Length: > 0 } branch ? "&version=GB" + Uri.EscapeDataString(branch) : string.Empty;
        return $"{connection.ProjectUrl}_git/{place.Wiki.RepositoryId:D}?path={Uri.EscapeDataString(path)}{version}";
    }
}
