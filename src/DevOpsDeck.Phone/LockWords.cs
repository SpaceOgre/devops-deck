namespace DevOpsDeck.Phone;

/// <summary>What the app says about its lock: the same while connecting, in Settings and on the lock. It has to stay what the app does.</summary>
public static class LockWords
{
    public const string Ask = "Ask for fingerprint";

    /// <summary>Under the switch while it is on: when it asks, and nothing more.</summary>
    public const string On = "When you open the app, and when you have been away for more than a minute.";

    /// <summary>Under it while it is off: what that risks. The rest is behind <see cref="How"/>.</summary>
    public const string Off = "Off: anyone who holds your unlocked phone can read and change things in your name.";

    public const string Hide = "Recent apps shows an empty picture, and screenshots of the app are blocked.";

    public const string Locked = "Locked";

    public const string HowToOpen = "Use your finger, face or PIN to open it";

    public const string NoScreenLock = "The app is locked, and this phone has no fingerprint or screen lock any more. "
        + "Set one in Android's settings and open the app again, or remove everything and connect anew.";

    public const string How = "How the lock and the token work";

    /// <summary>Behind <see cref="How"/>, a paragraph each.</summary>
    public static IReadOnlyList<string> Explained { get; } =
    [
        "With the lock off, anyone who holds your unlocked phone can read what your token can read: code, pull requests and work items. As far as the token may, they can also, in your name:\n"
            + "• comment, like comments, react to them, add images and change your comments\n"
            + "• change the status and the texts of work items, which are the whole team's\n"
            + "• vote on pull requests, change their descriptions, add images to them, cancel auto-complete and publish your drafts, if you turned that on",
        "These ask for your finger, face or PIN every time, also with the lock off:\n"
            + "• approving or rejecting a deployment\n"
            + "• turning on Start deployments, starting each deployment and creating a tag\n"
            + "• setting auto-complete\n"
            + "• approving a pull request, or publishing a draft, that can merge by it",
        "The app also asks within the minute when it sees that the phone was locked meanwhile, and whenever Android had stopped the app.",
        "The token is stored encrypted, and Android decrypts it only while the phone is unlocked. While the app runs, the token is in the phone's memory too.",
        "The lock closes the app's screens. It is not what encrypts the token.",
        "If you lose the phone, revoke the token in the browser. It then stops working everywhere.",
    ];

    /// <summary>What is under the switch.</summary>
    public static string Under(bool isOn) => isOn ? On : Off;

    /// <summary>What is under "Remember the lists".</summary>
    public static string UnderLists(bool isOn) => isOn
        ? "Starts faster, and keeps texts you have not sent."
        : "Off: the app starts empty. If Android stops it, it forgets unsent texts, and which changes may have been sent, deployments and tags aside.";
}
