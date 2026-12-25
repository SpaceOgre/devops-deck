using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// The images of a comment or another text. On a pull request they need Change pull requests, as its files need <see cref="WriteScopes.Code"/>. They are uploaded by <see cref="SendAsync"/>, before the text and one after the other, and by
/// nothing else; one that is in Azure DevOps is used from then on and never sent again.
/// </summary>
public sealed partial class CommentPage
{
    /// <summary>The images added to it.</summary>
    public CommentImages Images { get; } = new();

    /// <summary>What the preview shows of them.</summary>
    public CommentPictures Pictures { get; }

    /// <summary>Images can be added to it: on a pull request only while Change pull requests is on.</summary>
    public bool TakesImages => !IsOnPullRequest || _send.MayChangePullRequests();

    /// <summary>It has something to say of images: also one that was added while they could be.</summary>
    public bool ShowsImages => TakesImages || Images.All.Count > 0;

    /// <summary>Azure DevOps refused an image last, not the text.</summary>
    internal bool WasImageRefused { get; private set; }

    /// <summary>What was refused last needs Change pull requests, and <see cref="WriteScopes.Code"/>.</summary>
    internal bool NeedsCode => IsOnPullRequest && (WasImageRefused || _screen.Field is not null);

    // An image that was added and is not in Azure DevOps cannot go there now.
    private string? WaitsForImages => TakesImages || Images.NextToUpload is not { } image ? null
        : $"{image.Name} cannot be uploaded: {WriteScopes.ChangePullRequests} is off in Settings. Turn it on, or remove the image.";

    // What is being read or made ready, in the order it was chosen; the last of them is waited for by the next.
    private readonly List<ImageRead> _reads = [];
    private Task _adding = Task.CompletedTask;

    /// <summary>One can be added now: not while there is a question about somebody else's change.</summary>
    public bool CanAddImage => TakesImages && !IsSending && !Images.TakesNoMore && Edit is null or { WhyNoImage: null };

    // It is not to be forgotten now.
    internal bool IsBusy => IsSending || Images.IsAdding;

    /// <summary>Where the cursor stands, also after an image was put into the text or taken out of it.</summary>
    public int Caret { get; private set; }

    /// <summary>
    /// Adds an image that was chosen, at the cursor, once it is read and ready; until then the comment waits. Where it was taken is
    /// removed from it first. Nothing is sent: it is kept with the text, encrypted, until that is sent. Several come one after the other.
    /// </summary>
    /// <param name="read">Its file, which is being read.</param>
    /// <param name="makeSmaller">The phone's part.</param>
    internal Task AddImageAsync(ImageRead read, MakeSmaller makeSmaller)
    {
        if (!TakesImages)
        {
            read.CallOff();
            return Task.CompletedTask;
        }

        if (!Images.IsAdding)
        {
            Images.Refusal = null;
        }

        if (IsSending)
        {
            read.CallOff();
            Refuse($"{Words.What} was on its way already.");
            RaiseChanged();
            return Task.CompletedTask;
        }

        _reads.Add(read);
        Images.IsAdding = true;
        Suggestions.Close();
        _adding = AddNextAsync(_adding, read, makeSmaller);
        RaiseChanged();
        return _adding;
    }

    /// <summary>The person does not want to wait for what is being made ready.</summary>
    public void CancelImages()
    {
        foreach (var read in _reads.ToList())
        {
            read.CallOff();
        }
    }

    private async Task AddNextAsync(Task before, ImageRead read, MakeSmaller makeSmaller)
    {
        // Also when there is none before it: what called this has yet to note this one.
        await Task.Yield();
        await before;
        try
        {
            await AddAsync(read, makeSmaller);
        }
        catch (OperationCanceledException)
        {
            // Called off: the text is as it was.
        }
#pragma warning disable CA1031 // A picture can fail in ways of its own on each phone; nothing was sent, and the text is as it was.
        catch (Exception)
#pragma warning restore CA1031
        {
            Refuse("The image could not be read.");
        }

        _reads.Remove(read);
        Images.IsAdding = _reads.Count > 0;
        if (!_isClosed)
        {
            RaiseChanged();
            var reopening = Images.IsAdding ? Task.CompletedTask : EndLeaveAsync();
            await Task.Run(_texts.Flush);
            await reopening;
        }
    }

    private async Task AddAsync(ImageRead read, MakeSmaller makeSmaller)
    {
        // What was kept comes first: it has names too.
        await _texts.LoadAsync();
        switch (await read.WaitAsync())
        {
            case ReadCalledOff:
                break;
            case ReadTookTooLong:
                Refuse("It took longer than a minute to get. If it is in the cloud, open it in your photos first, and add it again.");
                break;
            case ChosenFile file:
                // The decoder cannot be stopped; what it still makes after a Cancel is dropped.
                var prepared = await Task.Run(() => PreparePhoto.Run(file.Name, file.Content, [], makeSmaller), read.CalledOff).WaitAsync(read.CalledOff);
                if (Edit is not null && await Edit.WhyNoImageAsync(read.CalledOff) is { } reason)
                {
                    Refuse(reason);
                    break;
                }

                await TakeAsync(prepared, file.Name, read.CalledOff);
                break;
        }
    }

    private async Task TakeAsync(PreparedPhoto prepared, string? fileName, CancellationToken calledOff)
    {
        switch (prepared)
        {
            case ImageRefusal refusal:
                Refuse(refusal.Reason);
                break;
            case PhotoReady when Images.IsFull:
                Refuse($"{Words.One} can have {PrepareImage.MaxImages} images.");
                break;
            case PhotoReady ready when _texts.ImageBytes + ready.Image.Content.Length > KeptTexts.MaxImageBytes:
                Refuse($"The phone keeps at most {TextImage.SizeText(KeptTexts.MaxImageBytes)} of images of texts that are not sent. Send one first, or remove images.");
                break;
            case PhotoReady ready:
                await StoreAsync(ready, fileName, calledOff);
                break;
        }
    }

