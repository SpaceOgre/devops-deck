using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// The images of a comment. Only one on a work item has them: a pull request's file needs a permission that the phone never asks
/// for (<see cref="WriteScopes"/>). They are uploaded by <see cref="SendAsync"/>, before the text and one after the other, and by
/// nothing else; one that is in Azure DevOps is used from then on and never sent again.
/// </summary>
public sealed partial class CommentPage
{
    /// <summary>The images added to it.</summary>
    public CommentImages Images { get; } = new();

    /// <summary>What the preview shows of them.</summary>
    public CommentPictures Pictures { get; }

    /// <summary>It can have images.</summary>
    public bool TakesImages => !IsOnPullRequest;

    // It is not to be forgotten now.
    internal bool IsBusy => IsSending || Images.IsAdding;

    /// <summary>Where the cursor stands, also after an image was put into the text or taken out of it.</summary>
    public int Caret { get; private set; }

    /// <summary>
    /// Adds an image that was chosen, at the cursor. Where it was taken is removed from it first. Nothing is sent: it is kept with
    /// the text, encrypted, until that is sent.
    /// </summary>
    /// <param name="fileName">What Android calls it.</param>
    /// <param name="content">The file, or its first <see cref="PrepareImage.MaxBytes"/> and one more; null when it could not be read.</param>
    /// <param name="makeSmaller">The phone's part.</param>
    internal async Task AddImageAsync(string? fileName, byte[]? content, MakeSmaller makeSmaller)
    {
        if (!TakesImages || IsSending || Images.IsAdding)
        {
            return;
        }

        (Images.IsAdding, Images.Refusal) = (true, null);
        Suggestions.Close();
        RaiseChanged();
        PreparedPhoto prepared;
        try
        {
            // What was kept comes first: it has names too.
            await _texts.LoadAsync();
            prepared = await Task.Run(() => PreparePhoto.Run(fileName, content, [], makeSmaller));
        }
#pragma warning disable CA1031 // A picture can fail in ways of its own on each phone; nothing was sent, and the text is as it was.
        catch (Exception)
#pragma warning restore CA1031
        {
            prepared = new ImageRefusal("The image could not be read.");
        }

        Images.IsAdding = false;
        if (_isClosed)
        {
            // The phone was disconnected, or has another token: nothing is kept again.
            return;
        }

        Images.Refusal = prepared switch
        {
            ImageRefusal refusal => refusal.Reason,
            _ when Images.All.Count >= PrepareImage.MaxImages => $"A comment can have {PrepareImage.MaxImages} images, so this one was not added.",
            PhotoReady ready when _texts.ImageBytes + ready.Image.Content.Length > KeptTexts.MaxImageBytes =>
                $"The phone keeps at most {TextImage.SizeText(KeptTexts.MaxImageBytes)} of images of comments that are not sent. Send one first, or remove images.",
            PhotoReady ready => Put(ready, fileName),
        };
        RaiseChanged();

        // Now, and not on the way out: an image takes longer to encrypt than a text.
        await Task.Run(_texts.Flush);
    }

    private string? Put(PhotoReady ready, string? fileName)
    {
        // Only now: something may have been written meanwhile.
        var image = ready.Image with { Name = PrepareImage.NameFor(PreparePhoto.NameOf(fileName), ready.Image.Format, Images.Taken(Text)) };
        var added = new AddedImage(Guid.NewGuid(), image.Content);
        var at = Math.Clamp(Caret, 0, Text.Length);
        var line = CommentImages.LineAt(Text, at, image.Markdown);
        Change(() =>
        {
            Images.Add(new KeptImage(added.Id, image.Name, image.Content.Length, ready.IsSmaller, new NotUploaded()), image.Content);
            Caret = at + line.Length;
            _mentions.Draft.Update(Text.Insert(at, line), Caret);
        }, added);
        return null;
    }

    /// <summary>Takes an image out of the list, and its lines out of the text. What is in Azure DevOps already stays there.</summary>
    public void RemoveImage(CommentImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (IsSending || !Images.All.Any(i => i.Kept.Id == image.Kept.Id))
        {
            return;
        }

        Suggestions.Close();
        Change(() =>
        {
            while (ImagePlaces.Find(Text, [image.Name]) is [.., var last])
            {
                var (start, length) = ImagePlaces.ToRemove(Text, last);
                Caret = Caret <= start ? Caret : Math.Max(start, Caret - length);
                _mentions.Draft.Update(Text.Remove(start, length), start);
            }

            Images.Remove(image.Kept.Id);
        });
    }

    // Before the text, which is not sent when one of them does not go through. Null: all that the text shows are there.
    private async Task<SendResult?> UploadImagesAsync(bool wasUnsure)
    {
        while (Images.NextToUpload is { Content: { } content } image)
        {
            // First on the phone, as the text itself: an app that is stopped now does not take it for one that was not sent.
            var before = image.Kept.Upload;
            Images.Set(image.Kept.Id, new UploadUnclear(), isUploading: true);
            _texts.Keep(_item, Now(wasUnsure));
            RaiseChanged();
            if (!await Task.Run(_texts.Flush))
            {
                Images.Set(image.Kept.Id, before);
                if (_texts.Find(_item) is not null)
                {
                    _texts.Keep(_item, Now(wasUnsure));
                }

                return NotStored();
            }

            var (upload, problem) = After(image, before, await _send.UploadImageAsync(_screen.Id, image.Name, content));
            Images.Set(image.Kept.Id, upload);
            if (_texts.Find(_item) is null)
            {
                return new SendResult(SendOutcome.NotSent, "The phone was disconnected meanwhile, so nothing more was sent.");
            }

            _texts.Keep(_item, Now(wasUnsure));
            if (problem is not null)
            {
                return problem;
            }
        }

        return null;
    }

    private static (ImageUpload Upload, SendResult? Problem) After(CommentImage image, ImageUpload before, ImageAnswered answered) => answered switch
    {
        ImageSent sent => (new ImageUploaded(sent.Address), null),
        ImageSentUnusable => (new UploadUnusable(), new SendResult(
            SendOutcome.NotSent, $"Azure DevOps took {image.Name} and answered without an address the text can show it by, so the comment was not sent. Remove it to go on.")),
        ImageNotSent { Result.Outcome: SendOutcome.MayHaveBeenSent } => (new UploadUnclear(), new SendResult(
            SendOutcome.NotSent, $"There was no clear answer to the upload of {image.Name}, so the comment was not sent. Trying again can leave a copy in Azure DevOps that no text shows.")),
        ImageNotSent { Result: var result } => (new UploadRefused(), result with
        {
            Text = $"{image.Name} could not be uploaded, so the comment was not sent either. {result.Text}",
        }),
        SendIsBusy => (before, new SendResult(SendOutcome.NotSent, IsBusyWords)),
    };
}
