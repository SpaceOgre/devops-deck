using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>What is known of an uploaded image's address before the upload: its name, where that is in it, and how long it will be.</summary>
public static class ImageAddress
{
    /// <summary>
    /// What a file called <paramref name="name"/> is called where its name is its address, as on a pull request: with twelve characters no
    /// other has, so two of a name are two files.
    /// </summary>
    public static string NewFileName(string name) => $"{Path.GetFileNameWithoutExtension(name)}-{Guid.NewGuid().ToString("N")[..12]}{Path.GetExtension(name)}";

    /// <summary>How many characters the address of <paramref name="fileName"/> on a work item will have.</summary>
    public static int LengthOnWorkItem(ActiveConnection connection, string fileName)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return LengthOf(connection.Http.BuildUri($"{WorkItemsClient.AttachmentsPath(LongestOf(connection.Project))}/{Guid.Empty:D}")) + "?fileName=".Length + Uri.EscapeDataString(fileName).Length;
    }

    /// <summary>The same on a pull request.</summary>
    public static int LengthOnPullRequest(ActiveConnection connection, Guid repositoryId, int id, string fileName)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return LengthOf(connection.Http.BuildUri(GitClient.AttachmentPath(LongestOf(connection.Project), repositoryId, id, fileName)));
    }

    // An answer's address has the project by its name or by its id.
    private static string LongestOf(string project) => Uri.EscapeDataString(project).Length >= 36 ? project : Guid.Empty.ToString("D");

    private static int LengthOf(Uri address) => address.GetLeftPart(UriPartial.Path).Length;
}
