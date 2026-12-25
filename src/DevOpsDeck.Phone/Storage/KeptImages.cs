using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Images;

namespace DevOpsDeck.Phone.Storage;

/// <summary>How far the upload of an image of a comment came.</summary>
[JsonDerivedType(typeof(NotUploaded), "not")]
[JsonDerivedType(typeof(ImageUploaded), "there")]
[JsonDerivedType(typeof(UploadRefused), "refused")]
[JsonDerivedType(typeof(UploadUnclear), "unclear")]
[JsonDerivedType(typeof(UploadUnusable), "unusable")]
public closed record ImageUpload;

/// <summary>Nothing of it was sent.</summary>
public sealed record NotUploaded : ImageUpload;

/// <summary>It is in Azure DevOps, and is never sent there again.</summary>
/// <param name="Address">What its text names it by.</param>
public sealed record ImageUploaded(Uri Address) : ImageUpload;

/// <summary>Azure DevOps does not have it: there was no connection, or it said no.</summary>
public sealed record UploadRefused : ImageUpload;

/// <summary>No clear answer, or the app was stopped before one came. Sending it again leaves at most a copy that no text shows.</summary>
public sealed record UploadUnclear : ImageUpload;

/// <summary>Azure DevOps took it and gave no address that a text may name: sent again it would answer the same.</summary>
public sealed record UploadUnusable : ImageUpload;

/// <summary>An image of a kept text, without its content.</summary>
/// <param name="Id">Where its content is.</param>
/// <param name="Name">What the text calls it.</param>
/// <param name="Bytes">How large it is.</param>
/// <param name="IsSmaller">It was made smaller before it was added.</param>
/// <param name="Upload">How far its upload came.</param>
public sealed record KeptImage(Guid Id, string Name, int Bytes, bool IsSmaller, ImageUpload Upload);

/// <summary>The content of an image that is being added to a text.</summary>
public sealed record AddedImage(Guid Id, ReadOnlyMemory<byte> Content);

/// <summary>An image's content.</summary>
public sealed record ImageContent(ReadOnlyMemory<byte> Bytes);

/// <summary>It is not on the phone any more, or can never be read again.</summary>
public sealed record ImageGone;

/// <summary>It cannot be read just now: the phone may be locked.</summary>
public sealed record ImageNotReadable;

/// <summary>What the phone has of an image.</summary>
public union StoredImage(ImageContent, ImageGone, ImageNotReadable);

/// <summary>
/// The contents of the images of the comments that are not sent, each in an encrypted file of its own: the texts are written again
/// at every change, and these once. Which of them are wanted is <see cref="KeptTexts"/>' to say, under its lock.
/// </summary>
/// <param name="folder">Where they are; nothing else is in it.</param>
/// <param name="keys">Their keys, two names for each.</param>
internal sealed class KeptImageFiles(string folder, ITokenKeys keys)
{
    internal void Write(Guid id, ReadOnlyMemory<byte> content)
    {
        Directory.CreateDirectory(folder);
        FileOf(id).Write(About(id), content.ToArray());
    }

    internal StoredImage Read(Guid id)
    {
        try
        {
            return FileOf(id).Read(About(id)) is { } content ? new ImageContent(content) : new ImageGone();
        }
        catch (Exception ex) when (EncryptedFile.IsKnown(ex))
        {
            return EncryptedFile.MayPass(ex) ? new ImageNotReadable() : new ImageGone();
        }
    }

    internal bool Delete(Guid id) => FileOf(id).Delete();

    /// <summary>Deletes all of them and their folder; false when Android could not.</summary>
    internal bool DeleteAll()
    {
        try
        {
            if (!KeepOnly(static _ => false))
            {
                return false;
            }

            if (Directory.Exists(folder))
            {
                Directory.Delete(folder);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Deletes every other one; false when Android could not, and then the next time does.</summary>
    /// <param name="isWanted">Asked of each after all were found: one that is written meanwhile is wanted before it is there.</param>
    internal bool KeepOnly(Func<Guid, bool> isWanted)
    {
        try
        {
            // Also half a file, of an app that was stopped while it wrote one.
            return !Directory.Exists(folder) || Directory.GetFiles(folder).Select(f => Path.GetFileName(f).Split('.')[0]).Distinct().ToList()
                .Select(n => Guid.TryParseExact(n, "N", out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty && !isWanted(id))
                .Aggregate(true, (gone, id) => FileOf(id).Delete() && gone);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Bound to the file: another one put in its place is not read as this.
    private static string About(Guid id) => $"an image of a comment that is not sent {id:N}";

    private EncryptedFile FileOf(Guid id) => new(Path.Combine(folder, id.ToString("N")), keys, $"devopsdeck-image-{id:N}");
}