    // On the phone first, and then in the text: a full phone is said now, and leaving the app has no image to write.
    private async Task StoreAsync(PhotoReady ready, string? fileName, CancellationToken calledOff)
    {
        var added = new AddedImage(Guid.NewGuid(), ready.Image.Content);
        var storing = Task.Run(() => _texts.StoreImage(added), CancellationToken.None);
        try
        {
            // Android encrypts a large one for seconds: a Cancel does not wait for that.
            if (await storing.WaitAsync(calledOff))
            {
                // Before anything else can call it off: both are on this thread.
                calledOff.ThrowIfCancellationRequested();
                if (Edit?.WhyNoImage is { } reason)
                {
                    // Only now: the texts of before were read late.
                    Refuse(reason);
                    Dropped = DropAsync(storing, added.Id);
                    return;
                }

                Put(added.Id, ready, fileName);
            }
            else
            {
                Refuse("The phone could not store it. The phone may be full.");
            }
        }
        catch (OperationCanceledException)
        {
            // Called off, disconnected, or another token: nothing is kept again.
            Dropped = DropAsync(storing, added.Id);
            throw;
        }
    }

    // What was called off while it was being stored is gone when this ends.
    internal Task Dropped { get; private set; } = Task.CompletedTask;

    private async Task DropAsync(Task storing, Guid id)
    {
        await storing;
        await Task.Run(() => _texts.DropImage(id));
    }

    private void Refuse(string reason) => Images.Refusal = Images.Refusal is { } earlier ? $"{earlier} {reason}" : reason;

    private void Put(Guid id, PhotoReady ready, string? fileName)
    {
        // Only now: something may have been written meanwhile.
        var image = ready.Image with { Name = PrepareImage.NameFor(PreparePhoto.NameOf(fileName), ready.Image.Format, Images.Taken(Text)) };
        var at = Math.Clamp(Caret, 0, Text.Length);
        var line = CommentImages.LineAt(Text, at, image.Markdown);
        Change(() =>
        {
            Images.Add(new KeptImage(id, image.Name, image.Content.Length, ready.IsSmaller, new NotUploaded()), image.Content);
            Caret = at + line.Length;
            _mentions.Draft.Update(Text.Insert(at, line), Caret);
        });
    }

    /// <summary>Takes an image out of the list, and its lines out of the text. What is in Azure DevOps already stays there.</summary>
    public void RemoveImage(CommentImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (IsSending || Edit is { CanType: false } || !Images.All.Any(i => i.Kept.Id == image.Kept.Id))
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
    private async Task<SendResult?> UploadImagesAsync(bool wasUnsure, Guid? repository)
    {
        while (Images.NextToUpload is { } image)
        {
            if (image is not { Problem: null, Content: { } content })
            {
                return new SendResult(SendOutcome.NotSent, $"{image.Problem ?? $"{image.Name} cannot be read."} {Words.What} was not sent.");
            }

            // First on the phone, as the text itself: an app that is stopped now does not take it for one that was not sent.
            var before = image.Kept.Upload;
            Images.Set(image.Kept.Id, new UploadUnclear(), isUploading: true);
            KeepNow(wasUnsure);
            RaiseChanged();
            if (!await Task.Run(_texts.Flush))
            {
                Images.Set(image.Kept.Id, before);
                if (_texts.Find(_item) is not null)
                {
                    KeepNow(wasUnsure);
                }

                return NotStored();
            }

            var (upload, problem) = After(image, before, await UploadAsync(repository, image.Name, content));
            Images.Set(image.Kept.Id, upload);
            if (_texts.Find(_item) is null)
            {
                return new SendResult(SendOutcome.NotSent, "The phone was disconnected meanwhile, so nothing more was sent.");
            }

            KeepNow(wasUnsure);
            if (problem is not null)
            {
                WasImageRefused = problem.Outcome == SendOutcome.Refused;
                return problem;
            }
        }

        return null;
    }

    private Task<ImageAnswered> UploadAsync(Guid? repository, string name, ReadOnlyMemory<byte> content) => IsOnPullRequest
        ? _send.UploadPullRequestImageAsync(repository!.Value, _screen.Id, name, content)
        : _send.UploadImageAsync(_screen.Id, name, content);

    private (ImageUpload Upload, SendResult? Problem) After(CommentImage image, ImageUpload before, ImageAnswered answered) => answered switch
    {
        ImageSent sent => (new ImageUploaded(sent.Address), null),
        ImageSentUnusable => (new UploadUnusable(), new SendResult(
            SendOutcome.NotSent, $"Azure DevOps took {image.Name} and answered without an address the text can show it by, so {Words.It} was not sent. Remove it to go on.")),
        ImageNotSent { Result.Outcome: SendOutcome.MayHaveBeenSent } => (new UploadUnclear(), new SendResult(
            SendOutcome.NotSent, $"There was no clear answer to the upload of {image.Name}, so {Words.It} was not sent. Trying again can leave a copy in Azure DevOps that no text shows.")),
        ImageNotSent { Result: var result } => (new UploadRefused(), result with
        {
            Text = $"{image.Name} could not be uploaded, so {Words.It} was not sent either. {result.Text}",
        }),
        SendIsBusy => (before, new SendResult(SendOutcome.NotSent, IsBusyWords)),
    };
}
