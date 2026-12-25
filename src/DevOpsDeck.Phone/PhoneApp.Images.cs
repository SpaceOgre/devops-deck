using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone;

/// <summary>Nothing was asked for since the app started: an answer is to a picker that was open when Android stopped the app.</summary>
internal sealed record OpenComment;

/// <summary>What was asked for is of a connection that is gone: an answer goes nowhere.</summary>
internal sealed record NoComment;

/// <summary>Which comment a chosen image is for.</summary>
internal union ImageTarget(CommentScreen, OpenComment, NoComment);

/// <summary>
/// An image that is chosen in Android's picker, which is another app: this one is left meanwhile, may be locked when the answer
/// comes, and may have been stopped. It is read from that moment, and the comment has it as soon as it is on screen.
/// </summary>
public sealed partial class PhoneApp
{
    // More than one when the picker was opened twice.
    private readonly List<(ImageTarget For, ImageRead Read)> _chosenImages = [];
    private ImageTarget _imageFor = new OpenComment();

    /// <summary>The person goes to choose an image for a comment.</summary>
    public void BeginImage(CommentScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        _imageFor = screen;
    }

    /// <summary>An image was chosen. It is not sent anywhere: the comment gets it, without where it was taken.</summary>
    /// <param name="read">Reads the file, on another thread, until what it is given ends it: at most <see cref="MaxImageFile"/> and one more byte.</param>
    public void ChooseImage(Func<CancellationToken, ChosenFile> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        _chosenImages.Add((_imageFor, new ImageRead(read, Environment.Time)));
        RaiseChanged();
    }

    /// <summary>The largest file that is read.</summary>
    public static int MaxImageFile => PreparePhoto.MaxFileBytes;

    private void ForgetImage()
    {
        _imageFor = new NoComment();
        foreach (var (_, read) in _chosenImages)
        {
            read.CallOff();
        }

        _chosenImages.Clear();
    }

    private void TakeImages(PhoneSession? session)
    {
        if (IsLocked || _isAway || session is null)
        {
            return;
        }

        while (_chosenImages is [var (target, read), ..])
        {
            _chosenImages.RemoveAt(0);
            var screen = target switch
            {
                CommentScreen asked => asked,
                OpenComment => Navigation.Top as CommentScreen,
                NoComment => null,
            };

            // Closed meanwhile, as by a link from another app: an image comes into no text that nobody looks at.
            if (screen is { On: CommentOn.WorkItem } && Navigation.Stack.Contains(screen))
            {
                _ = session.Comment(screen).AddImageAsync(read, Environment.MakeSmaller);
            }
            else
            {
                read.CallOff();
            }
        }
    }
}
