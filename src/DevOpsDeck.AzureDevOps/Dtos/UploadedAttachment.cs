namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// The answer to an upload: <c>AttachmentReference</c> of a work item's file, <c>Attachment</c> of a pull request's. Only
/// the address is read (their ids are of different types); <see cref="AttachmentAddress"/> checks it before it is used.
/// </summary>
/// <param name="Url">Where the file is read.</param>
public sealed record UploadedAttachment(string? Url);
