using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Links;
using UIKit;

namespace DevOpsDeck.PhoneUi;

/// <summary>
/// What the shared screens ask of the phone, as this trial answers it: what is not built yet says so, and nothing says that
/// something was done which was not.
/// </summary>
internal sealed class IosPhone : IPhoneBrowser, IPhoneTexts, IPhoneLock, IPhoneFiles, IPhoneWindow
{
    internal static PhoneDevice Device(Func<Phone.PhoneApp> app)
    {
        var phone = new IosPhone();
        return new(app, phone, phone, phone, phone, phone) { Licensed = typeof(IosPhone).Assembly };
    }

    public string? Open(Uri address) => NotYet("Opening a web page");

    public string? Download(Uri address) => NotYet("Downloading a file");

    public bool TakesLinks => false;

    public LinkSetup? Links() => null;

    public string? OpenLinksPage() => NotYet("Opening links");

    public bool Copy(string what, string text)
    {
        Say(NotYet("Copying"));
        return false;
    }

    public string? Share(string? title, string text) => NotYet("Sharing");

    public string? TakeFromClipboard()
    {
        Say(NotYet("Pasting"));
        return null;
    }

    public bool EmptyClipboardOf(string? field) => false;

    // This build only shows invented data: there is nowhere to type a token.
    public bool TakesToken => false;

    public string TokenKept => "Kept in memory only, until the app is closed.";

    public bool IsOnThisPhone => false;

    public bool IsPossible => false;

    public string NotPossible => NotYet("The lock");

    public Task<bool> AskAsync(string title, string? about = null)
    {
        Say(NotYet("Asking who you are"));
        return Task.FromResult(false);
    }

    public string? ChooseImage(CommentScreen screen) => NotYet("Choosing an image");

    public string? ChooseProfile(Guid project) => NotYet("Choosing a team profile");

    public bool IsInFront => true;

    public double? MiddleBelowTop => null;

    // Only asked over the first screen, which iOS has no way back from.
    public void Back()
    {
    }

    // Nothing is covered: there is no lock, and nothing is hidden from the list of apps.
    public void FollowCover()
    {
    }

    public bool HidesContent => false;

    public bool IsScreenReaderOn => UIAccessibility.IsVoiceOverRunning;

    public void LongPress()
    {
    }

    public double FontScale => 1;

    public string System => "iOS";

    private static string NotYet(string what) => $"{what} is not on this phone yet.";

    private static void Say(string words) => Shell.Current?.Notice(words);
}
