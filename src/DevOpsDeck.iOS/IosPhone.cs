using CoreGraphics;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Links;
using Foundation;
using LocalAuthentication;
using UIKit;

namespace DevOpsDeck.PhoneUi;

/// <summary>What the shared screens ask of the phone, as iOS does it. Nothing says that something was done which was not.</summary>
internal sealed class IosPhone : IPhoneBrowser, IPhoneTexts, IPhoneLock, IPhoneFiles, IPhoneWindow
{
    private const string NotOpened = "The phone could not open that address.";

    internal static PhoneDevice Device(Func<Phone.PhoneApp> app)
    {
        var phone = new IosPhone();
        return new(app, phone, phone, phone, phone, phone) { Licensed = typeof(IosPhone).Assembly };
    }

    /// <summary>What the texts call this phone's system, and what it knows its owner by.</summary>
    internal static PhoneOs Os()
    {
        var (proof, either, given) = IosLock.Kind switch
        {
            LABiometryType.FaceId => ("Face ID", "your Face ID or passcode", "your face or passcode"),
            LABiometryType.TouchId => ("Touch ID", "your Touch ID or passcode", "your finger or passcode"),
            _ => ("passcode", "your passcode", "your passcode"),
        };
        return new("iOS", "delete this app from the phone") { Proof = proof, Either = either, Given = given, TellsWhetherLocked = false };
    }

    /// <summary>Why the app cannot ask who you are; null when it can.</summary>
    internal static CannotAsk? WhyNotAsk() =>
        IosLock.IsPossible ? null : new CannotAsk.NoLockSet("iOS's Settings") { Lock = "passcode", Any = "passcode" };

    public string? Open(Uri address)
    {
        if (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp || NSUrl.FromString(address.AbsoluteUri) is not { } url)
        {
            return NotOpened;
        }

        // iOS answers later whether it did.
        UIApplication.SharedApplication.OpenUrl(url, new UIApplicationOpenUrlOptions(), opened =>
        {
            if (!opened)
            {
                Say(NotOpened);
            }
        });
        return null;
    }

    // The browser fetches it.
    public string? Download(Uri address) => Open(address);

    // Links of Azure DevOps open this app only with an entitlement, which a copy signed by SideStore cannot have.
    public bool TakesLinks => false;

    public LinkSetup? Links() => null;

    public string? OpenLinksPage() => "Links cannot open this app.";

    public bool Copy(string what, string text)
    {
        UIPasteboard.General.String = text;
        if (!UIPasteboard.General.HasStrings && text.Length > 0)
        {
            return false;
        }

        // iOS says nothing itself.
        Say("Copied.");
        return true;
    }

    public string? Share(string? title, string text)
    {
        if (IosWindow.Top is not { View: { } view } top)
        {
            return "The phone could not share that.";
        }

        var sheet = new UIActivityViewController([new NSString(text)], null);

        // An iPad shows it as a bubble, which has to come from somewhere.
        if (sheet.PopoverPresentationController is { } bubble)
        {
            bubble.SourceView = view;
            bubble.SourceRect = new CGRect(view.Bounds.Width / 2, view.Bounds.Height / 2, 0, 0);
        }

        top.PresentViewController(sheet, true, null);
        return null;
    }

    public string? TakeFromClipboard()
    {
        var text = UIPasteboard.General.String;
        if (!string.IsNullOrEmpty(text))
        {
            UIPasteboard.General.Items = [];
        }

        return text;
    }

    public bool EmptyClipboardOf(string? field)
    {
        if (!PastedToken.IsStillOn(UIPasteboard.General.String, field))
        {
            return false;
        }

        UIPasteboard.General.Items = [];
        return true;
    }

    // This build only shows invented data: there is nowhere to type a token.
    public bool TakesToken => false;

    public string TokenKept => "Kept in memory only, until the app is closed.";

    public bool IsOnThisPhone => true;

    public bool IsPossible => IosLock.IsPossible;

    public string NotPossible => "Set a passcode in iOS's Settings first.";

    public Task<bool> AskAsync(string title, string? about = null) =>
        IosLock.IsPossible ? IosLock.AskAsync(about is null ? title : $"{title}: {about}") : Task.FromResult(false);

    public string? ChooseImage(CommentScreen screen) => IosFiles.ChooseImage(screen) ? null : "The phone could not show its photos.";

    public string? ChooseProfile(Guid project) => IosFiles.ChooseProfile(project) ? null : "The phone could not show its files.";

    public bool IsInFront => IosWindow.IsInFront;

    public double? MiddleBelowTop => null;

    // Only asked over the first screen, which iOS has no way back from.
    public void Back()
    {
    }

    public void FollowCover() => IosWindow.FollowCover();

    // iOS lets no app stop screenshots, so only the app switcher is named.
    public (string Title, string Under)? Hiding =>
        ("Hide the content in the app switcher", "The app switcher shows only the app's name. Screenshots can still be taken.");

    public bool IsScreenReaderOn => UIAccessibility.IsVoiceOverRunning;

    public void LongPress()
    {
        // Deprecated from iOS 17.5 for one that is tied to a view, which iOS 16 does not have; it still ticks.
#pragma warning disable CA1422
        using var tick = new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Medium);
#pragma warning restore CA1422
        tick.ImpactOccurred();
    }

    public double FontScale => IosWindow.FontScale;

    public string System => "iOS";

    private static void Say(string words) => Shell.Current?.Notice(words);
}
