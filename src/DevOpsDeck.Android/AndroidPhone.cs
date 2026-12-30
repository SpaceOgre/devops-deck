using Android.Views;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Links;

namespace DevOpsDeck.PhoneUi;

/// <summary>
/// What the shared screens ask of the phone, as Android does it: through the activity that is in front. With none, nothing
/// is done and nothing is said.
/// </summary>
internal sealed class AndroidPhone : IPhoneBrowser, IPhoneTexts, IPhoneLock, IPhoneFiles, IPhoneWindow
{
    internal static void Give()
    {
        var phone = new AndroidPhone();
        Host.Give(new(static () => AndroidHost.App, phone, phone, phone, phone, phone)
        {
            Licensed = typeof(AndroidPhone).Assembly,
#if FIXTURES
            SettingsRows = FixtureRows.Of,
#endif
        });
        ScrollHandlePhone.Register();
    }

    public string? Open(Uri address) => MainActivity.Current?.OpenInBrowser(address) == true ? null : LinkWords.NoBrowser;

    public string? Download(Uri address) =>
        MainActivity.Current is { } activity && Browser.Open(activity, address) ? null : LinkWords.NoBrowser;

    public bool TakesLinks => true;

    public LinkSetup? Links() => LinkState.Now();

    public string? OpenLinksPage() => MainActivity.Current is { } activity && LinkState.OpenPage(activity)
        ? null : "This phone has no page for that. Look for DevOpsDeck under Apps in Android's settings.";

    public bool Copy(string what, string text) => MainActivity.Current?.Copy(what, text) != false;

    // Android takes no more than about a megabyte from an app at once.
    public string? Share(string? title, string text)
    {
        try
        {
            MainActivity.Current?.Share(title, text);
            return null;
        }
        catch (Java.Lang.RuntimeException)
        {
            return "That is more text than Android takes at once. Select less of it.";
        }
    }

    public string? TakeFromClipboard() => MainActivity.Current?.TakeFromClipboard();

    public bool EmptyClipboardOf(string? field) => MainActivity.Current?.EmptyClipboardOf(field) == true;

    public bool TakesToken => true;

    public string TokenKept => "Kept encrypted by Android.";

    public bool IsOnThisPhone => true;

    // The app's own context: at a start there is no activity yet.
    public bool IsPossible => Fingerprint.IsPossible(Android.App.Application.Context);

    public string NotPossible => "Set a fingerprint or a screen lock in Android's settings first.";

    public Task<bool> AskAsync(string title, string? about = null) =>
        MainActivity.Current is { } activity && Fingerprint.IsPossible(activity) ? Fingerprint.AskAsync(activity, title, about) : Task.FromResult(false);

    public string? ChooseImage(CommentScreen screen)
    {
        MainActivity.Current?.ChooseImage(screen);
        return null;
    }

    public string? ChooseProfile(Guid project)
    {
        MainActivity.Current?.ChooseProfile(project);
        return null;
    }

    public bool IsInFront => MainActivity.Current is { IsInFront: true };

    public double? MiddleBelowTop => MainActivity.Current?.MiddleBelowTop;

    public void Back() => MainActivity.Current?.OnBackPressedDispatcher.OnBackPressed();

    public void FollowCover() => MainActivity.Current?.FollowCover();

    public (string Title, string Under)? Hiding => ("Hide the content in recent apps", DevOpsDeck.Phone.LockWords.Hide);

    public bool IsScreenReaderOn => Android.App.Application.Context.GetSystemService(Android.Content.Context.AccessibilityService)
        is Android.Views.Accessibility.AccessibilityManager { IsTouchExplorationEnabled: true };

    public void LongPress() => MainActivity.Current?.Window?.DecorView.PerformHapticFeedback(FeedbackConstants.LongPress);

    public double FontScale => Android.App.Application.Context.Resources!.Configuration!.FontScale;

    public string System => "Android";
}
