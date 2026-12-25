namespace DevOpsDeck.Phone;

/// <summary>What the app says about its lock: the same while connecting, in Settings and on the lock. It has to stay what the app does.</summary>
public static class LockWords
{
    public const string Ask = "Ask for fingerprint";

    public const string Off = "Off: the app opens without asking.";

    public const string Why = "Asks for your finger, face or PIN when you open the app, and when you have been away from it for more than a minute. "
        + "Without it, anyone who holds your unlocked phone can read what your token can read: code, pull requests and work items. "
        + "In your name they can also comment, add images, change your comments, and change the status and the texts of work items, which are the whole team's, if the token may. "
        + "They can also vote on pull requests, change their descriptions, add images to them, cancel auto-complete and publish your drafts, if you turned that on. "
        + "Approving or rejecting a deployment, approving a pull request or publishing a draft that can merge by it, and setting auto-complete ask for your finger, face or PIN every time, also when this is off.";

    public const string Hide = "Recent apps shows an empty picture, and screenshots of the app are blocked.";

    public const string Locked = "Locked";

    public const string HowToOpen = "Use your finger, face or PIN to open it";

    public const string NoScreenLock = "The app is locked, and this phone has no fingerprint or screen lock any more. "
        + "Set one in Android's settings and open the app again, or remove everything and connect anew.";

    public const string How = "How the lock and the token work";

    /// <summary>Behind <see cref="How"/>, a paragraph each.</summary>
    public static IReadOnlyList<string> Explained { get; } =
    [
        "The app also asks within the minute when it sees that the phone was locked meanwhile, and whenever Android had stopped the app.",
        "The token is stored encrypted, and Android decrypts it only while the phone is unlocked. While the app runs, the token is in the phone's memory too.",
        "The lock closes the app's screens. It is not what encrypts the token.",
        "If you lose the phone, revoke the token in the browser. It then stops working everywhere.",
    ];

    /// <summary>What is under the switch.</summary>
    public static string Under(bool isOn) => isOn ? Why : $"{Off}\n{Why}";
}
