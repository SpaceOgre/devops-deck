using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>Where the images of one text are uploaded, and which address of an answer its text may name.</summary>
public sealed class ImageTarget
{
    private readonly bool _isNameInAddress;
    private readonly Func<string, string, WriteRequest> _request;
    private readonly Func<string, ReadOnlyMemory<byte>, CancellationToken, Task<string?>> _upload;
    private readonly Func<string, int> _addressLength;

    private ImageTarget(
        string place, bool isNameInAddress, Func<string, string, WriteRequest> request, Func<string, ReadOnlyMemory<byte>, CancellationToken, Task<string?>> upload, Func<string, int> addressLength)
    {
        Place = place;
        _isNameInAddress = isNameInAddress;
        _request = request;
        _upload = upload;
        _addressLength = addressLength;
    }

    /// <summary>What they are uploaded for, in words: <c>User Story 4101</c>.</summary>
    public string Place { get; }

    /// <summary>For a comment, a description or acceptance criteria of a work item.</summary>
    public static ImageTarget ForWorkItem(ActiveConnection connection, int id, string name)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return new(
            name,
            isNameInAddress: false,
            (file, size) => new WriteRequest(
                "POST", connection.Http.BuildUri(WorkItemsClient.AttachmentsPath(connection.Project), WorkItemsClient.AttachmentQuery(file)), Bytes(file, size), "application/octet-stream"),
            async (file, content, ct) =>
                AttachmentAddress.OfWorkItem(connection.Organization, (await connection.WorkItems.UploadAttachmentAsync(connection.Project, id, file, content, ct)).Url, file)?.AbsoluteUri,
            file => LengthOf(connection.Http.BuildUri($"{WorkItemsClient.AttachmentsPath(LongestOf(connection.Project))}/{Guid.Empty:D}")) + "?fileName=".Length + Uri.EscapeDataString(file).Length);
    }

    /// <summary>For a comment of a pull request: on it, on a line, or a reply.</summary>
    public static ImageTarget ForPullRequest(ActiveConnection connection, Guid repositoryId, int id)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return new(
            $"!{id}",
            isNameInAddress: true,
            (file, size) => new WriteRequest(
                "POST", connection.Http.BuildUri(GitClient.AttachmentPath(connection.Project, repositoryId, id, file)), Bytes(file, size), "application/octet-stream"),
            async (file, content, ct) =>
                AttachmentAddress.OfPullRequest(
                    connection.Organization, (await connection.Git.UploadAttachmentAsync(connection.Project, repositoryId, id, file, content, ct)).Url, repositoryId, id, file)?.AbsoluteUri,
            file => LengthOf(connection.Http.BuildUri(GitClient.AttachmentPath(LongestOf(connection.Project), repositoryId, id, file))));
    }

    /// <summary>For a page of a wiki: a file of its repository, on the branch the page is saved to.</summary>
    /// <param name="connection">The project.</param>
    /// <param name="wikiId">The wiki.</param>
    /// <param name="repositoryId">The repository its files are in.</param>
    /// <param name="mappedPath">The folder of the repository the wiki is in.</param>
    /// <param name="branch">The branch, or null when the wiki names none.</param>
    /// <param name="page">The page's title.</param>
    public static ImageTarget ForWiki(ActiveConnection connection, Guid wikiId, Guid repositoryId, string mappedPath, string? branch, string page)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return new(
            page,
            isNameInAddress: true,
            (file, size) => new WriteRequest(
                "PUT", connection.Http.BuildUri(WikiClient.AttachmentsPath(connection.Project, wikiId), WikiClient.AttachmentQuery(file, branch)), $"(the image {file}, {size}, as Base64)", "application/octet-stream"),
            async (file, content, ct) =>
                AttachmentAddress.OfWiki((await connection.Wikis.UploadAttachmentAsync(connection.Project, wikiId, branch, file, content, ct)).Path, mappedPath, file) is { } path
                && await IsWholeAsync(connection, repositoryId, mappedPath, branch, path, content, ct)
                    ? path
                    : null,
            file => mappedPath.TrimEnd('/').Length + "/.attachments/".Length + file.Length);
    }

    // How the service wants the bytes is not documented, so what it kept is read once: a page never shows a picture that is none.
    // What cannot be read (the token may not read code) is taken as it was answered.
    private static async Task<bool> IsWholeAsync(
        ActiveConnection connection, Guid repositoryId, string mappedPath, string? branch, string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        if (branch is null)
        {
            return true;
        }

        var folder = mappedPath.TrimEnd('/');
        try
        {
            var kept = await connection.Git.GetBranchItemContentAsync(
                connection.Project, repositoryId, path.StartsWith(folder + "/", StringComparison.Ordinal) ? path : folder + path, branch, (2L * content.Length) + 4, cancellationToken);
            return kept is not null && content.Span.SequenceEqual(kept);
        }
        catch (AdoApiException)
        {
            return true;
        }
    }

    /// <summary>
    /// What a file called <paramref name="name"/> is called there: where the name is its address, with a part no other has, so
    /// two of a name on one pull request are two files.
    /// </summary>
    public string NewFileName(string name) =>
        _isNameInAddress ? $"{Path.GetFileNameWithoutExtension(name)}-{Guid.NewGuid().ToString("N")[..12]}{Path.GetExtension(name)}" : name;

    /// <summary>The upload as the dialog shows it: the body in words, as a file's bytes say nothing.</summary>
    public WriteRequest Request(string fileName, string size) => _request(fileName, size);

    /// <summary>Uploads it once; null when the answer holds no address the text may name.</summary>
    public Task<string?> UploadAsync(string fileName, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) => _upload(fileName, content, cancellationToken);

    /// <summary>
    /// How many characters the address of <paramref name="fileName"/> will have, for a text with a limit: known before the upload,
    /// as the text is checked before anything is sent.
    /// </summary>
    public int AddressLength(string fileName) => _addressLength(fileName);

    // An answer's address has the project by its name or by its id.
    private static string LongestOf(string project) => Uri.EscapeDataString(project).Length >= 36 ? project : Guid.Empty.ToString("D");

    private static int LengthOf(Uri address) => address.GetLeftPart(UriPartial.Path).Length;

    private static string Bytes(string file, string size) => $"(the image {file}, {size})";
}
