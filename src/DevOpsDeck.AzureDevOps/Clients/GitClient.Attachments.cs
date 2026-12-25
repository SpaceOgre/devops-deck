using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>Files uploaded for the comments of a pull request.</summary>
public sealed partial class GitClient
{
    /// <summary>
    /// Uploads a file to a pull request (Pull Request Attachments - Create, 7.1). The name is part of the address, so it has to
    /// be one the pull request does not have; it is left out of errors and the log.
    /// </summary>
    public Task<UploadedAttachment> UploadAttachmentAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        string fileName,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken = default) =>
        _http.PostBytesOnceAsync(
            AttachmentPath(project, repositoryId, pullRequestId, fileName),
            $"{PullRequestPath(project, repositoryId, pullRequestId)}/attachments/(file)",
            content,
            AdoJsonContext.Default.UploadedAttachment,
            cancellationToken: cancellationToken);

    /// <summary>The path a file named <paramref name="fileName"/> is uploaded to.</summary>
    public static string AttachmentPath(string project, Guid repositoryId, int pullRequestId, string fileName) =>
        $"{PullRequestPath(project, repositoryId, pullRequestId)}/attachments/{AdoPath.Segment(fileName)}";
}
