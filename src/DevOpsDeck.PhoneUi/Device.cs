using Avalonia.Controls;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Links;

namespace DevOpsDeck.PhoneUi;

// What the screens ask of the phone, which only its own app can do. A call that says why returns null when it was done,
// else the sentence that says it was not: a screen never takes for done what was not.

/// <summary>The web and the links of other apps.</summary>
internal interface IPhoneBrowser
{
    /// <summary>Opens a web address; else why it did not.</summary>
    string? Open(Uri address);

    /// <summary>Has a browser fetch a file; else why it did not.</summary>
    string? Download(Uri address);

    /// <summary>Links of Azure DevOps can open this app, so Settings says whether they do.</summary>
    bool TakesLinks { get; }

    /// <summary>Whether they do; null when the system does not say.</summary>
    LinkSetup? Links();

    /// <summary>Opens the system's page for it; else why it did not.</summary>
    string? OpenLinksPage();
}

/// <summary>The clipboard and the system's list of where to send something.</summary>
internal interface IPhoneTexts
{
    /// <summary>False when the clipboard did not take the text.</summary>
    bool Copy(string what, string text);

    /// <summary>Offers a text to other apps; else why not.</summary>
    string? Share(string? title, string text);

    /// <summary>The text on the clipboard, which is empty after it.</summary>
    string? TakeFromClipboard();

    /// <summary>Empties the clipboard when the text of the field is still on it; false when it is not, or nothing says so.</summary>
    bool EmptyClipboardOf(string? field);

    /// <summary>A token can be typed or pasted here; without it the app only shows invented data, and has no field.</summary>
    bool TakesToken { get; }

    /// <summary>The line under the field of a new token, on where it is kept.</summary>
    string TokenKept { get; }
}

/// <summary>The system's question who it is.</summary>
internal interface IPhoneLock
{
    /// <summary>The app can ask at all; without it, the screens say that the lock is not on this phone.</summary>
    bool IsOnThisPhone { get; }

    /// <summary>There is something to ask with.</summary>
    bool IsPossible { get; }

    /// <summary>What to say to someone who turns the lock on where nothing can be asked.</summary>
    string NotPossible { get; }

    /// <summary>Asks; false when it was stopped or could not be asked.</summary>
    Task<bool> AskAsync(string title, string? about = null);
}

/// <summary>A file that the person chooses, which the app then gets.</summary>
internal interface IPhoneFiles
{
    /// <summary>An image for a comment; else why none can be chosen.</summary>
    string? ChooseImage(CommentScreen screen);

    /// <summary>A team profile for a project; else why none can be chosen.</summary>
    string? ChooseProfile(Guid project);
}

/// <summary>The window the screens are in, and how the person uses the phone.</summary>
internal interface IPhoneWindow
{
    /// <summary>The person sees the app and can use it.</summary>
    bool IsInFront { get; }

    /// <summary>The middle of the whole window, from the top of what is drawn on; null while it is not known.</summary>
    double? MiddleBelowTop { get; }

    /// <summary>The system's own back, past the app's first screen.</summary>
    void Back();

    /// <summary>Covers or uncovers what is drawn, as the app now says.</summary>
    void FollowCover();

    /// <summary>The switch that keeps what is shown out of the list of recent apps: its words; null where nothing can.</summary>
    (string Title, string Under)? Hiding { get; }

    /// <summary>A screen reader reads what is touched.</summary>
    bool IsScreenReaderOn { get; }

    /// <summary>The tick of a finger held on something.</summary>
    void LongPress();

    /// <summary>The system's text size, 1 as it comes.</summary>
    double FontScale { get; }

    /// <summary>The system's name, "Android".</summary>
    string System { get; }
}

/// <summary>A row that only one app has in Settings, drawn again when what it is drawn from changes.</summary>
internal sealed record SettingsRow(string Name, object?[] From, Func<Control> Draw);

/// <summary>Everything one app gives the screens.</summary>
internal sealed record PhoneDevice(
    Func<Phone.PhoneApp> App, IPhoneBrowser Browser, IPhoneTexts Texts, IPhoneLock Lock, IPhoneFiles Files, IPhoneWindow Window)
{
    /// <summary>The app's own assembly, which holds its licences: each app ships other packages.</summary>
    public required System.Reflection.Assembly Licensed { get; init; }

    /// <summary>Rows of this app's own, above About.</summary>
    public Func<Phone.PhoneApp, IEnumerable<SettingsRow>> SettingsRows { get; init; } = static _ => [];
}

/// <summary>The phone, as its app gave it before the first screen.</summary>
internal static class Host
{
    private static PhoneDevice? _device;

    internal static PhoneDevice Device => _device ?? throw new InvalidOperationException("No app has given the phone.");

    internal static Phone.PhoneApp App => Device.App();

    /// <summary>The app gives the phone, once, before the first screen: what was given first stays.</summary>
    internal static void Give(PhoneDevice device) => _device ??= device;
}
