using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone;

/// <summary>
/// An image that is chosen in Android's picker, which is another app: this one is left meanwhile, may be locked when the answer
/// comes, and may have been stopped. The answer waits until the comment is there to take it.
/// </summary>
public sealed partial class PhoneApp
{
    private (string? Name, byte[]? Content)? _chosenImage;

    // Which comment it is for. Not known any more when Android stopped the app: then it is for the one that is open again.
    private CommentScreen? _imageFor;

    /// <summary>The person goes to choose an image for a comment.</summary>
    public void BeginImage(CommentScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        (_imageFor, _chosenImage) = (screen, null);
    }

    /// <summary>An image was chosen. It is not sent anywhere: the comment gets it, without where it was taken.</summary>
    /// <param name="fileName">What Android calls it.</param>
    /// <param name="content">The file, or its first bytes and one more than may be; null when it could not be read.</param>
    public void ChooseImage(string? fileName, byte[]? content)
    {
        _chosenImage = (fileName, content);
        RaiseChanged();
    }

    private void ForgetImage() => (_imageFor, _chosenImage) = (null, null);

    private void TakeImage(PhoneSession? session)
    {
        if (IsLocked || _isAway || session is null || _chosenImage is not var (name, content))
        {
            return;
        }

        var screen = _imageFor ?? Navigation.Top as CommentScreen;
        ForgetImage();

        // Closed meanwhile, as by a link from another app: an image comes into no text that nobody looks at.
        if (screen is { On: CommentOn.WorkItem } && Navigation.Stack.Contains(screen))
        {
            _ = session.Comment(screen).AddImageAsync(name, content, Environment.MakeSmaller);
        }
    }
}
